using System.Windows;
using System.Windows.Media;

namespace DualSenseStudio.App.Controls;

/// <summary>Coloured light on the wall, a turntable, and the shadow the controller drops on it.</summary>
public sealed class StageBackdrop : FrameworkElement
{
    internal static readonly Color Violet = Color.FromRgb(160, 130, 255);

    public static readonly DependencyProperty AroundProperty = DependencyProperty.Register(nameof(Around), typeof(FrameworkElement),
        typeof(StageBackdrop), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) =>
        {
            if (e.NewValue is FrameworkElement area) area.LayoutUpdated += (_, _) => ((StageBackdrop)d).Follow();
        }));
    /// <summary>The element the controller stands in; the stage is centred on it.</summary>
    public FrameworkElement? Around { get => (FrameworkElement?)GetValue(AroundProperty); set => SetValue(AroundProperty, value); }

    // Painted once and kept: the controller in front moves sixty times a second, its light and the rings do not.
    public StageBackdrop() => CacheMode = new BitmapCache(1);

    private Color _light = Color.FromRgb(56, 123, 255);
    private bool _lit = true;
    /// <summary>Follows the light bar. Not lit: plain, for high contrast.</summary>
    public void Set(Color light, bool lit)
    {
        (_light, _lit) = (light, lit);
        InvalidateVisual();
    }

    private Point _middle;
    private double _size;

    // The controller moves when the window or the menu changes; the light goes with it.
    private void Follow()
    {
        var (middle, size) = Around is { ActualWidth: > 1, ActualHeight: > 1 } area && FindCommonVisualAncestor(area) != null
            ? (area.TranslatePoint(new(area.ActualWidth / 2, area.ActualHeight * .52), this), Math.Min(area.ActualWidth * .62, area.ActualHeight)) : default;
        if ((middle - _middle).Length < .5 && Math.Abs(size - _size) < .5) return;
        (_middle, _size) = (middle, size);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (!_lit || _size < 1) return;
        dc.PushClip(new RectangleGeometry(new(RenderSize)));
        Paint(dc, _middle, _size, _light, 1);
        dc.Pop();
    }

    internal static void Paint(DrawingContext dc, Point middle, double size, Color accent, double spread)
    {
        var light = Palette.Light;
        // The light bar's colour on the wall to one side, its violet neighbour on the other, both far wider than the controller.
        dc.DrawEllipse(Halo(accent, (byte)(light ? 62 : 128)), null, new(middle.X - size * .50, middle.Y - size * .14), size * 1.18, size * .92);
        dc.DrawEllipse(Halo(Violet, (byte)(light ? 48 : 98)), null, new(middle.X + size * .54, middle.Y + size * .10), size * 1.12, size * .86);
        void Ring(double radius, double thickness, byte alpha, DashStyle? dash)
        {
            Color C(double a, Color c) => Color.FromArgb((byte)a, c.R, c.G, c.B);
            var stroke = new LinearGradientBrush(new GradientStopCollection { new(C(alpha, accent), 0), new(C(alpha / 7d, accent), .36),
                new(C(alpha / 7d, Violet), .64), new(C(alpha, Violet), 1) }, 12);
            var pen = new Pen(stroke, thickness);
            if (dash != null) { pen.DashStyle = dash; pen.DashCap = PenLineCap.Round; }
            pen.Freeze();
            dc.DrawEllipse(null, pen, middle, size * radius, size * radius * .72);
        }
        Ring(.70, 1.2, (byte)(light ? 110 : 140), null);
        Ring(.75, 2, (byte)(light ? 80 : 96), new DashStyle([.1, 6], 0));
        Ring(.90, 1, (byte)(light ? 40 : 46), null);
        Ring(1.12, 1, (byte)(light ? 24 : 26), null);
        dc.DrawEllipse(Halo(light ? Color.FromRgb(40, 58, 96) : Colors.Black, (byte)(light ? 105 : 205)), null,
            new(middle.X, middle.Y + size * .12), size * .60 * spread, size * .36);
    }

    private static RadialGradientBrush Halo(Color color, byte strength)
    {
        Color C(double part) => Color.FromArgb((byte)(strength * part), color.R, color.G, color.B);
        var brush = new RadialGradientBrush(new GradientStopCollection { new(C(1), 0), new(C(.62), .3), new(C(.2), .64), new(C(0), 1) });
        brush.Freeze();
        return brush;
    }

    /// <summary>The window's own background: the same two lights, far off and faint.</summary>
    internal static Brush Ambient(Color accent, bool light)
    {
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            dc.PushClip(new RectangleGeometry(new(0, 0, 100, 60)));
            dc.DrawRectangle(light ? new LinearGradientBrush(Color.FromRgb(243, 246, 252), Color.FromRgb(228, 234, 246), 60)
                : new LinearGradientBrush(Color.FromRgb(8, 13, 26), Color.FromRgb(5, 8, 17), 60), null, new(0, 0, 100, 60));
            dc.DrawEllipse(Halo(accent, (byte)(light ? 60 : 82)), null, new(14, 0), 52, 40);
            dc.DrawEllipse(Halo(Violet, (byte)(light ? 52 : 66)), null, new(92, 62), 54, 42);
            dc.DrawEllipse(Halo(Color.FromRgb(49, 230, 210), (byte)(light ? 30 : 26)), null, new(78, -6), 34, 24);
        }
        drawing.Freeze();
        var brush = new DrawingBrush(drawing) { Stretch = Stretch.Fill, Viewbox = new(0, 0, 100, 60), ViewboxUnits = BrushMappingMode.Absolute };
        brush.Freeze();
        return brush;
    }
}
