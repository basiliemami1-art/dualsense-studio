using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DualSenseStudio.App.Services;

/// <summary>usbip-win2's command-line tool: plugs a virtual pad into Windows' virtual USB host.</summary>
internal static class UsbIpTool
{
    /// <summary>The virtual DualSense: default port, bus 1-1. The virtual Xbox pad has its own port and bus.</summary>
    public static (bool Ok, string Message) Attach(int port = UsbIpServer.DefaultPort, string busId = "1-1", string name = "DualSense مجازی", CancellationToken cancel = default)
    {
        var arguments = $"{PortOption(port)}attach -r 127.0.0.1 -b {busId} --once --terse --receive-mode low-latency";
        var (code, output) = Run(arguments, elevated: false, cancel);
        if (code != 0 && output.Contains("denied", StringComparison.OrdinalIgnoreCase))
        {
            try { (code, output) = Run(arguments, elevated: true, cancel); }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return (false, $"اجازهٔ مدیر برای وصل کردن {name} داده نشد."); }
        }
        return code == 0 ? (true, "") : (false, $"usbip attach ناموفق بود: {output.Trim()}");
    }

    public static void StopAttempts(int port = UsbIpServer.DefaultPort, string busId = "1-1")
    {
        try { Run($"{PortOption(port)}attach -x -r 127.0.0.1 -b {busId}", elevated: false); }
        catch (Exception ex) { AppLog.Error("usbip: stopping attach attempts", ex); }
    }

    private static string PortOption(int port) => port == UsbIpServer.DefaultPort ? "" : $"-t {port} ";

    // Waits for the tool, but not for one nobody needs any more: the player may turn native mode off, or close the app, meanwhile.
    private static bool Ended(Process process, int timeoutMs, CancellationToken cancel)
    {
        for (var until = Environment.TickCount64 + timeoutMs; !process.WaitForExit(100);)
            if (cancel.IsCancellationRequested || Environment.TickCount64 >= until) return false;
        return true;
    }

    // What it says is waited for only briefly once it has ended: a program it left behind may hold the pipe open for good.
    internal static (int Code, string Output) Ask(string exe, string arguments, int timeoutMs, CancellationToken cancel = default)
    {
        using var process = Process.Start(new ProcessStartInfo(exe, arguments)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        })!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!Ended(process, timeoutMs, cancel))
        {
            try { process.Kill(); }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { } // it ended just now
            return (-1, "usbip پاسخ نداد.");
        }
        Task.WaitAny(Task.WhenAll(output, error), Task.Delay(2000, CancellationToken.None));
        static string Said(Task<string> text) => text.IsCompletedSuccessfully ? text.Result : "";
        return (process.ExitCode, Said(output) + Said(error));
    }

    private static (int Code, string Output) Run(string arguments, bool elevated, CancellationToken cancel = default)
    {
        var exe = DualSenseBridge.FindUsbIp() ?? throw new InvalidOperationException("usbip-win2 نصب نیست.");
        if (!elevated) return Ask(exe, arguments, 15000, cancel);
        // An elevated process cannot share our pipes. usbip.exe is started elevated by itself, with no shell
        // and no output file: an elevated cmd.exe redirecting into a predictable %TEMP% path could be pointed
        // (through a link planted there) at a file only an administrator may write. Only the exit code returns.
        using var elevatedProcess = Process.Start(new ProcessStartInfo(exe, arguments)
        {
            UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
        })!;
        if (!Ended(elevatedProcess, 30000, cancel)) return (-1, "usbip پاسخ نداد.");
        return (elevatedProcess.ExitCode, elevatedProcess.ExitCode == 0 ? "" : $"کد خروج {elevatedProcess.ExitCode}");
    }
}
