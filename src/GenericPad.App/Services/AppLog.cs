using System.IO;

namespace GenericPad.App.Services;

/// <summary>
/// A small file log for errors that used to be swallowed: %LocalAppData%\GenericPad\logs\app.log, kept
/// under 1 MB (the previous file is renamed app.1.log). Never throws, so it is safe in catch blocks and
/// in shutdown paths.
/// </summary>
public static class AppLog
{
    private const long MaxBytes = 1 << 20;
    private static readonly object Gate = new();

    public static string Folder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GenericPad", "logs");
    public static string FilePath => Path.Combine(Folder, "app.log");

    public static void Info(string message) => Write("INFO ", message);
    public static void Warn(string message) => Write("WARN ", message);
    public static void Error(string context, Exception ex) => Write("ERROR", $"{context}: {ex.GetType().Name}: {ex.Message}{Environment.NewLine}{ex.StackTrace}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                var path = FilePath;
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxBytes) File.Move(path, Path.Combine(Folder, "app.1.log"), true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}{Environment.NewLine}");
            }
        }
        catch { /* logging must never take the app down */ }
    }
}
