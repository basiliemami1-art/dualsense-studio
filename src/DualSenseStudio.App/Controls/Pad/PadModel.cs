using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;

namespace DualSenseStudio.App.Controls.Pad;

/// <summary>The controller as scripts/build-pad-model.py wrote it: shape, textures, and where its keys sit.</summary>
internal sealed unsafe class PadModel : IDisposable
{
    internal enum Piece { Body, Touch, Arrow, Round, Pill, Mute, Well, Ball, Cap, Bumper, Trigger }
    internal readonly record struct Seat(Vector3 At, Vector3 Up, float Turn);

    /// <summary>What can be known without unpacking the shape: read once, a few hundred bytes.</summary>
    internal sealed class Plan
    {
        internal int Vertices, Indices, TextureWidth, TextureHeight;
        internal Vector4 Area;
        internal Vector3 Stick;
        /// <summary>Right, down, left, up; circle, cross, square, triangle; Create, Options; mute.</summary>
        internal readonly Seat[] Seats = new Seat[11];
        /// <summary>The outermost points of the right half; the camera keeps them in the picture.</summary>
        internal readonly Vector3[] Hull = new Vector3[20];
        internal readonly (int First, int Count)[] Pieces = new (int, int)[11];
    }

    private static readonly Lazy<Plan> _plan = new(() => { using var file = Open("pad.model"); return Read(file); });
    internal static Plan Known => _plan.Value;

    // One block outside the garbage collector's reach: 8 MB that are needed for a few milliseconds.
    private byte* _all;
    private int _indices, _edges, _marks;
    internal const int Mips = 5;
    internal ReadOnlySpan<byte> Vertices => new(_all, Known.Vertices * 16);
    internal ReadOnlySpan<ushort> Indices => new(_all + _indices, Known.Indices);
    internal byte* Edges => _all + _edges;
    internal byte* Marks => _all + _marks;
    public void Dispose() { NativeMemory.Free(_all); _all = null; }

    /// <summary>Bytes of a texture down to the level before <paramref name="mip"/>.</summary>
    internal static int Before(int mip)
    {
        var bytes = 0;
        for (var i = 0; i < mip; i++) bytes += (Known.TextureWidth >> i) * (Known.TextureHeight >> i) * 4;
        return bytes;
    }

    internal static PadModel Load()
    {
        using var file = Open("pad.model");
        var plan = Read(file);
        var model = new PadModel { _indices = plan.Vertices * 16 };
        model._edges = model._indices + plan.Indices * 2 + 15 & ~15;
        model._marks = model._edges + Before(Mips);
        model._all = (byte*)NativeMemory.Alloc((nuint)(model._marks + Before(Mips)));
        try
        {
            var steps = new byte[Math.Max(plan.Vertices, 4096)];
            // Each byte plane holds differences; adding them up gives the bytes back.
            void Planes(byte* to, int rows, int row, int size)
            {
                for (var p = 0; p < size; p++)
                    for (var y = 0; y < rows; y++)
                    {
                        file.ReadExactly(steps, 0, row);
                        byte sum = 0;
                        var o = to + (y * (long)row * size + p);
                        for (var i = 0; i < row; i++, o += size) *o = sum += steps[i];
                    }
            }
            Planes(model._all, 1, plan.Vertices, 16);
            var index = (ushort*)(model._all + model._indices);
            for (var high = 0; high < 2; high++)
                for (int i = 0, some; i < plan.Indices; i += some)
                {
                    some = Math.Min(steps.Length, plan.Indices - i);
                    file.ReadExactly(steps, 0, some);
                    for (var k = 0; k < some; k++) index[i + k] = (ushort)(high == 0 ? steps[k] : index[i + k] | steps[k] << 8);
                }
            for (var i = 1; i < plan.Indices; i++) index[i] += index[i - 1];
            foreach (var texture in stackalloc nint[] { (nint)model.Edges, (nint)model.Marks })
            {
                Planes((byte*)texture, plan.TextureHeight, plan.TextureWidth, 4);
                // Distances average well, so smaller copies keep a small picture calm.
                for (var mip = 1; mip < Mips; mip++)
                {
                    byte* from = (byte*)texture + Before(mip - 1), into = (byte*)texture + Before(mip);
                    int wide = (plan.TextureWidth >> mip - 1) * 4, w = plan.TextureWidth >> mip, h = plan.TextureHeight >> mip;
                    for (var y = 0; y < h; y++)
                        for (var x = 0; x < w * 4; x++)
                        {
                            var a = from + 2 * y * wide + (x & ~3) * 2 + (x & 3);
                            *into++ = (byte)(a[0] + a[4] + a[wide] + a[wide + 4] + 2 >> 2);
                        }
                }
            }
            return model;
        }
        catch { model.Dispose(); throw; }
    }

    private static Plan Read(Stream file)
    {
        using var data = new BinaryReader(file, System.Text.Encoding.ASCII, leaveOpen: true);
        if (data.ReadUInt32() != 0x31444150) throw new InvalidDataException("pad.model");
        Vector3 Point() => new(data.ReadSingle(), data.ReadSingle(), data.ReadSingle());
        var plan = new Plan { Vertices = data.ReadInt32(), Indices = data.ReadInt32() };
        if (data.ReadInt32() != plan.Pieces.Length) throw new InvalidDataException("pad.model");
        (plan.TextureWidth, plan.TextureHeight) = (data.ReadInt32(), data.ReadInt32());
        float x0 = data.ReadSingle(), z0 = data.ReadSingle(), x1 = data.ReadSingle(), z1 = data.ReadSingle();
        plan.Area = new(x0, z0, 1 / (x1 - x0), 1 / (z1 - z0));
        plan.Stick = Point();
        for (var i = 0; i < plan.Seats.Length; i++) plan.Seats[i] = new(Point(), Point(), data.ReadSingle());
        for (var i = 0; i < plan.Hull.Length; i++) plan.Hull[i] = Point();
        for (var i = 0; i < plan.Pieces.Length; i++) plan.Pieces[i] = (data.ReadInt32(), data.ReadInt32());
        return plan;
    }

    private static DeflateStream Open(string name) => new(typeof(PadModel).Assembly.GetManifestResourceStream("DualSenseStudio.App.Assets." + name)
        ?? throw new FileNotFoundException(name), CompressionMode.Decompress);

    /// <summary>The hash of the source the compiled shaders belong to, then one block of code per entry point.</summary>
    internal static (byte[] Source, byte[][] Code) Shaders()
    {
        using var data = new BinaryReader(Open("pad.shaders"));
        var source = data.ReadBytes(32);
        var code = new byte[8][];
        for (var i = 0; i < code.Length; i++) code[i] = data.ReadBytes(data.ReadInt32());
        return (source, code);
    }
}
