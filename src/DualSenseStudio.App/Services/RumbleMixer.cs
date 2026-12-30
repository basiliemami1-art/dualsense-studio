using System.Diagnostics;
using DualSenseStudio.App.Models;

namespace DualSenseStudio.App.Services;

// The feedback callback only queues the command with its arrival time; all effects run on the input thread.
public sealed class RumbleMixer
{
    private readonly object _gate = new();
    private readonly Queue<(byte Low, byte High, long At)> _events = new();
    private readonly List<(byte Low, byte High, long At)> _drained = [];
    private byte _low, _high;
    private ushort _sentLow, _sentHigh;
    private long _lastSend;
    private long _testUntil;
    private byte _testLow, _testHigh;
    public long FeedbackCount => Interlocked.Read(ref _feedbackCount);
    private long _feedbackCount;
    public string Status { get; private set; } = "لرزش: آماده";

    /// <summary>
    /// One command from the game (ViGEm thread). Every command is kept, in order, with the moment it came:
    /// the HD lane places each at its own time, so a pulse shorter than one input tick is not lost.
    /// </summary>
    public void Receive(byte low, byte high)
    {
        lock (_gate)
        {
            if (_events.Count >= 64) _events.Dequeue();
            _events.Enqueue((low, high, Stopwatch.GetTimestamp()));
        }
        Interlocked.Increment(ref _feedbackCount);
    }

    public void Test(bool low, bool high, long now)
    {
        _testLow = low ? (byte)190 : (byte)0;
        _testHigh = high ? (byte)190 : (byte)0;
        _testUntil = now + 650;
    }

    public void Reset(Action<ushort, ushort, uint> send)
    {
        lock (_gate) _events.Clear();
        _low = _high = 0; _testUntil = 0;
        _sentLow = _sentHigh = 0;
        send(0, 0, 0);
        Status = "لرزش: متوقف";
    }

    /// <summary>Silences the previous output path; the next tick replays the current effect on the new one.</summary>
    public void Handover(Func<ushort, ushort, uint, bool> previous)
    {
        previous(0, 0, 0);
        _sentLow = _sentHigh = 0;
    }

    /// <param name="timed">
    /// The HD lane: receives every command since the last tick with its arrival time (Stopwatch ticks).
    /// <paramref name="send"/> then only renews a long effect. Without it (SDL rumble) only the latest
    /// command matters, as rumble motors cannot play anything shorter than a tick anyway.
    /// </param>
    public void Tick(long now, AppSettings settings, bool connected, Func<ushort, ushort, uint, bool> send,
        Action<ushort, ushort, uint, long>? timed = null)
    {
        _drained.Clear();
        lock (_gate) while (_events.Count > 0) _drained.Add(_events.Dequeue());
        if (_drained.Count > 0) { _low = _drained[^1].Low; _high = _drained[^1].High; }
        var testing = now < _testUntil;
        var muted = settings.MuteGameRumble || settings.NativeHapticsPassthrough || !connected;
        if (muted) { _low = _high = 0; _testUntil = 0; }
        var low = muted ? (ushort)0 : Scale(testing ? _testLow : _low, settings.RumblePercent, settings.LowRumblePercent, settings.RumbleTexture);
        var high = muted ? (ushort)0 : Scale(testing ? _testHigh : _high, settings.RumblePercent, settings.HighRumblePercent, settings.RumbleTexture);
        if (timed != null && !muted && !testing && _drained.Count > 0)
        {
            foreach (var (l, h, at) in _drained)
            {
                var sl = Scale(l, settings.RumblePercent, settings.LowRumblePercent, settings.RumbleTexture);
                var sh = Scale(h, settings.RumblePercent, settings.HighRumblePercent, settings.RumbleTexture);
                timed(sl, sh, sl == 0 && sh == 0 ? 0u : 300u, at);
            }
            _sentLow = low; _sentHigh = high; _lastSend = now;
            Status = $"لرزش: بازی · بم {low * 100 / 65535}٪ · ریز {high * 100 / 65535}٪";
            return;
        }
        var changed = low != _sentLow || high != _sentHigh;
        // XInput is a latched state. Renew long effects until a zero command arrives.
        // Finite 300 ms packets stop naturally if this process dies or loses its device.
        if (!changed && (low == 0 && high == 0 || now - _lastSend < 100)) return;
        var ok = send(low, high, low == 0 && high == 0 ? 0u : 300u);
        _sentLow = low; _sentHigh = high; _lastSend = now;
        Status = ok ? $"لرزش: {(testing ? "آزمایش" : "بازی")} · بم {low * 100 / 65535}٪ · ریز {high * 100 / 65535}٪" : "لرزش: ارسال ناموفق؛ اتصال دسته را بررسی کنید";
    }

    /// <summary>The level the game asks for right now (0-1), before the user's scaling: drives trigger vibration.</summary>
    public float GameLevel(long now) => now < _testUntil ? 0 : Math.Max(_low, _high) / 255f;
    public (byte Low, byte High) GameMotors => (_low, _high);

    public static ushort Scale(byte value, int master, int channel, int texture)
        => (ushort)Math.Round(Level(value / 255d, master, channel, texture) * 65535);

    /// <summary>The same for a level of 0-1, as the bridge has it.</summary>
    public static float Scale(float value, int master, int channel, int texture) => (float)Level(value, master, channel, texture);

    private static double Level(double v, int master, int channel, int texture)
    {
        if (v <= 0) return 0;
        v = texture switch { 1 => Math.Pow(v, 1.35), 2 => Math.Pow(v, .75), _ => v };
        return Math.Clamp(v * Math.Clamp(master, 0, 100) / 100d * Math.Clamp(channel, 0, 150) / 100d, 0, 1);
    }
}
