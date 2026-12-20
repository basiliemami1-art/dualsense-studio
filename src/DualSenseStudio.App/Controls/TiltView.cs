using System.Windows.Controls;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace DualSenseStudio.App.Controls;

/// <summary>Gravity gives pitch and roll only. A shared mesh keeps the preview lightweight.</summary>
public sealed class TiltView : Viewport3D
{
    private readonly AxisAngleRotation3D _roll = new(new(0, 0, 1), 0);
    private readonly AxisAngleRotation3D _pitch = new(new(1, 0, 0), 0);

    private readonly AxisAngleRotation3D _yaw = new(new(0,1,0),0);
    private readonly AxisAngleRotation3D _orbit = new(new(1,0,0),0);
    private readonly TranslateTransform3D[] _moving = new TranslateTransform3D[19];
    private readonly DiffuseMaterial[] _paint = new DiffuseMaterial[19];
    private readonly Brush[] _rest = new Brush[19];
    private readonly SolidColorBrush _light = new(Colors.DeepSkyBlue);
    public Color LightColor => _light.Color;
    public void SetLight(Color color) { if (_light.Color != color) _light.Color = color; }
    private System.Windows.Point _last;
    private double _zoom = 1;
    private readonly AxisAngleRotation3D[] _triggers = [new(new(1,0,0),0),new(new(1,0,0),0)];
    private readonly SolidColorBrush _mute = new(Color.FromRgb(66,69,76));
    public void SetMuted(bool muted)
    {
        var color = muted ? Colors.DarkOrange : Color.FromRgb(66,69,76);
        if (_mute.Color != color) _mute.Color = color;
    }
    private readonly Point3D[] _outline = [
        new(1.8,.31,-1.26), new(1.8,-.48,-1.4), new(2.12,.45,-.51),
        new(2.22,-.55,.9), new(2.1,-.09,1.42), new(1.91,-.52,1.58),
        new(.76,.74,.44),new(.94,-.55,.65),new(.9,.52,-1.24),new(.48,-.51,-1.25)];

    // Freeze geometry once, only when the first visible viewer actually needs it.
    private static class Parts
    {
        internal static readonly MeshGeometry3D Sphere = MakeMesh(1);
        internal static readonly MeshGeometry3D Rounded = MakeMesh(.42);
        internal static readonly MeshGeometry3D[] Wings = [Wing(-1,0),Wing(1,0),Wing(-1,1),Wing(1,1),Wing(-1,2),Wing(1,2)];
        internal static readonly MeshGeometry3D Glass = PadSurface();
        internal static readonly MeshGeometry3D Direction = DirectionKey();
        internal static readonly MeshGeometry3D Button = Revolve([(0,1),(.6,.97),(.87,.9),(.96,.75),(1,.51),(1,-.75),(.84,-1),(0,-1)]);
        internal static readonly MeshGeometry3D Cap = Revolve([(0,1),(.84,1),(.97,.8),(1,.35),(1,-.65),(.88,-1),(0,-1)]);
        internal static readonly MeshGeometry3D Stick = Revolve([(0,.62),(.52,.65),(.66,.69),(.72,.86),(.78,.99),(.89,1),(.97,.83),(1,.51),(.99,-.44),(.91,-.84),(.77,-1),(0,-1)]);
        internal static readonly MeshGeometry3D Mark = MakeMesh(.46,8);
        internal static readonly MeshGeometry3D Dot = MakeMesh(1,6);
        internal static readonly MeshGeometry3D Knurl = Surface(6,192,(row,u) => {
            double r = row is 0 or 6 ? 0 : .95 + (row==3 ? .055 + .012*Math.Cos(96*u) : .02);
            return new(r*Math.Cos(u),row==0 ? .15 : .53-row*.216,r*Math.Sin(u));
        });
    }

    internal void ViewAngle(double yaw, double pitch)
    {
        _yaw.Angle = yaw;
        _orbit.Angle = pitch;
        _zoom = 1;
        ResizeCamera();
    }

    public TiltView()
    {
        Camera = new OrthographicCamera(new(0, 6, 2.4), new(0, -6, -2.4), new(0, 1, 0), 5.9);
        Focusable = true;
        Cursor = Cursors.Hand;
        KeyDown += (_,e) =>
        {
            switch (e.Key)
            {
                case Key.Home: ViewAngle(0,0); break;
                case Key.End: ViewAngle(0,140); break;
                case Key.Left: _yaw.Angle -= 10; break;
                case Key.Right: _yaw.Angle += 10; break;
                case Key.Up: _orbit.Angle -= 10; break;
                case Key.Down: _orbit.Angle += 10; break;
                default: return;
            }
            ResizeCamera();
            e.Handled = true;
        };
        var model = new Model3DGroup();
        var rotations = new Transform3DGroup();
        rotations.Children.Add(new RotateTransform3D(_roll));
        rotations.Children.Add(new RotateTransform3D(_pitch));
        rotations.Children.Add(new RotateTransform3D(_yaw));
        rotations.Children.Add(new RotateTransform3D(_orbit));
        MouseLeftButtonDown += (_, e) =>
        {
            Focus();
            if (e.ClickCount == 2) { ViewAngle(0,0); e.Handled=true; return; }
            _last = e.GetPosition(this); CaptureMouse(); e.Handled = true;
        };
        MouseMove += (_, e) =>
        {
            if (!IsMouseCaptured) return;
            var now = e.GetPosition(this);
            _yaw.Angle += (now.X - _last.X)*.6; _orbit.Angle += (now.Y - _last.Y)*.6;
            _last = now;
            ResizeCamera();
        };
        MouseLeftButtonUp += (_, _) => ReleaseMouseCapture();
        MouseWheel += (_, e) => { _zoom = Math.Clamp(_zoom * Math.Pow(1.12, -e.Delta / 120d), .55, 1.8); ResizeCamera(); e.Handled = true; };
        SizeChanged += (_, _) => ResizeCamera();
        model.Transform = rotations;
        _model = model;
        IsVisibleChanged += (_,_) => { if (IsVisible) Build(); };
    }

    private readonly Model3DGroup _model;
    private void Build()
    {
        if (Children.Count != 0) return;
        var model = _model;
        var mesh = Parts.Sphere;
        var rounded = Parts.Rounded;
        var cap = Parts.Cap;
        var stick = Parts.Stick;
        static Brush Ink(byte r, byte g, byte b) => new SolidColorBrush(Color.FromRgb(r,g,b));
        var shell = Ink(239,240,244);
        var porcelain = Ink(213,216,224);
        var graphite = Ink(24,26,31);
        var rubber = Ink(39,41,46);
        var silver = Ink(156,162,174);
        var mark = Ink(86,89,98);
        var smoked = Ink(66,69,76);
        var seam = Ink(10,12,16);
        var lens = Ink(229,230,234);
        void Part(Brush brush, double x, double y, double z, double w, double h, double d,
            double angle = 0, bool box = false, int id = -1, MeshGeometry3D? shape = null, int follow = -1)
        {
            var t = new Transform3DGroup();
            t.Children.Add(new ScaleTransform3D(w,h,d));
            if (angle != 0) t.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new(0,1,0),angle)));
            t.Children.Add(new TranslateTransform3D(x,y,z));
            var materials = new MaterialGroup();
            var paint = new DiffuseMaterial(brush);
            materials.Children.Add(paint);
            if (brush == _light) materials.Children.Add(new EmissiveMaterial(_light));
            else if (brush != seam && brush != mark)
                materials.Children.Add(brush==lens ? new SpecularMaterial(Ink(108,110,119),74)
                    : new SpecularMaterial(Ink(38,40,45),brush == rubber ? 19 : 40));
            if (id >= 0) { _rest[id]=brush; _paint[id] = paint; t.Children.Add(_moving[id] = new()); }
            if (follow >= 0) t.Children.Add(_moving[follow]);
            int active = id >= 0 ? id : follow;
            if (active is 10 or 11) t.Children.Add(new RotateTransform3D(_triggers[active-10],0,.03,-1.17));
            var part = new GeometryModel3D(shape ?? (box ? rounded : mesh), materials) { Transform = t };
            if (id < 0 && follow < 0 && brush != _light) part.Freeze();
            model.Children.Add(part);
        }
        // Lower case, dark centre fascia and recessed charging socket.
        Part(shell,0,-.185,-.28,1.58,.33,.968,box:true);
        Part(graphite,0,.095,-.286,1.35,.312,.976,box:true);
        Part(graphite,0,-.049,.31,1.156,.272,.405,box:true);
        Part(seam,0,.075,-1.264,.168,.063,.012,box:true);
        Part(silver,0,.075,-1.27,.132,.043,.009,box:true);
        Part(seam,0,.075,-1.28,.119,.033,.008,box:true);
        Part(mark,0,.075,-1.289,.085,.007,.005,box:true);
        Part(seam,0,-.13,.716,.081,.081,.028);
        Part(rubber,0,-.13,.735,.053,.053,.014);
        Part(Brushes.Black,0,-.13,.746,.041,.041,.008);
        // Tapered capacitive plate, thin gasket and luminous side rails.
        Part(_light,0,.379,-.674,.984,.066,.552,shape:Parts.Glass);
        Part(seam,0,.408,-.674,.945,.056,.562,shape:Parts.Glass);
        Part(shell,0,.462,-.674,.927,.064,.545,id:14,shape:Parts.Glass);
        for(int row=0;row<3;row++)
        for(int k=-3+row;k<=3-row;k++)
        {
            double z=-.056+row*.054;
            Part(smoked,k*.072,.408,z,.023,.005,.023,shape:Parts.Dot);
            Part(seam,k*.072,.412,z,.018,.006,.018,shape:Parts.Dot);
        }
        // Raised centre key and inset microphone switch.
        Part(seam,0,.402,.24,.161,.024,.137,id:15,shape:cap);
        void Stroke(double x,double z,double xx,double zz, double thickness=.015)
        {
            double dx=xx-x,dz=zz-z;
            Part(smoked,(x+xx)*.5,.434,(z+zz)*.5,Math.Sqrt(dx*dx+dz*dz)*.5+.009,.01,thickness,
                -Math.Atan2(dz,dx)*180/Math.PI,shape:Parts.Mark,follow:15);
        }
        Stroke(-.024,.145,-.024,.323,.022); Stroke(-.024,.14,.047,.169);
        Stroke(.047,.169,.062,.205); Stroke(.062,.205,.036,.223);
        Stroke(-.055,.222,-.121,.25,.01); Stroke(-.121,.25,-.062,.265,.009);
        Stroke(.016,.26,.084,.24,.01); Stroke(.084,.24,.122,.253,.01); Stroke(.122,.253,.022,.296,.01);
        Part(seam,0,.375,.455,.123,.035,.045,box:true);
        Part(_mute,0,.404,.455,.106,.019,.031,box:true,id:18);
        Part(seam,0,.351,.537,.024,.01,.012);
        // Rear service recess and pinhole.
        Part(porcelain,0,-.516,-.29,.663,.006,.255,box:true);
        Part(mark,-.77,-.51,-.26,.031,.014,.031);
        AddLabel(model,"DualSense",0,-.524,-.245,.616,.116,null,null,true);
        AddLabel(model,"WIRELESS  CONTROLLER",0,-.524,-.389,.642,.064,null,null,true);
        for (int j=0; j<2; j++)
        {
            int sign = 2*j-1;
            Part(shell,0,0,0,1,1,1,shape:Parts.Wings[j]);
            Part(graphite,0,0,0,1,1,1,shape:Parts.Wings[j+2]);
            Part(porcelain,0,0,0,1,1,1,shape:Parts.Wings[j+4]);
            Part(silver,sign*.52,-.131,.718,.035,.035,.012);
            Part(mark,sign*.52,-.131,.724,.024,.024,.01);
            Part(graphite,sign*1.372,.18,-1.156,.356,.157,.188,sign*9,true,12+j);
            Part(rubber,sign*1.366,-.19,-1.164,.318,.305,.229,sign*9,true,10+j);
            Part(graphite,sign*1.345,-.341,-1.278,.286,.181,.132,sign*9,true,follow:10+j);
            AddLabel(model, j==0 ? "L2":"R2", sign*1.35,-.316,-1.426,.205,.116,_moving[10+j],_triggers[j]);
            AddLabel(model, j==0 ? "L1":"R1", sign*1.376,.173,-1.357,.197,.101,_moving[12+j],null);
            double sx=.717*sign;
            Part(graphite,sx,.156,.329,.471,.268,.472);
            Part(rubber,sx,.354,.329,.398,.087,.398,shape:cap);
            Part(smoked,sx,.425,.329,.348,.022,.348,shape:cap);
            Part(seam,sx,.43,.329,.331,.024,.331,shape:cap);
            Part(graphite,sx,.436,.329,.297,.106,.297);
            Part(seam,sx,.55,.329,.172,.071,.172,shape:cap);
            Part(rubber,sx,.63,.329,.274,.094,.274,shape:stick,id:8+j);
            Part(graphite,sx,.655,.329,.274,.093,.274,shape:Parts.Knurl,follow:8+j);
            Part(rubber,sx,.694,.329,.169,.008,.169,shape:cap,follow:8+j);
            Part(mark,sign*1.039,.481,-.878,.067,.031,.132,sign*15,true);
            Part(porcelain,sign*1.039,.511,-.878,.053,.033,.116,sign*15,true,16+j);
            for(int n=-1;n<=1;n++)
                Part(mark,sign*1.005+(j==0?n*.032:0),.477,-1.035+(j==1?n*.021:0),
                    j==1?.042:.006,.009,j==1?.005:.021,j==1?0:n*23,shape:Parts.Mark);
            for (int i = 0; i < 4; i++)
            {
                double a=i*Math.PI/2, cx=1.435*sign+.319*Math.Cos(a), cz=-.415+.319*Math.Sin(a);
                int id=j*4+i;
                if(j==0)
                {
                    cx-=.032*Math.Cos(a); cz-=.032*Math.Sin(a);
                    Part(smoked,cx,.474,cz,.167,.034,.157,-i*90,shape:Parts.Direction);
                    Part(lens,cx,.518,cz,.155,.067,.144,-i*90,id:id,shape:Parts.Direction);
                    for(int side=-1;side<=1;side+=2)
                        Part(mark,cx-.017*Math.Cos(a)-side*.023*Math.Sin(a),.587,cz-.017*Math.Sin(a)+side*.023*Math.Cos(a),
                            .039,.004,.011,-i*90+side*45,shape:Parts.Mark,follow:id);
                    continue;
                }
                Part(smoked,cx,.47,cz,.169,.036,.169,shape:cap);
                Part(silver,cx,.51,cz,.154,.062,.154,id:id,shape:cap);
                Part(lens,cx,.546,cz,.144,.053,.144,shape:Parts.Button,follow:id);
                void Line(double x,double z,double xx,double zz)
                {
                    double dx=xx-x,dz=zz-z;
                    Part(mark,cx+(x+xx)/2,.599,cz+(z+zz)/2,Math.Sqrt(dx*dx+dz*dz)/2+.007,.005,.011,
                        -Math.Atan2(dz,dx)*180/Math.PI,shape:Parts.Mark,follow:id);
                }
                if(i==1) { Line(-.061,-.061,.061,.061); Line(-.061,.061,.061,-.061); }
                else
                {
                    int sides=i==0?20:i==2?4:3;
                    double step=2*Math.PI/sides, radius=i==0?.079:.098;
                    for(int k=0;k<sides;k++)
                    {
                        double b=k*step+(i==2?Math.PI/4:-Math.PI/2);
                        Line(radius*Math.Cos(b),radius*Math.Sin(b),radius*Math.Cos(b+step),radius*Math.Sin(b+step));
                    }
                }
            }
        }
        Children.Add(new ModelVisual3D { Content = new AmbientLight(Color.FromRgb(65,68,77)) });
        Children.Add(new ModelVisual3D { Content = new DirectionalLight(Color.FromRgb(185,182,177),new(.44,-1,.47)) });
        Children.Add(new ModelVisual3D { Content = new DirectionalLight(Color.FromRgb(66,76,95),new(-1,-.3,-.65)) });
        Children.Add(new ModelVisual3D { Content = new DirectionalLight(Color.FromRgb(115,121,132),new(.2,1,-.7)) });
        Children.Add(new ModelVisual3D { Content = model });
    }

    // The shoulder legends move on the same hinges as the physical keys.
    private static void AddLabel(Model3DGroup group,string text,double x,double y,double z,double w,double h,
        TranslateTransform3D? movement, AxisAngleRotation3D? hinge, bool rear=false)
    {
        var lettering = new FormattedText(text,System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,new Typeface("Segoe UI Semibold"),36,rear?Brushes.DimGray:Brushes.LightGray,1);
        var ink = new DrawingGroup();
        using (var dc = ink.Open()) dc.DrawText(lettering,new Point());
        var mesh = new MeshGeometry3D();
        foreach(var (u,v) in new[]{(0,0),(1,0),(1,1),(0,1)})
        {
            mesh.TextureCoordinates.Add(rear ? new(u,v) : new(1-u,1-v));
            mesh.Positions.Add(rear ? new(x+(u-.5)*w,y,z+(.5-v)*h) : new(x+(.5-u)*w,y+(.5-v)*h,z-Math.Sign(x)*(.5-u)*w*.158));
        }
        mesh.TriangleIndices = [0,2,1,0,3,2];
        mesh.Freeze();
        var transform = new Transform3DGroup();
        if (movement!=null) transform.Children.Add(movement);
        if (hinge!=null) transform.Children.Add(new RotateTransform3D(hinge,0,.03,-1.17));
        var brush = new DrawingBrush(ink);
        brush.Freeze();
        group.Children.Add(new GeometryModel3D(mesh,new DiffuseMaterial(brush)) { Transform=transform });
    }

    public void Set(double roll, double pitch)
    {
        if (_roll.Angle == roll && _pitch.Angle == pitch) return;
        _roll.Angle = roll;
        _pitch.Angle = pitch;
        // Allow room for both grips as the controller turns upright.
        ResizeCamera();
    }

    private void ResizeCamera()
    {
        if(ActualHeight < 1 || ActualWidth < 1) return;
        double halfWidth=2.36, halfHeight=1.61;
        var matrix=_model.Transform.Value;
        foreach (var p in _outline)
        for(int side=-1;side<=1;side+=2)
        {
            var point=matrix.Transform(new Point3D(side*p.X,p.Y,p.Z));
            halfWidth=Math.Max(halfWidth,Math.Abs(point.X));
            halfHeight=Math.Max(halfHeight,Math.Abs(.37139*point.Y-.92848*point.Z));
        }
        ((OrthographicCamera)Camera).Width = _zoom * 2.13 * Math.Max(halfWidth,halfHeight*ActualWidth/ActualHeight);
    }

    public void Display(Models.PadState p)
    {
        Build();
        ReadOnlySpan<bool> keys = [p.Right,p.Down,p.Left,p.Up,p.B,p.A,p.X,p.Y,p.LeftThumb,p.RightThumb,
            p.LeftTrigger>.04,p.RightTrigger>.04,p.LeftShoulder,p.RightShoulder,p.Touchpad,p.Guide,p.Back,p.Start,p.Mic];
        for (int i=0;i<keys.Length;i++)
        {
            var brush = keys[i] ? Brushes.Turquoise : _rest[i];
            if (_paint[i].Brush != brush) _paint[i].Brush = brush;
            // Unchanged values are not written: each write boxes a double and walks the property system.
            var travel = keys[i] ? (i>=14 ? -.016 : -.032) : 0;
            if (_moving[i].OffsetY != travel) _moving[i].OffsetY = travel;
        }
        static void Set(TranslateTransform3D t, double x, double z) { if (t.OffsetX != x) t.OffsetX = x; if (t.OffsetZ != z) t.OffsetZ = z; }
        Set(_moving[8], p.LeftX*.15, -p.LeftY*.15);
        Set(_moving[9], p.RightX*.15, -p.RightY*.15);
        if (_triggers[0].Angle != -p.LeftTrigger*25) _triggers[0].Angle = -p.LeftTrigger*25;
        if (_triggers[1].Angle != -p.RightTrigger*25) _triggers[1].Angle = -p.RightTrigger*25;
    }

    // Cross sections from the shoulder to the tapered grip, smoothly interpolated along Z.
    private static MeshGeometry3D Wing(int sign, int layer)
    {
        double[] z=[-1.237,-1.19,-1.05,-.78,-.42,-.08,.24,.63,1.1,1.37,1.51,1.55];
        double[] x=[1.23,1.27,1.292,1.372,1.438,1.496,1.578,1.69,1.79,1.835,1.834,1.81];
        double[] w=[0,.292,.436,.556,.634,.658,.616,.526,.411,.296,.166,0];
        double[] y=[.129,.181,.193,.208,.21,.183,.088,-.043,-.195,-.301,-.37,-.392];
        double[] h=[0,.224,.279,.303,.306,.307,.313,.336,.324,.242,.126,0];
        const int slices=44;
        return Surface((z.Length-1)*4, slices,(i,u)=>{
            int k=Math.Min(z.Length-2,i/4);
            double t=i*.25-k;
            double At(double[] v)
            {
                double a=v[Math.Max(0,k-1)], b=v[k], c=v[k+1], d=v[Math.Min(z.Length-1,k+2)];
                return b+.5*t*((c-a)+t*((2*a-5*b+4*c-d)+t*(3*(b-c)+d-a)));
            }
            double across=Shape(Math.Cos(u),.83);
            double along=At(z), lift=Shape(Math.Sin(u),.49);
            double inner=sign*across;
            double cut=Math.Clamp((along+.2)*1.7,0,1);
            double center=At(x), extent=At(w), height=At(y), depth=At(h);
            // White top shell stops short of the inlaid inner grip. All three mouldings meet at the nose.
            double inset=layer==0 ? 0 : layer==1 ? .16+.17*cut : .115+.22*cut;
            double reach=layer==0 ? 1 : layer==1 ? .91 : .987;
            double offset=layer==0 ? 0 : layer==1 ? .37 : .78;
            double rolloff=.17*Math.Pow(Math.Max(0,inner),3);
            return new(sign*center+extent*(reach*across-sign*inset),
                height+depth*(lift-offset-rolloff),along);
        });
    }

    private static MeshGeometry3D PadSurface() =>
        Surface(16,64,(i,u)=>{
            double v=Math.PI*i/16, y=Shape(Math.Cos(v),.3);
            double z=Shape(Math.Sin(v)*Math.Sin(u),.32);
            double x=Shape(Math.Sin(v)*Math.Cos(u),.32)*(1-.104*(z+1));
            return new(x,y-.46*x*x,z+.085*x*x);
        });

    private static MeshGeometry3D DirectionKey() =>
        Surface(12,32,(i,u)=>{
            double v=Math.PI*i/12, x=Shape(Math.Sin(v)*Math.Cos(u),.42);
            double z=Shape(Math.Sin(v)*Math.Sin(u),.5);
            return new(x-.32,Shape(Math.Cos(v),.44),z*(1+Math.Min(0,x)*.59));
        });

    private static MeshGeometry3D Revolve((double R,double Y)[] profile) =>
        Surface(profile.Length-1,44,(i,u)=>new(profile[i].R*Math.Cos(u),profile[i].Y,profile[i].R*Math.Sin(u)));

    // Collections are filled at their final size before they are attached: no regrowth copies and no
    // change notification per vertex, so building the model leaves little garbage behind.
    private static MeshGeometry3D Surface(int rows,int cols,Func<int,double,Point3D> position)
    {
        var positions=new Point3DCollection((rows+1)*cols);
        var indices=new Int32Collection(Math.Max(0,(2*rows-2)*cols*3));
        for(int i=0;i<=rows;i++)
        for(int j=0;j<cols;j++)
        {
            positions.Add(position(i,j*Math.Tau/cols));
            if(i==0) continue;
            int b=i*cols+j,a=b-cols,d=i*cols+(j+1)%cols,c=d-cols;
            if(i>1) { indices.Add(a);indices.Add(c);indices.Add(b); }
            if(i<rows) { indices.Add(c);indices.Add(d);indices.Add(b); }
        }
        var mesh=new MeshGeometry3D { Positions=positions, TriangleIndices=indices };
        mesh.Freeze();
        return mesh;
    }

    private static double Shape(double x, double power) => Math.CopySign(Math.Pow(Math.Abs(x), power), x);
    private static MeshGeometry3D MakeMesh(double power, int steps=24)
    {
        var count = (steps + 1) * (steps + 1);
        var positions = new Point3DCollection(count);
        var normals = new Vector3DCollection(count);
        var indices = new Int32Collection(steps * steps * 6);
        for (int i = 0; i <= steps; i++)
        for (int j = 0; j <= steps; j++)
        {
            double v = Math.PI * i / steps, u = 2 * Math.PI * j / steps;
            var point = new Point3D(Math.Sin(v) * Math.Cos(u), Math.Cos(v), Math.Sin(v) * Math.Sin(u));
            positions.Add(new(Shape(point.X,power),Shape(point.Y,power),Shape(point.Z,power)));
            normals.Add(new(Shape(point.X,2-power),Shape(point.Y,2-power),Shape(point.Z,2-power)));
            if (i == 0 || j == 0) continue;
            int b = positions.Count - 1, a = b - steps - 1;
            indices.Add(a - 1); indices.Add(a); indices.Add(b);
            indices.Add(a - 1); indices.Add(b); indices.Add(b - 1);
        }
        var mesh = new MeshGeometry3D { Positions = positions, Normals = normals, TriangleIndices = indices };
        mesh.Freeze();
        return mesh;
    }
}
