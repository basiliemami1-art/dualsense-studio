using System.Runtime.InteropServices;

namespace DualSenseStudio.App.Controls.Pad;

/// <summary>The few Direct3D 11 calls the controller's picture needs, straight on the COM tables: no package, no wrappers.</summary>
internal static unsafe partial class Direct3D
{
    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDevice(nint adapter, int driver, nint software, uint flags, int* levels, uint count, uint sdk, nint* device, int* level, nint* context);
    [LibraryImport("dxgi.dll")]
    private static partial int CreateDXGIFactory1(Guid* id, nint* factory);

    internal sealed class Failure(string call, int code) : Exception($"{call}: 0x{code:X8}")
    {
        /// <summary>The graphics driver was updated or reset, or the display adapter went away.</summary>
        internal bool Lost => code is unchecked((int)0x887A0005) or unchecked((int)0x887A0006) or unchecked((int)0x887A0007) or unchecked((int)0x887A0020);
    }

    /// <summary>One thread calls, and the driver starts no pool of its own: a dozen idle threads less.</summary>
    private const uint Alone = 1 | 8;

    internal static void Check(int result, string call) { if (result < 0) throw new Failure(call, result); }
    internal static void** Table(nint o) => *(void***)o;
    internal static void Release(ref nint o)
    {
        if (o != 0) ((delegate* unmanaged<nint, uint>)Table(o)[2])(o);
        o = 0;
    }

    /// <summary>The graphics chip that uses the least power, so the one a game runs on is left alone; software if there is none.</summary>
    internal static (nint Device, nint Context, string Name) Create(bool software)
    {
        nint device = 0, context = 0;
        int level, wanted = 0xb000; // feature level 11.0
        if (!software)
        {
            nint factory = 0, adapter = 0;
            var about = stackalloc byte[312];
            try
            {
                var id = new Guid("c1b6694f-ff09-44a9-b03c-77900a0a1d17"); // IDXGIFactory6
                var adapterId = new Guid("29038f61-3839-4626-91fd-086879011a05"); // IDXGIAdapter1
                if (CreateDXGIFactory1(&id, &factory) >= 0)
                    for (var i = 0u; ((delegate* unmanaged<nint, uint, int, Guid*, nint*, int>)Table(factory)[29])(factory, i, 1, &adapterId, &adapter) >= 0; i++)
                    {
                        ((delegate* unmanaged<nint, byte*, int>)Table(adapter)[10])(adapter, about); // GetDesc1
                        var name = new string((char*)about);
                        var made = (*(uint*)(about + 304) & 2) == 0 && D3D11CreateDevice(adapter, 0, 0, Alone, &wanted, 1, 7, &device, &level, &context) >= 0;
                        Release(ref adapter);
                        if (made) return (device, context, name);
                    }
                if (D3D11CreateDevice(0, 1, 0, Alone, &wanted, 1, 7, &device, &level, &context) >= 0) return (device, context, "default");
            }
            finally { Release(ref adapter); Release(ref factory); }
        }
        Check(D3D11CreateDevice(0, 5, 0, software ? 1u : Alone, &wanted, 1, 7, &device, &level, &context), "D3D11CreateDevice");
        return (device, context, "software");
    }

    // Formats and flags as the headers number them.
    internal const int Rgba16F = 10, Rg11B10F = 26, Rgba8 = 28, Bgra8 = 87, Depth16 = 53, D16 = 55, R16 = 56, Index16 = 57;
    internal const int AsVertices = 1, AsIndices = 2, AsConstants = 4, AsTexture = 8, AsTarget = 32, AsDepth = 64;

    [StructLayout(LayoutKind.Sequential)] internal struct Texture2D { internal int Width, Height, Mips, Layers, Format, Samples, Quality, Usage, Bind, Cpu, Misc; }
    [StructLayout(LayoutKind.Sequential)] internal struct Data { internal void* Bytes; internal int Row, Slice; }
    [StructLayout(LayoutKind.Sequential)] private struct Buffer { internal int Size, Usage, Bind, Cpu, Misc, Stride; }
    [StructLayout(LayoutKind.Sequential)] internal struct Viewport { internal float X, Y, Width, Height, Near, Far; }
    [StructLayout(LayoutKind.Sequential)] private struct Element { internal byte* Name; internal int Index, Format, Slot, Offset, Class, Step; }
    [StructLayout(LayoutKind.Sequential)] private struct Sampler { internal int Filter, U, V, W; internal float Bias; internal int Anisotropy, Compare; internal float R, G, B, A, Min, Max; }
    [StructLayout(LayoutKind.Sequential)] private struct Raster { internal int Fill, Cull, CounterClockwise, Bias; internal float BiasClamp, SlopeBias; internal int Clip, Scissor, Multisample, Lines; }
    [StructLayout(LayoutKind.Sequential)] private struct DepthState { internal int On, Write, Compare; internal fixed int Stencil[11]; }

    /// <summary>Asks the driver to give back what it keeps for later.</summary>
    internal static void Trim(nint device)
    {
        nint dxgi = 0;
        var id = new Guid("6007896c-3244-4afd-bf18-a6d3beda5023"); // IDXGIDevice3
        if (device == 0 || ((delegate* unmanaged<nint, Guid*, nint*, int>)Table(device)[0])(device, &id, &dxgi) < 0) return;
        ((delegate* unmanaged<nint, void>)Table(dxgi)[17])(dxgi);
        Release(ref dxgi);
    }

    internal static nint MakeBuffer(nint device, void* bytes, int size, int bind)
    {
        // Usage 1: never changes. Constants are written each frame with UpdateSubresource.
        var about = new Buffer { Size = size, Bind = bind, Usage = bytes != null ? 1 : 0 };
        var data = new Data { Bytes = bytes };
        nint o;
        Check(((delegate* unmanaged<nint, Buffer*, Data*, nint*, int>)Table(device)[3])(device, &about, bytes != null ? &data : null, &o), "CreateBuffer");
        return o;
    }
    internal static nint MakeTexture(nint device, Texture2D about, Data* data = null)
    {
        nint o;
        if (about.Mips == 0) about.Mips = 1;
        if (about.Layers == 0) about.Layers = 1;
        if (about.Samples == 0) about.Samples = 1;
        Check(((delegate* unmanaged<nint, Texture2D*, Data*, nint*, int>)Table(device)[5])(device, &about, data, &o), "CreateTexture2D");
        return o;
    }
    private static nint MakeView(nint device, int slot, nint texture, void* about, string call)
    {
        nint o;
        Check(((delegate* unmanaged<nint, nint, void*, nint*, int>)Table(device)[slot])(device, texture, about, &o), call);
        return o;
    }
    internal static nint ViewTexture(nint device, nint texture) => MakeView(device, 7, texture, null, "CreateShaderResourceView");
    internal static nint ViewDepthAsTexture(nint device, nint texture, bool samples) { var about = stackalloc int[6] { R16, samples ? 6 : 4, 0, samples ? 0 : 1, 0, 0 }; return MakeView(device, 7, texture, about, "CreateShaderResourceView"); }
    internal static nint ViewTarget(nint device, nint texture) => MakeView(device, 9, texture, null, "CreateRenderTargetView");
    internal static nint ViewDepth(nint device, nint texture, bool samples) { var about = stackalloc int[6] { D16, samples ? 5 : 3, 0, 0, 0, 0 }; return MakeView(device, 10, texture, about, "CreateDepthStencilView"); }

    internal static nint MakeShader(nint device, byte[] code, bool vertex)
    {
        nint o;
        fixed (byte* p = code)
            Check(((delegate* unmanaged<nint, byte*, nint, nint, nint*, int>)Table(device)[vertex ? 12 : 15])(device, p, code.Length, 0, &o), "CreateShader");
        return o;
    }
    internal static nint MakeLayout(nint device, byte[] code)
    {
        nint o;
        fixed (byte* at = "POSITION\0"u8, normal = "NORMAL\0"u8, p = code)
        {
            var parts = stackalloc Element[2];
            parts[0] = new() { Name = at, Format = 6 };                 // three floats
            parts[1] = new() { Name = normal, Format = 31, Offset = 12 }; // four signed bytes
            Check(((delegate* unmanaged<nint, Element*, uint, byte*, nint, nint*, int>)Table(device)[11])(device, parts, 2, p, code.Length, &o), "CreateInputLayout");
        }
        return o;
    }
    internal static nint MakeSampler(nint device, bool compare)
    {
        nint o;
        var about = new Sampler { Filter = compare ? 0x94 : 0x15, U = 3, V = 3, W = 3, Anisotropy = 1, Compare = 4, R = 1, G = 1, B = 1, A = 1, Max = float.MaxValue };
        Check(((delegate* unmanaged<nint, Sampler*, nint*, int>)Table(device)[23])(device, &about, &o), "CreateSamplerState");
        return o;
    }
    internal static nint MakeRaster(nint device, int cull, bool counterClockwise)
    {
        nint o;
        var about = new Raster { Fill = 3, Cull = cull, CounterClockwise = counterClockwise ? 1 : 0, Clip = 1, Multisample = 1 };
        Check(((delegate* unmanaged<nint, Raster*, nint*, int>)Table(device)[22])(device, &about, &o), "CreateRasterizerState");
        return o;
    }
    internal static nint MakeDepthState(nint device, bool on)
    {
        nint o;
        var about = new DepthState { On = on ? 1 : 0, Write = on ? 1 : 0, Compare = 4 };
        for (var i = 0; i < 2; i++) { about.Stencil[3 + i * 4] = 1; about.Stencil[4 + i * 4] = 1; about.Stencil[5 + i * 4] = 1; about.Stencil[6 + i * 4] = 8; }
        Check(((delegate* unmanaged<nint, DepthState*, nint*, int>)Table(device)[21])(device, &about, &o), "CreateDepthStencilState");
        return o;
    }
}
