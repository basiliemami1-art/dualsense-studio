using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DualSenseStudio.App.Controls.Pad;

namespace DualSenseStudio.App.Controls;

/// <summary>
/// The controller in three dimensions: mirrors what is pressed, turns with the mouse, and as a gauge follows gravity.
/// This element only says what to show; <see cref="PadStudio"/> draws it on a thread of its own.
/// </summary>
public sealed unsafe class TiltView : FrameworkElement
{
    private readonly PadView _view;
    private WriteableBitmap? _picture;
    private Color _light = Color.FromRgb(56, 123, 255);
    private Window? _window;
    private Point _last;
    private long _draggedAt;
    private Vector _spin;
    private bool _entered;

    /// <summary>Glows fade and the view glides. Off: every change is immediate (reduced motion, tests).</summary>
    public bool Animate { get => _view.Animate; set { lock (PadStudio.Gate) _view.Animate = value; } }
    /// <summary>Fine grain, engraving and rib. The small gauge has no room for them.</summary>
    public bool Studio { get => _view.Detail; set => Change(v => v.Detail = value); }
    /// <summary>Draws its own stage; the main window has one behind both its views.</summary>
    public bool Backdrop { get; set; }
    /// <summary>More pixels than the screen has, for pictures taken by the tests.</summary>
    internal static double Sharper { get; set; } = 1;

    public TiltView()
    {
        _view = new(Present, Dispatcher);
        Focusable = true;
        Cursor = Cursors.Hand;
        IsVisibleChanged += (_, _) => { if (IsVisible) Enter(); else Leave(); };
        Loaded += (_, _) => Watch(Window.GetWindow(this));
        Unloaded += (_, _) => { Watch(null); Leave(); };
        SizeChanged += (_, _) => Resized();
    }

    // ---- What it shows.
    private void Change(Action<PadView> change)
    {
        lock (PadStudio.Gate) { change(_view); _view.Dirty = true; }
        PadStudio.Nudge();
    }

    public Color LightColor => _light;
    public void SetLight(Color color)
    {
        _light = color;
        Change(v => { v.Goal.Light = PadPose.Linear(color.R, color.G, color.B); v.Light = Palette.Light; });
        if (Backdrop) InvalidateVisual(); // the theme may have changed with it
    }

    public void SetMuted(bool muted)
    {
        if (_view.Goal.Muted != (muted ? 1 : 0)) Change(v => v.Goal.Muted = muted ? 1 : 0);
    }

    /// <summary>Gravity gives roll and pitch only.</summary>
    public void Set(double roll, double pitch)
    {
        // A quarter of a degree cannot be seen, and a sensor at rest never quite rests.
        (roll, pitch) = (Math.Round(roll * 4) / 4, Math.Round(pitch * 4) / 4);
        if (_view.Goal.Roll != (float)roll || _view.Goal.Lean != (float)pitch) Change(v => (v.Goal.Roll, v.Goal.Lean) = ((float)roll, (float)pitch));
    }

    /// <summary>What the two actuators do, 0 to 1 each: rings of light run over the grips.</summary>
    public void Hum(double left, double right)
    {
        // Below this nobody feels it, and a picture that never rests costs power.
        static float Felt(double v) => v < .06 ? 0 : (float)Math.Min(1, v);
        var hum = new System.Numerics.Vector2(Felt(left), Felt(right));
        lock (PadStudio.Gate)
        {
            _view.HumAt = Environment.TickCount64;
            if (!_view.Animate || _view.Goal.Hum == hum) return;
            _view.Goal.Hum = hum;
            _view.Dirty = true;
        }
        PadStudio.Nudge();
    }

    public void Display(Models.PadState p)
    {
        ReadOnlySpan<bool> keys = [p.Right, p.Down, p.Left, p.Up, p.B, p.A, p.X, p.Y, p.LeftThumb, p.RightThumb,
            p.LeftTrigger > .04, p.RightTrigger > .04, p.LeftShoulder, p.RightShoulder, p.Touchpad, p.Guide, p.Back, p.Start, p.Mic];
        // A stick at rest wanders by a hair; a hair cannot be seen.
        static float Fine(double v) => (float)(Math.Round(v * 250) / 250);
        var changed = false;
        lock (PadStudio.Gate)
        {
            ref var goal = ref _view.Goal;
            void Put(ref float field, float value) { if (field != value) { field = value; changed = true; } }
            for (var i = 0; i < keys.Length; i++)
            {
                // Triggers and sticks light up as far as they are moved.
                Put(ref goal.Glow[i], i switch
                {
                    PerKey.LeftStick => Math.Max(keys[i] ? 1 : 0, Moved(p.LeftX, p.LeftY)),
                    PerKey.RightStick => Math.Max(keys[i] ? 1 : 0, Moved(p.RightX, p.RightY)),
                    PerKey.LeftTrigger => keys[i] ? Fine(p.LeftTrigger) : 0, PerKey.RightTrigger => keys[i] ? Fine(p.RightTrigger) : 0,
                    _ => keys[i] ? 1 : 0,
                });
                Put(ref goal.Press[i], keys[i] ? 1 : 0);
            }
            Put(ref goal.Left.X, Fine(p.LeftX)); Put(ref goal.Left.Y, Fine(p.LeftY));
            Put(ref goal.Right.X, Fine(p.RightX)); Put(ref goal.Right.Y, Fine(p.RightY));
            Put(ref goal.LeftPull, Fine(p.LeftTrigger)); Put(ref goal.RightPull, Fine(p.RightTrigger));
            _view.Dirty |= changed;
        }
        if (changed) PadStudio.Nudge();
        static float Moved(double x, double y) { var far = Math.Min(1, Math.Sqrt(x * x + y * y)); return far < .05 ? 0 : Fine(far * .8); }
    }

    // ---- Where it is seen from.
    internal double CameraDistance { get { lock (PadStudio.Gate) return _view.Goal.Frame(Math.Max(1, ActualWidth), Math.Max(1, ActualHeight)).Distance; } }

    private void Look(double yaw, double pitch, double zoom) => Change(v =>
    {
        v.Coasting = false;
        (v.Goal.Yaw, v.Goal.Pitch, v.Goal.Zoom) = (v.Now.Yaw, v.Now.Pitch, v.Now.Zoom) = ((float)yaw, (float)pitch, (float)zoom);
    });
    internal void ViewAngle(double yaw, double pitch) => Look(yaw, pitch, 1);

    /// <summary>Turns to an angle the short way round; at once when motion is reduced.</summary>
    internal void Turn(double yaw, double pitch) => Change(v =>
    {
        v.Coasting = false;
        v.Now.Yaw = (float)(yaw + Math.IEEERemainder(v.Now.Yaw - yaw, 360)); v.Now.Pitch = (float)(pitch + Math.IEEERemainder(v.Now.Pitch - pitch, 360));
        (v.Goal.Yaw, v.Goal.Pitch, v.Goal.Zoom) = ((float)yaw, (float)pitch, 1);
    });

    private void Enter()
    {
        if (!_entered && Animate) Change(v => (v.Now.Yaw, v.Now.Pitch, v.Now.Zoom) = (-40, -24, 1.3f));
        _entered = true;
        Measure();
        PadStudio.Show(_view);
    }

    private void Leave()
    {
        PadStudio.Hide(_view);
        _picture = null; // two copies of every pixel
        InvalidateVisual();
    }

    /// <summary>Nobody can see it: nothing is drawn until it is back.</summary>
    internal bool Paused
    {
        get => _view.Paused;
        set
        {
            if (_view.Paused == value) return;
            Change(v => v.Paused = value);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        double yaw, pitch, zoom;
        lock (PadStudio.Gate) (yaw, pitch, zoom) = (_view.Goal.Yaw, _view.Goal.Pitch, _view.Goal.Zoom);
        switch (e.Key)
        {
            case Key.Home: Turn(0, 0); break;
            case Key.End: Turn(0, 140); break;
            case Key.Left: Step(-15, 0); break;
            case Key.Right: Step(15, 0); break;
            case Key.Up: Step(0, -15); break;
            case Key.Down: Step(0, 15); break;
            default: return;
        }
        e.Handled = true;
        void Step(double x, double y) => Change(v => { v.Coasting = false; (v.Goal.Yaw, v.Goal.Pitch) = ((float)(yaw + x), (float)(pitch + y)); });
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        e.Handled = true;
        if (e.ClickCount == 2) { Turn(0, 0); return; }
        _spin = default;
        _last = e.GetPosition(this); _draggedAt = Environment.TickCount64;
        Change(v => { v.Coasting = false; (v.Goal.Yaw, v.Goal.Pitch) = (v.Now.Yaw, v.Now.Pitch); });
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsMouseCaptured) return;
        var now = e.GetPosition(this);
        var moved = (now - _last) * .6;
        Change(v => { v.Goal.Yaw = v.Now.Yaw += (float)moved.X; v.Goal.Pitch = v.Now.Pitch += (float)moved.Y; });
        // Speed of the hand, smoothed: letting go carries it on.
        var at = Environment.TickCount64;
        _spin += (moved / Math.Max(.004, (at - _draggedAt) / 1000d) - _spin) * .35;
        (_draggedAt, _last) = (at, now);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture();
        if (!Animate || Environment.TickCount64 - _draggedAt >= 80 || Math.Abs(_spin.X) + Math.Abs(_spin.Y) < 30) return;
        Change(v => { v.Spin = new((float)Math.Clamp(_spin.X, -540, 540), (float)Math.Clamp(_spin.Y, -540, 540)); v.Coasting = true; });
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        Change(v => v.Goal.Zoom = Math.Clamp(v.Goal.Zoom * MathF.Pow(1.12f, -e.Delta / 120f), .5f, 1.8f));
        e.Handled = true;
    }

    // ---- Picture and window.
    private void Watch(Window? window)
    {
        void Active(object? s, EventArgs e) { lock (PadStudio.Gate) _view.Background = !_window!.IsActive; }
        if (_window != null) { _window.Activated -= _active; _window.Deactivated -= _active; }
        _window = window;
        if (window == null) return;
        _active = Active;
        window.Activated += _active; window.Deactivated += _active;
        Active(null, EventArgs.Empty);
    }
    private EventHandler? _active;

    // While an edge is dragged every size lasts for one picture. The old one is stretched meanwhile, and only now and
    // then all buffers are made anew.
    private const int Settle = 180;
    private long _sizedAt;
    private System.Windows.Threading.DispatcherTimer? _later;
    private void Resized()
    {
        var left = Settle - (Environment.TickCount64 - _sizedAt);
        if (left <= 0 || _picture == null) { Measure(); return; }
        if (_later == null) { _later = new(System.Windows.Threading.DispatcherPriority.Input, Dispatcher); _later.Tick += (_, _) => { _later.Stop(); Measure(); }; }
        if (_later.IsEnabled) return;
        _later.Interval = TimeSpan.FromMilliseconds(left);
        _later.Start();
    }

    private void Measure()
    {
        // As many pixels as the screen has; how many of them are worth drawing is the studio's business.
        _sizedAt = Environment.TickCount64;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX * Sharper;
        double w = ActualWidth * scale, h = ActualHeight * scale, most = Sharper > 1 ? 1_200_000 * Sharper * Sharper : PadQuality.Most;
        if (w * h > most) { var less = Math.Sqrt(most / (w * h)); w *= less; h *= less; }
        int width = (int)Math.Round(w), height = (int)Math.Round(h);
        if (width != _view.Width || height != _view.Height) Change(v => (v.Width, v.Height) = (width, height));
    }
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) { base.OnDpiChanged(oldDpi, newDpi); Measure(); }

    private void Present() => _view.Read((pixels, stride, width, height) =>
    {
        if (_picture is not { } picture || picture.PixelWidth != width || picture.PixelHeight != height)
        {
            _picture = picture = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
            InvalidateVisual();
        }
        int top = height, bottom = 0, row = width * 4;
        picture.Lock();
        try
        {
            // Rows that did not change need not go to the screen again.
            for (var y = 0; y < height; y++)
            {
                var from = new ReadOnlySpan<byte>(pixels + y * (long)stride, row);
                var into = new Span<byte>((byte*)picture.BackBuffer + y * (long)picture.BackBufferStride, row);
                if (from.SequenceEqual(into)) continue;
                from.CopyTo(into);
                top = Math.Min(top, y); bottom = y + 1;
            }
            if (top < bottom) picture.AddDirtyRect(new Int32Rect(0, top, width, bottom - top));
        }
        finally { picture.Unlock(); }
    });

    /// <summary>Draws the present state at once, also when the view is on no screen.</summary>
    internal void Finish()
    {
        Measure();
        if (PadStudio.Now(_view)) Present();
    }

    internal int PixelsNow => _picture is { } picture ? picture.PixelWidth * picture.PixelHeight : 0;

    /// <summary>A copy of the pixels last shown.</summary>
    internal byte[] Seen()
    {
        if (_picture is not { } picture) return [];
        var all = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        picture.CopyPixels(all, picture.PixelWidth * 4, 0);
        return all;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var all = new Rect(RenderSize);
        if (all.Width < 1 || all.Height < 1) return;
        dc.DrawRectangle(Brushes.Transparent, null, all); // the whole stage can be dragged
        if (Backdrop)
        {
            dc.PushClip(new RectangleGeometry(all));
            StageBackdrop.Paint(dc, new(all.Width / 2, all.Height * .53), Math.Min(all.Width * .62, all.Height), _light, 1);
            dc.Pop();
        }
        if (_picture == null) return;
        // Just resized: the controller keeps its shape until the next picture.
        double wide = _picture.PixelWidth / (double)_picture.PixelHeight, across = Math.Min(all.Width, all.Height * wide), down = Math.Min(all.Height, all.Width / wide);
        dc.DrawImage(_picture, across > all.Width * .99 && down > all.Height * .99 ? all : new Rect((all.Width - across) / 2, (all.Height - down) / 2, across, down));
    }
}
