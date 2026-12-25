using System.Windows.Media;

namespace DualSenseStudio.App.Controls;

/// <summary>
/// The light theme is the dark palette with its lightness turned around: dark surfaces become pale,
/// light text becomes dark, and bright accents are deepened until they can be read on every pale surface.
/// Hue, saturation and alpha are kept, so every state (hover, selected, warning) keeps its meaning.
/// </summary>
internal static class Palette
{
    public static bool Light { get; set; }

    public static Color Map(Color c)
    {
        double r = c.R / 255d, g = c.G / 255d, b = c.B / 255d;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double l = (max + min) / 2, s = 0, h = 0, d = max - min;
        if (d > 0)
        {
            s = l > .5 ? d / (2 - max - min) : d / (max + min);
            h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
            h /= 6;
        }
        if (l < .40) return FromHsl(c.A, h, s * .75, .985 - l * .42);   // surfaces and borders
        l = l > .70 ? .10 + (1 - l) * 1.3 : l * .62;                    // text, accents
        // Equal lightness is not equal brightness: a green needs to go further down than a violet.
        var ink = FromHsl(c.A, h, s, l);
        while (l > .1 && .2126 * ink.ScR + .7152 * ink.ScG + .0722 * ink.ScB > Darkest) ink = FromHsl(c.A, h, s, l -= .01);
        return ink;
    }

    /// <summary>Words of this brightness have a contrast of 4.5 on the darkest surface of the light theme.</summary>
    private const double Darkest = .085;

    public static Brush Map(Brush brush)
    {
        Brush mapped;
        switch (brush)
        {
            case SolidColorBrush solid: mapped = new SolidColorBrush(Map(solid.Color)) { Opacity = solid.Opacity }; break;
            case GradientBrush gradient:
                var copy = gradient.Clone();
                foreach (var stop in copy.GradientStops) stop.Color = Map(stop.Color);
                mapped = copy;
                break;
            default: return brush;
        }
        mapped.Freeze();
        return mapped;
    }

    /// <summary>A brush for code-built UI that follows the current theme.</summary>
    public static Brush Ink(byte r, byte g, byte b)
    {
        var color = Color.FromRgb(r, g, b);
        var brush = new SolidColorBrush(Light ? Map(color) : color);
        brush.Freeze();
        return brush;
    }

    private static Color FromHsl(byte a, double h, double s, double l)
    {
        if (s == 0) { var v = (byte)Math.Round(l * 255); return Color.FromArgb(a, v, v, v); }
        double q = l < .5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
        static double Hue(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            return t < 1 / 6d ? p + (q - p) * 6 * t : t < .5 ? q : t < 2 / 3d ? p + (q - p) * (2 / 3d - t) * 6 : p;
        }
        byte Channel(double t) => (byte)Math.Round(Math.Clamp(Hue(p, q, t), 0, 1) * 255);
        return Color.FromArgb(a, Channel(h + 1 / 3d), Channel(h), Channel(h - 1 / 3d));
    }
}
