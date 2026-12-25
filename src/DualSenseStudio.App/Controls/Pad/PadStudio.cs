using System.Diagnostics;
using System.Numerics;
using DualSenseStudio.App.Services;

namespace DualSenseStudio.App.Controls.Pad;

/// <summary>
/// One thread draws all views of the controller, only while something in them moves. It never competes with the
/// controller's own threads: lower priority, the graphics chip that uses the least power, and at most three quarters of that.
/// </summary>
internal static class PadStudio
{
    internal static readonly Lock Gate = new();
    private static readonly List<PadView> Views = [];
    private static readonly AutoResetEvent Wake = new(false);
    private static readonly SemaphoreSlim Drawn = new(0);
    private static Thread? _thread;
    private static int _failures;
    private static PadView? _single;
    /// <summary>How long a picture may stand still before the graphics driver gets its memory back.</summary>
    private const int Rest = 10_000;

    /// <summary>No picture can be drawn on this computer, not even in software.</summary>
    internal static bool Broken { get; private set; }
    /// <summary>What draws, for the diagnostics page; empty while nothing is shown.</summary>
    internal static string Adapter { get; private set; } = "";
    internal static event Action? Broke;
    /// <summary>Pictures drawn so far.</summary>
    internal static long Pictures { get; private set; }
    /// <summary>Sets of buffers made so far; a view that keeps its size keeps its buffers.</summary>
    internal static long Canvases { get; private set; }
    /// <summary>For the benchmark: what a picture cost in milliseconds, and that a window has got one.</summary>
    internal static Action<double>? Cost = null; internal static Action? Presented = null;
    /// <summary>For the tests: runs before each picture, and may fail the way a driver does.</summary>
    internal static Action? Trouble = null;

    private static PadLevel _level;
    private static int _cap;
    /// <summary>What the user wants: how good, and at most how many pictures a second (0: as it suits).</summary>
    internal static void Prefer(PadLevel level, int cap)
    {
        lock (Gate)
        {
            if ((_level, _cap) == (level, cap)) return;
            (_level, _cap) = (level, cap);
            foreach (var view in Views) view.Dirty = true;
        }
        Wake.Set();
    }
    /// <summary>Size of the picture last drawn for a window.</summary>
    internal static (int Width, int Height) Size { get; private set; }

    internal static void Show(PadView view) { lock (Gate) { if (!Views.Contains(view)) Views.Add(view); Start(); } Wake.Set(); }
    internal static void Hide(PadView view) { lock (Gate) Views.Remove(view); Wake.Set(); }
    internal static void Nudge() => Wake.Set();

    /// <summary>Draws one view at rest at once, shown or not, and waits for it: for pictures taken by the tests.</summary>
    internal static bool Now(PadView view)
    {
        if (Broken) return false;
        while (Drawn.Wait(0)) { }
        lock (Gate) { _single = view; Start(); }
        Wake.Set();
        return Drawn.Wait(TimeSpan.FromSeconds(30)) && !Broken;
    }

    private static void Start()
    {
        if (_thread != null || Broken) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "Controller picture", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    private static void Run()
    {
        PadRenderer? pad = null;
        using var clock = new InputClock();
        var canvases = new Dictionary<PadView, PadRenderer.Canvas>();
        var due = new List<PadView>();
        void Drop(PadView view)
        {
            if (!canvases.Remove(view, out var canvas)) return;
            view.Take(); // the window may be reading it
            pad!.Drop(canvas);
        }
        void Close()
        {
            foreach (var view in canvases.Keys.ToArray()) Drop(view);
            pad?.Dispose(); pad = null; Adapter = "";
        }
        long before = 0, powerAt = 0;
        double cost = 0, next = 0;
        var quality = new PadQuality();
        var (level, battery, shadow) = (PadLevel.Auto, false, 1024);
        while (true)
        {
            due.Clear();
            PadView? single;
            bool any;
            int cap;
            lock (Gate)
            {
                single = _single; _single = null;
                foreach (var view in Views) if (view.Due) due.Add(view);
                any = Views.Exists(v => !v.Paused);
                cap = _cap;
                if (level != _level) { level = _level; quality.Forget(); }
            }
            if (single == null && due.Count == 0)
            {
                // At rest or out of sight: the picture stays where it is, and what drew it goes. It is back within a blink.
                if (Wake.WaitOne(pad == null ? Timeout.Infinite : any ? Rest : 3000)) continue;
                Close();
                continue;
            }
            try
            {
                pad ??= new PadRenderer(_failures > 1);
                Adapter = pad.Adapter;
                if (single != null)
                {
                    Draw(single, 1, PadQuality.Most * 4);
                    _failures = 0;
                    Drawn.Release();
                    continue;
                }
                // As often as was asked for, and never all of the chip's time.
                var calm = due.TrueForAll(v => v.Calm);
                if (Environment.TickCount64 - powerAt > 5000 || powerAt == 0) (powerAt, battery) = (Environment.TickCount64, OnBattery());
                var plan = quality.Plan(level, cap, calm, battery);
                if (plan.Shadow != shadow) pad.Shadows(shadow = plan.Shadow);
                // Counted from when the last one was due, not from when it came: small delays do not add up.
                var clocked = Stopwatch.GetTimestamp() * 1000d / Stopwatch.Frequency;
                next = Math.Max(next + Math.Max(plan.Every, cost * PadQuality.Share), clocked - 2);
                clock.Wait(Math.Min(next - clocked, 100));
                var at = Stopwatch.GetTimestamp();
                var passed = before == 0 ? 1 / 60f : Math.Clamp((float)Stopwatch.GetElapsedTime(before, at).TotalSeconds, .001f, .06f);
                before = at;
                foreach (var view in canvases.Keys.ToArray()) if (!Shown(view)) Drop(view);
                var pixels = 0;
                foreach (var view in due) pixels = Math.Max(pixels, Draw(view, passed, pad.Software ? PadQuality.Steps[^1] : plan.Pixels));
                var spent = Stopwatch.GetElapsedTime(at).TotalMilliseconds;
                cost += (spent - cost) * .2;
                if (level == PadLevel.Auto && !pad.Software && pixels > 0 && quality.Drew(spent, pixels, plan.Every, calm, clocked)) cost = 0;
                _failures = 0;
            }
            catch (Exception ex)
            {
                AppLog.Error("Controller picture", ex);
                Close();
                cost = 0;
                // Lost devices come back; anything else twice means the driver cannot do it, and then software draws.
                if (ex is Direct3D.Failure { Lost: true } && _failures < 1) _failures = 1; else _failures++;
                if (_failures > 3)
                {
                    lock (Gate) { Broken = true; _thread = null; }
                    Drawn.Release();
                    Broke?.Invoke();
                    return;
                }
                lock (Gate) { if (single != null) _single ??= single; foreach (var view in due) view.Dirty = true; }
                Thread.Sleep(200);
            }
        }

        // Returns how many pixels the picture has.
        unsafe int Draw(PadView view, float passed, int most)
        {
            PadPose pose;
            int width, height;
            bool detail, light;
            lock (Gate)
            {
                if (view.Width < 2 || view.Height < 2) { view.Dirty = view.Moving = false; return 0; }
                view.Step(passed, passed >= 1);
                (pose, width, height, detail, light) = (view.Now, view.Width, view.Height, view.Detail, view.Light);
            }
            // In software every pixel costs processor time.
            (width, height) = PadQuality.Fit(width, height, pad!.Software ? PadQuality.Steps[^1] : most);
            Trouble?.Invoke();
            if (!canvases.TryGetValue(view, out var canvas) || canvas.Width != width || canvas.Height != height)
            {
                Drop(view);
                canvases[view] = canvas = pad!.MakeCanvas(width, height);
                Canvases++;
            }
            view.Take();
            var from = Stopwatch.GetTimestamp();
            pad!.Draw(canvas, pose, detail, light);
            Cost?.Invoke(Stopwatch.GetElapsedTime(from).TotalMilliseconds);
            Pictures++;
            if (passed < 1) Size = (width, height);
            view.Give(canvas.Pixels, canvas.Row, width, height, passed < 1);
            return width * height;
        }
        static bool Shown(PadView view) { lock (Gate) return Views.Contains(view); }
        static bool OnBattery() => GetSystemPowerStatus(out var power) && power.Line == 0;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Power { internal byte Line, Flag, Percent, Saver; internal int Left, Full; }
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out Power power);
}

/// <summary>What one view shows and where it is heading. Fields are guarded by <see cref="PadStudio.Gate"/>.</summary>
internal sealed unsafe class PadView(Action present, System.Windows.Threading.Dispatcher dispatcher)
{
    internal PadPose Goal = PadPose.Rest, Now = PadPose.Rest;
    internal int Width, Height;
    internal bool Animate, Detail = true, Light, Dirty, Moving;
    /// <summary>Drawn half as often: its window is in the background.</summary>
    internal bool Background;
    /// <summary>Not drawn at all: minimized, or another window covers it.</summary>
    internal bool Paused;
    internal long HumAt;
    private bool _waiting, _onlyHum;

    /// <summary>Glide towards the goal's angles, or roll on by itself after a drag.</summary>
    internal bool Coasting;
    internal Vector2 Spin;

    internal bool Due => !_waiting && !Paused && (Dirty || Moving);
    internal bool Calm => Background || _onlyHum;

    // The last picture lies in the drawing thread's memory; the window copies it from there.
    private readonly Lock _reading = new();
    private byte* _pixels;
    private int _row, _width, _height;

    internal void Take() { lock (_reading) _pixels = null; }

    internal void Give(byte* pixels, int row, int width, int height, bool post)
    {
        lock (_reading) { _pixels = pixels; (_row, _width, _height) = (row, width, height); }
        if (!post) return;
        lock (PadStudio.Gate) _waiting = true;
        dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, _deliver ??= () =>
        {
            present();
            PadStudio.Presented?.Invoke();
            lock (PadStudio.Gate) _waiting = false;
            PadStudio.Nudge();
        });
    }
    private Action? _deliver;

    internal delegate void Reader(byte* pixels, int row, int width, int height);
    internal void Read(Reader reader) { lock (_reading) if (_pixels != null) reader(_pixels, _row, _width, _height); }

    /// <summary>Moves everything a little nearer to its goal; quick to rise, slower to fade.</summary>
    internal void Step(float dt, bool atOnce)
    {
        Dirty = false;
        if (Environment.TickCount64 - HumAt > 400) Goal.Hum = default;
        if (!Animate || atOnce)
        {
            var phase = Now.Phase;
            Now = Goal;
            Now.Phase = phase;
            if (Animate) Coasting = false;
            Moving = Goal.Hum != default && Animate;
            return;
        }
        var far = 0f;
        float Near(float now, float goal, float time, float close = .002f)
        {
            var gap = goal - now;
            if (Math.Abs(gap) <= close) return goal;
            far = Math.Max(far, Math.Abs(gap));
            return now + gap * (1 - MathF.Exp(-dt / time));
        }
        for (var i = 0; i < PerKey.Count; i++)
        {
            Now.Glow[i] = Near(Now.Glow[i], Goal.Glow[i], Goal.Glow[i] > Now.Glow[i] ? .028f : .13f, .004f);
            Now.Press[i] = Near(Now.Press[i], Goal.Press[i], Goal.Press[i] > Now.Press[i] ? .022f : .045f, .01f);
        }
        Now.Left = new(Near(Now.Left.X, Goal.Left.X, .022f), Near(Now.Left.Y, Goal.Left.Y, .022f));
        Now.Right = new(Near(Now.Right.X, Goal.Right.X, .022f), Near(Now.Right.Y, Goal.Right.Y, .022f));
        Now.LeftPull = Near(Now.LeftPull, Goal.LeftPull, .022f); Now.RightPull = Near(Now.RightPull, Goal.RightPull, .022f);
        Now.Light = new(Near(Now.Light.X, Goal.Light.X, .16f), Near(Now.Light.Y, Goal.Light.Y, .16f), Near(Now.Light.Z, Goal.Light.Z, .16f));
        Now.Muted = Near(Now.Muted, Goal.Muted, .09f, .01f);
        Now.Roll = Goal.Roll + Near(MathF.IEEERemainder(Now.Roll - Goal.Roll, 360), 0, .06f, .05f);
        Now.Lean = Near(Now.Lean, Goal.Lean, .06f, .05f);
        if (Coasting)
        {
            Goal.Yaw = Now.Yaw += Spin.X * dt; Goal.Pitch = Now.Pitch += Spin.Y * dt;
            Spin *= MathF.Exp(-3.2f * dt);
            far = 1;
            if (Math.Abs(Spin.X) + Math.Abs(Spin.Y) < 2) Coasting = false;
        }
        else { Now.Yaw = Near(Now.Yaw, Goal.Yaw, .17f, .04f); Now.Pitch = Near(Now.Pitch, Goal.Pitch, .17f, .04f); }
        Now.Zoom = Near(Now.Zoom, Goal.Zoom, .12f, .001f);
        var hands = far;
        Now.Hum = new(Near(Now.Hum.X, Goal.Hum.X, Goal.Hum.X > Now.Hum.X ? .03f : .16f, .01f), Near(Now.Hum.Y, Goal.Hum.Y, Goal.Hum.Y > Now.Hum.Y ? .03f : .16f, .01f));
        var hums = Now.Hum != default;
        if (hums) Now.Phase = new((Now.Phase.X + dt * 15) % MathF.Tau, (Now.Phase.Y + dt * 15) % MathF.Tau);
        _onlyHum = hums && hands == 0;
        Moving = far > 0 || hums;
    }
}
