using System.IO;
using System.Text.Json;

namespace GenericPad.App.Services;

/// <summary>
/// The game lists that used to be compiled into HapticMonitor: games with native DualSense support,
/// apps that are not games, and tools that hide the controller. The defaults ship in Data/games.json;
/// %LocalAppData%\GenericPad\known-games.json (same keys) adds to them without a new build, and an update of
/// the app brings a new default list.
/// </summary>
public sealed record GameCatalog(string[] NativeGames, string[] NotGames, string[] Tools)
{
    public static string UserFile { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GenericPad", "known-games.json"); // games.json there is GameLibrary's

    private static readonly Lazy<GameCatalog> Shared = new(() => Merge(Parse(ReadEmbedded()), File.Exists(UserFile) ? TryParse(UserFile) : null));
    public static GameCatalog Current => Shared.Value;

    private sealed record Json(string[]? nativeGames, string[]? notGames, string[]? tools);

    public static GameCatalog Parse(string json)
    {
        var data = JsonSerializer.Deserialize<Json>(json, new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        return new(data?.nativeGames ?? [], data?.notGames ?? [], data?.tools ?? []);
    }

    private static GameCatalog? TryParse(string path)
    {
        try { return Parse(File.ReadAllText(path)); }
        catch (Exception ex) { AppLog.Error($"Game list {path}", ex); return null; }
    }

    public static GameCatalog Merge(GameCatalog defaults, GameCatalog? user) => user == null ? defaults : new(
        defaults.NativeGames.Concat(user.NativeGames).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
        defaults.NotGames.Concat(user.NotGames).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
        defaults.Tools.Concat(user.Tools).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());

    private static string ReadEmbedded()
    {
        using var stream = typeof(GameCatalog).Assembly.GetManifestResourceStream("GenericPad.App.Data.games.json");
        if (stream == null) return "{}";
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
