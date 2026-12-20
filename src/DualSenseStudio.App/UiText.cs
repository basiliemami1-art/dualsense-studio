using System.Windows.Controls;
using DualSenseStudio.App.Services;

namespace DualSenseStudio.App;

/// <summary>
/// Puts text on screen already in the display language and skips text that is already shown.
/// A status refresh used to set the Persian text, which the translation watcher then replaced with
/// English: two text-tree rebuilds and a layout pass per line, several times a second.
/// </summary>
internal static class UiText
{
    public static void Show(this TextBlock block, string text)
    {
        var shown = Loc.T(text);
        if (!string.Equals(block.Text, shown, StringComparison.Ordinal)) block.Text = shown;
    }

    public static void Show(this ContentControl control, string text)
    {
        var shown = Loc.T(text);
        if (control.Content is not string current || !string.Equals(current, shown, StringComparison.Ordinal)) control.Content = shown;
    }
}
