using DualSenseStudio.App.Models;

namespace DualSenseStudio.App.Services;

/// <summary>Input reports of a DualSense as they arrive. Read: length, 0 on timeout, -1 when it is gone.</summary>
internal interface IPadReports : IDisposable
{
    bool Bluetooth { get; }
    int Read(byte[] report, int timeoutMs);
}

/// <summary>The buttons, sticks and triggers in a DualSense input report, as the preview draws them.</summary>
internal static class InputView
{
    /// <summary>
    /// Wired pads send report 0x01 with triggers before buttons. Over Bluetooth it is 0x31 with the same layout
    /// one byte later, or, before anything asked for full reports, a short 0x01 with the triggers last.
    /// </summary>
    public static bool Read(ReadOnlySpan<byte> report, bool bluetooth, PadState pad)
    {
        if (report.Length < 1) return false;
        ReadOnlySpan<byte> sticks, triggers, buttons;
        if (report[0] == 0x31)
        {
            // Byte 1 bit 1 marks microphone audio instead of pad state.
            if (!bluetooth || report.Length < 12 || (report[1] & 0x02) != 0) return false;
            sticks = report.Slice(2, 4); triggers = report.Slice(6, 2); buttons = report.Slice(9, 3);
        }
        else if (report[0] != 0x01) return false;
        else if (bluetooth)
        {
            if (report.Length < 10) return false;
            sticks = report.Slice(1, 4); buttons = report.Slice(5, 3); triggers = report.Slice(8, 2);
        }
        else
        {
            if (report.Length < 11) return false;
            sticks = report.Slice(1, 4); triggers = report.Slice(5, 2); buttons = report.Slice(8, 3);
        }
        pad.LeftX = Axis(sticks[0]); pad.LeftY = -Axis(sticks[1]); pad.RightX = Axis(sticks[2]); pad.RightY = -Axis(sticks[3]);
        pad.LeftTrigger = triggers[0] / 255d; pad.RightTrigger = triggers[1] / 255d;
        var hat = buttons[0] & 0x0F;
        pad.Up = hat is 0 or 1 or 7; pad.Right = hat is 1 or 2 or 3; pad.Down = hat is 3 or 4 or 5; pad.Left = hat is 5 or 6 or 7;
        bool Bit(byte value, int mask) => (value & mask) != 0;
        pad.X = Bit(buttons[0], 0x10); pad.A = Bit(buttons[0], 0x20); pad.B = Bit(buttons[0], 0x40); pad.Y = Bit(buttons[0], 0x80);
        pad.LeftShoulder = Bit(buttons[1], 0x01); pad.RightShoulder = Bit(buttons[1], 0x02);
        pad.Back = Bit(buttons[1], 0x10); pad.Start = Bit(buttons[1], 0x20);
        pad.LeftThumb = Bit(buttons[1], 0x40); pad.RightThumb = Bit(buttons[1], 0x80);
        pad.Guide = Bit(buttons[2], 0x01); pad.Touchpad = Bit(buttons[2], 0x02);
        // The short Bluetooth report counts packets in the bits above; it has no mute, Fn or back buttons.
        var full = !bluetooth || report[0] == 0x31;
        pad.Mic = full && Bit(buttons[2], 0x04);
        pad.LeftFn = full && Bit(buttons[2], 0x10); pad.RightFn = full && Bit(buttons[2], 0x20);
        pad.LeftBack = full && Bit(buttons[2], 0x40); pad.RightBack = full && Bit(buttons[2], 0x80);
        return true;
    }

    private static double Axis(byte v) => Math.Clamp((v - 128) / 127d, -1, 1);
}

/// <summary>
/// Watches the controller while a game has it (native mode), only so the live preview keeps moving. It holds a
/// read-only handle, which cannot send the pad anything: the game's haptics, triggers and light are untouched.
/// Windows gives every handle its own copy of the reports, so the game misses none. Closed when no one looks.
/// </summary>
internal sealed class NativePadView : IDisposable
{
    private const int FrameMs = 15, RetryMs = 2000;
    private readonly Func<IPadReports?> _open;
    private readonly AutoResetEvent _wake = new(false);
    private readonly PadState _state = new();
    private Thread? _thread;
    private volatile bool _wanted, _stop;
    private bool _fresh;

    public NativePadView(Func<IPadReports?> open) => _open = open;

    /// <summary>Called from the input loop every cycle; the thread exists only once someone has looked.</summary>
    public void Watch(bool wanted)
    {
        if (_wanted == wanted || _stop) return;
        _wanted = wanted;
        if (wanted && _thread == null)
        {
            _thread = new Thread(Run) { IsBackground = true, Name = "DualSense preview in native mode" };
            _thread.Start();
        }
        _wake.Set();
    }

    public bool CopyTo(PadState pad)
    {
        lock (_state)
        {
            if (!_fresh) return false;
            pad.CopyFrom(_state);
            return true;
        }
    }

    private void Run()
    {
        var report = new byte[128];
        while (!_stop)
        {
            if (!_wanted) { _wake.WaitOne(); continue; }
            try
            {
                using var pad = _open();
                while (pad != null && _wanted && !_stop)
                {
                    var n = pad.Read(report, 250);
                    if (n < 0) break;
                    if (n > 0) lock (_state) _fresh |= InputView.Read(report.AsSpan(0, n), pad.Bluetooth, _state);
                    // The screen needs about 30 states a second, the pad sends 250 or more.
                    if (n > 0) _wake.WaitOne(FrameMs);
                }
            }
            catch (Exception ex) { AppLog.Error("Native mode preview", ex); }
            lock (_state) { _fresh = false; _state.Reset(); }
            if (_wanted && !_stop) _wake.WaitOne(RetryMs);
        }
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        if (_thread?.Join(2000) != false) _wake.Dispose();
    }
}
