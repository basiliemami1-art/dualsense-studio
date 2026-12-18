using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace GenericPad.App.Controls;

/// <summary>Gravity gives pitch and roll only. A shared mesh keeps the preview lightweight.</summary>
public sealed class TiltView : Viewport3D
{
    private readonly AxisAngleRotation3D _roll = new(new(0, 0, 1), 0);
    private readonly AxisAngleRotation3D _pitch = new(new(1, 0, 0), 0);

    private readonly AxisAngleRotation3D _yaw = new(new(0,1,0),0);
    private readonly AxisAngleRotation3D _orbit = new(new(1,0,0),0);
    private readonly TranslateTransform3D[] _moving = new TranslateTransform3D[16];
    private readonly DiffuseMaterial[] _paint = new DiffuseMaterial[16];
    private System.Windows.Point _last;
    private double _zoom = 1;
    public TiltView()
    {
        Camera = new OrthographicCamera(new(0, 5, 3), new(0, -5, -3), new(0, 1, 0), 5.9);
        var model = new Model3DGroup();
        var rotations = new Transform3DGroup();
        rotations.Children.Add(new RotateTransform3D(_roll));
        rotations.Children.Add(new RotateTransform3D(_pitch));
        rotations.Children.Add(new RotateTransform3D(_yaw));
        rotations.Children.Add(new RotateTransform3D(_orbit));
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { _yaw.Angle = _orbit.Angle = 0; _zoom = 1; ResizeCamera(); return; }
            _last = e.GetPosition(this); CaptureMouse(); e.Handled = true;
        };
        MouseMove += (_, e) =>
        {
            if (!IsMouseCaptured) return;
            var now = e.GetPosition(this);
            _yaw.Angle += (now.X - _last.X)*.6; _orbit.Angle += (now.Y - _last.Y)*.6;
            _last = now;
        };
        MouseLeftButtonUp += (_, _) => ReleaseMouseCapture();
        MouseWheel += (_, e) => { _zoom = Math.Clamp(_zoom * Math.Pow(1.12, -e.Delta / 120d), .55, 1.8); ResizeCamera(); e.Handled = true; };
        SizeChanged += (_, _) => ResizeCamera();
        model.Transform = rotations;
        var mesh = MakeMesh(1);
        var rounded = MakeMesh(.46);
        var shell = new SolidColorBrush(Color.FromRgb(203,215,239));
        var graphite = new SolidColorBrush(Color.FromRgb(29,38,58));
        void Part(Brush brush, double x, double y, double z, double w, double h, double d,
            double angle = 0, bool box = false, int id = -1)
        {
            var t = new Transform3DGroup();
            t.Children.Add(new ScaleTransform3D(w,h,d));
            t.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new(0,1,0),angle)));
            t.Children.Add(new TranslateTransform3D(x,y,z));
            var materials = new MaterialGroup();
            var paint = new DiffuseMaterial(brush);
            materials.Children.Add(paint);
            materials.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromRgb(55,62,78)),32));
            if (id >= 0) { _paint[id] = paint; t.Children.Add(_moving[id] = new()); }
            var part = new GeometryModel3D(box ? rounded : mesh, materials) { Transform = t };
            if (id < 0) part.Freeze();
            model.Children.Add(part);
        }
        Part(graphite,0,0,-.2,1.81,.38,.86,box:true);
        Part(Brushes.DeepSkyBlue,0,.34,-.55,.91,.1,.52,box:true);
        Part(shell,0,.41,-.57,.84,.09,.49,box:true,id:14);
        Part(graphite,0,.4,.18,.145,.06,.14,id:15);
        Part(Brushes.DarkOrange,0,.39,.45,.09,.025,.027,box:true);
        for (int j=0; j<2; j++)
        {
            int sign = 2*j-1;
            Part(graphite,1.58*sign,-.14,.23,.57,.39,1.32,sign*18,true);
            Part(shell,1.65*sign,.03,.19,.55,.4,1.33,sign*18,true);
            Part(shell,1.36*sign,.18,-.32,.73,.32,.79,sign*8,true);
            Part(graphite,1.38*sign,.11,-1.13,.43,.18,.17,sign*8,true,12+j);
            Part(Brushes.SlateGray,1.42*sign,-.22,-1.14,.37,.25,.23,sign*8,true,10+j);
            Part(graphite,.63*sign,.32,.36,.39,.16,.39);
            Part(Brushes.SlateGray,.63*sign,.43,.36,.3,.12,.3);
            Part(graphite,.63*sign,.56,.36,.235,.1,.235,id:8+j);
            Part(graphite,sign*.98,.47,-.73,.035,.035,.11,sign*14,true);
            for (int i = 0; i < 4; i++)
                Part(graphite, sign*1.43+.274*Math.Cos(i*Math.PI/2),.51,
                    -.38+.274*Math.Sin(i*Math.PI/2), .126,.08,.126,box:j==0,id:j*4+i);
        }
        Children.Add(new ModelVisual3D { Content = new AmbientLight(Color.FromRgb(88, 105, 145)) });
        Children.Add(new ModelVisual3D { Content = new DirectionalLight(Colors.White, new(.5, -1, .3)) });
        Children.Add(new ModelVisual3D { Content = model });
    }

    public void Set(double roll, double pitch)
    {
        if (_roll.Angle == roll && _pitch.Angle == pitch) return;
        _roll.Angle = roll;
        _pitch.Angle = pitch;
        // Allow room for both grips as the controller turns upright.
        ResizeCamera();
    }

    private void ResizeCamera() => ((OrthographicCamera)Camera).Width = _zoom * Math.Max(5.2,
        (3.35 + 1.8 * Math.Abs(Math.Sin(_roll.Angle * Math.PI / 180))) * ActualWidth / Math.Max(1, ActualHeight));

    public void Display(Models.PadState p)
    {
        ReadOnlySpan<bool> keys = [p.Right,p.Down,p.Left,p.Up,p.B,p.A,p.X,p.Y,p.LeftThumb,p.RightThumb,
            p.LeftTrigger>.04,p.RightTrigger>.04,p.LeftShoulder,p.RightShoulder,p.Touchpad,p.Guide];
        for (int i=0;i<keys.Length;i++)
        {
            _paint[i].Brush = keys[i] ? Brushes.Turquoise : i==14 ? Brushes.LightSteelBlue : i is 10 or 11 ? Brushes.SlateGray : Brushes.MidnightBlue;
            _moving[i].OffsetY = keys[i] ? -.055 : 0;
        }
        _moving[8].OffsetX = p.LeftX*.15; _moving[8].OffsetZ = -p.LeftY*.15;
        _moving[9].OffsetX = p.RightX*.15; _moving[9].OffsetZ = -p.RightY*.15;
        _moving[10].OffsetZ = p.LeftTrigger*.26; _moving[11].OffsetZ = p.RightTrigger*.26;
    }

    private static MeshGeometry3D MakeMesh(double power)
    {
        var mesh = new MeshGeometry3D();
        const int steps = 28;
        static double Shape(double x, double power) => Math.CopySign(Math.Pow(Math.Abs(x), power), x);
        for (int i = 0; i <= steps; i++)
        for (int j = 0; j <= steps; j++)
        {
            double v = Math.PI * i / steps, u = 2 * Math.PI * j / steps;
            var point = new Point3D(Math.Sin(v) * Math.Cos(u), Math.Cos(v), Math.Sin(v) * Math.Sin(u));
            mesh.Positions.Add(new(Shape(point.X,power),Shape(point.Y,power),Shape(point.Z,power)));
            mesh.Normals.Add(new(Shape(point.X,2-power),Shape(point.Y,2-power),Shape(point.Z,2-power)));
            if (i == 0 || j == 0) continue;
            int b = mesh.Positions.Count - 1, a = b - steps - 1;
            foreach (var index in new[] { a - 1, a, b, a - 1, b, b - 1 }) mesh.TriangleIndices.Add(index);
        }
        mesh.Freeze();
        return mesh;
    }
}
