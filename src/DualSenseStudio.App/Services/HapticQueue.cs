using System.Diagnostics;

namespace DualSenseStudio.App.Services;

/// <summary>
/// The packets waiting for the Bluetooth pacer: haptics plus, when the speaker plays, its Opus block.
/// Slots are allocated once and copied in and out under the lock, so no buffer is shared with a packet
/// still being sent. Each packet carries the time it was queued, so the pacer can report how old the
/// haptics are when they leave.
///
/// Depth follows the link: playback starts once <see cref="Cushion"/> packets wait (2, raised to at most 4
/// after underruns while the game was still producing, lowered again after 30 s without one). When the
/// queue has held one packet more than the cushion needs for a whole second (the game's audio clock
/// running a little faster than ours, or a burst that never drained), <see cref="Speedup"/> asks the
/// producer to consume the stream 1 % faster, which removes the standing packet smoothly in about two
/// seconds instead of skipping 21 ms of the game's haptics. Only a queue standing two or more packets
/// too deep for a second still loses its oldest packet, one per second, so a hit never arrives up to
/// 171 ms late. A full queue still drops its oldest packet.
/// </summary>
internal sealed class HapticQueue
{
    public const int Capacity = 8, MinCushion = 2, MaxCushion = 4;
    /// <summary>Pops in one trim window: about one second of packets.</summary>
    internal const int TrimWindow = 47;
    // Five packet periods leave one period of scheduling slack above the largest startup cushion.
    internal static readonly long MaxAgeTicks = Stopwatch.Frequency * (MaxCushion + 1) * OpusSpeaker.InputFrames / 48000;
    private const long CalmMs = 30_000;

    public enum Pop { Sent, Waiting, RanDry }

    private sealed class Slot
    {
        public readonly byte[] Haptics = new byte[Ds5Bluetooth.HapticBytes];
        public readonly byte[] Speaker = new byte[Ds5Bluetooth.SpeakerBytes];
        public bool HasSpeaker, Felt;
        public long QueuedAt;
    }

    private readonly Slot[] _slots = Enumerable.Range(0, Capacity).Select(_ => new Slot()).ToArray();
    private readonly object _lock = new();
    private int _head, _count, _windowPops, _windowMin = int.MaxValue, _cushion = MinCushion;
    private bool _started;
    private long _lastUnderrun = long.MinValue / 2;

    public int Count { get { lock (_lock) return _count; } }
    /// <summary>Packets the queue must hold before playback starts.</summary>
    private long _previousArrival;
    private double _jitter;
    private int _jitterRun;
    internal double JitterMs { get { lock (_lock) return _jitter; } }
    public int Cushion { get { lock (_lock) return _cushion; } }
    /// <summary>Oldest packets dropped because the queue was full.</summary>
    public long Overflows { get; private set; }
    /// <summary>Oldest packets dropped because the queue stood too deep for a second.</summary>
    public long Trimmed { get; private set; }

    public long Expired { get; private set; }
    /// <summary>One-second windows in which the producer was asked to run 1 % faster.</summary>
    public long SpeedupWindows { get; private set; }

    private volatile bool _speedup;
    /// <summary>
    /// The queue stood one packet deeper than its cushion for the last second: the producer should
    /// consume its stream slightly faster until it is back. Read from the producer thread.
    /// </summary>
    public bool Speedup => _speedup;

    /// <summary>Whether the last packet <see cref="TryPop"/> sent carries the game's own (non-silent) haptics.</summary>
    public bool LastFelt { get; private set; }

    /// <summary>
    /// Queues one packet; an empty speaker span means the speaker is silent. <paramref name="felt"/>: the
    /// haptics are the game's own and not silent, decided before 8-bit rounding (quiet textures may round
    /// to sparse steps).
    /// </summary>
    public void Push(ReadOnlySpan<byte> haptics, ReadOnlySpan<byte> speaker, long now, bool felt = true)
    {
        lock (_lock)
        {
            // Sustained late packets, not an isolated burst or the first packet after silence.
            if (_previousArrival > 0 && now > _previousArrival)
            {
                var interval = (now - _previousArrival) * 1000d / Stopwatch.Frequency;
                if (interval > 120) { _jitter = 0; _jitterRun = 0; }
                else
                {
                    _jitter += (Math.Abs(interval - 1000d * OpusSpeaker.InputFrames / 48000) - _jitter) / 16;
                    if (interval > 30 && _count < 2 && _jitter > 7) _jitterRun++;
                    else if (interval >= 12 || _count >= 3) _jitterRun = Math.Max(0,_jitterRun-1);
                    if (_jitterRun >= 5 && _cushion < 3)
                    {
                        _cushion = Math.Max(_cushion, 3);
                        _lastUnderrun = Environment.TickCount64;
                        _jitterRun = 0;
                    }
                }
            }
            _previousArrival = now;
            if (_count == Capacity) { Advance(); Overflows++; }
            var slot = _slots[(_head + _count) % Capacity];
            haptics.CopyTo(slot.Haptics);
            slot.HasSpeaker = !speaker.IsEmpty;
            if (slot.HasSpeaker) speaker.CopyTo(slot.Speaker);
            slot.Felt = felt;
            slot.QueuedAt = now;
            _count++;
        }
    }

    /// <summary>
    /// The next packet for the pad, copied into the caller's buffers; age is how long it waited, in
    /// Stopwatch ticks. Waiting: nothing to send yet (still filling the cushion). RanDry: the queue
    /// was playing and is now empty.
    /// </summary>
    public Pop TryPop(Span<byte> haptics, Span<byte> speaker, out bool hasSpeaker, out long age, long now)
    {
        hasSpeaker = false; age = 0;
        lock (_lock)
        {
            while (_count > 0 && now - _slots[_head].QueuedAt > MaxAgeTicks)
            {
                Advance();
                Expired++;
                ResetWindow();
            }
            if (!_started && _count >= _cushion) _started = true;
            if (!_started) return Pop.Waiting;
            if (_count == 0) { _started = false; ResetWindow(); _speedup = false; return Pop.RanDry; }
            var slot = _slots[_head];
            slot.Haptics.CopyTo(haptics);
            hasSpeaker = slot.HasSpeaker;
            if (hasSpeaker) slot.Speaker.CopyTo(speaker);
            LastFelt = slot.Felt;
            age = Math.Max(0, now - slot.QueuedAt);
            Advance();
            _windowMin = Math.Min(_windowMin, _count);
            if (++_windowPops >= TrimWindow)
            {
                // Never fewer than the cushion minus one left after a pop: the rest is standing delay.
                var excess = _windowMin - (_cushion - 1);
                if (excess >= 2 && _count > 0) { Advance(); Trimmed++; }
                _speedup = excess >= 1;
                if (_speedup) SpeedupWindows++;
                ResetWindow();
            }
            return Pop.Sent;
        }
    }

    /// <summary>The queue ran dry while the game was still producing: wait for one more packet next time.</summary>
    public void Underrun(long nowMs)
    {
        lock (_lock) { _cushion = Math.Min(MaxCushion, _cushion + 1); _lastUnderrun = nowMs; }
    }

    /// <summary>Called now and then: after 30 calm seconds the cushion steps back down.</summary>
    public void Relax(long nowMs)
    {
        lock (_lock)
            if (_cushion > MinCushion && nowMs - _lastUnderrun > CalmMs) { _cushion--; _lastUnderrun = nowMs; }
    }

    public void Clear()
    {
        lock (_lock) { _previousArrival = _jitterRun = 0; _jitter = 0; _head = _count = 0; _started = false; ResetWindow(); _speedup = false; }
    }

    private void Advance() { _head = (_head + 1) % Capacity; _count--; }
    private void ResetWindow() { _windowPops = 0; _windowMin = int.MaxValue; }

    public static double Ms(long ticks) => ticks * 1000d / Stopwatch.Frequency;
}

/// <summary>Per-second packet ages for the log and the status line: median and 95th percentile.</summary>
internal sealed class AgeStats
{
    private readonly double[] _ages = new double[256];
    private int _count;

    public void Add(double ms) { if (_count < _ages.Length) _ages[_count++] = ms; }
    public int Count => _count;

    public QueueDelay? TakeDisplayDelay()
    {
        if (_count == 0) return null;
        var (median, p95) = Take();
        return new((int)Math.Round(median), (int)Math.Round(p95));
    }

    /// <summary>Median and 95th percentile of what was added since the last call, then starts again.</summary>
    public (double Median, double P95) Take()
    {
        if (_count == 0) return (0, 0);
        var span = _ages.AsSpan(0, _count);
        span.Sort();
        var result = (span[(_count - 1) / 2], span[Math.Min(_count - 1, (int)Math.Ceiling(_count * .95) - 1)]);
        _count = 0;
        return result;
    }
}
