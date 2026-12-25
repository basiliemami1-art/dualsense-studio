using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DualSenseStudio.App.Services;
using Microsoft.Win32;

namespace DualSenseStudio.App;

public partial class MainWindow
{
    private bool _compact, _wasMaximized;
    private bool? _railClosed;
    private Rect _desktop;
    private long _sampleAt, _cpuAt;
    private TimeSpan _previousCpu;

    private void Page_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != SideTabs || SideTabs.SelectedItem is not TabItem page) return;
        PageHeading.Text = Loc.T(page.Header.ToString() ?? "");
        PageHint.Text = Loc.T(PageHints[Math.Clamp(SideTabs.SelectedIndex, 0, PageHints.Length - 1)]);
        FadeEdges(); // as it was left; again when it has its place
        Dispatcher.BeginInvoke(FadeEdges, System.Windows.Threading.DispatcherPriority.Loaded);
        if (_uiReady) { _lastDrawn = null; if (ViewSimple.IsChecked == true) ApplyView(); }
        if (!_uiReady || !Motion || page.Content is not UIElement sheet) return;
        // The new page settles into place; once there, nothing keeps running.
        var ease = new System.Windows.Media.Animation.CubicEase();
        var slide = new TranslateTransform();
        sheet.RenderTransform = slide;
        slide.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        sheet.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(.3, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
    }

    // Lists inside a page scroll as well; only the page itself counts.
    private void Page_Scrolled(object sender, ScrollChangedEventArgs e) { if (ReferenceEquals(e.OriginalSource, (SideTabs.SelectedItem as TabItem)?.Content)) FadeEdges(); }

    /// <summary>Something fades at an edge only while there is more beyond it.</summary>
    private void FadeEdges()
    {
        if ((SideTabs.SelectedItem as TabItem)?.Content is not ScrollViewer page || SideTabs.Template?.FindName("FadeTop", SideTabs) is not Border top || SideTabs.Template.FindName("FadeBottom", SideTabs) is not Border bottom) return;
        top.Opacity = Math.Clamp(page.VerticalOffset / 24, 0, 1);
        bottom.Opacity = Math.Clamp((page.ScrollableHeight - page.VerticalOffset) / 24, 0, 1);
    }

    // What each page is for, in the order of the menu.
    private static readonly string[] PageHints =
    [
        "دسته، خروجی بازی و پروفایل‌ها", "منحنی، ددزون و حساسیت استیک‌ها", "نشانه‌گیری با حرکت دسته", "لرزش HD و شدت آن",
        "الگوی لرزش خودتان را بسازید", "تریگر و ضربه، هماهنگ با کاری که در بازی می‌کنید", "مقاومت L2 و R2",
        "وقتی دسته در اختیار خود بازی است", "حالت هر بازی، جداگانه", "پروفایل‌ها، ظاهر برنامه و سلامت دسته", "سرعت، پیش‌نیازها و گزارش‌ها",
    ];

    private void Rail_Click(object sender, RoutedEventArgs e)
    {
        _railClosed = Navigation.Tag is not true;
        UpdateRail();
    }

    private void UpdateRail()
    {
        var width = ActualWidth > 0 ? ActualWidth : Width;
        var collapsed = _railClosed ?? width < 1130;
        // The controller needs some 450 beside the settings, and an open menu takes its share of the rest.
        var slim = !_compact && width < (collapsed ? 960 : 1076);
        Hero.Visibility = Stage.Visibility = slim ? Visibility.Collapsed : Visibility.Visible;
        PreviewColumn.Width = slim ? new GridLength(0) : new GridLength(1.24, GridUnitType.Star);
        Navigation.Tag = collapsed;
        // The switch in the title bar keeps its glyph and gives up its words when there is no room.
        Tag = width < 960 ? "Narrow" : null;
        Navigation.Width = collapsed ? 48 : 164;
        // The profile is chosen under the controller; without it, in the line at the bottom.
        ProfileQuick.Visibility = slim ? Visibility.Visible : Visibility.Collapsed;
        // The title and what it says need the width; the four small tools go up into the title bar.
        var up = !_compact && width < 960;
        if (ReferenceEquals(PageTools.Parent, TitleTools) != up)
        {
            ((Panel)PageTools.Parent).Children.Remove(PageTools);
            (up ? (Panel)TitleTools : PageTitle).Children.Insert(0, PageTools);
        }
        PlaceName();
    }

    /// <summary>The app's name gives way to the button that makes a hidden controller visible again.</summary>
    private void PlaceName() =>
        ProductName.Visibility = ProductVersion.Visibility = Tag != null && HiddenPadButton.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    private void Compact_Click(object sender, RoutedEventArgs e)
    {
        _compact = !_compact;
        if (_compact)
        {
            _wasMaximized = WindowState == WindowState.Maximized;
            WindowState = WindowState.Normal;
            _desktop = new Rect(Left, Top, Width, Height);
            MinWidth = 490;
            MinHeight = 560;
            Width = 550;
            Height = 650;
        }
        else
        {
            WindowState = WindowState.Normal;
            MinWidth = 790;
            MinHeight = 520;
            Left = _desktop.Left;
            Top = _desktop.Top;
            Width = _desktop.Width;
            Height = _desktop.Height;
        }
        SideTabs.Visibility = PageTitle.Visibility = Rail.Visibility = _compact ? Visibility.Collapsed : Visibility.Visible;
        SettingsColumn.MinWidth = _compact ? 0 : 400;
        SettingsColumn.Width = _compact ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        Hero.Margin = new Thickness(0, 0, _compact ? 0 : 14, 0);
        Grid.SetColumnSpan(Metrics, _compact ? 2 : 1);
        Grid.SetColumn(Metrics, _compact ? 0 : 1);
        Metrics.HorizontalAlignment = _compact ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        UpdateRail();
        EnsureVisibleOnScreen();
        if (!_compact && _wasMaximized) WindowState = WindowState.Maximized;
    }

    private void UpdateCharts(EngineFrame frame)
    {
        if (_compact) { _cpuAt = 0; return; }
        if (LeftStick.IsVisible)
        {
            var raw = frame.Raw;
            LeftStick.Set(raw.LeftX, raw.LeftY, DeadzoneSlider.Value / 100);
            RightStick.Set(raw.RightX, raw.RightY, DeadzoneSlider.Value / 100);
        }
        if (Tilt.IsVisible)
        {
            if (frame.Acceleration is { } a && a.LengthSquared() is > .01f and < 10000)
            {
                var roll = Math.Atan2(a.X, a.Y) * 180 / Math.PI;
                var pitch = Math.Atan2(a.Z, Math.Sqrt(a.X * a.X + a.Y * a.Y)) * 180 / Math.PI;
                Tilt.Set(roll, pitch);
                TiltLabel.Text = $"Roll  {roll:0}°     ·     Pitch  {pitch:0}°";
            }
            else
            {
                Tilt.Set(0, 0);
                TiltLabel.Text = Loc.T("برای نمایش زاویه، ژیروسکوپ یا DSU را روشن کنید.");
            }
        }

        var now = Environment.TickCount64;
        if (HapticTrace.IsVisible && now - _sampleAt >= 90)
        {
            _sampleAt = now;
            double left = HapticLeftMeter.Value / 100, right = HapticRightMeter.Value / 100;
            HapticTrace.Add(left, right);
            PeakL.Text = $"L   {left * left:P0}";
            PeakR.Text = $"R   {right * right:P0}";
        }
        if (!CPUTrace.IsVisible) { _cpuAt = 0; return; }
        if (now - _cpuAt < 1000) return;
        using var process = Process.GetCurrentProcess();
        RamStats.Text = $"RAM  {process.WorkingSet64 / 1048576d:0.0} MiB    ·    GC heap  {GC.GetTotalMemory(false) / 1048576d:0.0} MiB";
        var total = process.TotalProcessorTime;
        if (_cpuAt > 0)
        {
            var cpu = (total - _previousCpu).TotalMilliseconds / ((now - _cpuAt) * (double)Environment.ProcessorCount);
            CPUValue.Text = $"{cpu:P1}";
            CPUTrace.Add(cpu);
        }
        else CPUValue.Text = "—";
        _cpuAt = now;
        _previousCpu = total;
        PollValue.Text = $"{frame.Status.PollHz:0} Hz";
        ProcessValue.Text = $"{frame.Status.ProcessingMs:0.000} ms";
        PollTrace.Add(frame.Status.PollHz / 500);
        ProcessTrace.Add(frame.Status.ProcessingMs);
    }

    private Button GameCover(GameEntry game)
    {
        var label = Loc.T("انتخاب تصویر بازی");
        var button = new Button
        {
            Width = 60, Height = 68, Padding = new Thickness(0), Margin = new Thickness(0, 0, 12, 10),
            Background = Frozen(35, 68, 129), Foreground = Brushes.White, FontSize = 18, ToolTip = label,
            Content = new string(game.Exe.Take(2).ToArray()).ToUpperInvariant()
        };
        AutomationProperties.SetName(button, $"{label} {game.Exe}");
        if (!string.IsNullOrWhiteSpace(game.CoverPath))
        {
            _ = LoadCoverAsync(button, game.CoverPath);
            var clear = new MenuItem { Header = Loc.T("حذف تصویر بازی") };
            clear.Click += (_, _) =>
            {
                _engine?.Games.Update(game.Exe, g => g with { CoverPath = "" });
                DeleteOwnCover(game.CoverPath);
            };
            button.ContextMenu = new ContextMenu();
            button.ContextMenu.Items.Add(clear);
        }
        button.Click += async (_, _) =>
        {
            var picker = new OpenFileDialog { Title = label, Filter = "PNG, JPEG|*.png;*.jpg;*.jpeg" };
            if (picker.ShowDialog(this) != true) return;
            _covers.Remove(picker.FileName);
            if (!await LoadCoverAsync(button, picker.FileName)) { MessageBox.Show(this, Loc.T("تصویر بازی خوانده نشد."), label); return; }
            // A copy in the app's own folder: moving or deleting the original keeps the cover.
            var copy = await Task.Run(() => CopyCover(game.Exe, picker.FileName));
            if (copy == null) { MessageBox.Show(this, Loc.T("تصویر بازی کپی نشد (حداکثر ۲۰ مگابایت)."), label); return; }
            var previous = _engine?.Games.Get(game.Exe)?.CoverPath;
            _engine?.Games.Update(game.Exe, g => g with { CoverPath = copy });
            if (previous != copy) DeleteOwnCover(previous);
        };
        return button;
    }

    private static readonly string CoversFolder = Path.Combine(Path.GetDirectoryName(GameLibrary.DefaultPath)!, "covers");
    private const long MaxCoverBytes = 20 * 1024 * 1024;

    private static string? CopyCover(string exe, string source)
    {
        try
        {
            if (new FileInfo(source).Length > MaxCoverBytes) return null;
            Directory.CreateDirectory(CoversFolder);
            var invalid = Path.GetInvalidFileNameChars();
            var name = new string(exe.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
            var target = Path.Combine(CoversFolder, $"{name}-{Guid.NewGuid():N}{Path.GetExtension(source).ToLowerInvariant()}");
            File.Copy(source, target);
            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Game cover copy", ex);
            return null;
        }
    }

    /// <summary>Removes a cover only if the app made it; a user's own file is never touched.</summary>
    private void DeleteOwnCover(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        var full = Path.GetFullPath(path);
        if (!full.StartsWith(CoversFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
        _covers.Remove(full);
        try { File.Delete(full); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static readonly SemaphoreSlim DecoderSlots = new(2);
    private readonly Dictionary<string, BitmapImage> _covers = new(StringComparer.OrdinalIgnoreCase);
    private async Task<bool> LoadCoverAsync(Button target, string path)
    {
        try
        {
            if (_covers.TryGetValue(path, out var existing))
            {
                target.Content = null;
                target.Background = new ImageBrush(existing) { Stretch = Stretch.UniformToFill };
                return true;
            }
            await DecoderSlots.WaitAsync();
            BitmapImage image;
            try
            {
                image = await Task.Run(() =>
            {
                using var stream = File.OpenRead(path);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 160;
                bmp.StreamSource = stream;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
                });
            }
            finally { DecoderSlots.Release(); }
            if (_covers.Count >= 32) _covers.Remove(_covers.Keys.First());
            _covers[path] = image;
            target.Content = null;
            target.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
            or ArgumentException or InvalidOperationException or FileFormatException or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }
}
