using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace DualSenseStudio.App.Controls;

// The studio around the controller: softbox reflections, baked shading, light spill, press glow, the
// backdrop and the motion of the view. WPF has no reflections or shadows, so each is a small texture.
public sealed partial class TiltView
{
    /// <summary>Glows fade and the view glides. Off: every change is immediate (reduced motion, tests).</summary>
    public bool Animate { get; set; }
    /// <summary>Reflections. The small tilt gauge turns all the time and goes without.</summary>
    public bool Studio { get; set; } = true;
    /// <summary>Draws its own stage; the main window has one behind both its views.</summary>
    public bool Backdrop { get; set; }

    // Camera: 62 degrees above the horizon. Right is +X, so only up and forward need stating.
    private static readonly Vector3D Forward = new(0, -.883, -.469), Up = new(0, .469, -.883);
    private static readonly Point3D Target = new(0, 0, .13);
    private const double FieldOfView = 26;
    internal double CameraDistance { get; private set; }

    // ---- Reflections: a picture of the studio, looked up by each vertex's direction as seen by the camera.
    private readonly List<(MeshGeometry3D Mesh, System.Numerics.Vector3[] Normals)> _reflective = [];
    private Matrix3D? _reflectedAt;

    private void UpdateReflections()
    {
        if (_reflective.Count == 0) return;
        var m = _model.Transform.Value;
        if (m == _reflectedAt) return;
        _reflectedAt = m;
        // The camera's axes in the controller's own space: two dot products per vertex and nothing else.
        double rx = m.M11, ry = m.M21, rz = m.M31;
        double ux = m.M12 * Up.Y + m.M13 * Up.Z, uy = m.M22 * Up.Y + m.M23 * Up.Z, uz = m.M32 * Up.Y + m.M33 * Up.Z;
        foreach (var (mesh, normals) in _reflective)
        {
            var at = new Point[normals.Length];
            for (var i = 0; i < at.Length; i++)
            {
                var n = normals[i];
                at[i] = new(.5 + .485 * (n.X * rx + n.Y * ry + n.Z * rz), .5 - .485 * (n.X * ux + n.Y * uy + n.Z * uz));
            }
            var points = new PointCollection(at);
            points.Freeze();
            mesh.TextureCoordinates = points;
        }
    }

    private MeshGeometry3D Reflective(MeshGeometry3D source, Vector3D scale, double angle)
    {
        var turn = new RotateTransform3D(new AxisAngleRotation3D(new(0, 1, 0), angle));
        var normals = new System.Numerics.Vector3[source.Normals.Count];
        for (var i = 0; i < normals.Length; i++)
        {
            var n = source.Normals[i];
            n = turn.Transform(new Vector3D(n.X / scale.X, n.Y / scale.Y, n.Z / scale.Z));
            if (n.LengthSquared > 0) n.Normalize();
            normals[i] = new((float)n.X, (float)n.Y, (float)n.Z);
        }
        var mesh = new MeshGeometry3D { Positions = source.Positions, Normals = source.Normals, TriangleIndices = source.TriangleIndices };
        _reflective.Add((mesh, normals));
        return mesh;
    }

    private static class Baked
    {
        // One room, two strengths: white plastic already returns most of the light, black gloss shows the room.
        private static readonly BitmapSource Room = Paint(256, 256, 9, dc =>
        {
            dc.DrawRectangle(Brushes.Black, null, new(0, 0, 256, 256));
            dc.DrawEllipse(Fade(Color.FromRgb(120, 150, 215), .70, 1), null, new(128, 128), 128, 128);
            dc.DrawEllipse(Fade(Color.FromRgb(20, 150, 190), .52, 1), null, new(150, 96), 162, 162);
            dc.DrawEllipse(Fade(Color.FromRgb(110, 60, 200), .56, 1), null, new(104, 100), 164, 164);
            dc.DrawEllipse(Halo(Color.FromRgb(236, 240, 255), 150), null, new(96, 62), 104, 78); // the ceiling the key light bounces off
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(235, 240, 255)), null, new(46, 24, 82, 40), 12, 12);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(150, 165, 200)), null, new(150, 30, 46, 22), 9, 9);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(150, 180, 235)), null, new(214, 92, 11, 82), 5, 5);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(120, 150, 210)), null, new(28, 112, 9, 70), 4, 4);
        });
        internal static readonly ImageBrush OnWhite = Dim(.30), OnBlack = Dim(.38), OnGlass = OnWhite;
        // Dimmed in the picture, not with the brush: a see-through brush in 3D costs a full-size surface of its own.
        private static ImageBrush Dim(double light) => Texture(Paint(256, 256, 0, dc =>
        {
            dc.DrawRectangle(Brushes.Black, null, new(0, 0, 256, 256));
            dc.PushOpacity(light);
            dc.DrawImage(Room, new(0, 0, 256, 256));
        }));

        // Shading seen from above: contact shadows round every part that sits on the shell.
        internal static readonly ImageBrush Shell = Texture(Paint(Width, Height, 7, dc =>
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(219, 222, 231), Color.FromRgb(192, 197, 213), 90), null, new(0, 0, Width, Height));
            void Shade(double x, double z, double r, byte alpha) =>
                dc.DrawEllipse(new RadialGradientBrush(new GradientStopCollection { new(Color.FromArgb(alpha, 26, 34, 58), 0),
                    new(Color.FromArgb(alpha, 26, 34, 58), .62), new(Color.FromArgb(0, 26, 34, 58), 1) }), null, At(x, z), r * Scale, r * Scale);
            for (var side = -1; side <= 1; side += 2)
            {
                Shade(side * .717, .329, .72, 150);
                Shade(side * 1.435, -.415, .66, 34);
                Shade(side * 1.039, -.878, .19, 96);
                for (var i = 0; i < 4; i++)
                    Shade(side * 1.435 + .315 * Math.Cos(i * Math.PI / 2), -.415 + .315 * Math.Sin(i * Math.PI / 2), .245, 120);
                // Where the shell turns under toward the touchpad.
                dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(120, 26, 34, 58)), 16), At(side * .985, -1.2), At(side * .93, -.02));
            }
        }));

        internal const double Scale = 100;
        internal const int Width = 500, Height = 340;
        internal static Point At(double x, double z) => new(x * Scale + Width / 2d, z * Scale + 150);
        internal static Point Planar(Point3D p) => new((p.X * Scale + Width / 2d) / Width, (p.Z * Scale + 150) / Height);

        internal static ImageBrush Texture(ImageSource image)
        {
            var brush = new ImageBrush(image) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new(0, 0, 1, 1), Stretch = Stretch.Fill };
            brush.Freeze();
            return brush;
        }

        internal static BitmapSource Paint(int width, int height, double blur, Action<DrawingContext> draw)
        {
            var visual = new DrawingVisual();
            if (blur > 0) visual.Effect = new BlurEffect { Radius = blur, RenderingBias = RenderingBias.Quality };
            using (var dc = visual.RenderOpen()) { dc.PushClip(new RectangleGeometry(new(0, 0, width, height))); draw(dc); }
            var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            image.Render(visual);
            image.Freeze();
            return image;
        }
    }

    private static RadialGradientBrush Fade(Color color, double from, double to)
    {
        var brush = new RadialGradientBrush(new GradientStopCollection { new(Color.FromArgb(0, color.R, color.G, color.B), from), new(color, to) });
        brush.Freeze();
        return brush;
    }

    internal static RadialGradientBrush Halo(Color color, byte strength)
    {
        Color C(double part) => Color.FromArgb((byte)(strength * part), color.R, color.G, color.B);
        var brush = new RadialGradientBrush(new GradientStopCollection { new(C(1), 0), new(C(.62), .3), new(C(.2), .64), new(C(0), 1) });
        brush.Freeze();
        return brush;
    }

    // ---- Light bar: what its glow adds to the plastic beside it. Repainted only when the colour changes.
    private readonly ImageBrush _spill = new() { ViewportUnits = BrushMappingMode.Absolute, Viewport = new(0, 0, 1, 1), Stretch = Stretch.Fill };

    private void PaintSpill()
    {
        var c = _light.Color;
        _spill.ImageSource = Baked.Paint(Baked.Width / 2, Baked.Height / 2, 11, dc =>
        {
            dc.PushTransform(new ScaleTransform(.5, .5));
            for (var side = -1; side <= 1; side += 2)
            {
                dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(120, c.R, c.G, c.B)), 34), Baked.At(side * 1.0, -1.16), Baked.At(side * .93, -.12));
                dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(210, c.R, c.G, c.B)), 13), Baked.At(side * .985, -1.16), Baked.At(side * .925, -.12));
            }
        });
    }

    // ---- Press glow: one brush per control, shared by the key, its symbol and the halo on the shell.
    private readonly SolidColorBrush[] _glow = new SolidColorBrush[19];
    private readonly ImageBrush[] _halo = new ImageBrush[19];
    private readonly double[] _level = new double[19];
    private static readonly Color Mint = Color.FromRgb(49, 230, 210), Violet = StageBackdrop.Violet;
    // Right, down, left, up, then ○ ✕ □ △ in PlayStation's own colours.
    private static Color GlowOf(int id) => id switch
    {
        4 => Color.FromRgb(255, 72, 88), 5 => Color.FromRgb(84, 150, 255), 6 => Color.FromRgb(255, 96, 205), 7 => Color.FromRgb(50, 235, 160),
        9 or 11 or 13 or 17 => Violet, 18 => Colors.DarkOrange, _ => Mint,
    };

    private SolidColorBrush Glow(int id) => _glow[id] ??= new SolidColorBrush(GlowOf(id)) { Opacity = 0 };

    private void SetGlow(int id, double level)
    {
        // Sticks and triggers move in small steps by themselves: a fade per step would only keep the screen busy.
        var analog = id is >= 8 and <= 11;
        level = analog ? Math.Round(level * 20) / 20 : level;
        if (_level[id] == level) return;
        var rising = level > _level[id];
        _level[id] = level;
        Fade(_glow[id], level * (id == 14 ? .4 : .62));
        Fade(_halo[id], level);
        void Fade(Brush? brush, double to)
        {
            if (brush == null) return;
            if (!Animate || analog) { brush.BeginAnimation(Brush.OpacityProperty, null); brush.Opacity = to; return; }
            brush.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(rising ? 70 : 320)) { EasingFunction = Ease });
        }
    }
    private static readonly IEasingFunction Ease = MakeEase();
    private static IEasingFunction MakeEase() { var ease = new CubicEase { EasingMode = EasingMode.EaseOut }; ease.Freeze(); return ease; }

    private static readonly MeshGeometry3D Disc = MakeDisc();
    private static MeshGeometry3D MakeDisc()
    {
        var mesh = new MeshGeometry3D
        {
            Positions = [new(-1, 0, -1), new(1, 0, -1), new(1, 0, 1), new(-1, 0, 1)],
            TextureCoordinates = [new(0, 0), new(1, 0), new(1, 1), new(0, 1)],
            TriangleIndices = [0, 2, 1, 0, 3, 2],
        };
        mesh.Freeze();
        return mesh;
    }

    private GeometryModel3D HaloOn(int id, double x, double y, double z, double radius, double lean = 0)
    {
        // A small picture: 3D gives a gradient brush a large surface of its own, and there are ten of these.
        _halo[id] = Baked.Texture(Baked.Paint(64, 64, 0, dc => dc.DrawEllipse(Halo(GlowOf(id), 205), null, new(32, 32), 32, 32))).Clone();
        _halo[id].Opacity = 0;
        var place = new Transform3DGroup();
        place.Children.Add(new ScaleTransform3D(radius, 1, radius));
        if (lean != 0) place.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new(0, 0, 1), lean)));
        place.Children.Add(new TranslateTransform3D(x, y, z));
        return new GeometryModel3D(Disc, new EmissiveMaterial(_halo[id])) { Transform = place };
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth, h = ActualHeight;
        if (w < 1 || h < 1) return;
        dc.DrawRectangle(Brushes.Transparent, null, new(0, 0, w, h)); // the whole stage can be dragged
        if (!Backdrop) return;
        dc.PushClip(new RectangleGeometry(new(0, 0, w, h)));
        StageBackdrop.Paint(dc, new(w / 2, h * .53), Math.Min(w * .62, h), _light.Color, Spread);
        dc.Pop();
    }

    // How wide the controller stands at this angle; its shadow follows.
    private double Spread { get; set; } = 1;

    // ---- Motion: only subscribed while something moves, so a still view costs nothing.
    private double _spinX, _spinY, _toYaw, _toPitch;
    private bool _gliding, _moving3D;
    private TimeSpan _frameAt;

    /// <summary>Turns to an angle the short way round; at once when motion is reduced.</summary>
    internal void Turn(double yaw, double pitch)
    {
        if (!Animate) { ViewAngle(yaw, pitch); return; }
        _yaw.Angle = Near(_yaw.Angle, yaw); _orbit.Angle = Near(_orbit.Angle, pitch);
        _toYaw = yaw; _toPitch = pitch; _toZoom = 1;
        _gliding = false;
        Move();
        static double Near(double from, double to) => to + Math.IEEERemainder(from - to, 360);
    }
    private double _toZoom = 1;

    private void Coast(double x, double y)
    {
        if (!Animate || Math.Abs(x) + Math.Abs(y) < 30) return;
        _spinX = Math.Clamp(x, -540, 540); _spinY = Math.Clamp(y, -540, 540);
        _gliding = true;
        Move();
    }

    private void Enter()
    {
        if (!Animate || _yaw.Angle != 0 || _orbit.Angle != 0) return;
        _yaw.Angle = -38; _orbit.Angle = -26; _zoom = 1.28;
        Turn(0, 0);
    }

    private void Move()
    {
        if (_moving3D) return;
        _moving3D = true;
        _frameAt = default;
        CompositionTarget.Rendering += Frame;
    }

    private void Rest()
    {
        if (!_moving3D) return;
        _moving3D = false;
        CompositionTarget.Rendering -= Frame;
    }

    private void Frame(object? sender, EventArgs e)
    {
        var at = ((RenderingEventArgs)e).RenderingTime;
        if (at == _frameAt) return; // raised more than once per frame at times
        var dt = _frameAt == default ? 1 / 60d : Math.Clamp((at - _frameAt).TotalSeconds, 0, .05);
        _frameAt = at;
        if (!IsVisible) { Rest(); return; }
        if (_gliding)
        {
            _yaw.Angle += _spinX * dt; _orbit.Angle += _spinY * dt;
            var drag = Math.Exp(-3.4 * dt);
            _spinX *= drag; _spinY *= drag;
            if (Math.Abs(_spinX) + Math.Abs(_spinY) < 3) Rest();
        }
        else
        {
            var part = 1 - Math.Exp(-5.5 * dt);
            _yaw.Angle += (_toYaw - _yaw.Angle) * part;
            _orbit.Angle += (_toPitch - _orbit.Angle) * part;
            _zoom += (_toZoom - _zoom) * part;
            if (Math.Abs(_toYaw - _yaw.Angle) + Math.Abs(_toPitch - _orbit.Angle) < .05 && Math.Abs(_toZoom - _zoom) < .002)
            { _yaw.Angle = _toYaw; _orbit.Angle = _toPitch; _zoom = _toZoom; Rest(); }
        }
        ResizeCamera();
    }
}
