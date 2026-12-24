using System.IO;
using System.Text.Json;
using DualSenseStudio.App.Services;

namespace DualSenseStudio.App.Models;

/// <summary>What the triggers do while smart haptics is on. Same: the player's own trigger setting stays.</summary>
public enum TriggerFeel { Same = 0, Gun = 1, Bow = 2, Pedals = 3 }

/// <summary>
/// How smart haptics answers what happens in a game. Every effect has its own strength in percent (0 = off,
/// 100 = as designed). A player can keep one per controller profile and share it as a file.
/// </summary>
public sealed record SmartProfile(string Name = "", int Strength = 100, int Sensitivity = 50,
    int Shots = 100, int Blasts = 100, int Heartbeat = 0, int Rain = 0, int Road = 0, int Engine = 0, int Gear = 0,
    // Shots that do not follow from the fire button: someone else's.
    int OtherShots = 0,
    // 0 the right trigger, 1 the right shoulder button.
    int FireButton = 0,
    TriggerFeel Trigger = TriggerFeel.Same, int TriggerForce = 6,
    // With the gun trigger: the game sees the pull only from the click on, so the shot falls on it.
    bool Click = true,
    int Wind = 0,
    // How much of a blast is the game's own sound, felt.
    int Texture = 100,
    // Whether the fire trigger trembles while an automatic fires.
    bool Tremble = false)
{
    public const int MaxName = 40, MaxStrength = 150;

    public SmartProfile Safe()
    {
        static int Percent(int v) => Math.Clamp(v, 0, MaxStrength);
        return new(CleanName(Name), Percent(Strength), Math.Clamp(Sensitivity, 0, 100),
            Percent(Shots), Percent(Blasts), Percent(Heartbeat), Percent(Rain), Percent(Road), Percent(Engine), Percent(Gear),
            Math.Clamp(OtherShots, 0, 100), Math.Clamp(FireButton, 0, 1),
            Enum.IsDefined(Trigger) ? Trigger : TriggerFeel.Same, Math.Clamp(TriggerForce, 1, 8), Click, Percent(Wind), Percent(Texture), Tremble);
    }

    // The name comes from other people's files: one line of plain text, nothing that can reorder what is around it.
    private static string CleanName(string? name)
    {
        var text = new string((name ?? "").Where(c => !char.IsControl(c) && !char.IsSurrogate(c)
            && char.GetUnicodeCategory(c) is not (System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator)
            && c is not (>= '\u202A' and <= '\u202E') and not (>= '\u2066' and <= '\u2069')).ToArray()).Trim();
        return text.Length > MaxName ? text[..MaxName].TrimEnd() : text;
    }

    /// <summary>Only what the player does and what hits them. Nothing answers to the mere background of a scene.</summary>
    public static readonly SmartProfile Shooter = new(Trigger: TriggerFeel.Gun);
    public static readonly SmartProfile Driving = new(Shots: 0, Road: 80, Engine: 60, Gear: 100, Trigger: TriggerFeel.Pedals, TriggerForce: 4);
    public static readonly SmartProfile Adventure = new(Shots: 80, Heartbeat: 100, Rain: 70, Trigger: TriggerFeel.Bow);
    public static readonly SmartProfile Gentle = new(Strength: 60, Sensitivity: 35);
    /// <summary>In the order of the page's buttons.</summary>
    public static readonly SmartProfile[] Presets = [Shooter, Driving, Adventure, Gentle];
}

/// <summary>A profile as a small text file that players can pass on. It holds numbers and a name, never code or paths.</summary>
public static class SmartProfileFile
{
    public const string Extension = ".dshaptic";
    private const string Format = "DualSenseStudio/smart/1";
    private const int Limit = 16 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        MaxDepth = 4,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
    private sealed record Document(string Format, SmartProfile Profile);

    public static byte[] Encode(SmartProfile profile) => JsonSerializer.SerializeToUtf8Bytes(new Document(Format, profile.Safe()), Options);

    public static SmartProfile Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > Limit) throw new InvalidDataException();
        var document = JsonSerializer.Deserialize<Document>(bytes, Options);
        if (document is not { Format: Format, Profile: not null } || document.Profile != document.Profile.Safe()) throw new InvalidDataException();
        using var json = JsonDocument.Parse(bytes.ToArray());
        // Every setting must be there, or a missing one would quietly become its default.
        if (json.RootElement.GetProperty("Profile").GetPropertyCount() != JsonSerializer.SerializeToElement(document.Profile, Options).GetPropertyCount())
            throw new InvalidDataException();
        return document.Profile;
    }

    public static SmartProfile Read(string file)
    {
        using var stream = File.OpenRead(file);
        if (stream.Length > Limit) throw new InvalidDataException();
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return Decode(data);
    }
}
