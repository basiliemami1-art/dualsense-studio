using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Interop;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;

namespace DualSenseStudio.App;

public partial class MainWindow
{
    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (e.ClickCount == 2) ToggleMaximize();
        else if (WindowState == WindowState.Normal) DragMove();
    }
    // As the window was before it was minimized; from the tray it comes back like that.
    private WindowState _stateBefore;
    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState != WindowState.Minimized) _stateBefore = WindowState;
        if (WindowState == WindowState.Minimized && TrayToggle?.IsChecked == true && TrayNotice.Pin(this, true))
            ShowInTaskbar = false;
        else if (WindowState != WindowState.Minimized && !ShowInTaskbar)
        {
            TrayNotice.Pin(this, false);
            ShowInTaskbar = true;
        }
        // Minimized: no drawing, but profile switches from the controller are still picked up quickly.
        if (_frameTimer != null) _frameTimer.Interval = TimeSpan.FromMilliseconds(WindowState == WindowState.Minimized ? 100 : 33);
        if (MaximizeGlyph != null) MaximizeGlyph.Text = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        if (MaximizeButton != null) MaximizeButton.ToolTip = Loc.T(WindowState == WindowState.Maximized ? "بازگردانی" : "بزرگ‌کردن");
        if (MaximizeLabel != null) MaximizeLabel.Text = WindowState == WindowState.Maximized ? "بازگردانی" : "بیشینه";
    }

    private void RestoreFromTray()
    {
        TrayNotice.Pin(this, false);
        ShowInTaskbar = true;
        WindowState = _stateBefore;
        Activate();
    }

    /// <summary>The app was started again: show this window wherever it is (tray, taskbar or behind others).</summary>
    internal void BringForward()
    {
        if (!ShowInTaskbar) RestoreFromTray();
        else if (WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(this);
        Activate();
    }

    private void ShowTrayMenu()
    {
        var open = new MenuItem { Header = Loc.T("باز کردن DualSense Studio"), FontWeight = FontWeights.SemiBold };
        open.Click += (_, _) => RestoreFromTray();
        var exit = new MenuItem { Header = Loc.T("خروج") };
        exit.Click += (_, _) => Close();
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint,
            FlowDirection = Loc.English ? FlowDirection.LeftToRight : FlowDirection.RightToLeft };
        menu.Items.Add(open); menu.Items.Add(exit);
        // The menu closes on an outside click only when this process owns the foreground.
        SetForegroundWindow(new WindowInteropHelper(this).Handle);
        menu.IsOpen = true;
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);

    /// <summary>نوار عنوان نباید بیرون صفحه بیفتد؛ پنجره همیشه قابل دسترس باز می‌شود.</summary>
    private void EnsureVisibleOnScreen()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            var monitor = MonitorFromWindow(hwnd, 2);
            if (monitor == IntPtr.Zero) return;
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(monitor, ref info)) return;
            var transform = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            var workTopLeft = transform.Transform(new Point(info.Work.Left, info.Work.Top));
            var workBottomRight = transform.Transform(new Point(info.Work.Right, info.Work.Bottom));
            var workW = workBottomRight.X - workTopLeft.X;
            var workH = workBottomRight.Y - workTopLeft.Y;
            if (Width > workW) Width = workW;
            if (Height > workH) Height = workH;
            if (double.IsNaN(Left)) Left = workTopLeft.X + Math.Max(0, (workW - Width) / 2);
            if (double.IsNaN(Top)) Top = workTopLeft.Y + Math.Max(0, (workH - Height) / 2);
            if (Top < workTopLeft.Y) Top = workTopLeft.Y;
            if (Left < workTopLeft.X) Left = workTopLeft.X;
            if (Top + Height > workBottomRight.Y) Top = Math.Max(workTopLeft.Y, workBottomRight.Y - Height);
            if (Left + Width > workBottomRight.X) Left = Math.Max(workTopLeft.X, workBottomRight.X - Width);
        }
        catch { }
    }

    /// <summary>ماکزیمم شدن پنجره بدون قاب نباید نوار وظیفه را بپوشاند.</summary>
    private void HookMaximizeWorkArea(HwndSource source)
    {
        source.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg == TrayNotice.TrayMessage && (int)lParam is 0x202 or 0x205)
            {
                if ((int)lParam == 0x202) Dispatcher.InvokeAsync(RestoreFromTray);
                else Dispatcher.InvokeAsync(ShowTrayMenu);
                handled = true;
                return IntPtr.Zero;
            }
            // Explorer restarted: put the icon back, or the hidden window would have no way back.
            if (msg == TrayNotice.TaskbarCreated && TrayNotice.Pinned)
                Dispatcher.InvokeAsync(() => { if (!TrayNotice.Pin(this, true)) RestoreFromTray(); });
            const int WM_GETMINMAXINFO = 0x0024;
            if (msg == WM_GETMINMAXINFO)
            {
                var mmi = Marshal.PtrToStructure<MinMaxInfo>(lParam);
                var monitor = MonitorFromWindow(hwnd, 2);
                if (monitor != IntPtr.Zero)
                {
                    var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                    if (GetMonitorInfo(monitor, ref info))
                    {
                        mmi.MaxPosition.X = info.Work.Left - info.Monitor.Left;
                        mmi.MaxPosition.Y = info.Work.Top - info.Monitor.Top;
                        mmi.MaxSize.X = info.Work.Right - info.Work.Left;
                        mmi.MaxSize.Y = info.Work.Bottom - info.Work.Top;
                        Marshal.StructureToPtr(mmi, lParam, true);
                        handled = true;
                    }
                }
            }
            return IntPtr.Zero;
        });
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point2 { public int X; public int Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MinMaxInfo
    {
        public Point2 Reserved;
        public Point2 MaxSize;
        public Point2 MaxPosition;
        public Point2 MinTrackSize;
        public Point2 MaxTrackSize;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Rect2 { public int Left; public int Top; public int Right; public int Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)] private struct MonitorInfo
    {
        public int Size;
        public Rect2 Monitor;
        public Rect2 Work;
        public uint Flags;
    }
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Auto)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo lpmi);
}
