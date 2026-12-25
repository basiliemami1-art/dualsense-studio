using DualSenseStudio.App.Models;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Exceptions;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;
using Nefarius.ViGEm.Client.Targets.DualShock4;

namespace DualSenseStudio.App.Services;

/// <summary>
/// The Xbox 360 controller games see in compatibility mode, through the MIT-licensed ViGEm .NET client and
/// the signed ViGEmBus driver. The driver is never installed by this service. (A virtual Xbox Series pad
/// over USB/IP was tried: Windows' Xbox driver demands Xbox security authentication, which only a licensed
/// controller can answer, so it never reaches games. See tests/DualSenseStudio.Tests/XboxResearch.)
/// </summary>
public enum VirtualPadKind { Xbox360 = 0, DualShock4 = 1 }

/// <summary>What the engine needs from the pad that games see.</summary>
internal interface IVirtualPad : IDisposable
{
    VirtualPadKind Kind { get; set; }
    bool IsConnected { get; }
    string LastError { get; }
    int PlayerIndex { get; }
    long ReportsSent { get; }
    event Action<byte, byte>? RumbleFeedback;
    void TryConnect();
    void Update(PadState pad);
    void RefreshPlayerIndex();
}

/// <summary>The driver that makes the pads. Opening it throws when it is not installed.</summary>
internal interface IPadBus : IDisposable
{
    IXbox360Controller Xbox360();
    IDualShock4Controller DualShock4();
}

internal sealed class ViGEmBus : IPadBus
{
    private readonly ViGEmClient _client = new();
    public IXbox360Controller Xbox360() => _client.CreateXbox360Controller();
    public IDualShock4Controller DualShock4() => _client.CreateDualShock4Controller();
    public void Dispose() => _client.Dispose();
}

/// <remarks>
/// Since 1.7 the virtual pad can also be a DualShock 4 (ViGEmBus makes both). Games that know
/// PlayStation pads then show PS button glyphs, and the PS button and touchpad click reach them. Note
/// that ViGEmBus itself is retired (no new features), though its signed driver still works.
/// </remarks>
public sealed class VirtualPadService : IVirtualPad
{
    private readonly Func<IPadBus> _open;
    private IPadBus? _client;
    private IXbox360Controller? _controller;
    private IDualShock4Controller? _ds4;
    private bool _vigemConnected;
    private long _vigemReports;
    private VirtualPadKind _kind;

    public VirtualPadService() : this(() => new ViGEmBus()) { }
    internal VirtualPadService(Func<IPadBus> open) => _open = open;

    /// <summary>Which pad games see; a change unplugs the current one, and the next TryConnect makes the new kind.</summary>
    public VirtualPadKind Kind
    {
        get => _kind;
        set { if (_kind == value) return; _kind = value; Dispose(); }
    }

    public bool IsConnected => _vigemConnected;
    public string LastError { get; private set; } = "درایور خروجی مجازی نصب یا فعال نیست.";
    public int PlayerIndex { get; private set; } = -1;
    public long ReportsSent => _vigemReports;
    public DateTime LastReportAt { get; private set; }

    private PadReport? _lastReport;
    private int _generation;

    /// <summary>لرزش درخواستی بازی (موتور بزرگ/کوچک، ۰ تا ۲۵۵) برای ارسال به دسته فیزیکی.</summary>
    public event Action<byte, byte>? RumbleFeedback;

    public void TryConnect()
    {
        if (IsConnected) return;
        ConnectViGEm();
    }
    private void ConnectViGEm()
    {
        DisposeViGEm();
        var generation = Interlocked.Increment(ref _generation);
        try
        {
            _client = _open();
            if (_kind == VirtualPadKind.DualShock4)
            {
                _ds4 = _client.DualShock4();
                _ds4.AutoSubmitReport = false;
                // Deprecated in favour of raw output reports, but it still delivers the two motor levels, which is all we use.
#pragma warning disable CS0618
                _ds4.FeedbackReceived += (_, e) =>
                {
                    if (generation == Volatile.Read(ref _generation))
                        RumbleFeedback?.Invoke(e.LargeMotor, e.SmallMotor);
                };
#pragma warning restore CS0618
                _ds4.Connect();
                _vigemConnected = true;
                LastError = string.Empty;
                PlayerIndex = -1; // DualShock 4 pads have no XInput slot
                return;
            }
            _controller = _client.Xbox360();
            _controller.AutoSubmitReport = false;
            _controller.FeedbackReceived += (_, e) =>
            {
                if (generation == Volatile.Read(ref _generation))
                    RumbleFeedback?.Invoke(e.LargeMotor, e.SmallMotor);
            };
            _controller.Connect();
            _vigemConnected = true;
            LastError = string.Empty;

            try { PlayerIndex = _controller.UserIndex; }
            catch { PlayerIndex = -1; }
        }
        catch (Exception ex)
        {
            LastError = FriendlyError(ex);
            DisposeViGEm();
        }
    }

    public void Update(PadState p)
    {
        if (!IsConnected) return;
        if (_controller is null && _ds4 is null) return;

        // Skip identical reports: less bus traffic, lower latency jitter.
        var report = PadReport.From(p);
        if (report == _lastReport) return;

        try
        {
            if (_ds4 != null)
            {
                UpdateDualShock4(_ds4, p);
                _lastReport = report;
                _vigemReports++;
                LastReportAt = DateTime.UtcNow;
                return;
            }
            if (_controller is null) return;
            _controller.SetButtonState(Xbox360Button.Up, p.Up);
            _controller.SetButtonState(Xbox360Button.Down, p.Down);
            _controller.SetButtonState(Xbox360Button.Left, p.Left);
            _controller.SetButtonState(Xbox360Button.Right, p.Right);
            _controller.SetButtonState(Xbox360Button.Start, p.Start);
            _controller.SetButtonState(Xbox360Button.Back, p.Back);
            _controller.SetButtonState(Xbox360Button.LeftThumb, p.LeftThumb);
            _controller.SetButtonState(Xbox360Button.RightThumb, p.RightThumb);
            _controller.SetButtonState(Xbox360Button.Guide, p.Guide);
            _controller.SetButtonState(Xbox360Button.LeftShoulder, p.LeftShoulder);
            _controller.SetButtonState(Xbox360Button.RightShoulder, p.RightShoulder);
            _controller.SetButtonState(Xbox360Button.A, p.A);
            _controller.SetButtonState(Xbox360Button.B, p.B);
            _controller.SetButtonState(Xbox360Button.X, p.X);
            _controller.SetButtonState(Xbox360Button.Y, p.Y);
            _controller.SetSliderValue(Xbox360Slider.LeftTrigger, Trigger(p.LeftTrigger));
            _controller.SetSliderValue(Xbox360Slider.RightTrigger, Trigger(p.RightTrigger));
            _controller.SetAxisValue(Xbox360Axis.LeftThumbX, Axis(p.LeftX));
            _controller.SetAxisValue(Xbox360Axis.LeftThumbY, Axis(p.LeftY));
            _controller.SetAxisValue(Xbox360Axis.RightThumbX, Axis(p.RightX));
            _controller.SetAxisValue(Xbox360Axis.RightThumbY, Axis(p.RightY));
            _controller.SubmitReport();
            if (PlayerIndex < 0) RefreshPlayerIndex();
            _lastReport = report;
            _vigemReports++;
            LastReportAt = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            LastError = FriendlyError(ex);
            Dispose();
        }
    }

    // PadState uses Xbox names for the face buttons by position: A = Cross, B = Circle, X = Square, Y = Triangle.
    private static void UpdateDualShock4(IDualShock4Controller pad, PadState p)
    {
        pad.SetButtonState(DualShock4Button.Cross, p.A);
        pad.SetButtonState(DualShock4Button.Circle, p.B);
        pad.SetButtonState(DualShock4Button.Square, p.X);
        pad.SetButtonState(DualShock4Button.Triangle, p.Y);
        pad.SetButtonState(DualShock4Button.ShoulderLeft, p.LeftShoulder);
        pad.SetButtonState(DualShock4Button.ShoulderRight, p.RightShoulder);
        pad.SetButtonState(DualShock4Button.TriggerLeft, p.LeftTrigger > .05);
        pad.SetButtonState(DualShock4Button.TriggerRight, p.RightTrigger > .05);
        pad.SetButtonState(DualShock4Button.ThumbLeft, p.LeftThumb);
        pad.SetButtonState(DualShock4Button.ThumbRight, p.RightThumb);
        pad.SetButtonState(DualShock4Button.Options, p.Start);
        pad.SetButtonState(DualShock4Button.Share, p.Back);
        pad.SetButtonState(DualShock4SpecialButton.Ps, p.Guide);
        pad.SetButtonState(DualShock4SpecialButton.Touchpad, p.Touchpad);
        pad.SetDPadDirection(DPad(p.Up, p.Down, p.Left, p.Right));
        pad.SetSliderValue(DualShock4Slider.LeftTrigger, Trigger(p.LeftTrigger));
        pad.SetSliderValue(DualShock4Slider.RightTrigger, Trigger(p.RightTrigger));
        pad.SetAxisValue(DualShock4Axis.LeftThumbX, ByteAxis(p.LeftX));
        pad.SetAxisValue(DualShock4Axis.LeftThumbY, ByteAxis(-p.LeftY)); // DualShock 4: 0 is up
        pad.SetAxisValue(DualShock4Axis.RightThumbX, ByteAxis(p.RightX));
        pad.SetAxisValue(DualShock4Axis.RightThumbY, ByteAxis(-p.RightY));
        pad.SubmitReport();
    }

    internal static DualShock4DPadDirection DPad(bool up, bool down, bool left, bool right) => (up && !down, down && !up, left && !right, right && !left) switch
    {
        (true, _, true, _) => DualShock4DPadDirection.Northwest,
        (true, _, _, true) => DualShock4DPadDirection.Northeast,
        (_, true, true, _) => DualShock4DPadDirection.Southwest,
        (_, true, _, true) => DualShock4DPadDirection.Southeast,
        (true, _, _, _) => DualShock4DPadDirection.North,
        (_, true, _, _) => DualShock4DPadDirection.South,
        (_, _, true, _) => DualShock4DPadDirection.West,
        (_, _, _, true) => DualShock4DPadDirection.East,
        _ => DualShock4DPadDirection.None,
    };

    internal static byte ByteAxis(double value) => (byte)Math.Round((Math.Clamp(value, -1, 1) + 1) * 127.5);

    private static byte Trigger(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * byte.MaxValue);
    private static short Axis(double value) => value >= 0
        ? (short)Math.Round(Math.Clamp(value, 0, 1) * short.MaxValue)
        : (short)Math.Round(Math.Clamp(value, -1, 0) * -short.MinValue);

    private static string FriendlyError(Exception ex)
    {
        // The library's exceptions carry no text of their own, only a type.
        return ex switch
        {
            VigemBusNotFoundException => "درایور ViGEmBus نصب نیست؛ بازی‌های XInput خروجی برنامه را نمی‌بینند.",
            VigemBusVersionMismatchException => "نسخهٔ درایور ViGEmBus با این برنامه جور نیست؛ آن را به‌روز کنید.",
            VigemBusAccessFailedException => "درایور ViGEmBus پاسخ نداد؛ ویندوز را یک بار دوباره راه‌اندازی کنید.",
            VigemNoFreeSlotException => "ویندوز جای خالی برای دستهٔ مجازی ندارد؛ دسته‌های مجازی برنامه‌های دیگر را ببندید.",
            _ => $"خروجی XInput ساخته نشد: {ex.GetBaseException().Message}",
        };
    }

    public void RefreshPlayerIndex()
    {
        if (!_vigemConnected || _controller == null) return;
        try { PlayerIndex = _controller.UserIndex; }
        catch { PlayerIndex = -1; }
    }

    private void DisposeViGEm()
    {
        try { _controller?.Disconnect(); } catch { }
        try { _ds4?.Disconnect(); } catch { }
        try { _client?.Dispose(); } catch { }
        _controller = null;
        _ds4 = null;
        _client = null;
        _vigemConnected = false;
        PlayerIndex = -1;
    }

    public void Dispose()
    {
        Interlocked.Increment(ref _generation);
        _lastReport = null;
        DisposeViGEm();
    }
}
