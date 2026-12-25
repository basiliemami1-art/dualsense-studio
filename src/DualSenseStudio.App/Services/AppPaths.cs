using System.IO;
using System.Text.Json;

namespace DualSenseStudio.App.Services;

/// <summary>
/// Per-user configuration, game library, covers and logs live in %AppData%\DualSenseStudio
/// (separate from Velopack's binary install folder in %LocalAppData%\DualSenseStudio).
/// Existing data from older builds (%LocalAppData%\GenericPad) is migrated automatically once.
/// </summary>
public static class AppPaths
{
    public static string LegacyDataDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GenericPad");

    public static string DataDir { get; } = InitializeDefault();

    private static string InitializeDefault()
    {
        // The tests name a folder of their own here, so that nothing they do reaches the player's settings.
        if (AppContext.GetData("DualSenseStudio.DataDir") is string own) return own;
        var target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DualSenseStudio");
        MigrateIfNeeded(target, LegacyDataDir);
        return target;
    }

    public static bool MigrateIfNeeded(string targetDir, string legacyDir)
    {
        try
        {
            if (!Directory.Exists(legacyDir)) return false;
            if (File.Exists(Path.Combine(targetDir, "settings.json")) || File.Exists(Path.Combine(targetDir, "games.json"))) return false;

            Directory.CreateDirectory(targetDir);
            var copied = false;
            foreach (var file in new[] { "settings.json", "settings.bak.json", "known-games.json", "games.bak.json" })
            {
                var src = Path.Combine(legacyDir, file);
                if (!File.Exists(src)) continue;
                File.Copy(src, Path.Combine(targetDir, file), overwrite: false);
                copied = true;
            }

            var legacyCovers = Path.Combine(legacyDir, "covers");
            var targetCovers = Path.Combine(targetDir, "covers");
            if (Directory.Exists(legacyCovers))
            {
                Directory.CreateDirectory(targetCovers);
                foreach (var cover in Directory.GetFiles(legacyCovers))
                {
                    File.Copy(cover, Path.Combine(targetCovers, Path.GetFileName(cover)), overwrite: false);
                    copied = true;
                }
            }

            var legacyGames = Path.Combine(legacyDir, "games.json");
            if (File.Exists(legacyGames))
            {
                var targetGames = Path.Combine(targetDir, "games.json");
                try
                {
                    var entries = JsonSerializer.Deserialize<GameEntry[]>(File.ReadAllText(legacyGames));
                    if (entries != null)
                    {
                        var oldPrefix = Path.GetFullPath(legacyCovers) + Path.DirectorySeparatorChar;
                        var rewritten = entries.Select(e => e.CoverPath.StartsWith(oldPrefix, StringComparison.OrdinalIgnoreCase)
                            ? e with { CoverPath = Path.Combine(targetCovers, e.CoverPath[oldPrefix.Length..]) }
                            : e).ToArray();
                        File.WriteAllText(targetGames, JsonSerializer.Serialize(rewritten, new JsonSerializerOptions { WriteIndented = true }));
                    }
                    else File.Copy(legacyGames, targetGames, overwrite: false);
                }
                catch { File.Copy(legacyGames, targetGames, overwrite: false); }
                copied = true;
            }
            return copied;
        }
        catch { return false; }
    }
}
