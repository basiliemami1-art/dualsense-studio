using System.Windows;
using System.Windows.Media;
using DualSenseStudio.App.Services;

namespace DualSenseStudio.App.Controls;

public abstract class StudioPlot : FrameworkElement
{
    private static readonly Pen[] Dark = [Stroke(49, 230, 210, 2, false), Stroke(175, 147, 255, 2, false),
        Stroke(40, 58, 88, 1, false), Stroke(220, 232, 255, 1, false)];
    private static readonly Pen[] Light = [Stroke(49, 230, 210, 2, true), Stroke(175, 147, 255, 2, true),
        Stroke(40, 58, 88, 1, true), Stroke(220, 232, 255, 1, true)];
    private static Pen[] Pens => Palette.Light ? Light : Dark;
    protected static Pen Mint => Pens[0];
    protected static Pen Violet => Pens[1];
    protected static Pen GridLine => Pens[2];
    protected static Pen Mark => Pens[3];
    public bool Right { get; set; }
    protected Pen Ink => Right ? Violet : Mint;
    private static readonly Brush[] DarkFill = [Fill(49, 230, 210, false), Fill(175, 147, 255, false)], LightFill = [Fill(49, 230, 210, true), Fill(175, 147, 255, true)];
    protected static Brush MintFill => (Palette.Light ? LightFill : DarkFill)[0];
    protected static Brush VioletFill => (Palette.Light ? LightFill : DarkFill)[1];
    protected Brush InkFill => Right ? VioletFill : MintFill;

    private static Brush Fill(byte r, byte g, byte b, bool light)
    {
        var color = Color.FromRgb(r, g, b);
        if (light) color = Palette.Map(color);
        var brush = new LinearGradientBrush(Color.FromArgb(120, color.R, color.G, color.B), Color.FromArgb(6, color.R, color.G, color.B), 90);
        brush.Freeze();
        return brush;
    }

    // One curve with colour fading out below it.
    protected static void Area(DrawingContext dc, Pen stroke, Brush fill, double baseline, int count, Func<int, Point> at)
    {
        var points = new Point[count];
        for (var i = 0; i < count; i++) points[i] = at(i);
        StreamGeometry Shape(bool closed)
        {
            var shape = new StreamGeometry();
            using (var open = shape.Open())
            {
                open.BeginFigure(points[0], closed, false);
                open.PolyLineTo(points, true, true);
                if (closed) { open.LineTo(new(points[^1].X, baseline), false, false); open.LineTo(new(points[0].X, baseline), false, false); }
            }
            shape.Freeze();
            return shape;
        }
        dc.DrawGeometry(fill, null, Shape(true));
        dc.DrawGeometry(null, stroke, Shape(false));
    }

    protected static void Dot(DrawingContext dc, Pen ink, Point at, double radius)
    {
        dc.PushOpacity(.28);
        dc.DrawEllipse(ink.Brush, null, at, radius * 2.4, radius * 2.4);
        dc.Pop();
        dc.DrawEllipse(ink.Brush, Mark, at, radius, radius);
    }

    protected StudioPlot() => FlowDirection = FlowDirection.LeftToRight;

    private static Pen Stroke(byte r, byte g, byte b, double width, bool light)
    {
        var color = Color.FromRgb(r, g, b);
        var pen = new Pen(new SolidColorBrush(light ? Palette.Map(color) : color), width);
        pen.Freeze();
        return pen;
    }
}

public sealed class TracePlot : StudioPlot
{
    private readonly double[] _a = new double[64], _b = new double[64];
    private int _head, _count;
    private long _last;
    public bool Stereo { get; set; }
    public double Scale { get; set; } = 100;
    public string Unit { get; set; } = "%";
    private readonly long[] _times = new long[64];
    public TracePlot()
    {
        ToolTip = "—";
        MouseMove += (_, e) =>
        {
            int age = (int)Math.Round((1 - e.GetPosition(this).X / Math.Max(1,ActualWidth)) * (_a.Length-1));
            if (age < 0 || age >= _count) { ToolTip = "—"; return; }
            int i = (_head + _a.Length - age - 1) % _a.Length;
            var time = (Environment.TickCount64 - _times[i])/1000d;
            ToolTip = Stereo ? $"-{time:F1}s   L {_a[i]*_a[i]:P0}   R {_b[i]*_b[i]:P0}"
                : $"-{time:F1}s   {_a[i]*Scale:0.###} {Unit}";
        };
    }

    public void Add(double first, double second = 0)
    {
        var now = Environment.TickCount64;
        if (now - _last > (Stereo ? 400 : 2000)) _count = 0;
        _last = now;
        _times[_head] = now;
        _a[_head] = first;
        _b[_head] = second;
        _head = (_head + 1) % _a.Length;
        _count = Math.Min(_count + 1, _a.Length);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
        var w = ActualWidth;
        var h = Math.Max(0, ActualHeight - 4);
        for (var i = 0; i <= 4; i++)
            dc.DrawLine(GridLine, new(0, 2 + h * i / 4), new(w, 2 + h * i / 4));
        for (var i = 1; i < 8; i++)
            dc.DrawLine(GridLine, new(w * i / 8, 2), new(w * i / 8, 2 + h));

        void Plot(double[] samples, Pen stroke, Brush fill, double baseline, double scale)
        {
            if (_count < 2) return;
            Point At(int i) => new(w * (samples.Length - i) / (samples.Length - 1),
                baseline - scale * Math.Clamp(samples[(_head + samples.Length - i) % samples.Length], 0, 1));
            Area(dc, stroke, fill, baseline, _count, n => At(_count - n));
        }
        Plot(_a, Ink, InkFill, 2 + (Stereo ? h / 2 : h), Stereo ? h / 2 : h);
        if (Stereo) Plot(_b, Violet, VioletFill, h + 2, h / 2);
    }
}

public sealed class StickPlot : StudioPlot
{
    private (double X, double Y, double Zone) _input;
    public void Set(double x, double y, double zone)
    {
        if (_input == (x, y, zone)) return;
        _input = (x, y, zone);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        var r = Math.Max(0, Math.Min(c.X, c.Y) - 6);
        dc.DrawEllipse(InkFill, GridLine, c, r, r);
        dc.DrawEllipse(null, GridLine, c, r / 2, r / 2);
        dc.DrawLine(GridLine, new(c.X - r, c.Y), new(c.X + r, c.Y));
        dc.DrawLine(GridLine, new(c.X, c.Y - r), new(c.X, c.Y + r));
        dc.DrawEllipse(GridLine.Brush, Mark, c, r * _input.Zone, r * _input.Zone);
        var tip = new Point(c.X + r * _input.X, c.Y - r * _input.Y);
        dc.DrawLine(Ink, c, tip);
        Dot(dc, Ink, tip, 4);
    }
}

public sealed class ForcePlot : StudioPlot
{
    private TriggerZone _zone;
    public event Action<int,int,int>? Edited;
    private int _anchor;
    public ForcePlot()
    {
        Cursor = System.Windows.Input.Cursors.Hand;
        MouseLeftButtonDown += (_,e) =>
        {
            if (ActualWidth <= 0) return;
            _anchor = Zone(e.GetPosition(this).X); CaptureMouse(); Drag(e.GetPosition(this));
        };
        MouseMove += (_,e) => { if (IsMouseCaptured) Drag(e.GetPosition(this)); };
        MouseLeftButtonUp += (_,_) => ReleaseMouseCapture();
    }
    private int Zone(double x) => Math.Clamp((int)(10*x/Math.Max(1,ActualWidth)),0,9);
    private void Drag(Point p) => Edited?.Invoke(Math.Min(_anchor,Zone(p.X)),Math.Max(_anchor,Zone(p.X)),
        Math.Clamp((int)Math.Ceiling(8*(1-p.Y/Math.Max(1,ActualHeight))),1,8));
    public void Set(TriggerZone zone, bool weapon)
    {
        var next = zone.Normalized(weapon);
        if (_zone == next) return;
        _zone = next;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
        var unit = ActualWidth / 10;
        for (var i = 0; i < 10; i++)
        {
            var width = Math.Max(0, unit - 3);
            var height = Math.Max(0, ActualHeight - 6);
            dc.DrawRoundedRectangle(GridLine.Brush, null, new(unit * i, 3, width, height), 2, 2);
            if (i < _zone.Start || i > _zone.End) continue;
            var fill = height * _zone.Force / 8;
            dc.DrawRoundedRectangle(InkFill, Ink, new(unit * i + 1, 4 + height - fill, Math.Max(0, width - 2), Math.Max(0, fill - 2)), 3, 3);
        }
    }
}

public sealed class ScopePlot : StudioPlot
{
    internal float[] Bins { get; } = new float[34];
    private Models.StudioPatch? _patch;
    internal Models.StudioPatch? Patch { set { _patch = value; InvalidateVisual(); } }
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = Math.Max(0, ActualHeight - 5);
        for (int i = 0; i <= 4; i++)
        {
            dc.DrawLine(GridLine, new(0, 2 + h * i / 4), new(w, 2 + h * i / 4));
            dc.DrawLine(GridLine, new(w*i/4, 2), new(w*i/4, h+2));
        }
        if (_patch is { } p)
        {
            double scale = w / (p.Attack + p.Decay + p.Hold + p.Release);
            var prev = new Point(0,h+2);
            var points = new List<Point> { prev };
            foreach (var (duration, level) in new[] { (p.Attack,100), (p.Decay,p.Sustain), (p.Hold,p.Sustain), (p.Release,0) })
            {
                var next = new Point(prev.X+duration*scale,2+h*(1-level/100d));
                points.Add(prev = next);
            }
            Area(dc, Mint, MintFill, h+2, points.Count, i => points[i]);
            foreach (var point in points.Skip(1)) Dot(dc, Violet, point, 3);
            return;
        }
        for (int i = 0; i < Bins.Length; i++)
        {
            var height = Math.Max(2, Math.Sqrt(Math.Clamp(Bins[i],0,1)) * h);
            dc.DrawRoundedRectangle(i<14 ? Mint.Brush : Violet.Brush, null, new(i*w/Bins.Length, h+2-height,
                Math.Max(1,w/Bins.Length-3),height),2,2);
        }
    }
}

public sealed class ResponsePlot : StudioPlot
{
    public double Power { get; set; } = 1;
    public event Action<double>? Edited;
    public ResponsePlot()
    {
        Cursor = System.Windows.Input.Cursors.Hand;
        MouseLeftButtonDown += (_, e) => { CaptureMouse(); Drag(e.GetPosition(this)); };
        MouseLeftButtonUp += (_,_) => ReleaseMouseCapture();
        MouseMove += (_,e) => { if (IsMouseCaptured) Drag(e.GetPosition(this)); };
    }
    private void Drag(Point p)
    {
        var x = Math.Clamp(p.X/Math.Max(1,ActualWidth),.04,.96);
        var y = Math.Clamp(1-p.Y/Math.Max(1,ActualHeight),.01,.99);
        Edited?.Invoke(Math.Clamp(Math.Log(y)/Math.Log(x),.4,3));
    }
    protected override void OnRender(DrawingContext dc)
    {
        var w=ActualWidth; var h=ActualHeight;
        dc.DrawRoundedRectangle(null,GridLine,new Rect(RenderSize),8,8);
        for(int i=1;i<4;i++) { dc.DrawLine(GridLine,new(w*i/4,0),new(w*i/4,h)); dc.DrawLine(GridLine,new(0,h*i/4),new(w,h*i/4)); }
        dc.DrawLine(GridLine,new(0,h),new(w,0));
        Point Curve(int i)=>new(w*i/100,h*(1-Math.Pow(i/100d,Power)));
        Area(dc,Mint,MintFill,h,101,Curve);
        Dot(dc,Violet,Curve(50),5);
    }
}
