using System.Runtime.InteropServices;

namespace DualSenseStudio.App.Services;

/// <summary>
/// Many games paint the rim of the screen red when the player is close to dying. Four times a second this looks at
/// 48 × 27 points of the game's window, works out one number from them and forgets them: no picture is kept.
/// </summary>
internal sealed class ScreenSense : IDisposable
{
    public const int Width = 48, Height = 27, PeriodMs = 250;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _stop = new();
    private volatile uint _pid;
    private volatile float _danger;
    private volatile bool _seeing;

    /// <summary>0 when all is well, up to 1 the redder the rim.</summary>
    public float Danger => _danger;
    /// <summary>False while the game's picture cannot be read (exclusive full screen, or no game in front).</summary>
    public bool Seeing => _seeing;
    public void Watch(uint pid) => _pid = pid;

    private readonly Func<uint, byte[], bool> _capture;
    /// <param name="capture">Fills the points of one process's picture; tests pass their own.</param>
    public ScreenSense(Func<uint, byte[], bool>? capture = null)
    {
        _capture = capture ?? Capture;
        _thread = new Thread(Run) { IsBackground = true, Name = "Screen rim", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    private void Run()
    {
        var pixels = new byte[Width * Height * 4];
        var rim = new RedRim();
        while (!_stop.Wait(PeriodMs))
        {
            try
            {
                var pid = _pid;
                _seeing = pid != 0 && _capture(pid, pixels);
                if (!_seeing) rim.Reset();
                _danger = _seeing ? rim.Next(pixels) : 0;
            }
            catch (Exception ex) { AppLog.Error("Screen rim", ex); _danger = 0; _seeing = false; return; }
        }
    }

    /// <summary>Points of the window in front, if it is this game's. False when there is none or it only gives black.</summary>
    internal static bool Capture(uint pid, byte[] pixels)
    {
        var window = GetForegroundWindow();
        GetWindowThreadProcessId(window, out var owner);
        if (window == 0 || owner != pid || !GetClientRect(window, out var client)) return false;
        var origin = default(Point);
        if (client.Right < 320 || client.Bottom < 180 || !ClientToScreen(window, ref origin)) return false;
        var screen = GetDC(0);
        if (screen == 0) return false;
        try { return Points(screen, origin.X, origin.Y, client.Right, client.Bottom, pixels); }
        finally { ReleaseDC(0, screen); }
    }

    /// <summary>Single points of one rectangle, spread evenly. False when it cannot be read or is all black.</summary>
    internal static bool Points(nint screen, int x, int y, int width, int height, byte[] pixels)
    {
        nint memory = 0, bitmap = 0, before = 0;
        try
        {
            memory = CreateCompatibleDC(screen);
            var header = new BitmapHeader { Size = 40, Width = Width, Height = -Height, Planes = 1, BitCount = 32 };
            bitmap = CreateDIBSection(screen, ref header, 0, out var bits, 0, 0);
            if (memory == 0 || bitmap == 0) return false;
            before = SelectObject(memory, bitmap);
            SetStretchBltMode(memory, 3); // COLORONCOLOR: single points, no averaging of the whole picture
            if (!StretchBlt(memory, 0, 0, Width, Height, screen, x, y, width, height, 0x00CC0020)) return false;
            GdiFlush();
            Marshal.Copy(bits, pixels, 0, pixels.Length);
        }
        finally
        {
            if (before != 0) SelectObject(memory, before);
            if (bitmap != 0) DeleteObject(bitmap);
            if (memory != 0) DeleteDC(memory);
        }
        for (var i = 0; i < pixels.Length; i += 4) if (pixels[i] + pixels[i + 1] + pixels[i + 2] > 24) return true;
        return false;
    }

    public void Dispose()
    {
        _stop.Set();
        if (_thread.Join(1000)) _stop.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, X, Y, Used, Important; }
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window, ref Point point);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref BitmapHeader header, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(nint dc, int mode);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(nint to, int x, int y, int width, int height, nint from, int fromX, int fromY, int fromWidth, int fromHeight, uint operation);
}

/// <summary>Decides from a few points of the picture whether its rim has turned red, and how much.</summary>
internal sealed class RedRim
{
    private const float On = .16f, Off = .09f;
    private float _usual;
    private int _seen, _held;
    private bool _danger;

    public void Reset() { _usual = 0; _seen = _held = 0; _danger = false; }

    /// <param name="bgra">ScreenSense.Width × Height points, top row first.</param>
    public float Next(ReadOnlySpan<byte> bgra)
    {
        const int W = ScreenSense.Width, H = ScreenSense.Height, EdgeX = 5, EdgeY = 3;
        Span<float> sum = stackalloc float[5]; Span<int> count = stackalloc int[5];
        for (var y = 0; y < H; y++)
            for (var x = 0; x < W; x++)
            {
                var i = (y * W + x) * 4;
                var red = Math.Max(0, bgra[i + 2] - Math.Max(bgra[i], bgra[i + 1])) / 255f;
                var side = x < EdgeX ? 0 : x >= W - EdgeX ? 1 : y < EdgeY ? 2 : y >= H - EdgeY ? 3
                    : x >= W / 3 && x < W * 2 / 3 && y >= H / 3 && y < H * 2 / 3 ? 4 : -1;
                if (side >= 0) { sum[side] += red; count[side]++; }
            }
        for (var s = 0; s < 5; s++) sum[s] /= count[s];
        var centre = sum[4];
        var sides = sum[..4];
        sides.Sort();
        // The weakest side but one: a red wall or lamp on one side is not a warning, a red sunset has a red centre too.
        var rim = Math.Max(0, sides[1] - .8f * centre);
        // A game whose frame is always a little red gets used to.
        _usual = _seen++ == 0 ? Math.Min(rim, On / 2) : _usual + (rim - _usual) * (rim < _usual ? .05f : .001f);
        var above = rim - _usual;
        // Three looks in a row, so that the short flash of one hit does not count.
        _held = above > (_danger ? Off : On) ? Math.Min(_held + 1, 3) : Math.Max(_held - 1, 0);
        if (_held == 3) _danger = true; else if (_held == 0) _danger = false;
        return _danger ? Math.Clamp((above - Off) / .35f, .1f, 1) : 0;
    }
}
