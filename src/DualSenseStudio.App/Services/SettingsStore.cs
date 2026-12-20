using System.Text.Json;
using System.IO;
using DualSenseStudio.App.Models;
namespace DualSenseStudio.App.Services;

/// <summary>
/// settings.json with a safety net: every save first keeps the previous file as settings.bak.json, and a
/// file that cannot be read is moved aside (settings.corrupt-yyyyMMdd-HHmmss.json) instead of being
/// silently overwritten with defaults; the backup is used in its place. Profiles survive a bad write.
/// </summary>
public sealed class SettingsStore
{
    private readonly string _path;
    public SettingsStore() : this(Path.Combine(AppPaths.DataDir, "settings.json")) { }
    public SettingsStore(string path) => _path = path;

    public string BackupPath => Path.ChangeExtension(_path, ".bak.json");
    /// <summary>What happened on the last <see cref="Load"/>, for the log: empty when the file was fine.</summary>
    public string LoadNote { get; private set; } = "";

    public AppSettings Load()
    {
        LoadNote = "";
        if (!File.Exists(_path)) return TryRead(BackupPath, out var fromBackup) ? Restored(fromBackup!, "") : new();
        if (TryRead(_path, out var settings)) return settings!;
        var aside = Path.Combine(Path.GetDirectoryName(_path)!, $"settings.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        try { File.Move(_path, aside, true); } catch (Exception ex) { AppLog.Error("Settings: moving the unreadable file aside", ex); aside = ""; }
        AppLog.Warn($"Settings file could not be read; kept as {aside}.");
        if (TryRead(BackupPath, out var backup)) return Restored(backup!, aside);
        LoadNote = $"فایل تنظیمات خراب بود و پشتیبانی نداشت؛ تنظیمات پیش‌فرض بارگذاری شد. فایل خراب: {aside}";
        return new();
    }

    private AppSettings Restored(AppSettings settings, string aside)
    {
        LoadNote = aside.Length > 0
            ? $"فایل تنظیمات خراب بود؛ نسخهٔ پشتیبان بارگذاری شد. فایل خراب: {aside}"
            : "فایل تنظیمات پیدا نشد؛ نسخهٔ پشتیبان بارگذاری شد.";
        return settings;
    }

    private static bool TryRead(string path, out AppSettings? settings)
    {
        settings = null;
        try
        {
            if (!File.Exists(path)) return false;
            settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path));
            return settings != null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            AppLog.Error($"Settings: reading {Path.GetFileName(path)}", ex);
            return false;
        }
    }

    public bool Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
            // Only a file that still reads back becomes the backup, so a bad file never replaces a good backup.
            if (TryRead(_path, out _)) File.Copy(_path, BackupPath, true);
            File.Move(temporary, _path, true);
            return true;
        }
        catch (Exception ex) { AppLog.Error("Settings: saving", ex); return false; }
    }
}
