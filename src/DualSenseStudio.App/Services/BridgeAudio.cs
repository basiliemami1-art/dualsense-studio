using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DualSenseStudio.App.Services;

/// <summary>Timestamp motor changes at ingress, including stops between two Bluetooth packets.</summary>
internal sealed class BridgeRumble
{
    private readonly RumbleTimeline _timeline = new();
    private readonly RumbleSynth _synth = new();
    private readonly HapticDecimator _filter = new();
    private readonly float[] _left = new float[OpusSpeaker.InputFrames], _right = new float[OpusSpeaker.InputFrames];
    private bool _playing;

    public void Push(byte low, byte high, long at) =>
        _timeline.Push(low / 255f, high / 255f, long.MaxValue, at);

    public bool Render(long now, bool suppressed, Models.StudioPatch? patch, Span<byte> output, RumbleFeel? feel = null)
    {
        if (feel != null)
        {
            _synth.Feel = feel;
            _synth.Style = feel.Style;
            _synth.LowHz = Math.Clamp(feel.LowHz, 20, 400);
            _synth.HighHz = Math.Clamp(feel.HighHz, 20, 400);
        }
        if (_synth.Patch?.Enabled != patch?.Enabled) _synth.Reset();
        _synth.Patch = patch;
        if (!_playing && _timeline.Pending == 0)
        {
            _timeline.RestartWindow();
            return false;
        }
        if (suppressed)
        {
            _timeline.Clear();
            _synth.Reset();
            _filter.Reset();
            _playing = false;
            return false;
        }
        Array.Clear(_left);
        Array.Clear(_right);
        _timeline.Render(_synth, _left, _right, now, Stopwatch.Frequency / 48000d);
        for (var i = 0; i < _left.Length; i++)
        {
            _left[i] = ControllerAudio.SoftClip(_left[i]);
            _right[i] = ControllerAudio.SoftClip(_right[i]);
        }
        _filter.Process(_left, _right, output);
        _playing = _synth.Active || _timeline.Level > 0;
        if (!_playing) _filter.Reset();
        return output.ContainsAnyExcept((byte)0);
    }
}

/// <summary>
/// The game's 4-channel stream to the pad: channels 3-4 become 3 kHz haptics (anti-alias FIR), channels
/// 1-2 the speaker (Opus). Packets leave at a steady 21.33 ms with a two-packet cushion, because the
/// stream arrives in bursts; silence closes the lane so nothing is sent while the game is quiet.
/// A game that only drives plain rumble can have its two motor levels played here as haptics instead.
/// </summary>
internal sealed class BridgeAudio : IDisposable
{
    private const int Frames = OpusSpeaker.InputFrames, HoldPackets = 24;
    /// <summary>A game that has written nothing for this long left its rumble behind (exit or crash).</summary>
    internal const int AbandonedRumbleMs = 15000;
    private readonly BridgeSession _session;
    private readonly HapticDecimator _decimator = new();
    private readonly OpusSpeaker _opus = new();
    private readonly float[] _left = new float[Frames], _right = new float[Frames], _speaker = new float[Frames * 2];
    // Producer buffers (Feed thread) and pacer buffers, each allocated once.
    private readonly byte[] _packHaptics = new byte[Ds5Bluetooth.HapticBytes], _packSpeaker = new byte[Ds5Bluetooth.SpeakerBytes];
    private readonly byte[] _sendHaptics = new byte[Ds5Bluetooth.HapticBytes], _sendSpeaker = new byte[Ds5Bluetooth.SpeakerBytes];
    private readonly byte[] _rumbleHaptics = new byte[Ds5Bluetooth.HapticBytes];
    private readonly HapticQueue _queue = new();
    private readonly AgeStats _ages = new(), _nativeAges = new();
    private readonly Thread _pacer;
    private volatile bool _stop, _producing;
    // Detach the old command timeline on USB/IP disconnect; only the pacer renders it.
    private BridgeRumble _rumble = new();
    private int _peaks;
    public (float Left, float Right) Peaks
    {
        get
        {
            var pair = Interlocked.Exchange(ref _peaks, 0);
            return ((pair & 255) / 128f, (pair >> 8) / 128f);
        }
    }

    private void MeasurePacket()
    {
        int left = 0, right = 0;
        for (var i = 0; i < _sendHaptics.Length; i += 2)
        {
            left = Math.Max(left, Math.Abs((int)(sbyte)_sendHaptics[i]));
            right = Math.Max(right, Math.Abs((int)(sbyte)_sendHaptics[i + 1]));
        }
        // Preserve brief hits between UI snapshots, even if the next packet is silent.
        int before, after;
        do
        {
            before = Volatile.Read(ref _peaks);
            after = Math.Max(left, before & 255) | Math.Max(right, before >> 8) << 8;
        } while (Interlocked.CompareExchange(ref _peaks, after, before) != before);
    }
    private long _gameHapticsAt = long.MinValue / 2, _synthAt = long.MinValue / 2;
    private int _filled, _quietHaptics = HoldPackets + 1, _quietSpeaker = HoldPackets + 1;
    private long _statStart = Environment.TickCount64, _statFrames, _statSentAt;
    private float _statSpeaker, _statHapticL, _statHapticR;
    private QueueDelay? _nativeQueueDelay;

    public long Sent { get; private set; }
    public long Underruns { get; private set; }
    public bool SpeakerActive { get; private set; }
    /// <summary>The game streamed non-silent haptics in the last half second.</summary>
    public bool GameHapticsActive => Environment.TickCount64 - Interlocked.Read(ref _gameHapticsAt) < 500;
    /// <summary>The game's plain rumble was played as haptics in the last half second.</summary>
    public bool SynthActive => Environment.TickCount64 - Interlocked.Read(ref _synthAt) < 500;
    /// <summary>How long packets waited in the queue over the last second: median and 95th percentile, ms.</summary>
    public QueueDelay? NativeQueueDelay => Volatile.Read(ref _nativeQueueDelay);
    /// <summary>Packets dropped to keep haptics fresh (full queue, or a queue that stood too deep).</summary>
    public long Dropped => _queue.Overflows + _queue.Trimmed + _queue.Expired;

    /// <summary>The game's plain rumble motors (0-255), held until it sends new levels, as on the pad itself.</summary>
    public void SetRumble(byte low, byte high) => Volatile.Read(ref _rumble).Push(low, high, Stopwatch.GetTimestamp());

    public BridgeAudio(BridgeSession session)
    {
        _session = session;
        _pacer = new Thread(Pace) { IsBackground = true, Name = "DualSense Bluetooth audio pacer" };
        _pacer.Start();
    }

    /// <summary>
    /// How much faster than real time the stream is consumed while the queue stands one packet too deep:
    /// 1 % removes a 21.33 ms packet in about two seconds. That shifts the speaker's pitch by a sixth of a
    /// semitone for those seconds, below what is heard on the pad's speaker, and never skips a haptic.
    /// </summary>
    internal const double SpeedupRatio = 1.01;
    private readonly FrameResampler _resampler = new(4);
    private readonly float[] _current = new float[4], _resampled = new float[4];

    /// <summary>48 kHz, 4 x s16le frames, in the order the game played them.</summary>
    public void Feed(ReadOnlySpan<byte> pcm)
    {
        for (var at = 0; at + 8 <= pcm.Length; at += 8)
        {
            for (var ch = 0; ch < 4; ch++) _current[ch] = (short)(pcm[at + ch * 2] | pcm[at + ch * 2 + 1] << 8) / 32768f;
            _statSpeaker = Math.Max(_statSpeaker, Math.Max(Math.Abs(_current[0]), Math.Abs(_current[1])));
            _statHapticL = Math.Max(_statHapticL, Math.Abs(_current[2]));
            _statHapticR = Math.Max(_statHapticR, Math.Abs(_current[3]));
            _statFrames++;
            if (!_resampler.Next(_current, _queue.Speedup ? SpeedupRatio : 1, _resampled)) continue;
            _speaker[_filled * 2] = _resampled[0]; _speaker[_filled * 2 + 1] = _resampled[1];
            _left[_filled] = _resampled[2]; _right[_filled] = _resampled[3];
            if (++_filled == Frames) { _filled = 0; Pack(); }
        }
        if (Environment.TickCount64 - _statStart >= 1000)
        {
            static string Db(float v) => v <= 0 ? "silent" : $"{20 * Math.Log10(v):0} dB";
            BridgeLog.Write($"audio {(Environment.TickCount64 - _statStart) / 1000d:0.0}s: {_statFrames} frames · speaker peak {Db(_statSpeaker)} · haptic peak L {Db(_statHapticL)} R {Db(_statHapticR)} · Bluetooth packets {Sent - _statSentAt} · underruns {Underruns}");
            _statStart = Environment.TickCount64; _statFrames = 0; _statSentAt = Sent;
            _statSpeaker = _statHapticL = _statHapticR = 0;
        }
    }

    public void Flush(bool disconnected)
    {
        _filled = 0;
        _resampler.Reset();
        _decimator.Reset();
        _producing = false;
        _queue.Clear();
        Interlocked.Exchange(ref _gameHapticsAt, long.MinValue / 2);
        if (disconnected)
        {
            Interlocked.Exchange(ref _rumble, new BridgeRumble());
            Interlocked.Exchange(ref _synthAt, long.MinValue / 2);
            Interlocked.Exchange(ref _peaks, 0);
        }
    }

    private void Pack()
    {
        var haptics = _packHaptics;
        _decimator.Process(_left, _right, haptics);
        var peak = 0f;
        foreach (var v in _speaker) peak = Math.Max(peak, Math.Abs(v));
        // Decided on the filtered signal, not the 8-bit bytes: a very quiet texture may round to only a
        // few steps per packet and is still the game's haptics, not silence.
        var felt = _decimator.LastPeak >= HapticDecimator.FeltThreshold;
        if (felt) { Interlocked.Exchange(ref _gameHapticsAt, Environment.TickCount64); if (!_session.OwnTest) _session.Drive.Haptic(Frames); }
        // Vibration switched off by the player: what the game sent still counts as its own, but is not played.
        if (felt && _session.Options.Vibration == 3) { Array.Clear(haptics); felt = false; }
        if (peak > 1e-4f) _session.Drive.Speaker(Frames);
        _quietHaptics = felt ? 0 : _quietHaptics + 1;
        _quietSpeaker = peak > 1e-4f ? 0 : _quietSpeaker + 1;
        var speakerOn = _quietSpeaker <= HoldPackets;
        // The stream went quiet: the queue may now run dry, and that is the end of a burst, not an underrun.
        if (_quietHaptics > HoldPackets && !speakerOn) { _producing = false; return; }
        var speaker = Span<byte>.Empty;
        if (speakerOn) { _opus.Encode(_speaker, _packSpeaker); speaker = _packSpeaker; }
        _queue.Push(haptics, speaker, Stopwatch.GetTimestamp(), felt);
        _producing = true;
    }

    /// <summary>One packet of the game's plain rumble as haptics into _rumbleHaptics; false when there is nothing to play.</summary>
    private bool RenderRumble(long now, bool nativePacket)
    {
        var options = _session.Options;
        var suppressed = nativePacket || GameHapticsActive || !options.HdRumble || options.Vibration == 3
            || Environment.TickCount64 - _session.LastCommand > AbandonedRumbleMs;
        if (!Volatile.Read(ref _rumble).Render(now, suppressed, options.Studio, _rumbleHaptics, options.Feel)) return false;
        _session.Drive.Synth(Frames);
        Interlocked.Exchange(ref _synthAt, Environment.TickCount64);
        return true;
    }

    private void Pace()
    {
        var mmcss = InputClock.Prioritize("Pro Audio");
        using var clock = new InputClock();
        var period = Stopwatch.Frequency * (double)Frames / 48000;
        var next = (double)Stopwatch.GetTimestamp();
        var packet = new byte[Ds5Bluetooth.AudioLength];
        bool laneOpen = false, routed = false, headphone = false;
        var counter = 0;
        var routeVersion = _session.RouteVersion;
        long idleSince = Environment.TickCount64, statAt = Environment.TickCount64, statSent = 0, statUnderruns = 0, statDropped = 0;
        var cpu = System.Diagnostics.Process.GetCurrentProcess();
        var cpuAt = cpu.TotalProcessorTime;
        while (!_stop)
        {
            var wait = (next - Stopwatch.GetTimestamp()) * 1000 / Stopwatch.Frequency;
            if (wait > 0) { clock.Wait(Math.Min(wait, 5)); continue; }
            next += period;
            var now = Stopwatch.GetTimestamp();
            var popped = _queue.TryPop(_sendHaptics, _sendSpeaker, out var hasSpeaker, out var age, now);
            // Running dry while the game is still producing is an underrun; the end of its sound is not.
            if (popped == HapticQueue.Pop.RanDry && laneOpen && _producing) { Underruns++; _queue.Underrun(Environment.TickCount64); }
            if (popped == HapticQueue.Pop.Sent) _ages.Add(HapticQueue.Ms(age));
            var has = popped == HapticQueue.Pop.Sent;
            var nativeHaptics = has && _queue.LastFelt;
            if (next < now - period * 4) next = now + period;
            if (RenderRumble(now, nativeHaptics))
            {
                // Only into silence: the game's own haptics always win.
                if (!has) { has = true; hasSpeaker = false; _rumbleHaptics.CopyTo(_sendHaptics, 0); }
                else if (!nativeHaptics) _rumbleHaptics.CopyTo(_sendHaptics, 0);
            }
            var ms = Environment.TickCount64;
            if (ms - statAt >= 1000) LogSecond(ref statAt, ref statSent, ref statUnderruns, ref statDropped, cpu, ref cpuAt, laneOpen, ms);
            if (!has)
            {
                if (laneOpen && ms - idleSince > 500) { laneOpen = routed = false; SpeakerActive = false; }
                continue;
            }
            idleSince = ms;
            if (!laneOpen) { _session.Write(Ds5Bluetooth.AudioSetup(_session.NextSeq(), false, _session.Options.MotorPower)); laneOpen = true; }
            // Headphones plugged or unplugged, or their volume changed: the route goes out again.
            if (routeVersion != _session.RouteVersion) { routeVersion = _session.RouteVersion; routed = false; }
            if (hasSpeaker && !routed) { var (route, jack) = _session.SpeakerRoute(); _session.Write(route); headphone = jack; routed = true; }
            if (!hasSpeaker) routed = false;
            SpeakerActive = hasSpeaker;
            Ds5Bluetooth.AudioPacket(packet, _session.NextSeq(), counter, _sendHaptics, hasSpeaker ? _sendSpeaker : [], headphone, _session.MicrophoneOn);
            counter = (counter + 2) & 0xFF;
            if (_session.Write(packet))
            {
                MeasurePacket();
                Sent++;
                if (nativeHaptics) _nativeAges.Add(HapticQueue.Ms(age));
            }
        }
        InputClock.Restore(mmcss);
    }

    /// <summary>
    /// Once a second while packets flow: how old the haptics were when they left, how deep the queue stands,
    /// what was dropped or ran dry, and the app's CPU use. Read next to the game's own log line to tell a
    /// weak feeling from the game, the conversion or the link.
    /// </summary>
    private void LogSecond(ref long statAt, ref long statSent, ref long statUnderruns, ref long statDropped,
        System.Diagnostics.Process cpu, ref TimeSpan cpuAt, bool laneOpen, long ms)
    {
        var seconds = (ms - statAt) / 1000d;
        var (median, p95) = _ages.Take();
        Volatile.Write(ref _nativeQueueDelay, _nativeAges.TakeDisplayDelay());
        _queue.Relax(ms);
        cpu.Refresh();
        var used = cpu.TotalProcessorTime;
        var load = (used - cpuAt).TotalMilliseconds / (seconds * 1000 * Environment.ProcessorCount) * 100;
        if (laneOpen || Sent != statSent)
            BridgeLog.Write($"bluetooth {seconds:0.0}s: packets {Sent - statSent} · queue age median {median:0} ms p95 {p95:0} ms · cushion {_queue.Cushion} · depth {_queue.Count} · clock {(_queue.Speedup ? "+1%" : "1:1")} · dropped {Dropped - statDropped} · underruns {Underruns - statUnderruns} · CPU {load:0.0}%");
        statAt = ms; statSent = Sent; statUnderruns = Underruns; statDropped = Dropped; cpuAt = used;
    }

    public void Dispose()
    {
        _stop = true;
        _pacer.Join(1000);
    }
}
