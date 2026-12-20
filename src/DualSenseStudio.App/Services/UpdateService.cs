using System.Reflection;
using Microsoft.Win32;
using Velopack;
using Velopack.Sources;

namespace DualSenseStudio.App.Services;

/// <summary>
/// Velopack updates: checked in the background, downloaded, then installed when the user restarts from the
/// app or quits it. The feed is the "UpdateSource" setting, else the one built in by scripts/build.ps1
/// (a folder, an https URL holding the releases vpk made, or a GitHub repository URL whose Releases hold
/// them). A copy run without the installer never updates.
/// </summary>
public sealed class UpdateService
{
    private UpdateManager? _manager;
    private VelopackAsset? _ready;

    public static string BuiltInFeed { get; } = typeof(UpdateService).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "UpdateFeed")?.Value ?? "";
    public static string Feed(string setting) => setting.Trim().Length > 0 ? setting.Trim() : BuiltInFeed;
    public static string Version { get; } = typeof(UpdateService).Assembly.GetName().Version?.ToString(3) ?? "";

    /// <summary>Version downloaded and waiting to be installed, or null.</summary>
    public string? ReadyVersion => _ready?.Version.ToString();

    /// <summary>Never throws: the result is a line for the log.</summary>
    public async Task<string> CheckAsync(string setting)
    {
        var feed = Feed(setting);
        if (feed.Length == 0) return "منبع به‌روزرسانی تعیین نشده است.";
        try
        {
            var manager = Manager(feed);
            if (!manager.IsInstalled) return "این نسخه با نصب‌کنندهٔ DualSense Studio نصب نشده؛ به‌روزرسانی خودکار فقط برای نسخهٔ نصب‌شده کار می‌کند.";
            _manager = manager;
            if (manager.UpdatePendingRestart is { } pending) { _ready = pending; return $"نسخهٔ {pending.Version} دانلود شده و با اجرای دوباره نصب می‌شود."; }
            var info = await manager.CheckForUpdatesAsync().ConfigureAwait(false);
            if (info == null) return $"آخرین نسخه نصب است ({manager.CurrentVersion}).";
            await manager.DownloadUpdatesAsync(info).ConfigureAwait(false);
            _ready = info.TargetFullRelease;
            return $"نسخهٔ {_ready.Version} آماده شد؛ با «نصب و اجرای دوباره» یا هنگام بستن برنامه نصب می‌شود.";
        }
        catch (Exception ex) { return $"بررسی به‌روزرسانی انجام نشد: {ex.GetBaseException().Message}"; }
    }

    /// <summary>https://github.com/owner/repo reads the repository's GitHub Releases; anything else is a folder or URL feed.</summary>
    internal static UpdateManager Manager(string feed) => IsGitHub(feed)
        ? new UpdateManager(new GithubSource(feed.Trim().TrimEnd('/'), null, false))
        : new UpdateManager(feed);

    internal static bool IsGitHub(string feed) => feed.Trim().StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase);

    private bool _restarting;

    /// <summary>
    /// Starts Velopack's updater, which waits for this app to exit, installs and starts the new version.
    /// Empty when it started (the caller then closes the window), otherwise the reason.
    /// </summary>
    public string RestartNow()
    {
        if (_manager == null || _ready == null) return "به‌روزرسانی آماده‌ای نیست.";
        try { _manager.WaitExitThenApplyUpdates(_ready, silent: false, restart: true); _restarting = true; return ""; }
        catch (Exception ex) { return $"نصب به‌روزرسانی شروع نشد: {ex.GetBaseException().Message}"; }
    }

    /// <summary>On exit: Velopack's updater waits for the app to close, installs, and does not restart it.</summary>
    public void ApplyOnExit()
    {
        if (_restarting || _manager == null || _ready == null) return;
        try { _manager.WaitExitThenApplyUpdates(_ready, silent: true, restart: false); }
        catch (Exception ex) { AppLog.Error("Update: applying on exit", ex); }
    }
}

/// <summary>A driver or tool GenericPad works with but never installs itself.</summary>
public sealed record Prerequisite(string Name, bool Installed, string Purpose, string Url);

public static class Prerequisites
{
    public static Prerequisite[] Check() =>
    [
        new("ViGEmBus", Service("ViGEmBus"), "دستهٔ مجازی Xbox 360 یا DualShock 4 برای حالت سازگاری", "https://github.com/nefarius/ViGEmBus/releases"),
        new("usbip-win2", DualSenseBridge.FindUsbIp() != null, "DualSense سیمی مجازی برای هپتیک و تریگر بومی روی بلوتوث", "https://github.com/vadimgrn/usbip-win2/releases"),
        new("HidHide", Service("HidHide"), "پنهان کردن دستهٔ بلوتوث از بازی‌ها در حالت بومی", "https://github.com/nefarius/HidHide/releases"),
    ];

    private static bool Service(string name)
    {
        try { using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{name}"); return key != null; }
        catch { return false; }
    }
}
