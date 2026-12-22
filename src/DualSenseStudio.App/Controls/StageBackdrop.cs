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
            if (e.NewValue is FrameworkElement area) area.SizeChanged += (_, _) => ((StageBackdrop)d).InvalidateVisual();
        }));
    /// <summary>The element the controller stands in; the stage is centred on it.</summary>
    public FrameworkElement? Around { get => (FrameworkElement?)GetValue(AroundProperty); set => SetValue(AroundProperty, value); }

    private Color _light = Color.FromRgb(56, 123, 255);
    private bool _lit = true;
    /// <summary>Follows the light bar. Not lit: plain, for high contrast.</summary>
    public void Set(Color light, bool lit)
    {
        (_light, _lit) = (light, lit);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (!_lit || Around is not { ActualWidth: > 1, ActualHeight: > 1 } area || !IsAncestorShared(area)) return;
        dc.PushClip(new RectangleGeometry(new(1, 1, Math.Max(0, ActualWidth - 2), Math.Max(0, ActualHeight - 2)), 19, 19));
        var middle = area.TranslatePoint(new(area.ActualWidth / 2, area.ActualHeight * .53), this);
        Paint(dc, middle, Math.Min(area.ActualWidth * .62, area.ActualHeight), _light, 1);
        dc.Pop();
    }

    private bool IsAncestorShared(Visual other) => FindCommonVisualAncestor(other) != null;

    internal static void Paint(DrawingContext dc, Point middle, double size, Color accent, double spread)
    {
        var light = Palette.Light;
        dc.DrawEllipse(TiltView.Halo(accent, (byte)(light ? 58 : 118)), null, new(middle.X - size * .46, middle.Y - size * .10), size * .84, size * .66);
        dc.DrawEllipse(TiltView.Halo(Violet, (byte)(light ? 46 : 92)), null, new(middle.X + size * .48, middle.Y + size * .08), size * .80, size * .62);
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
        Ring(.66, 1.2, (byte)(light ? 120 : 165), null);
        Ring(.70, 2.2, (byte)(light ? 90 : 120), new DashStyle([.1, 5], 0));
        Ring(.79, 1, (byte)(light ? 50 : 66), null);
        dc.DrawEllipse(TiltView.Halo(light ? Color.FromRgb(40, 58, 96) : Colors.Black, (byte)(light ? 105 : 205)), null,
            new(middle.X, middle.Y + size * .12), size * .60 * spread, size * .36);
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
            dc.DrawEllipse(TiltView.Halo(accent, (byte)(light ? 60 : 82)), null, new(14, 0), 52, 40);
            dc.DrawEllipse(TiltView.Halo(Violet, (byte)(light ? 52 : 66)), null, new(92, 62), 54, 42);
            dc.DrawEllipse(TiltView.Halo(Color.FromRgb(49, 230, 210), (byte)(light ? 30 : 26)), null, new(78, -6), 34, 24);
        }
        drawing.Freeze();
        var brush = new DrawingBrush(drawing) { Stretch = Stretch.Fill, Viewbox = new(0, 0, 100, 60), ViewboxUnits = BrushMappingMode.Absolute };
        brush.Freeze();
        return brush;
    }
}
