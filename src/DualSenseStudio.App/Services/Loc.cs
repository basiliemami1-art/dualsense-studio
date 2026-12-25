using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DualSenseStudio.App.Services;

/// <summary>
/// English and Persian. The app was written in Persian, so Persian text is the key: Localization/en.json
/// maps each Persian string to its English form, with {0}, {1}… where the code fills in a value (a
/// number, a game, a device…). Text is translated where it reaches the screen (the log, status lines,
/// notifications, and the window's own controls when it opens), so the services keep producing one
/// language and nothing else changes. A filled-in value is itself translated when it is a known phrase.
/// Anything without an English entry stays Persian rather than disappearing.
/// </summary>
public static class Loc
{
    private static Dictionary<string, string> _exact = new(StringComparer.Ordinal);
    private static List<(Regex Pattern, string English)> _patterns = [];
    // Sentences that have a " · " of their own: a list joined with the same sign must not cut them in two.
    private static List<(Regex Pattern, string English)> _dotted = [];
    // What was said lately: status lines ask for the same sentences several times a second.
    private static readonly ConcurrentDictionary<string, string> Said = new(StringComparer.Ordinal);
    private static readonly Regex Hole = new(@"\\\{(\d+)}", RegexOptions.Compiled);

    public static bool English { get; private set; }
    /// <summary>"fa" or "en", after resolving an empty setting from the Windows display language.</summary>
    public static string Language => English ? "en" : "fa";

    /// <summary>
    /// <paramref name="setting"/>: "", "fa" or "en". Empty follows Windows: Persian when the display language
    /// is Persian or a Persian keyboard layout is installed (many Persian speakers run an English Windows),
    /// otherwise English.
    /// </summary>
    public static void Init(string setting)
    {
        English = MeansEnglish(setting);
        if (English && _exact.Count == 0) Load(ReadEmbedded());
    }

    /// <summary>What <see cref="Init"/> would choose for this setting; changes nothing.</summary>
    public static bool MeansEnglish(string setting) => setting switch
    {
        "en" => true,
        "fa" => false,
        _ => !CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("fa", StringComparison.OrdinalIgnoreCase) && !HasPersianKeyboard(),
    };

    [DllImport("user32.dll")]
    private static extern int GetKeyboardLayoutList(int count, IntPtr[]? layouts);

    private static bool HasPersianKeyboard()
    {
        try
        {
            var count = GetKeyboardLayoutList(0, null);
            if (count <= 0) return false;
            var layouts = new IntPtr[count];
            count = GetKeyboardLayoutList(count, layouts);
            // The low word of a layout handle is its language id; 0x0429 is Persian (fa-IR).
            return layouts.Take(count).Any(h => (h.ToInt64() & 0x3FF) == 0x29);
        }
        catch (Exception) { return false; }
    }

    private static string ReadEmbedded()
    {
        using var stream = typeof(Loc).Assembly.GetManifestResourceStream("DualSenseStudio.App.Localization.en.json");
        if (stream == null) return "{}";
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Loads a Persian → English table (used directly by the tests).</summary>
    public static void Load(string json)
    {
        var table = JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];
        var exact = new Dictionary<string, string>(StringComparer.Ordinal);
        var patterns = new List<(Regex, string, int)>();
        foreach (var (fa, en) in table)
        {
            if (!fa.Contains("{0}")) { exact[fa] = en; continue; }
            var regex = "^" + Hole.Replace(Regex.Escape(fa), "(.*?)") + "$";
            // Longest fixed text first, so a specific sentence wins over a short generic one.
            var fixedLength = Hole.Replace(Regex.Escape(fa), "").Length;
            patterns.Add((new Regex(regex, RegexOptions.Singleline | RegexOptions.CultureInvariant), en, fixedLength));
        }
        _exact = exact;
        _patterns = patterns.OrderByDescending(p => p.Item3).Select(p => (p.Item1, p.Item2)).ToList();
        _dotted = _patterns.Where(p => p.Pattern.ToString().Contains(@"\ ·\ ", StringComparison.Ordinal)).ToList();
        Said.Clear();
    }

    /// <summary>Forces a language without reading Windows' setting (tests).</summary>
    public static void Set(bool english) => English = english;

    public static string T(string text)
    {
        if (!English || string.IsNullOrEmpty(text) || !HasPersian(text)) return text;
        if (Said.TryGetValue(text, out var known)) return known;
        var english = Translate(text, 0);
        if (Said.Count >= 256) Said.Clear();
        return Said[text] = english;
    }

    private static string Translate(string text, int depth)
    {
        if (!HasPersian(text)) return text;
        if (_exact.TryGetValue(text, out var exact)) return exact;
        var trimmed = text.Trim();
        if (trimmed.Length != text.Length && _exact.TryGetValue(trimmed, out exact)) return text.Replace(trimmed, exact);
        if (depth < 4)
        {
            if (Fill(_patterns, text, depth) is { } filled) return filled;
            // Parts joined with " · " (a name, a purpose, a state): each on its own.
            if (text.Contains(" · ", StringComparison.Ordinal)) return Parts(text.Split(" · "), depth);
            // Several lines or bullet points: each on its own.
            if (text.Contains('\n'))
                return string.Join("\n", text.Split('\n').Select(line => Translate(line, depth + 1)));
            if (text.StartsWith("• ", StringComparison.Ordinal)) return "• " + Translate(text[2..], depth + 1);
        }
        return text;
    }

    private static string? Fill(List<(Regex Pattern, string English)> patterns, string text, int depth)
    {
        foreach (var (pattern, english) in patterns)
        {
            var match = pattern.Match(text);
            if (!match.Success) continue;
            var values = new object[match.Groups.Count - 1];
            for (var i = 1; i < match.Groups.Count; i++) values[i - 1] = Translate(match.Groups[i].Value, depth + 1);
            try { return string.Format(CultureInfo.InvariantCulture, english, values); }
            catch (FormatException) { return text; }
        }
        return null;
    }

    private static string Parts(string[] parts, int depth)
    {
        var done = new List<string>();
        for (var i = 0; i < parts.Length;)
        {
            var next = i + 1;
            string? run = null;
            for (var end = Math.Min(parts.Length, i + 4); run == null && end > i + 1; end--)
            {
                var text = string.Join(" · ", parts[i..end]);
                run = _exact.GetValueOrDefault(text) ?? Fill(_dotted, text, depth);
                if (run != null) next = end;
            }
            done.Add(run ?? Translate(parts[i], depth + 1));
            i = next;
        }
        return string.Join(" · ", done);
    }

    internal static bool HasPersian(string text)
    {
        foreach (var c in text) if (c is >= '؀' and <= 'ۿ') return true;
        return false;
    }
}
