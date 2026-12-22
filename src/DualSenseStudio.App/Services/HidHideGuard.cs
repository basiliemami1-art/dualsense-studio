using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace DualSenseStudio.App.Services;

public enum HidHideState { Unknown, NotInstalled, Ok, PadVisible, CloakOff, AppNotAllowed }

/// <summary>
/// The bridge only works when games see the virtual wired pad and not the real Bluetooth one, which
/// HidHide arranges per device instance. Re-pairing the controller gives it a new instance, silently
/// undoing that, so the state is read back (HidHideCLI lists without admin rights) and can be fixed in
/// one elevated call.
/// </summary>
public static class HidHideGuard
{
    public static string? FindCli()
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var uninstall = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            foreach (var name in uninstall?.GetSubKeyNames() ?? [])
            {
                using var app = uninstall!.OpenSubKey(name);
                if (app?.GetValue("DisplayName") is "HidHide" && app.GetValue("InstallLocation") is string location
                    && File.Exists(Path.Combine(location, "x64", "HidHideCLI.exe")))
                    return Path.Combine(location, "x64", "HidHideCLI.exe");
            }
        }
        return null;
    }

    /// <summary>"\\?\HID#...#8&amp;1b7a2409&amp;0&amp;0000#{guid}" → "HID\...\8&amp;1b7a2409&amp;0&amp;0000".</summary>
    public static string InstanceFromPath(string path)
    {
        var body = path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
        var guid = body.LastIndexOf("#{", StringComparison.Ordinal);
        if (guid > 0) body = body[..guid];
        return body.Replace('#', '\\');
    }

    /// <summary>Reads HidHide's lists for the pad at <paramref name="padPath"/> (or none when GenericPad cannot see it).</summary>
    public static HidHideState Check(string? padPath)
    {
        var cli = FindCli();
        if (cli == null) return HidHideState.NotInstalled;
        var output = Run(cli, "--cloak-state --app-list --dev-list", elevated: false, timeoutMs: 8000).Output;
        if (output.Length == 0) return HidHideState.Unknown;
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var self = Environment.ProcessPath ?? "";
        if (!lines.Any(l => l.StartsWith("--app-reg", StringComparison.Ordinal) && l.Contains(self, StringComparison.OrdinalIgnoreCase)))
            return HidHideState.AppNotAllowed;
        if (padPath == null) return HidHideState.Unknown;
        var instance = InstanceFromPath(padPath);
        if (!lines.Any(l => l.StartsWith("--dev-hide", StringComparison.Ordinal) && l.Contains(instance, StringComparison.OrdinalIgnoreCase)))
            return HidHideState.PadVisible;
        return lines.Contains("--cloak-on") ? HidHideState.Ok : HidHideState.CloakOff;
    }

    /// <summary>Allows GenericPad, hides the pad and turns hiding on; one UAC prompt.</summary>
    public static (bool Ok, string Message) Fix(string? padPath)
    {
        var cli = FindCli();
        if (cli == null) return (false, "HidHide نصب نیست.");
        var arguments = $"--app-reg \"{Environment.ProcessPath}\"";
        if (padPath != null) arguments += $" --dev-hide \"{InstanceFromPath(padPath)}\"";
        arguments += " --cloak-on";
        try
        {
            var (code, _) = Run(cli, arguments, elevated: true);
            return code == 0 ? (true, "HidHide به‌روز شد: DualSense Studio مجاز است و دستهٔ بلوتوث از بازی‌ها پنهان شد.") : (false, $"HidHide تغییر نکرد (کد {code}).");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return (false, "اجازهٔ مدیر برای HidHide داده نشد."); }
    }

    // Reading the output has a limit too: a tool that never closes it once froze the caller for good
    // (caught in a dump of a stuck test run). Input is closed at once, so the tool cannot wait for any.
    internal static (int Code, string Output) Run(string cli, string arguments, bool elevated, int timeoutMs = 30000)
    {
        var start = new ProcessStartInfo(cli, arguments) { CreateNoWindow = true };
        if (elevated) { start.UseShellExecute = true; start.Verb = "runas"; start.WindowStyle = ProcessWindowStyle.Hidden; }
        else { start.UseShellExecute = false; start.RedirectStandardOutput = start.RedirectStandardInput = true; }
        using var process = Process.Start(start)!;
        if (elevated) return process.WaitForExit(timeoutMs) ? (process.ExitCode, "") : (-1, "");
        process.StandardInput.Close();
        var deadline = Environment.TickCount64 + timeoutMs;
        var output = process.StandardOutput.ReadToEndAsync();
        if (output.Wait(timeoutMs) && process.WaitForExit((int)Math.Max(0, deadline - Environment.TickCount64)))
            return (process.ExitCode, output.Result);
        try { process.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
        AppLog.Warn($"{Path.GetFileName(cli)} did not answer within {timeoutMs} ms.");
        return (-1, "");
    }
}
