using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DualSenseStudio.App;

/// <summary>
/// Runs a test on a Windows desktop of its own. Its windows are real and can have the keyboard, but nobody sees them,
/// and whoever is using the PC keeps theirs.
/// </summary>
internal static class HiddenDesktop
{
    private const string Mark = "--hidden";

    /// <summary>The result of this same program over there, or null when this already is over there.</summary>
    public static int? Run(ref string[] args)
    {
        if (args.LastOrDefault() == Mark) { args = args[..^1]; return null; }
        var name = "dualsense-test-" + Guid.NewGuid().ToString("N");
        var desktop = CreateDesktop(name, 0, 0, 0, 0x10000000, 0);
        if (desktop == 0) return null; // no window station of our own: run here, as before
        try
        {
            var start = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = name, Flags = 0x100, Input = GetStdHandle(-10), Output = GetStdHandle(-11), Error = GetStdHandle(-12) };
            foreach (var handle in new[] { start.Input, start.Output, start.Error }) if (handle is not (0 or -1)) SetHandleInformation(handle, 1, 1);
            var line = new System.Text.StringBuilder(string.Join(' ', new[] { Environment.ProcessPath! }.Concat(args).Append(Mark).Select(a => '"' + a.TrimEnd('\\') + '"')));
            if (!CreateProcess(null, line, 0, 0, true, 0, 0, null, ref start, out var child)) throw new Win32Exception();
            WaitForSingleObject(child.Process, uint.MaxValue);
            GetExitCodeProcess(child.Process, out var code);
            CloseHandle(child.Process); CloseHandle(child.Thread);
            return code;
        }
        finally { CloseDesktop(desktop); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size; public string? Reserved, Desktop, Title; public int X, Y, Width, Height, Columns, Rows, Fill, Flags; public short Show, Reserved2; public nint Reserved3, Input, Output, Error;
    }
    private struct Child { public nint Process, Thread; public int ProcessId, ThreadId; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateDesktopW")] private static extern nint CreateDesktop(string name, nint device, nint mode, int flags, uint access, nint security);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(nint desktop);
    [DllImport("kernel32.dll")] private static extern nint GetStdHandle(int which);
    [DllImport("kernel32.dll")] private static extern bool SetHandleInformation(nint handle, int mask, int flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateProcessW")]
    private static extern bool CreateProcess(string? app, System.Text.StringBuilder line, nint process, nint thread, bool inherit, uint flags, nint environment, string? folder, ref StartupInfo start, out Child child);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(nint handle, uint ms);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(nint process, out int code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}
