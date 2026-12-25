using DualSenseStudio.App.Models;
using System.Collections.Concurrent;
using System.Diagnostics;

namespace DualSenseStudio.App.Services;

/// <param name="GameAudio">Mix the game's own bass in while it commands vibration (process loopback).</param>
public sealed record ControllerAudioOptions(bool HdHaptics = true, HapticStyle Style = HapticStyle.Rich,
    double LowHz = RumbleSynth.DefaultLowHz, double HighHz = RumbleSynth.DefaultHighHz, bool GameAudio = false, float GameAudioGain = 1, StudioPatch? Studio = null);
public sealed record ControllerAudioTarget(bool Bluetooth, string HidPath = "", string UsbEndpointId = "");
public sealed record ControllerAudioStatus(string Transport = "", bool Ready = false, bool Streaming = false, double PacketsPerSecond = 0,
    long WriteErrors = 0, float PeakLeft = 0, float PeakRight = 0, string Error = "", int SweepHz = 0, bool GameAudio = false);

/// <summary>
/// The controller's haptic lane for games that only speak XInput. It plays nothing of its own: the
/// only input is the vibration the game itself commands (strength and timing as the game designer set
/// them), rendered as voice-coil waveforms the way a PS5 plays PS4 titles. One MMCSS thread sends
/// them over whichever link the controller uses: Bluetooth report 0x39 every 21.33 ms, or the USB
/// audio function's actuator channels. The built-in test and profile ticks only play when asked.
/// </summary>
public sealed class ControllerAudio : IDisposable
{
    private const int Rate = 48000;
    private const int Block = 1024;                       // one Bluetooth packet = 64 frames at 3 kHz = 21.33 ms
    private const int HoldBlocks = 24;                    // keep the lane open ~0.5 s after the last vibration
    private const int MaxUsbChunk = 1440;
    private static readonly double TicksPerFrame = Stopwatch.Frequency / (double)Rate;

    private readonly ConcurrentQueue<string> _messages = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private volatile bool _stop;
    private volatile bool _ready;
    private ControllerAudioOptions _options = new();
    private ControllerAudioTarget? _target;
    // Detach pending tests and motor levels together. The render thread owns its DSP history.
    internal sealed class Session
    {
        public readonly RumbleTimeline Timeline = new();
        public Preview? Request;
        public readonly StudioVoice Voice = new();
        public Clip? Recording;
        private int testKind, testFrame;
        private Preview? preview;
        public int SweepHz { get; private set; }

        internal bool Mix(Span<float> l, Span<float> r)
        {
            int frames = l.Length;
            if (Interlocked.Exchange(ref Request, null) is { } request)
            {
                preview = request; testKind = request.Kind; testFrame = 0;
                Voice.Reset();
            }
            SweepHz = 0;
            var replaying = testKind == 4;
            if (testKind == 4 && preview?.Data is { } clip)
            {
                l.Clear(); r.Clear();
                int take = Math.Min(frames, clip.Length - testFrame);
                clip.Left.AsSpan(testFrame, take).CopyTo(l);
                clip.Right.AsSpan(testFrame, take).CopyTo(r);
                if ((testFrame += take) >= clip.Length) { testKind = 0; preview = null; }
            }
            else if (testKind == 3 && preview?.Patch is { } patch)
            {
                int held = Math.Clamp((patch.Attack + patch.Decay + patch.Hold) * 48 - testFrame, 0, frames);
                l.Clear(); r.Clear();
                Voice.Render(patch, 1, 1, l[..held], r[..held]);
                Voice.Render(patch, 0, 0, l[held..], r[held..]);
                if ((testFrame += frames) >= (patch.Attack + patch.Decay + patch.Hold + patch.Release) * 48) testKind = 0;
            }
            else if (testKind != 0)
            {
                var length = testKind switch { 1 => HapticPatterns.HapticTestFrames, 2 => HapticPatterns.SweepFrames, _ => HapticPatterns.TickFrames(testKind - 10) };
                if (testKind == 2) SweepHz = HapticPatterns.SweepFrequency(testFrame);
                for (var i = 0; i < frames && testFrame < length; i++, testFrame++)
                {
                    if (testKind == 1) { var (a, b) = HapticPatterns.Haptic(testFrame); l[i] += a; r[i] += b; }
                    else if (testKind == 2) { var v = HapticPatterns.Sweep(testFrame); l[i] += v; r[i] += v; }
                    else { var v = HapticPatterns.Tick(testFrame); l[i] += v; r[i] += v; }
                }
                if (testFrame >= length) testKind = 0;
            }
            return replaying;
        }
    }
    internal sealed class Clip
    {
        public readonly float[] Left = new float[48000 * 6], Right = new float[48000 * 6];
        public volatile int Length;
        public void Append(ReadOnlySpan<float> l, ReadOnlySpan<float> r)
        {
            var n = Math.Min(l.Length, Left.Length - Length);
            l[..n].CopyTo(Left.AsSpan(Length)); r[..n].CopyTo(Right.AsSpan(Length));
            Length += n;
        }
    }
    internal sealed record Preview(int Kind, StudioPatch? Patch = null, Clip? Data = null);
    internal StudioMonitor Monitor { get; } = new();
    internal void PreviewPatch(StudioPatch patch) => Interlocked.Exchange(ref Volatile.Read(ref _session).Request, new(3, patch.Safe()));
    internal bool IsRecording => Volatile.Read(ref _session).Recording != null;
    internal void Record(Clip? clip) => Interlocked.Exchange(ref Volatile.Read(ref _session).Recording, clip);
    internal void Replay(Clip clip) => Interlocked.Exchange(ref Volatile.Read(ref _session).Request, new(4, Data: clip));
    internal Session CurrentSession => Volatile.Read(ref _session);
    private Session _session = new();
    public void Cancel() => Interlocked.Exchange(ref _session, new Session());
    private ControllerAudioStatus _status = new();
    private uint _gameProcess;
    private SmartVoice? _smart;
    /// <summary>Smart haptics' own effects, added to the game's vibration while set. Needs the HD lane.</summary>
    internal SmartVoice? Smart { set => Volatile.Write(ref _smart, value); }

    /// <summary>The open way to the controller: Bluetooth reports or its USB audio. Neither: why not.</summary>
    internal readonly record struct Way(IPadOutput? Pad, IHapticStream? Stream, string Why = "");
    private readonly Func<ControllerAudioTarget, Way> _open;
    private static Way OpenWay(ControllerAudioTarget target) => target.Bluetooth
        ? new(HidOutput.OpenBluetoothDualSense(target.HidPath, out var why), null, why)
        : new(null, new UsbControllerStream(target.UsbEndpointId));

    public ControllerAudio() : this(OpenWay) { }

    /// <summary>Tests pass a controller of their own.</summary>
    internal ControllerAudio(Func<ControllerAudioTarget, Way> open)
    {
        _open = open;
        _thread = new Thread(Run) { IsBackground = true, Name = "DualSense HD haptics" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    /// <summary>True while a transport is open and writes succeed; game rumble then goes here instead of SDL.</summary>
    public bool Ready => _ready;
    public ControllerAudioStatus Status => Volatile.Read(ref _status);
    public bool TryReadMessage(out string? message) => _messages.TryDequeue(out message);
    public void Configure(ControllerAudioOptions options) => Volatile.Write(ref _options, options);
    public void SetTarget(ControllerAudioTarget? target) { Volatile.Write(ref _target, target); _wake.Set(); }
    /// <summary>1: haptic test pattern, 2: frequency sweep, 10 + n: n short ticks (profile switch).</summary>
    public void PlayTest(int kind) => Interlocked.Exchange(ref Volatile.Read(ref _session).Request, new Preview(kind));
    /// <summary>The game whose own sound may add texture (0: none).</summary>
    public void SetGameProcess(uint processId) => Volatile.Write(ref _gameProcess, processId);

    /// <summary>Same contract as SDL rumble: finite durations expire on their own, zero stops the effect.</summary>
    public void SetRumble(ushort low, ushort high, uint durationMs) => PushRumble(low, high, durationMs, Stopwatch.GetTimestamp());

    /// <summary>A rumble command with the moment the game sent it (Stopwatch ticks); it lands at that point of the waveform.</summary>
    public void PushRumble(ushort low, ushort high, uint durationMs, long at) =>
        Volatile.Read(ref _session).Timeline.Push(low / 65535f, high / 65535f, low == 0 && high == 0 ? 0 : at + durationMs * Stopwatch.Frequency / 1000, at);

    private void Run()
    {
        var mmcss = InputClock.Prioritize("Pro Audio");
        using var clock = new InputClock();
        var session = Volatile.Read(ref _session);
        var synth = new RumbleSynth();
        var decimator = new HapticDecimator();
        IPadOutput? hid = null;
        IHapticStream? usb = null;
        ControllerAudioTarget? opened = null;
        var left = new float[MaxUsbChunk]; var right = new float[MaxUsbChunk];
        var silence = new float[MaxUsbChunk * 2];          // USB speaker channels stay silent
        var hapticBytes = new byte[Ds5Bluetooth.HapticBytes];
        var packet = new byte[Ds5Bluetooth.AudioLength];
        var blockTicks = Stopwatch.Frequency * (double)Block / Rate;
        var nextPacket = 0d;
        int seq = 0, counter = 0, quietHaptics = HoldBlocks + 1;
        int failures = 0;
        var laneOpen = false;
        long packets = 0, writeErrors = 0, nextSetup = 0, nextOpen = 0, statsStart = Stopwatch.GetTimestamp();
        var error = "";
        float peakL = 0, peakR = 0;
        var bass = new float[MaxUsbChunk];
        var gate = new GameAudioGate();
        using var worker = new GameAudioWorker(_messages.Enqueue);
        BassBuffer? capture = null;
        var sweepHz = 0;

        void Report(string message) { if (message != error) { error = message; _messages.Enqueue(message); } }

        void CloseTransport()
        {
            if (hid != null) Report("ارسال هپتیک بلوتوث متوقف شد.");
            hid?.Dispose(); usb?.Dispose(); hid = null; usb = null;
            laneOpen = false; quietHaptics = HoldBlocks + 1; decimator.Reset(); failures = 0;
            sweepHz = 0; peakL = peakR = 0;
            Cancel();
        }

        // Renders `frames` of the game's current vibration (plus a requested test) into left/right.
        bool Produce(int frames, ControllerAudioOptions options)
        {
            var l = left.AsSpan(0, frames); var r = right.AsSpan(0, frames);
            l.Clear(); r.Clear();
            var active = Volatile.Read(ref _session);
            var smart = Volatile.Read(ref _smart);
            if (active != session)
            {
                session = active;
                smart?.Reset();
                sweepHz = 0;
                peakL = peakR = 0;
                synth.Reset(); gate.Reset(); decimator.Reset();
            }
            if (options.HdHaptics)
            {
                if (synth.Patch?.Enabled != options.Studio?.Enabled) synth.Reset();
                synth.Patch = options.Studio;
                synth.Style = options.Style;
                synth.LowHz = Math.Clamp(options.LowHz, 20, 400);
                synth.HighHz = Math.Clamp(options.HighHz, 20, 400);
                var now = Stopwatch.GetTimestamp();
                session.Timeline.Render(synth, l, r, now, TicksPerFrame);
                if (capture != null)
                {
                    var b = bass.AsSpan(0, frames);
                    capture.Read(b);
                    gate.Apply(b, session.Timeline.Level, Math.Clamp(options.GameAudioGain, 0, 3) * 2, l, r);
                }
                smart?.Render(l, r, now, TicksPerFrame, session.Timeline.Level);
            }
            else session.Timeline.Clear();
            var replaying = session.Mix(l, r);
            sweepHz = session.SweepHz;
            float haptic = 0;
            for (var i = 0; i < frames; i++)
            {
                // Gentle saturation instead of hard clipping when a test overlaps game vibration.
                if (!replaying) { l[i] = SoftClip(l[i]); r[i] = SoftClip(r[i]); }
                haptic = Math.Max(haptic, Math.Max(Math.Abs(l[i]), Math.Abs(r[i])));
                peakL = Math.Max(peakL, Math.Abs(l[i])); peakR = Math.Max(peakR, Math.Abs(r[i]));
            }
            if (session != Volatile.Read(ref _session)) { l.Clear(); r.Clear(); return false; }
            Monitor.Feed(l, r);
            if (!replaying) Volatile.Read(ref session.Recording)?.Append(l, r);
            return haptic >= 1 / 254f;
        }

        try
        {
            while (!_stop)
            {
                var options = Volatile.Read(ref _options);
                var target = Volatile.Read(ref _target);
                var now = Environment.TickCount64;
                var pid = target != null && options.GameAudio && options.HdHaptics ? Volatile.Read(ref _gameProcess) : 0;
                var current = worker.Select(pid);
                if (current != capture) gate.Reset();
                capture = current;
                if (!Equals(target, opened) || (target != null && hid == null && usb == null && now >= nextOpen))
                {
                    if (!Equals(target, opened)) { CloseTransport(); opened = target; error = ""; }
                    nextOpen = now + 2000;
                    if (target != null)
                    {
                        try
                        {
                            if (target.Bluetooth)
                            {
                                (hid, _, var why) = _open(target);
                                if (hid == null) Report($"هپتیک HD بلوتوث آماده نشد: {why}");
                                else { nextPacket = Stopwatch.GetTimestamp(); Report("هپتیک HD روی بلوتوث فعال شد (گزارش 0x39)."); }
                            }
                            else if (target.UsbEndpointId.Length > 0)
                            {
                                usb = _open(target).Stream;
                                Report("هپتیک HD روی USB فعال شد (کانال‌های ۳ و ۴ دستگاه صوتی دسته).");
                            }
                        }
                        catch (Exception ex) { CloseTransport(); Report($"هپتیک HD آماده نشد: {ex.Message}"); }
                    }
                }
                _ready = hid != null || usb != null;

                if (hid != null)
                {
                    var due = nextPacket - Stopwatch.GetTimestamp();
                    if (due > 0) { clock.Wait(Math.Min(due * 1000d / Stopwatch.Frequency, 5)); continue; }
                    nextPacket += blockTicks;
                    if (nextPacket < Stopwatch.GetTimestamp() - blockTicks * 4) nextPacket = Stopwatch.GetTimestamp() + blockTicks;
                    quietHaptics = Produce(Block, options) ? 0 : quietHaptics + 1;
                    if (quietHaptics > HoldBlocks) laneOpen = false;
                    else
                    {
                        var ok = true;
                        if (!laneOpen || now >= nextSetup)
                        {
                            ok = hid.Write(Ds5Bluetooth.AudioSetup(seq++, false), 30, out _);
                            laneOpen = true; nextSetup = now + 3000;
                        }
                        decimator.Process(left.AsSpan(0, Block), right.AsSpan(0, Block), hapticBytes);
                        Ds5Bluetooth.AudioPacket(packet, seq++, counter, hapticBytes, []);
                        counter = (counter + 2) & 0xFF;
                        ok &= hid.Write(packet, 30, out var code);
                        if (ok) { packets++; failures = 0; }
                        else
                        {
                            writeErrors++;
                            if (++failures >= 20) { Report($"دسته به گزارش‌های هپتیک پاسخ نمی‌دهد (خطای {code})؛ اتصال دوباره بررسی می‌شود."); CloseTransport(); nextOpen = now + 1000; }
                        }
                    }
                }
                else if (usb != null)
                {
                    try
                    {
                        var frames = Math.Min(usb.Wanted(), MaxUsbChunk);
                        if (frames >= 240)
                        {
                            Produce(frames, options);
                            usb.Write(silence.AsSpan(0, frames * 2), left.AsSpan(0, frames), right.AsSpan(0, frames));
                            packets++;
                        }
                    }
                    catch (Exception ex) { CloseTransport(); nextOpen = now + 1000; Report($"جریان USB دسته قطع شد: {ex.Message}"); }
                    clock.Wait(4);
                }
                else _wake.WaitOne(100);

                var elapsed = Stopwatch.GetElapsedTime(statsStart).TotalSeconds;
                if (elapsed >= .1 || !_ready)
                {
                    if (!_ready && _status is { Ready:false, Transport:"", Streaming:false } idle &&
                        idle.WriteErrors == writeErrors && idle.Error == error && idle.GameAudio == (capture != null))
                    {
                        statsStart = Stopwatch.GetTimestamp();
                        packets = 0;
                        continue;
                    }
                    var transport = hid != null ? "Bluetooth 0x39" : usb != null ? "USB · ۴ کانال" : "";
                    Volatile.Write(ref _status, new(transport, _ready, laneOpen || usb != null && peakL + peakR > 0,
                        elapsed >= .1 ? packets / elapsed : 0, writeErrors, peakL, peakR, _ready ? "" : error, sweepHz, capture != null));
                    if (elapsed >= .1) { statsStart = Stopwatch.GetTimestamp(); packets = 0; peakL = peakR = 0; }
                }
            }
        }
        catch (Exception ex) { _messages.Enqueue($"خطای موتور هپتیک HD: {ex.Message}"); }
        finally
        {
            _ready = false;
            CloseTransport();
            InputClock.Restore(mmcss);
        }
    }

    // Linear up to 0.6, then a tanh knee that meets it with the same slope and never passes 1.
    internal static float SoftClip(float x) => Math.Abs(x) <= .6f ? x : MathF.CopySign(.6f + .4f * MathF.Tanh((Math.Abs(x) - .6f) / .4f), x);

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        if (_thread.Join(4200)) _wake.Dispose();
        else AppLog.Warn("Audio did not stop in time.");
    }
}
