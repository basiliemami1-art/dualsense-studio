using System.Text.Json;
using System.IO;
using DualSenseStudio.App.Models;
namespace DualSenseStudio.App.Services;

/// <summary>
/// settings.json with a safety net: every save first keeps the previous file as settings.bak.json, and a
/// file that cannot be read is moved aside (settings.corrupt-yyyyMMdd-HHmmss.json) instead of being
/// silently overwritten with defaults; the backup is used in its place. Profiles survive a bad write.
/// A file that another program holds is not damaged: it is waited for, and left where it is.
/// </summary>
public sealed class SettingsStore
{
    private readonly string _path;
    public SettingsStore() : this(Path.Combine(AppPaths.DataDir, "settings.json")) { }
    public SettingsStore(string path) => _path = path;

    public string BackupPath => Path.ChangeExtension(_path, ".bak.json");
    /// <summary>What happened on the last <see cref="Load"/>, for the log: empty when the file was fine.</summary>
    public string LoadNote { get; private set; } = "";

    private const int Tries = 10, WaitMs = 150;
    private enum Read { Fine, Missing, Broken, Locked }
    // The file could not be opened, so what it holds is newer than what is in use.
    private bool _unread;
    private string _used = "";

    public AppSettings Load()
    {
        LoadNote = ""; _unread = false;
        var read = TryRead(_path, out var settings);
        for (var n = 1; n < Tries && read == Read.Locked; n++) { Thread.Sleep(WaitMs); read = TryRead(_path, out settings); }
        if (read == Read.Fine) return settings!;
        if (read == Read.Missing) return TryRead(BackupPath, out var fromBackup) == Read.Fine ? Restored(fromBackup!, "") : new();
        if (read == Read.Locked)
        {
            _unread = true;
            var kept = TryRead(BackupPath, out var older) == Read.Fine;
            LoadNote = kept ? "فایل تنظیمات باز نشد، چون برنامهٔ دیگری آن را نگه داشته بود؛ نسخهٔ پشتیبان بارگذاری شد. فایل اصلی از بین نمی‌رود: پیش از ذخیرهٔ بعدی، نسخه‌ای از آن با نام settings.unread کنار گذاشته می‌شود."
                : "فایل تنظیمات باز نشد، چون برنامهٔ دیگری آن را نگه داشته بود؛ تنظیمات پیش‌فرض بارگذاری شد. فایل اصلی از بین نمی‌رود: پیش از ذخیرهٔ بعدی، نسخه‌ای از آن با نام settings.unread کنار گذاشته می‌شود.";
            settings = kept ? older! : new();
            _used = Text(settings);
            return settings;
        }
        var aside = Path.Combine(Path.GetDirectoryName(_path)!, $"settings.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        try { File.Move(_path, aside, true); } catch (Exception ex) { AppLog.Error("Settings: moving the unreadable file aside", ex); aside = ""; }
        AppLog.Warn($"Settings file could not be read; kept as {aside}.");
        if (TryRead(BackupPath, out var backup) == Read.Fine) return Restored(backup!, aside);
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

    private static Read TryRead(string path, out AppSettings? settings)
    {
        settings = null;
        try
        {
            if (!File.Exists(path)) return Read.Missing;
            settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path));
            return settings != null ? Read.Fine : Read.Broken;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return Read.Missing; }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            AppLog.Error($"Settings: reading {Path.GetFileName(path)}", ex);
            return ex is IOException or UnauthorizedAccessException ? Read.Locked : Read.Broken;
        }
    }

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private static string Text(AppSettings settings) => JsonSerializer.Serialize(settings, Indented);

    public bool Save(AppSettings settings)
    {
        try
        {
            // Nothing was changed, so the newer file that could not be opened stays as it is.
            if (_unread && Text(settings) == _used) return true;
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, Text(settings));
            // Only a file that still reads back becomes the backup, so a bad file never replaces a good backup.
            var read = TryRead(_path, out _);
            if (_unread && read == Read.Locked) return false;
            if (read == Read.Fine)
            {
                File.Copy(_path, BackupPath, true);
                if (_unread) File.Copy(_path, Path.Combine(Path.GetDirectoryName(_path)!, $"settings.unread-{DateTime.Now:yyyyMMdd-HHmmss}.json"), true);
            }
            File.Move(temporary, _path, true);
            _unread = false;
            return true;
        }
        catch (Exception ex) { AppLog.Error("Settings: saving", ex); return false; }
    }
}
