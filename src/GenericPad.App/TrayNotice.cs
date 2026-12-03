using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace GenericPad.App;

/// <summary>
/// A Windows notification without a permanent tray icon: the icon appears with a balloon (shown as a
/// toast on Windows 10/11) and is removed again 20 s later. Windows itself holds notifications back while
/// a full-screen game runs, so callers also signal on the controller where they can.
/// </summary>
internal static class TrayNotice
{
    private const int Add = 0, Modify = 1, Delete = 2;
    private const int FlagIcon = 0x02, FlagTip = 0x04, FlagInfo = 0x10, InfoWarning = 0x02;
    private static DispatcherTimer? _remove;
    private static IntPtr _icon;

    public static void Show(Window owner, string title, string text)
    {
        var window = new WindowInteropHelper(owner).Handle;
        if (window == IntPtr.Zero) return;
        if (_icon == IntPtr.Zero && Environment.ProcessPath is { } exe) ExtractIconEx(exe, 0, IntPtr.Zero, out _icon, 1);
        var data = new NotifyIconData
        {
            Size = Marshal.SizeOf<NotifyIconData>(), Window = window, Id = 1, Flags = FlagIcon | FlagTip, Icon = _icon, Tip = "GenericPad",
        };
        if (_remove == null) Shell_NotifyIcon(Add, ref data);
        data.Flags = FlagInfo; data.Info = text; data.InfoTitle = title; data.InfoFlags = InfoWarning;
        Shell_NotifyIcon(Modify, ref data);
        _remove?.Stop();
        _remove = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _remove.Tick += (_, _) => Hide(owner);
        _remove.Start();
    }

    public static void Hide(Window owner)
    {
        _remove?.Stop();
        _remove = null;
        var data = new NotifyIconData { Size = Marshal.SizeOf<NotifyIconData>(), Window = new WindowInteropHelper(owner).Handle, Id = 1 };
        Shell_NotifyIcon(Delete, ref data);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int Size; public IntPtr Window; public int Id; public int Flags; public int CallbackMessage; public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public int State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public int Timeout;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public int InfoFlags; public Guid Item; public IntPtr BalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW")]
    private static extern bool Shell_NotifyIcon(int message, ref NotifyIconData data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int index, IntPtr large, out IntPtr small, uint icons);
}
