using System.Numerics;
using System.Runtime.InteropServices;
using static DualSenseStudio.App.Controls.Pad.Direct3D;

namespace DualSenseStudio.App.Controls.Pad;

/// <summary>Draws the controller. One graphics device for all views; everything here belongs to the thread that made it.</summary>
internal sealed unsafe class PadRenderer : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Frame
    {
        internal Matrix4x4 ViewProj, Turned, ToLight;
        internal Vector4 Eye, Bar, Area, Look, HumLeft, HumRight, Right, Up, Back, Toward;
        internal Boxes BoxAt, BoxAcross, BoxHigh;
        internal Lamps At, Colour;
    }
    [System.Runtime.CompilerServices.InlineArray(20)] private struct Lamps { private Vector4 _first; }
    [System.Runtime.CompilerServices.InlineArray(4)] private struct Boxes { private Vector4 _first; }
    // The studio: where each soft box hangs around the camera (right, up, towards it), half its width and height.
    private static readonly (Vector3 At, float Wide, float High)[] SoftBoxes =
        [(new(-.50f, .80f, .62f), .62f, .30f), (new(.42f, .92f, .10f), .55f, .16f), (new(.97f, .10f, .12f), .10f, .85f), (new(-.96f, -.22f, -.02f), .09f, .70f)];
    [StructLayout(LayoutKind.Sequential)] private struct Part { internal Matrix4x4 Placed; internal Vector4 What, Glow; }
    private readonly record struct Drawn(PadModel.Piece Piece, bool Mirrored, Part Part);

    private nint _device, _context;
    internal string Adapter { get; }
    internal bool Software { get; }

    private readonly nint[] _shaders = new nint[8];
    private nint _layout, _vertices, _indices, _frame, _part, _screen, _last, _linear, _compare, _cullBack, _cullFront, _cullNone, _depthOn, _depthOff;
    private nint _edges, _marks, _shadow, _shadowDepth, _shadowSeen;
    private int _shadowSize;
    private readonly List<Drawn> _drawn = new(40);

    internal PadRenderer(bool software)
    {
        (_device, _context, Adapter) = Create(software);
        Software = Adapter == "software";
        try
        {
            var (_, code) = PadModel.Shaders();
            for (var i = 0; i < code.Length; i++) _shaders[i] = MakeShader(_device, code[i], i is 0 or 1 or 3);
            _layout = MakeLayout(_device, code[0]);
            using var model = PadModel.Load();
            fixed (byte* v = model.Vertices) _vertices = MakeBuffer(_device, v, model.Vertices.Length, AsVertices);
            fixed (ushort* i = model.Indices) _indices = MakeBuffer(_device, i, model.Indices.Length * 2, AsIndices);
            _edges = Picture(model.Edges); _marks = Picture(model.Marks);
            _frame = MakeBuffer(_device, null, sizeof(Frame), AsConstants); _part = MakeBuffer(_device, null, sizeof(Part), AsConstants);
            _screen = MakeBuffer(_device, null, 16, AsConstants); _last = MakeBuffer(_device, null, 16, AsConstants);
            _linear = MakeSampler(_device, false); _compare = MakeSampler(_device, true);
            _cullBack = MakeRaster(_device, 3, true); _cullFront = MakeRaster(_device, 2, true); _cullNone = MakeRaster(_device, 1, true);
            _depthOn = MakeDepthState(_device, true); _depthOff = MakeDepthState(_device, false);
            Shadows(1024);
        }
        catch { Dispose(); throw; }
    }

    /// <summary>The shadow map, in another size. The shader measures in parts of it, so nothing else changes.</summary>
    internal void Shadows(int size)
    {
        if (size == _shadowSize) return;
        Release(ref _shadowSeen); Release(ref _shadowDepth); Release(ref _shadow);
        _shadowSize = 0;
        _shadow = MakeTexture(_device, new() { Width = size, Height = size, Format = Depth16, Bind = AsDepth | AsTexture });
        _shadowDepth = ViewDepth(_device, _shadow, false); _shadowSeen = ViewDepthAsTexture(_device, _shadow, false);
        _shadowSize = size;
    }

    private nint Picture(byte* pixels)
    {
        var plan = PadModel.Known;
        var levels = stackalloc Data[PadModel.Mips];
        for (var i = 0; i < PadModel.Mips; i++) levels[i] = new() { Bytes = pixels + PadModel.Before(i), Row = (plan.TextureWidth >> i) * 4 };
        var texture = MakeTexture(_device, new() { Width = plan.TextureWidth, Height = plan.TextureHeight, Mips = PadModel.Mips, Format = Rgba8, Usage = 1, Bind = AsTexture }, levels);
        try { return ViewTexture(_device, texture); } finally { Release(ref texture); }
    }

    private void Write(nint resource, void* bytes) =>
        ((delegate* unmanaged<nint, nint, uint, void*, void*, int, int, void>)Table(_context)[48])(_context, resource, 0, null, bytes, 0, 0);

    // ---- What one view draws into.
    internal sealed class Canvas(int width, int height)
    {
        internal readonly int Width = width, Height = height;
        internal nint Many, ManySeen, Depth, DepthSeen, Few, FewSeen, FewDepth, FewDepthSeen, OutTarget, Out, Read;
        /// <summary>The finished picture, readable by any thread until the next one is drawn.</summary>
        internal byte* Pixels;
        internal int Row;
        // Four samples of 4 + 2 bytes are the biggest thing here, so the picture is drawn in strips that share them.
        internal const int Strips = 3;
        internal readonly int Strip = (height + Strips - 1) / Strips;
        internal readonly nint[] Down = new nint[Levels], DownSeen = new nint[Levels], Rise = new nint[Levels], RiseSeen = new nint[Levels];
        internal const int Levels = 5;
        internal static int Shrunk(int size, int level) => Math.Max(1, size + 3 >> level + 2);

        internal void Make(nint device)
        {
            (Many, ManySeen, Depth, DepthSeen) = Samples(Width, Strip);
            (Few, FewSeen, FewDepth, FewDepthSeen) = Samples(Shrunk(Width, 0), Shrunk(Height, 0));
            for (var i = 0; i < Levels; i++)
            {
                (Down[i], DownSeen[i]) = Both(i);
                if (i < Levels - 1) (Rise[i], RiseSeen[i]) = Both(i);
            }
            Out = MakeTexture(device, new() { Width = Width, Height = Strip, Format = Bgra8, Bind = AsTarget }); OutTarget = ViewTarget(device, Out);
            Read = MakeTexture(device, new() { Width = Width, Height = Height, Format = Bgra8, Usage = 3, Cpu = 0x20000 });
            (nint, nint, nint, nint) Samples(int w, int h)
            {
                nint many = 0, depth = 0;
                try
                {
                    many = MakeTexture(device, new() { Width = w, Height = h, Format = Rg11B10F, Samples = 4, Bind = AsTarget | AsTexture });
                    depth = MakeTexture(device, new() { Width = w, Height = h, Format = Depth16, Samples = 4, Bind = AsDepth | AsTexture });
                    return (ViewTarget(device, many), ViewTexture(device, many), ViewDepth(device, depth, true), ViewDepthAsTexture(device, depth, true));
                }
                finally { Release(ref many); Release(ref depth); }
            }
            (nint, nint) Both(int level)
            {
                var texture = MakeTexture(device, new() { Width = Shrunk(Width, level), Height = Shrunk(Height, level), Format = Rgba16F, Bind = AsTarget | AsTexture });
                try { return (ViewTarget(device, texture), ViewTexture(device, texture)); } finally { Release(ref texture); }
            }
        }
        internal void Drop()
        {
            Release(ref Few); Release(ref FewSeen); Release(ref FewDepth); Release(ref FewDepthSeen);
            Release(ref Many); Release(ref ManySeen); Release(ref Depth); Release(ref DepthSeen); Release(ref OutTarget); Release(ref Out); Release(ref Read);
            foreach (var list in new[] { Down, DownSeen, Rise, RiseSeen }) for (var i = 0; i < Levels; i++) Release(ref list[i]);
        }
    }

    internal Canvas MakeCanvas(int width, int height)
    {
        var canvas = new Canvas(width, height);
        try { canvas.Make(_device); return canvas; }
        catch { canvas.Drop(); throw; }
    }

    /// <summary>Takes the finished picture back before the canvas is drawn on again or dropped.</summary>
    internal void Close(Canvas canvas)
    {
        if (canvas.Pixels == null) return;
        canvas.Pixels = null;
        ((delegate* unmanaged<nint, nint, uint, void>)Table(_context)[15])(_context, canvas.Read, 0);
    }

    internal void Drop(Canvas canvas)
    {
        Close(canvas);
        canvas.Drop();
        // The driver frees what is no longer used only when it gets something to do.
        ((delegate* unmanaged<nint, void>)Table(_context)[111])(_context);
        Trim(_device);
    }

    /// <summary>Draws into the canvas and leaves the picture, premultiplied BGRA, at <see cref="Canvas.Pixels"/>.</summary>
    internal void Draw(Canvas canvas, in PadPose pose, bool detail, bool light)
    {
        Close(canvas);
        Arrange(pose);
        var frame = Set(pose, canvas, detail, light);
        Write(_frame, &frame);

        void** t = Table(_context);
        nint c = _context;
        void Constants(nint a, nint b)
        {
            var both = stackalloc nint[2] { a, b };
            ((delegate* unmanaged<nint, uint, uint, nint*, void>)t[7])(c, 0, 2, both);
            ((delegate* unmanaged<nint, uint, uint, nint*, void>)t[16])(c, 0, 2, both);
        }
        void See(nint a, nint b = 0, nint d = 0, nint e = 0)
        {
            var four = stackalloc nint[4] { a, b, d, e };
            ((delegate* unmanaged<nint, uint, uint, nint*, void>)t[8])(c, 0, 4, four);
        }
        void Shader(int vertex, int pixel)
        {
            ((delegate* unmanaged<nint, nint, nint, uint, void>)t[11])(c, _shaders[vertex], 0, 0);
            ((delegate* unmanaged<nint, nint, nint, uint, void>)t[9])(c, pixel < 0 ? 0 : _shaders[pixel], 0, 0);
        }
        void Into(nint target, nint depth, int width, int height, int top = 0)
        {
            var view = new Viewport { Y = top, Width = width, Height = height, Far = 1 };
            ((delegate* unmanaged<nint, uint, nint*, nint, void>)t[33])(c, target == 0 ? 0u : 1u, &target, depth);
            ((delegate* unmanaged<nint, uint, Viewport*, void>)t[44])(c, 1, &view);
        }
        void Raster(nint state) => ((delegate* unmanaged<nint, nint, void>)t[43])(c, state);
        void Depth(nint state) => ((delegate* unmanaged<nint, nint, uint, void>)t[36])(c, state, 0);
        void All()
        {
            var plan = PadModel.Known;
            var mirrored = false;
            Raster(_cullBack);
            foreach (ref readonly var drawn in CollectionsMarshal.AsSpan(_drawn))
            {
                if (drawn.Mirrored != mirrored) Raster((mirrored = drawn.Mirrored) ? _cullFront : _cullBack);
                var part = drawn.Part;
                Write(_part, &part);
                var (first, count) = plan.Pieces[(int)drawn.Piece];
                ((delegate* unmanaged<nint, uint, uint, int, void>)t[12])(c, (uint)count, (uint)first, 0);
            }
        }

        uint size = 16, zero = 0;
        nint vertices = _vertices;
        ((delegate* unmanaged<nint, uint, uint, nint*, uint*, uint*, void>)t[18])(c, 0, 1, &vertices, &size, &zero);
        ((delegate* unmanaged<nint, nint, int, uint, void>)t[19])(c, _indices, Index16, 0);
        ((delegate* unmanaged<nint, int, void>)t[24])(c, 4);
        var samplers = stackalloc nint[2] { _linear, _compare };
        ((delegate* unmanaged<nint, uint, uint, nint*, void>)t[10])(c, 0, 2, samplers);
        var clear = stackalloc float[4] { 0, 0, 0, 0 };
        void Scene(nint target, nint depth, int width, int height, int top)
        {
            Constants(_frame, _part); Depth(_depthOn);
            ((delegate* unmanaged<nint, nint, void>)t[17])(c, _layout);
            See(0);
            Into(target, depth, width, height, top);
            if (target != 0) ((delegate* unmanaged<nint, nint, float*, void>)t[50])(c, target, clear);
            ((delegate* unmanaged<nint, nint, uint, float, byte, void>)t[53])(c, depth, 1, 1, 0);
            if (target != 0) See(_edges, _marks, _shadowSeen);
            Shader(target == 0 ? 1 : 0, target == 0 ? -1 : 2);
            All();
        }
        void Flat()
        {
            Constants(_screen, _last); Depth(_depthOff); Raster(_cullNone);
            ((delegate* unmanaged<nint, nint, void>)t[17])(c, 0);
        }
        void Pass(int pixel, nint target, int width, int height, Vector4 step, nint a, nint b = 0, nint d = 0, nint e = 0)
        {
            See(0);
            Into(target, 0, width, height);
            See(a, b, d, e);
            Write(_screen, &step);
            Shader(3, pixel);
            ((delegate* unmanaged<nint, uint, uint, void>)t[13])(c, 3, 0);
        }
        int W(int level) => Canvas.Shrunk(canvas.Width, level);
        int H(int level) => Canvas.Shrunk(canvas.Height, level);
        const int last = Canvas.Levels - 1;
        Scene(0, _shadowDepth, _shadowSize, _shadowSize, 0);
        // Glow, from a small picture of its own: what is brighter than white, smaller and smaller, then back up again.
        Scene(canvas.Few, canvas.FewDepth, W(0), H(0), 0);
        Flat();
        Pass(4, canvas.Down[0], W(0), H(0), default, canvas.FewSeen, canvas.FewDepthSeen);
        for (var i = 1; i <= last; i++) Pass(5, canvas.Down[i], W(i), H(i), new(.75f / W(i - 1), .75f / H(i - 1), 0, 0), canvas.DownSeen[i - 1]);
        for (var i = last - 1; i >= 0; i--)
            Pass(6, canvas.Rise[i], W(i), H(i), new(1f / W(i + 1), 1f / H(i + 1), .62f, 0), canvas.DownSeen[i], i == last - 1 ? canvas.DownSeen[last] : canvas.RiseSeen[i + 1]);
        var drop = new Vector4(0, .035f, light ? .40f : .62f, 1.15f);
        Write(_last, &drop);
        var box = stackalloc int[6] { 0, 0, 0, canvas.Width, 0, 1 };
        for (var top = 0; top < canvas.Height; top += canvas.Strip)
        {
            Scene(canvas.Many, canvas.Depth, canvas.Width, canvas.Height, -top);
            Flat();
            Pass(7, canvas.OutTarget, canvas.Width, Math.Min(canvas.Strip, canvas.Height - top), new(1f / W(0), 1f / H(0), top, canvas.Height),
                canvas.ManySeen, canvas.DepthSeen, canvas.RiseSeen[0], canvas.RiseSeen[1]);
            box[4] = Math.Min(canvas.Strip, canvas.Height - top);
            ((delegate* unmanaged<nint, nint, uint, uint, uint, uint, nint, uint, int*, void>)t[46])(c, canvas.Read, 0, 0, (uint)top, 0, canvas.Out, 0, box);
        }
        See(0);
        Into(0, 0, 1, 1);

        Data data;
        Check(((delegate* unmanaged<nint, nint, uint, int, uint, Data*, int>)t[14])(c, canvas.Read, 0, 1, 0, &data), "Map");
        canvas.Pixels = (byte*)data.Bytes;
        canvas.Row = data.Row;
    }

    private static Frame Set(in PadPose pose, Canvas canvas, bool detail, bool light)
    {
        var frame = new Frame { Turned = pose.Turned, Area = PadModel.Known.Area, Bar = new(pose.Light, 1) };
        Vector3 back = -PadPose.Forward, up = PadPose.Up;
        var (distance, middle) = pose.Frame(canvas.Width, canvas.Height);
        var target = PadPose.Target + up * middle;
        var eye = target + back * distance;
        float near = Math.Max(.4f, distance - 3.4f), wide = 2 * near * MathF.Tan(PadPose.FieldOfView * MathF.PI / 360);
        frame.ViewProj = Matrix4x4.CreateLookAt(eye, target, up) * Matrix4x4.CreatePerspective(wide, wide * canvas.Height / canvas.Width, near, distance + 3.4f);
        for (var i = 0; i < SoftBoxes.Length; i++)
        {
            var (hangs, w, h) = SoftBoxes[i];
            var at = Vector3.Normalize(hangs.X * Vector3.UnitX + hangs.Y * up + hangs.Z * back);
            var across = Vector3.Normalize(Vector3.Cross(at, up));
            (frame.BoxAt[i], frame.BoxAcross[i], frame.BoxHigh[i]) = (new(at, 0), new(across, w), new(Vector3.Cross(at, across), h));
        }
        var key = frame.BoxAt[0].AsVector3();
        frame.Toward = frame.BoxAt[0];
        frame.ToLight = Matrix4x4.CreateLookAt(PadPose.Target + key * 6, PadPose.Target, up) * Matrix4x4.CreateOrthographic(5.6f, 5.6f, 2.6f, 9.4f);
        frame.Eye = new(eye, light ? 1 : 0);
        frame.HumLeft = new(pose.Hum.X, pose.Phase.X, -1.74f, .74f);
        frame.HumRight = new(pose.Hum.Y, pose.Phase.Y, 1.74f, .74f);
        (frame.Right, frame.Up, frame.Back) = (Vector4.UnitX, new(up, 0), new(back, 0));
        var lamps = 0;
        for (var i = 0; i < PerKey.Count; i++)
        {
            var glow = pose.Glow[i];
            if (glow < .004f) continue;
            var (at, reach, strength) = Lamp(i);
            frame.At[lamps] = new(at, reach);
            frame.Colour[lamps++] = new(PadPose.Colours[i], glow * strength);
        }
        frame.Colour[19] = new(PadPose.Colours[PerKey.Home], pose.Glow[PerKey.Home] * 3);
        frame.Look = new(lamps, 0, pose.Muted, detail ? 1 : 0);
        return frame;
    }

    private static (Vector3 At, float Reach, float Strength) Lamp(int id)
    {
        var plan = PadModel.Known;
        var side = id % 2 == 0 ? -1 : 1;
        return id switch
        {
            < 4 => (Vector3.Transform(new(0, 0, -.255f), Sit(plan.Seats[id])), .30f, 1.5f),
            < 8 => (plan.Seats[id].At, .30f, 1.5f),
            PerKey.LeftStick or PerKey.RightStick => (plan.Stick with { X = side * plan.Stick.X, Y = plan.Stick.Y + .02f }, .42f, 1.1f),
            PerKey.LeftTrigger or PerKey.RightTrigger => (new(side * 1.38f, -.05f, -1.32f), .34f, 1.2f),
            PerKey.LeftBumper or PerKey.RightBumper => (new(side * 1.39f, .12f, -1.2f), .30f, 1.2f),
            PerKey.Touch => (new(0, .36f, -.70f), .75f, .7f),
            PerKey.Home => (new(0, .39f, .107f), .26f, 1.2f),
            PerKey.Create or PerKey.Options => (plan.Seats[id - 8].At, .20f, 1.1f),
            _ => (plan.Seats[10].At, .20f, 1.1f),
        };
    }

    private static Matrix4x4 Sit(in PadModel.Seat seat, float down = 0)
    {
        var up = seat.Up;
        var right = Vector3.Normalize(new Vector3(1, 0, 0) - up * up.X);
        var back = Vector3.Cross(right, up);
        var lean = new Matrix4x4(right.X, right.Y, right.Z, 0, up.X, up.Y, up.Z, 0, back.X, back.Y, back.Z, 0, 0, 0, 0, 1);
        return Matrix4x4.CreateRotationY(seat.Turn) * lean * Matrix4x4.CreateTranslation(seat.At - up * down);
    }

    private void Arrange(in PadPose pose)
    {
        var plan = PadModel.Known;
        _drawn.Clear();
        const float d = MathF.PI / 180;
        void Add(PadModel.Piece piece, Matrix4x4 placed, float kind, float symbol = 0, int id = -1, float glow = 0, float sky = 1, bool mirrored = false) =>
            _drawn.Add(new(piece, mirrored, new() { Placed = placed, What = new(kind, symbol, glow, sky), Glow = id < 0 ? default : new(PadPose.Colours[id], 0) }));

        // Nearest to the camera first: what is hidden is never shaded.
        for (var side = 0; side < 2; side++)
        {
            float sign = side * 2 - 1;
            var tilt = side == 0 ? pose.Left : pose.Right;
            var length = tilt.Length();
            if (length > 1) tilt /= length;
            var at = Matrix4x4.CreateTranslation(plan.Stick with { X = sign * plan.Stick.X });
            var pivot = Matrix4x4.CreateTranslation(0, .30f - .022f * pose.Press[8 + side], 0) * Matrix4x4.CreateRotationX(-tilt.Y * 17 * d) * Matrix4x4.CreateRotationZ(-tilt.X * 17 * d)
                * Matrix4x4.CreateTranslation(0, -.30f, 0) * at;
            Add(PadModel.Piece.Cap, pivot, 4, 0, 8 + side, pose.Glow[8 + side]);
            Add(PadModel.Piece.Ball, pivot, 6);
            Add(PadModel.Piece.Well, at, 5);
        }
        for (var i = 0; i < 4; i++) Add(PadModel.Piece.Arrow, Sit(plan.Seats[i], .030f * pose.Press[i]), 3, 5, i, pose.Glow[i]);
        for (var i = 4; i < 8; i++) Add(PadModel.Piece.Round, Sit(plan.Seats[i], .034f * pose.Press[i]), 2, i - 3, i, pose.Glow[i]);
        for (var i = 8; i < 10; i++) Add(PadModel.Piece.Pill, Sit(plan.Seats[i], .014f * pose.Press[i + 8]), 2, 0, i + 8, pose.Glow[i + 8]);
        Add(PadModel.Piece.Mute, Sit(plan.Seats[10], .010f * pose.Press[18]), 7, 0, 18, pose.Glow[18]);
        Add(PadModel.Piece.Touch, Matrix4x4.CreateTranslation(0, -.014f * pose.Press[14], 0), 1, 0, 14, pose.Glow[14]);
        Add(PadModel.Piece.Body, Matrix4x4.Identity, 0);
        for (var side = 0; side < 2; side++)
        {
            float sign = side * 2 - 1, pull = side == 0 ? pose.LeftPull : pose.RightPull;
            var mirror = Matrix4x4.CreateScale(sign, 1, 1);
            var bumper = Matrix4x4.CreateRotationY(-10 * d) * Matrix4x4.CreateTranslation(1.395f, .06f - .018f * pose.Press[12 + side], -1.265f + .012f * pose.Press[12 + side]);
            Add(PadModel.Piece.Bumper, bumper * mirror, 8, 0, 12 + side, pose.Glow[12 + side], mirrored: side == 0);
            var trigger = Matrix4x4.CreateRotationX(-19 * d * pull) * Matrix4x4.CreateRotationY(-10 * d) * Matrix4x4.CreateTranslation(1.375f, -.14f, -1.13f);
            Add(PadModel.Piece.Trigger, trigger * mirror, 9, 0, 10 + side, pose.Glow[10 + side], mirrored: side == 0);
        }
    }

    public void Dispose()
    {
        for (var i = 0; i < _shaders.Length; i++) Release(ref _shaders[i]);
        foreach (ref var o in new Span<nint>([.. new[] { _layout, _vertices, _indices, _frame, _part, _screen, _last, _linear, _compare, _cullBack, _cullFront, _cullNone,
            _depthOn, _depthOff, _edges, _marks, _shadow, _shadowDepth, _shadowSeen }])) Release(ref o);
        if (_context != 0)
        {
            ((delegate* unmanaged<nint, void>)Table(_context)[110])(_context); // ClearState
            ((delegate* unmanaged<nint, void>)Table(_context)[111])(_context); // Flush
            Trim(_device);
        }
        Release(ref _context); Release(ref _device);
    }
}
