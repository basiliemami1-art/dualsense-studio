using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;

namespace DualSenseStudio.App;

public partial class MainWindow
{
    // The picture itself has to change, not only the numbers behind it.
    private bool ModelChanges()
    {
        byte[] Look(PadState pad) { Model.Display(pad); Model.Finish(); return Model.Seen(); }
        byte[] rest=Look(new()), pressed=Look(new(){ A=true, RightTrigger=1 }), again=Look(new());
        return rest.Length>1000 && !rest.AsSpan().SequenceEqual(pressed) && rest.AsSpan().SequenceEqual(again);
    }

    public void Audit(string lang,string path)
    {
        static void Check(bool ok,string message)
        {
            if (!ok) throw new Exception(message);
            Console.WriteLine("PASS "+message);
        }
        Left=Top=0;
        var root=(FrameworkElement)Content;
        void Draw(string name,int width=1340,int height=780,int scale=1)
        {
            var size=new Size(width,height);
            root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
            if (path.Length==0) return;
            // Drawn on their own thread otherwise; a picture waits for them.
            Controls.TiltView.Sharper=scale;
            if (Model.Visibility==Visibility.Visible) Model.Finish();
            if (Tilt.ActualWidth>0) Tilt.Finish();
            root.UpdateLayout();
            var img=new RenderTargetBitmap(width*scale,height*scale,96*scale,96*scale,PixelFormats.Pbgra32);
            img.Render(root);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(img));
            using var f=File.Create(Path.Combine(path,lang+name+".png"));enc.Save(f);
        }
        // Use physical screen coordinates, since Left/Right in a mirrored template are logical.
        var screen = new Grid { Width=440, Height=112, Background=Shell.Background, FlowDirection=FlowDirection.LeftToRight };
        var rows = new StackPanel { FlowDirection=FlowDirection, Margin=new Thickness(10) };
        screen.Children.Add(rows);
        var switches = new[] { AutoNativeToggle, BridgeToggle }.Select(source => new ToggleButton
        {
            Style=source.Style, Content=source.Content, Margin=new Thickness(0,3,0,3)
        }).ToArray();
        foreach (var button in switches) rows.Children.Add(button);
        foreach (var enabled in new[]{true,false})
        {
            switches[0].IsChecked=enabled;
            switches[1].IsChecked=!enabled;
            screen.Measure(new Size(440,112));
            screen.Arrange(new Rect(0,0,440,112));
            screen.UpdateLayout();
            foreach (var button in switches)
            {
                double Center(string name)
                {
                    var part=(FrameworkElement)button.Template.FindName(name,button);
                    return part.TranslatePoint(new Point(part.ActualWidth/2,part.ActualHeight/2),screen).X;
                }
                var track=Center("ToggleLamp");
                var offset=Center("ToggleDot")-track;
                Check(lang=="fa" ? track<80 : track>360,lang+" switch follows row direction");
                Check(button.IsChecked==true ? offset>4 : offset< -4,lang+" physical switch position for checked="+button.IsChecked);
            }
            if (enabled && path.Length>0)
            {
                var img = new RenderTargetBitmap(880,224,192,192,PixelFormats.Pbgra32);
                img.Render(screen);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(img));
                using var f = File.Create(Path.Combine(path,lang+"-switches.png")); enc.Save(f);
            }
        }
        UpdateVisuals(); UpdateHd(new(),new());
        Draw("home");
        if (path.Length != 0)
        {
            Navigation.SelectedIndex=5; Draw("-smart-off",1540,900,2);
            SmartSwitch.IsChecked=true;
            ShowSmart(new(SmartState.Listening,"ExampleGame"));
            LampShot.Opacity=1; LampRain.Opacity=.6;
            Draw("-smart-on",1540,900,2);
            Draw("-smart-narrow",930,700,2);
            foreach (var part in ((StackPanel)((ScrollViewer)SideTabs.SelectedContent).Content).Children.OfType<Expander>()) part.IsExpanded=true;
            SmartTriggerBox.SelectedIndex=2;
            Draw("-smart-more",1540,900,2);
            ((ScrollViewer)SideTabs.SelectedContent).ScrollToVerticalOffset(690); Draw("-smart-more1",1540,900,2);
            ((ScrollViewer)SideTabs.SelectedContent).ScrollToVerticalOffset(1330); Draw("-smart-more3",1540,900,2);
            ((ScrollViewer)SideTabs.SelectedContent).ScrollToEnd(); Draw("-smart-more2",1540,900,2);
            ((ScrollViewer)SideTabs.SelectedContent).ScrollToTop(); SmartTriggerBox.SelectedIndex=1;
            SmartSwitch.IsChecked=false;
        }
        for(int page=0;page<11;page++)
        {
            Navigation.SelectedIndex=page;
            if(page==6)AdaptiveTriggerBox.SelectedIndex=4;
            Draw(page.ToString());
            if (page==10) foreach (var (width,height) in new[]{(1340,780),(1232,736),(980,590),(790,520)})
            {
                // A low window makes the items lower; it never hides one.
                Draw("-menu"+height,width,height);
                var items=Navigation.Items.Cast<ListBoxItem>().ToArray();
                var seen=items.All(i=>{ var top=i.TranslatePoint(new Point(),Navigation).Y; return top>=0 && i.ActualHeight>=20 && top+i.ActualHeight<=Navigation.ActualHeight+.5; });
                Check(seen && Rail.TranslatePoint(new Point(0,Rail.ActualHeight),root).Y<=height,lang+$" every page in the menu at {width}x{height}, {items[0].ActualHeight:0} high");
            }
            Check(SideTabs.SelectedIndex==page && SideTabs.SelectedContent is ScrollViewer { ActualHeight: > 240 },lang+" page "+page);
        }
        NativeHapticsToggle.IsChecked=true;
        UpdateConnectionUi(new(Connected:true,Game:"MockGame",Native:false,OutputKind:VirtualPadKind.DualShock4));
        Check(!EffectiveNative && HdControls.IsEnabled && FeedbackControls.IsEnabled && ReportsText.Text.Contains("DualShock 4"),"Compatibility overrides global native mode");
        UpdateConnectionUi(new(Native:true,Bridge:new(BridgeState.Running)));
        Check(EffectiveNative && !FeedbackControls.IsEnabled && ConnectionText.Text.Contains("Bluetooth"),"Bridge status");
        UpdateHd(null,new(Native:true,Bridge:new(BridgeState.Running)));
        Check(HdTestButton.IsEnabled && HdControls.IsEnabled && !HdHapticsToggle.IsEnabled && !HapticStyleBox.IsEnabled,"Haptic test works in native mode; compatibility options stay off");
        UpdateHd(null,new(Native:true,Bridge:new(BridgeState.WaitingForPad,"x"),PadHidden:true));
        Check(HdHeadline.Text==(lang=="en"?"Controller hidden":"دسته پنهان است") && HdDetail.Text.Contains("HidHide"),lang+" haptics page names HidHide as the reason");
        UpdateHd(null,new(Native:true,Bridge:new(BridgeState.WaitingForPad,"x")));
        Check(HdHeadline.Text==(lang=="en"?"Native haptics are not ready":"هپتیک بومی آماده نیست"),lang+" haptics page says native haptics are not ready");
        UpdateHd(null,new(Native:true),true);
        Check(HdHeadline.Text==(lang=="en"?"The controller's haptic output is ready":"خروجی هپتیک دسته آماده است"),lang+" cabled pad is shown as ready");
        UpdateHd(null,new(Native:true,Bridge:new(BridgeState.Running,Source:FeedbackSource.OwnTest)));
        Check(HdHeadline.Text==(lang=="en"?"The app's haptic test":"تست هپتیک برنامه"),lang+" own test is not shown as a game");
        NativeHapticsToggle.IsChecked=false;
        UpdateConnectionUi(new(PadHidden:true));
        Check(HiddenPadButton.Visibility==Visibility.Visible && ConnectionText.Text==(lang=="en"?"Controller hidden":"دسته پنهان است"),lang+" hidden controller offers a fix");
        UpdateConnectionUi(new());
        Check(HiddenPadButton.Visibility==Visibility.Collapsed,"Fix is gone once the controller is visible");
        MuteRumbleToggle.IsChecked=false;
        StopEffects_Click(this,new());
        Check(_effectsPaused && !CaptureSettings().MuteGameRumble && CaptureSettings().AdaptiveTriggerMode==4,"Pause keeps the saved trigger and mute state");
        UpdateHd(null,new(Native:true,Bridge:new(BridgeState.Running)));
        Check(HdTestButton.IsEnabled && !HdHapticsToggle.IsEnabled && HdHeadline.Text==(lang=="en"?"Vibration and triggers are paused":"لرزش و تریگرها متوقف‌اند"),lang+" pause is explained on the haptics page");
        Resume_Click(this,new());
        Check(!_effectsPaused && HdControls.IsEnabled && HdHapticsToggle.IsEnabled,"Resume effects");
        Navigation.SelectedIndex=4;
        Check(ImportPatch.Content.ToString()==(lang=="en"?"Import patch":"ورود الگو") &&
              ExportPatch.Content.ToString()==(lang=="en"?"Export patch":"خروجی الگو"),lang+" patch actions");
        LoadPatch(StudioPatchFile.Decode(StudioPatchFile.Encode(StudioPatch.Presets[3])));
        Check(CapturePatch()==StudioPatch.Presets[3],lang+" patch import");
        PatchPreset.SelectedIndex=1;StoreA_Click(this,new());PatchPreset.SelectedIndex=2;
        SwapA_Click(this,new());
        Check(CapturePatch()==StudioPatch.Presets[1],"A/B patch recall");
        // The new feature has one switch in two places, and nothing changes until it is used.
        Check(!CaptureSettings().SmartHaptics && CaptureSettings().Smart==SmartProfile.Shooter && ((RadioButton)SmartPresets.Children[0]).IsChecked==true,lang+" smart haptics starts off, with the shooter profile");
        HdHapticsToggle.IsChecked=false;
        SmartQuick.IsChecked=true;
        Check(SmartSwitch.IsChecked==true && CaptureSettings().SmartHaptics && HdHapticsToggle.IsChecked==true,lang+" title-bar button turns smart haptics on, with the HD haptics it needs");
        SmartSwitch.IsChecked=false;
        Check(SmartQuick.IsChecked==false && !CaptureSettings().SmartHaptics,lang+" page button turns it off again");
        for (int i=0;i<SmartProfile.Presets.Length;i++)
        {
            SmartPreset_Click(SmartPresets.Children[i],new());
            Check(CaptureSmart()==SmartProfile.Presets[i] && ((RadioButton)SmartPresets.Children[i]).IsChecked==true,lang+" smart preset "+i);
        }
        SmartShots.Value=33;
        Check(SmartPresets.Children.OfType<RadioButton>().All(b=>b.IsChecked!=true),lang+" own values belong to no preset");
        SmartName.Text="My profile"; SmartTriggerBox.SelectedIndex=2;
        Check(SmartBowTry.Visibility==Visibility.Visible && SmartForcePanel.Visibility==Visibility.Visible,lang+" bow offers its try button");
        SmartTriggerBox.SelectedIndex=1;SmartFireBox.SelectedIndex=0;
        Check(SmartClickPanel.Visibility==Visibility.Visible,lang+" gun trigger offers the shot on its click");
        SmartFireBox.SelectedIndex=1;
        Check(SmartClickPanel.Visibility==Visibility.Collapsed,lang+" no click option when another button fires");
        Check(!CaptureSmart().Tremble,lang+" trigger motor is quiet in automatic fire");
        SmartTrembleToggle.IsChecked=true;
        Check(CaptureSettings().Smart!.Tremble,lang+" trigger tremble can be switched on");
        ShowSmart(new(SmartState.Listening,"MockGame",Led:true));
        Check(SmartDetail.Text.Length>0 && (lang!="en" || !Loc.HasPersian(SmartDetail.Text)),lang+" says when the game's vibration gives the moment");
        ShowSmart(new(SmartState.Listening,"MockGame",Pedal:true));
        Check(SmartDetail.Text.Contains("R2") && (lang!="en" || !Loc.HasPersian(SmartDetail.Text)),lang+" says when R2 behaves like a throttle");
        foreach (var weapon in Enum.GetValues<WeaponKind>())
        {
            ShowSmart(new(SmartState.Listening,"MockGame",Weapon:weapon,Rate:weapon==WeaponKind.Automatic?700:0));
            Check(SmartDetail.Text.Contains("700")==(weapon==WeaponKind.Automatic) && (lang!="en" || !Loc.HasPersian(SmartDetail.Text)),lang+" weapon shown as "+weapon);
        }
        SmartFireBox.SelectedIndex=0;SmartTriggerBox.SelectedIndex=2;
        var shared=SmartProfileFile.Encode(CaptureSmart());
        LoadSmart(SmartProfile.Gentle);
        LoadSmart(SmartProfileFile.Decode(shared));
        Check(CaptureSmart() is { Name: "My profile", Shots: 33, Trigger: TriggerFeel.Bow, Tremble: true },lang+" shared smart profile comes back the same");
        foreach (var state in Enum.GetValues<SmartState>())
        {
            ShowSmart(new(state,"MockGame"));
            Check(SmartThisGame.Visibility==Visibility.Visible == state is SmartState.Listening or SmartState.Starting or SmartState.Excluded,lang+" program button in state "+state);
            Check(SmartHeadline.Text.Length>0 && SmartDetail.Text.Length>0 && (lang!="en" || !Loc.HasPersian(SmartHeadline.Text+SmartDetail.Text)),lang+" smart state "+state);
        }
        NativeHapticsToggle.IsChecked=true;
        _shownSmart=new(SmartState.Native); ShowSmart(_shownSmart);
        Check(SmartThisGame.Visibility==Visibility.Visible && SmartThisGame.Content.ToString()==(lang=="en"?"Switch to compatibility mode":"رفتن به حالت سازگاری"),lang+" native mode offers the way out");
        SmartThisGame_Click(this,new());
        Check(NativeHapticsToggle.IsChecked==false && !CaptureSettings().NativeHapticsPassthrough,lang+" one click returns to compatibility mode");
        LoadSmart(SmartProfile.Shooter);PushSettings();
        _lastEdit=0;PatchLeftHz.Value=300;Undo_Click(this,new());
        Check(PatchLeftHz.Value==85,"Undo");
        Redo_Click(this,new());Check(PatchLeftHz.Value==300,"Redo");
        bool saver = CaptureSettings().MemorySaver;
        MemoryToggle.IsChecked = false;
        Check(saver && !CaptureSettings().MemorySaver,"Memory preference is persisted by settings capture");
        MemoryToggle.IsChecked = saver;
        Model.Animate=false; // nothing advances a glow that fades in while the window is not on screen
        ShowModel(true); Model.Display(new()); Draw("model");
        Check(Mode3D.IsChecked==true && Mode2D.IsChecked!=true,"Preview switch marks the 3D view as the current one");
        Model.Display(new() { A=true, Y=true, LeftX=.8, RightTrigger=.9, Touchpad=true });
        Model.Set(16,-14);Draw("pressed");
        Check(Model.Visibility==Visibility.Visible && ModelChanges(),"3D controller responds to input and rotation");
        Model.Set(0,0);Model.Display(new());
        var big=BuildLargePreview();
        big.Measure(new Size(1040,720));big.Arrange(new Rect(0,0,1040,720));big.UpdateLayout();
        Check(_largeModel is { ActualWidth: > 900 } && _largePreview==null,"Large view preserves 3D mode");
        var viewer = _largeModel!;
        double CameraWidth() => viewer.CameraDistance;
        var initialWidth = CameraWidth();
        viewer.ViewAngle(90,0);
        Check(CameraWidth()>initialWidth,"Camera steps back when grips rotate across the short edge");
        viewer.ViewAngle(0,0);
        Check(Math.Abs(CameraWidth()-initialWidth)<.0001,"Camera reset restores framing");
        viewer.SetMuted(true);
        viewer.Display(new(){Mic=true,LeftTrigger=1,RightTrigger=.4});
        viewer.SetMuted(false);
        viewer.Display(new());
        Controls.TiltView.Sharper=2;
        if(path.Length!=0)
        {
            viewer.Finish();big.UpdateLayout();
            var image=new RenderTargetBitmap(2080,1440,192,192,PixelFormats.Pbgra32);
            image.Render(big);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
            using var file=File.Create(Path.Combine(path,lang+"large.png"));png.Save(file);
        }
        if (path.Length != 0 && lang == "fa")
        {
            foreach (var (name,yaw,pitch) in new[]{("rear",0d,143d),("detail",-24d,14d),("ports",12d,-75d)})
            {
                _largeModel!.ViewAngle(yaw,pitch);_largeModel.Finish();big.UpdateLayout();
                var image=new RenderTargetBitmap(2080,1440,192,192,PixelFormats.Pbgra32);
                image.Render(big);
                var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
                using var file=File.Create(Path.Combine(path,lang+name+".png"));png.Save(file);
            }
        }
        _largeModel=null;
        Mode2D.IsChecked=true;
        Check(Photo.Visibility==Visibility.Visible && Model.Visibility==Visibility.Collapsed && Mode3D.IsChecked!=true && !CaptureSettings().ModelView,"Choosing 2D shows the photo and saves the choice");
        Search_Click(this,new());SearchInput.Text="HD";
        Check(Matches.Children.Count>0,"Search includes nested items");
        SearchLayer.Visibility=Visibility.Collapsed;
        Rail_Click(this,new());Draw("narrow",980,590);
        Compact_Click(this,new());Draw("compact",550,650);
        Check(SideTabs.Visibility==Visibility.Collapsed && Hero.Visibility==Visibility.Visible,"Compact view");
        Compact_Click(this,new());Draw("restored");
        Check(SideTabs.Visibility==Visibility.Visible,"Restore");
        // A prerequisite line as built for a missing driver: several translated runs and a link.
        var line=new TextBlock();
        line.Inlines.Add(new System.Windows.Documents.Run("✗ "));
        line.Inlines.Add(new System.Windows.Documents.Run("HidHide"));
        line.Inlines.Add(new System.Windows.Documents.Run(" · پنهان کردن دستهٔ بلوتوث از بازی‌ها در حالت بومی · نصب نیست "));
        line.Inlines.Add(new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run("صفحهٔ دانلود")));
        var holder=new StackPanel();holder.Children.Add(line);
        UiLocalizer.Translate(holder);
        Check(lang=="fa" || !Loc.HasPersian(new System.Windows.Documents.TextRange(line.ContentStart,line.ContentEnd).Text),"Multi-run lines with a link translate without error");
        // English translation must not turn plain text blocks into text trees: each later update would insert a Run.
        StickCoordsText.Text="L +0.10 · +0.00     R +0.00 · +0.00";
        Check(!LogicalTreeHelper.GetChildren(StickCoordsText).OfType<System.Windows.Documents.Inline>().Any() && !LogicalTreeHelper.GetChildren(ConnectionText).OfType<System.Windows.Documents.Inline>().Any(),"Translated plain text stays plain, so frequent updates rebuild no text tree");
        for (int i=0;i<6;i++){ThemeBox.SelectedIndex=i;Draw("theme"+i);}
        ThemeBox.SelectedIndex=1;
        static double Lin(byte v){var x=v/255.0;return x<=.04045?x/12.92:Math.Pow((x+.055)/1.055,2.4);}
        static double RelLum(Color c)=>.2126*Lin(c.R)+.7152*Lin(c.G)+.0722*Lin(c.B);
        static double Contrast(Color a,Color b){var (x,y)=(RelLum(a),RelLum(b));return (Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);}
        var probe=new System.Windows.Controls.Primitives.ToggleButton{Style=(Style)FindResource("PillToggle"),IsChecked=true,Content="x"};
        probe.ApplyTemplate();probe.Measure(new Size(240,40));probe.Arrange(new Rect(0,0,240,40));
        var dot=((System.Windows.Shapes.Ellipse)probe.Template.FindName("ToggleDot",probe)).Fill;
        var lamp=((Border)probe.Template.FindName("ToggleLamp",probe)).Background;
        Check(dot is SolidColorBrush d && lamp is SolidColorBrush l && Contrast(d.Color,l.Color)>=3,"Light theme: an on switch's thumb stands out from its track (3:1)");
        var press=new Button{Content="x"};
        press.Measure(new Size(90,40));press.Arrange(new Rect(0,0,90,40));press.UpdateLayout();
        static IEnumerable<DependencyObject> Parts(DependencyObject o)=>Enumerable.Range(0,VisualTreeHelper.GetChildrenCount(o)).Select(i=>VisualTreeHelper.GetChild(o,i)).SelectMany(c=>Parts(c).Prepend(c));
        var caption=((SolidColorBrush)Parts(press).OfType<TextBlock>().Single().Foreground).Color;
        foreach(var (hue,name) in new[]{("#387BFF","blue"),("#FFE14D","yellow"),("#53E6B6","mint")})
        {
            _accent=hue;ApplyTheme();
            var stops=((LinearGradientBrush)Resources["AccentFill"]).GradientStops;
            Check(stops.All(s=>Contrast(caption,s.Color)>=4.2),"Light theme: captions are readable on a "+name+" accent button");
        }
        _accent="#387BFF";ApplyTheme();
        var photo=new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/dualsense-studio-render.png"));
        var corner=new byte[4];new System.Windows.Media.Imaging.FormatConvertedBitmap(photo,PixelFormats.Bgra32,null,0).CopyPixels(new Int32Rect(2,2,1,1),corner,4,0);
        Check(corner[3]<16,"The 2D photo has a transparent background, so light panels show no dark tile");
        static double Lum(string key)=>((SolidColorBrush)Application.Current.Resources[key]).Color is var c?(.2126*c.R+.7152*c.G+.0722*c.B)/255:0;
        Check(Lum("PanelBrush")>.85 && Lum("TextBrush")<.3 && Lum("P_111B2D")>.85,"Light theme repaints panels and text");
        ThemeBox.SelectedIndex=0;
        Check(Lum("PanelBrush")<.15 && Lum("TextBrush")>.85,"Dark theme restores the palette");
        static IEnumerable<DependencyObject> Tree(DependencyObject d){yield return d;for(int i=0;i<VisualTreeHelper.GetChildrenCount(d);i++)foreach(var c in Tree(VisualTreeHelper.GetChild(d,i)))yield return c;}
        var glyphs=Tree(root).OfType<TextBlock>().Where(t=>t.Text is "\uE7A7" or "\uE7A6" or "\uE721").ToList();
        Check(glyphs.Count==3 && glyphs.All(t=>t.FontFamily.Source.Contains("MDL2")),"Top bar icons use the icon font");
        foreach(var exp in _index.Select(x=>x.Item).OfType<Expander>())exp.IsExpanded=true;
        for(int page=0;page<11;page++)
        {
            Navigation.SelectedIndex=page;
            root.Measure(new Size(980,590));root.Arrange(new Rect(0,0,980,590));root.UpdateLayout();
            var scroll=(ScrollViewer)SideTabs.SelectedContent;
            scroll.ScrollToEnd();root.UpdateLayout();
        }
        Check(true,"Expanded pages");
    }
}

internal static class StudioUi
{
    [STAThread] public static int Main(string[] args)
    {
        try
        {
            var app=new App();app.InitializeComponent();
            foreach(var lang in new[]{"fa","en"})
            {
                // "only" makes the pictures for the website without the checks.
                if (args.Length<2) new MainWindow(new AppSettings(Language:lang,ReduceMotion:true)).Audit(lang,args.FirstOrDefault()??"");
                if (args.FirstOrDefault() is { Length: >0 } path) new MainWindow(new AppSettings(Language:lang,ReduceMotion:true)).Showcase(lang,path);
            }
            return 0;
        }
        catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
