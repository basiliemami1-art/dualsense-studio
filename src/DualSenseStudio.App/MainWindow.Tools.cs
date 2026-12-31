using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;
using Microsoft.Win32;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;

namespace DualSenseStudio.App;

public partial class MainWindow
{
    private double _power;
    private string _accent = "#387BFF";
    private AppSettings? _historyState;
    private readonly List<AppSettings> _undo = [], _redo = [];
    private long _lastEdit;
    private bool _restoring;
    private Window? _overlay;
    private TextBlock? _overlayLabel;
    private long _nextOverlay;
    private readonly List<(int Page, FrameworkElement Item, string Label)> _index = [];

    private void InitWorkspace()
    {
        CurveGraph.Edited += power => PowerSlider.Value = Math.Round(power * 100);
        LeftForce.Edited += (a,b,f) => SetTrigger(L2ResistStartSlider,L2ResistEndSlider,L2ResistForceSlider,a,b,f);
        RightForce.Edited += (a,b,f) => SetTrigger(R2ResistStartSlider,R2ResistEndSlider,R2ResistForceSlider,a,b,f);
        for (int page=0; page<SideTabs.Items.Count; page++)
        {
            var tab = (TabItem)SideTabs.Items[page];
            Index(tab, page, tab.Header.ToString() ?? "");
        }
    }

    private void Index(DependencyObject node, int page, string title)
    {
        if (node is FrameworkElement fe)
        {
            string? text = node switch
            {
                HeaderedContentControl h => h.Header as string,
                ButtonBase button => button.Content as string,
                TextBlock label when string.IsNullOrEmpty(label.Name) && label.Text.Length <= 55 => label.Text,
                Slider or ComboBox => System.Windows.Automation.AutomationProperties.GetName(fe),
                _ => null
            };
            if (!string.IsNullOrWhiteSpace(text)) _index.Add((page,fe,title == text ? title : $"{title}  /  {text}"));
        }
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>()) Index(child,page,title);
    }

    private void Search_Click(object sender, RoutedEventArgs e)
    {
        SearchLayer.Visibility = Visibility.Visible;
        SearchInput.Clear();
        FindSettings(this,null);
        SearchInput.Focus();
    }

    private void DismissSearch(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource == SearchLayer) SearchLayer.Visibility = Visibility.Collapsed;
    }
    private void FindSettings(object sender, TextChangedEventArgs? e)
    {
        if (Matches == null) return;
        Matches.Children.Clear();
        foreach (var hit in _index.Where(x=>x.Label.Contains(SearchInput.Text.Trim(),StringComparison.OrdinalIgnoreCase)).Take(40))
        {
            var button = new Button { Content=hit.Label, Background=InactiveControlBrush, Padding=new Thickness(8), Margin=new Thickness(1) };
            button.Click += (_,_) =>
            {
                SearchLayer.Visibility = Visibility.Collapsed;
                SideTabs.SelectedIndex = hit.Page;
                for (DependencyObject? parent=hit.Item; parent!=null; parent=LogicalTreeHelper.GetParent(parent))
                    // Also when the simple view hides it: who looks for something wants to see it.
                    if (parent is Expander expander) (expander.IsExpanded, expander.Visibility) = (true, Visibility.Visible);
                Dispatcher.InvokeAsync(() => { hit.Item.BringIntoView(); hit.Item.Focus(); }, System.Windows.Threading.DispatcherPriority.Loaded);
            };
            Matches.Children.Add(button);
        }
    }

    private void SetTrigger(Slider start, Slider end, Slider force, int a, int b, int f)
    {
        _uiReady = false;
        start.Value = a; end.Value = b; force.Value = f;
        _uiReady = true;
        PushSettings();
    }

    private void SetPower(double power)
    {
        _power = power is >= .4 and <= 3 ? power : 0;
        PowerSlider.Value = _power > 0 ? _power * 100 : 100;
        CurveGraph.Power = _power > 0 ? _power : ProfileBox.SelectedIndex switch {1=>.8,2=>1.5,3=>.65,_=>1};
        CurveGraph.InvalidateVisual();
        CurveLabel.Text = $"y = x ^ {CurveGraph.Power:0.00}";
    }
    private void Curve_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_uiReady) return;
        SetPower(e.NewValue/100);
        PushSettings();
    }
    private void CurveDefault_Click(object sender, RoutedEventArgs e)
    {
        _uiReady = false;
        SetPower(0);
        _uiReady = true;
        PushSettings();
    }

    private void ShowModel(bool model)
    {
        model &= !Controls.Pad.PadStudio.Broken;
        Photo.Visibility = model ? Visibility.Collapsed : Visibility.Visible;
        Model.Visibility = model ? Visibility.Visible : Visibility.Collapsed;
        // The segment shows the view on screen; setting it here does not count as a user choice.
        _settingPreviewMode = true;
        (model ? Mode3D : Mode2D).IsChecked = true;
        _settingPreviewMode = false;
        if (model)
        {
            Model.Display(_pad);
            PreviewDetailText.Visibility = Visibility.Collapsed;
            // Building the 3D model leaves the GC with ~15 MiB of free committed space; return it once.
            if (!_modelSettled && MemoryToggle.IsChecked == true) { _modelSettled = true; _ = SettleAfterModelAsync(); }
        }
        else ControllerView.SetState(_pad);
    }
    private bool _settingPreviewMode, _modelSettled;
    // Waits for a calm moment (no game, no test display, controller at rest) for up to a minute, then
    // compacts once. Never during play, never on a timer after that.
    private async Task SettleAfterModelAsync()
    {
        for (var attempt = 0; attempt < 12; attempt++)
        {
            await Task.Delay(5000);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            if (!IsLoaded || MemoryToggle.IsChecked != true) return;
            if (_engine?.Frame is not { } frame || !MemoryBudget.CanSettle(frame) || _recording ||
                IsMouseCaptureWithin || _wasPreview || DateTime.UtcNow < _previewTestUntil) continue;
            MemoryBudget.ReleaseStartupData();
            return;
        }
    }
    private void PreviewMode_Checked(object sender, RoutedEventArgs e)
    {
        if (_settingPreviewMode) return;
        var model = ReferenceEquals(sender, Mode3D);
        if (model == (Model.Visibility == Visibility.Visible)) return;
        ShowModel(model);
        PushSettings();
    }

    private void LoadWorkspace(AppSettings config)
    {
        SetPower(config.CurvePower);
        _accent = config.Accent is { Length: 7 } ? config.Accent : "#387BFF";
        AccentInput.Text = _accent;
        ThemeBox.SelectedIndex = Math.Clamp(config.Theme,0,5);
        LightSync.IsChecked = config.SyncLight;
        ReduceToggle.IsChecked = config.ReduceMotion;
        MemoryToggle.IsChecked = config.MemorySaver;
        TrayToggle.IsChecked = config.Tray;
        ModelQualityBox.SelectedIndex = Math.Clamp(config.ModelQuality, 0, 2); ModelRateBox.SelectedIndex = Math.Clamp(config.ModelRate / 30, 0, 2);
        ShowModel(config.ModelView);
        (config.SimpleView ? ViewSimple : ViewFull).IsChecked = true;
        ApplyView();
    }
    private void Remember(AppSettings settings)
    {
        long now = Environment.TickCount64;
        if (!_restoring && _historyState != null)
        {
            if (_undo.Count == 0 || now - _lastEdit > 350 || _historyState.ActiveProfile != settings.ActiveProfile)
            {
                if (_undo.Count >= 40) _undo.RemoveAt(0);
                _undo.Add(_historyState);
            }
            _redo.Clear();
        }
        _lastEdit = now;
        _historyState = settings;
    }
    private void Restore(List<AppSettings> from, List<AppSettings> to)
    {
        if (from.Count == 0) return;
        to.Add(CaptureSettings());
        _restoring = true;
        try
        {
            LoadControls(from[^1]); from.RemoveAt(from.Count-1);
            PushSettings(); ApplyTheme();
        }
        finally { _restoring=false; _lastEdit=0; }
    }
    private void Undo_Click(object sender, RoutedEventArgs e) => Restore(_undo,_redo);
    private void Redo_Click(object sender, RoutedEventArgs e) => Restore(_redo,_undo);

    private void Preferences_Changed(object sender, RoutedEventArgs e)
    {
        if (!_uiReady) return;
        ApplyTheme();
        PushSettings();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    private void Accent_Click(object sender, RoutedEventArgs e)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(AccentInput.Text, "^#[a-fA-F0-9]{6}$"))
        { Notice("رنگ را به شکل ‎#387BFF وارد کنید."); return; }
        _accent = AccentInput.Text;
        Preferences_Changed(sender,e);
    }

    private bool Motion => ReduceToggle.IsChecked != true && SystemParameters.ClientAreaAnimation;
    private long _modelInfoAt;
    /// <summary>What the choice means, and what draws right now.</summary>
    private void ShowModelInfo()
    {
        _modelInfoAt = Environment.TickCount64;
        var about = Loc.T(ModelQualityBox.SelectedIndex switch
        {
            1 => "کمترین مصرف: تصویر کوچک‌تر کشیده می‌شود و ۳۰ بار در ثانیه تازه می‌شود.",
            2 => "تا دو برابر پیکسل بیشتر، با سایهٔ نرم‌تر. حافظه و توان بیشتری می‌خواهد.",
            _ => "اگر گرافیک به ۶۰ تصویر در ثانیه نرسد، کمی از پیکسل‌ها کم می‌شود تا حرکت نرم بماند. با باتری، ۳۰ تصویر در ثانیه.",
        });
        var (width, height) = Controls.Pad.PadStudio.Size;
        ModelInfo.Text = Controls.Pad.PadStudio.Adapter is { Length: > 0 } adapter && width > 0 ? $"{about} {Loc.T($"اکنون: {adapter}، {width}×{height} پیکسل.")}" : about;
    }
    private (int,int,string) _themeKey = (-1,-1,"");
    private void ApplyTheme()
    {
        var theme = SystemParameters.HighContrast ? 3 : ThemeBox.SelectedIndex;
        Model.Animate = Tilt.Animate = Motion;
        Controls.Pad.PadStudio.Prefer((Controls.Pad.PadLevel)Math.Max(0, ModelQualityBox.SelectedIndex), Math.Max(0, ModelRateBox.SelectedIndex) * 30);
        ShowModelInfo();
        if (_largeModel != null) _largeModel.Animate = Motion;
        var led = LightSync.IsChecked == true ? LightbarBox.SelectedIndex : 0;
        if (_themeKey == (theme,led,_accent)) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != 0) _themeKey = (theme,led,_accent);
        var paint = led switch {1=>"#2D64FF",2=>"#53E6B6",3=>"#9664FF",_=>_accent};
        if (!System.Text.RegularExpressions.Regex.IsMatch(paint, "^#[a-fA-F0-9]{6}$")) paint = "#387BFF";
        var hue = (Color)ColorConverter.ConvertFromString(paint);
        ApplyPalette(theme == 1);
        Model.SetLight(hue); Tilt.SetLight(hue); _largeModel?.SetLight(hue);
        Stage.Set(hue, theme != 3);
        // White text sits on the accent and on the violet it runs into, with a sheen over both: dark enough for a contrast of 4.5.
        static Color Deep(Color c)
        {
            c = Color.Multiply(c, Math.Min(1f,.14f/Math.Max(.001f,.2126f*c.ScR+.7152f*c.ScG+.0722f*c.ScB)));
            c.A = 255;
            return c;
        }
        var accent = Deep(hue);
        Resources["StudioAccent"] = new SolidColorBrush(accent);
        Resources["AccentFill"] = new LinearGradientBrush(accent, Deep(Color.FromRgb((byte)((hue.R+2*128)/3),(byte)((hue.G+2*82)/3),(byte)((hue.B+2*255)/3))),35);
        // The current page: a wash of the accent, and a mark that stands out from it.
        Resources["AccentSoft"] = new SolidColorBrush(Color.FromArgb((byte)(theme == 1 ? 38 : 62), hue.R, hue.G, hue.B));
        Resources["AccentLine"] = new SolidColorBrush(theme == 1 ? accent : Color.FromRgb((byte)((hue.R + 255) / 2), (byte)((hue.G + 255) / 2), (byte)((hue.B + 255) / 2)));
        int effect = theme == 4 ? 2 : theme == 5 ? 3 : 1;
        bool glass = hwnd!=0 && OperatingSystem.IsWindowsVersionAtLeast(10,0,22621)
            && DwmSetWindowAttribute(hwnd,38,ref effect,sizeof(int))==0 && theme is 4 or 5;
        Background = glass ? Brushes.Transparent : Controls.Palette.Ink(8,13,24);
        Shell.Background = theme switch
        {
            1 => Controls.StageBackdrop.Ambient(hue,true),
            2 or 3 => Brushes.Black,
            _ => glass ? new SolidColorBrush(Color.FromArgb(135,8,13,24)) : Controls.StageBackdrop.Ambient(hue,false)
        };
        PageHeading.Foreground = theme==1 ? Brushes.MidnightBlue : Brushes.White;
        if (theme==3)
        {
            Resources["StudioAccent"]=Resources["AccentFill"]=Resources["AccentSoft"]=Brushes.DarkBlue;
            Resources["AccentLine"]=Brushes.White;
        }
        // High contrast: black surfaces, and every edge drawn in white.
        foreach (var key in new[] {"PanelSurface","P_Fill","P_FillDown","P_Well","PanelEdge","P_Line","P_FillHover","FadeAbove","FadeBelow"})
            if (theme==3) Resources[key]=key.StartsWith("Fade", StringComparison.Ordinal) ? Brushes.Transparent : key is "PanelEdge" or "P_Line" ? Brushes.White : key=="P_FillHover" ? Brushes.DarkSlateBlue : Brushes.Black;
            else Resources.Remove(key);
    }

    // Every colour in App.xaml and MainWindow.xaml is a palette resource, so one swap repaints the
    // whole window, including hover and selection states inside templates.
    private static readonly string[] NamedBrushes =
        ["BackgroundBrush", "PanelBrush", "PanelAltBrush", "TextBrush", "MutedBrush", "AccentBrush", "PurpleBrush", "PreviewSurface", "PanelSurface", "PanelEdge", "FadeAbove", "FadeBelow"];
    private static Dictionary<string, object>? _darkPalette;
    private bool? _paletteLight;
    private void ApplyPalette(bool light)
    {
        if (_paletteLight == light) return;
        var resources = Application.Current.Resources;
        _darkPalette ??= resources.Keys.OfType<string>()
            .Where(k => k.StartsWith("P_", StringComparison.Ordinal) || NamedBrushes.Contains(k))
            .ToDictionary(k => k, k => resources[k]);
        Controls.Palette.Light = light;
        foreach (var (key, value) in _darkPalette)
            resources[key] = light && value is Brush brush ? Controls.Palette.Map(brush) : value;
#pragma warning disable WPF0001 // ThemeMode is marked experimental; it themes menus, tooltips and pop-ups.
        Application.Current.ThemeMode = light ? ThemeMode.Light : ThemeMode.Dark;
#pragma warning restore WPF0001
        var first = _paletteLight == null;
        _paletteLight = light;
        if (first) return;
        // Code-built rows pick their colours when they are made, so the ones there are do not fit any more.
        GamesPanel.Children.Clear();
        _cards.Clear();
        _gamesDirty = true;
        RefreshPrerequisites();
    }

    private void Transfer_Click(object sender, RoutedEventArgs e)
    {
        string? action = ((Button)sender).Tag as string;
        try
        {
            if (action=="import")
            {
                var open = new OpenFileDialog {Filter="JSON|*.json"};
                if(open.ShowDialog(this)!=true) return;
                if(new FileInfo(open.FileName).Length > 128000) throw new JsonException();
                using var doc = JsonDocument.Parse(File.ReadAllText(open.FileName));
                if(!doc.RootElement.TryGetProperty("ProfileIndex",out _)) throw new JsonException();
                var p=doc.RootElement.Deserialize<ProfileSlot>() ?? throw new JsonException();
                if(MessageBox.Show(this,Loc.T("پروفایل فعال جایگزین می‌شود."),"DualSense Studio",MessageBoxButton.YesNo)!=MessageBoxResult.Yes) return;
                _lastEdit=0;
                LoadControls(p.ApplyTo(CaptureSettings())); PushSettings(); return;
            }
            var save = new SaveFileDialog {Filter="JSON|*.json",FileName=$"DualSense-{action}.json"};
            if(save.ShowDialog(this)!=true) return;
            var status=_engine?.Frame.Status;
            object data = action switch
            {
                "export" => ProfileSlot.From(CaptureSettings()),
                "games" => _engine?.Games.All ?? [],
                _ => new { Version=UpdateService.Version, OS=Environment.OSVersion.VersionString, status?.Transport,
                    status?.Connected, status?.OutputName, status?.PollHz, status?.ProcessingMs, status?.Timing,
                    status?.Bridge?.Dropped, status?.Bridge?.Underruns, _engine?.StudioAudio.Status.WriteErrors }
            };
            File.WriteAllText(save.FileName,JsonSerializer.Serialize(data,new JsonSerializerOptions {WriteIndented=true}));
            Notice("فایل ذخیره شد.");
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or IOException or UnauthorizedAccessException)
        { Notice("فایل معتبر نیست."); }
    }

    private void StartGuide_Click(object sender,RoutedEventArgs e)
    {
        SideTabs.SelectedIndex=1;
        if(_engine?.Frame.Status.Connected==true) Calibrate_Click(sender,e);
        else Notice("اتصال دسته را بررسی کنید.");
    }
    private void Overlay_Click(object sender,RoutedEventArgs e)
    {
        if(_overlay!=null) { _overlay.Close(); return; }
        _overlayLabel=new TextBlock {Foreground=Brushes.White,FontSize=13,Margin=new Thickness(14,10,14,10),TextWrapping=TextWrapping.Wrap};
        var hud=new Window {Title="DualSense Studio • HUD",ShowInTaskbar=false,Topmost=true,
            WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,Width=310,SizeToContent=SizeToContent.Height,
            Background=Frozen(12,21,40),Opacity=.93,Content=_overlayLabel,ShowActivated=false};
        hud.MouseLeftButtonDown+=(_,evt)=>{if(evt.ClickCount==2)hud.Close();else hud.DragMove();};
        hud.MouseRightButtonDown+=(_,_)=>hud.Close();
        hud.Closed+=(_,_)=>{_overlay=null;_overlayLabel=null;};
        _overlay=hud; _nextOverlay=0; hud.Show();
    }

    private long _healthStart;
    private uint _healthPad;
    private readonly double[] _range=new double[8];
    private void Health_Click(object sender,RoutedEventArgs e)
    {
        if (_engine?.Frame.Status is not {Connected:true} s) {Notice("اتصال دسته را بررسی کنید.");return;}
        _healthPad=s.SelectedId; _healthStart=Environment.TickCount64;
        Array.Clear(_range);
    }

    private void UpdateTools(EngineFrame frame)
    {
        long now=Environment.TickCount64;
        var status=frame.Status;
        if (_overlayLabel!=null && now>=_nextOverlay)
        {
            _nextOverlay=now+300;
            _overlayLabel.Text=$"{status.OutputName}    •    {status.Transport}    •    {status.Battery}\nP{_activeProfile+1}    •    {status.PollHz:0} Hz    •    {Loc.T("زمان پردازش")} {status.ProcessingMs:0.00} ms    •    {(status.Native?"Native":status.HdRumble?"HD":"Rumble")}   {status.Game}";
        }
        if(_healthStart==0)return;
        if(!status.Connected || _healthPad!=status.SelectedId) { _healthStart=0;HealthText.Text=Loc.T("اتصال دسته را بررسی کنید.");return; }
        var p=frame.Raw;
        var elapsed=now-_healthStart;
        int offset=elapsed<3000?0:4;
        _range[offset]=Math.Max(_range[offset],Math.Sqrt(p.LeftX*p.LeftX+p.LeftY*p.LeftY));
        _range[offset+1]=Math.Max(_range[offset+1],Math.Sqrt(p.RightX*p.RightX+p.RightY*p.RightY));
        _range[offset+2]=Math.Max(_range[offset+2],p.LeftTrigger);
        _range[offset+3]=Math.Max(_range[offset+3],p.RightTrigger);
        HealthText.Text=elapsed<3000 ? Loc.T("استیک‌ها و تریگرها را رها کنید.") : Loc.T("استیک‌ها را بچرخانید و تریگرها را فشار دهید.");
        if(elapsed<11000)return;
        _healthStart=0;
        HealthText.Text=$"L  {_range[0]:P1} → {_range[4]:P1}      R  {_range[1]:P1} → {_range[5]:P1}\nL2  {_range[2]:P1} → {_range[6]:P1}      R2  {_range[3]:P1} → {_range[7]:P1}";
        TriggerThresholdSlider.Value=Math.Clamp(Math.Ceiling(Math.Max(_range[2],_range[3])*100)+1,1,25);
    }
}
