using System.Runtime.InteropServices;

namespace DualSenseStudio.App.Services;

/// <summary>A bounded, single-session buffer. No COM calls or filtering under the buffer lock.</summary>
internal sealed class BassBuffer
{
    private readonly float[] _ring = new float[48000 / 20];
    private int _read, _count;

    public void Clear() { lock (_ring) _count = _read = 0; }

    public void Write(ReadOnlySpan<float> samples)
    {
        if (samples.Length > _ring.Length) samples = samples[^_ring.Length..];
        lock (_ring)
        {
            var offset = (_read + _count) % _ring.Length;
            var first = Math.Min(samples.Length, _ring.Length - offset);
            samples[..first].CopyTo(_ring.AsSpan(offset));
            samples[first..].CopyTo(_ring);
            var overflow = Math.Max(0, _count + samples.Length - _ring.Length);
            _read = (_read + overflow) % _ring.Length;
            _count += samples.Length - overflow;
        }
    }

    public void Read(Span<float> output)
    {
        lock (_ring)
        {
            var take = Math.Min(output.Length, _count);
            var first = Math.Min(take, _ring.Length - _read);
            output[..(output.Length - take)].Clear();
            _ring.AsSpan(_read, first).CopyTo(output[(output.Length - take)..]);
            _ring.AsSpan(0, take - first).CopyTo(output[(output.Length - take + first)..]);
            _read = (_read + take) % _ring.Length;
            _count -= take;
        }
    }
}

/// <summary>Receives a game's sound as it is captured: interleaved 48 kHz stereo.</summary>
internal delegate void SoundTap(ReadOnlySpan<float> stereo);

internal interface IGameCapture : IDisposable
{
    WaitHandle Available { get; }
    void Pull(BassBuffer buffer);
}

/// <summary>Owns WASAPI on a separate MTA thread. A process change immediately detaches the old buffer.</summary>
internal sealed class GameAudioWorker : IDisposable
{
    private readonly AutoResetEvent _changed = new(false);
    private readonly Thread _thread;
    private readonly Action<string> _report;
    private readonly Func<uint, IGameCapture> _open;
    private readonly string _started;
    private sealed record Request(uint Pid, BassBuffer Buffer);
    private volatile Request? _requested, _active;
    private volatile bool _stop;

    public GameAudioWorker(Action<string> report, Func<uint, IGameCapture>? open = null,
        string started = "بافت صدای بازی فعال شد: صدای بم خود بازی فقط هنگام لرزش به هپتیک اضافه می‌شود.")
    {
        _report = report; _started = started;
        _open = open ?? (pid => new GameAudioCapture(pid));
        _thread = new Thread(Run) { IsBackground = true, Name = "Game audio capture" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    // Only the haptic thread changes the request or consumes the returned buffer.
    public BassBuffer? Select(uint pid)
    {
        if ((_requested?.Pid ?? 0) != pid)
        {
            _requested = pid == 0 ? null : new Request(pid, new BassBuffer());
            _changed.Set();
        }
        var current = _active;
        return ReferenceEquals(current, _requested) ? current?.Buffer : null;
    }

    private void Run()
    {
        // A capture that keeps failing is retried every 5 s, but reported once per game.
        Request? reported = null;
        while (!_stop)
        {
            // Consume notifications before taking the snapshot so an activation failure backs off
            // even when a request arrived before this worker started waiting.
            _changed.WaitOne(0);
            var request = _requested;
            if (_stop) break;
            if (request == null) { _changed.WaitOne(); continue; }
            try
            {
                using var capture = _open(request.Pid);
                if (_stop || !ReferenceEquals(request, _requested)) continue;
                WaitHandle[] signals = [_changed, capture.Available];
                _active = request;
                _report(_started);
                while (!_stop && ReferenceEquals(request, _requested))
                    if (WaitHandle.WaitAny(signals) == 1) capture.Pull(request.Buffer);
            }
            catch (Exception ex)
            {
                _active = null;
                if (_stop || !ReferenceEquals(request, _requested)) continue;
                if (!ReferenceEquals(reported, request))
                {
                    reported = request;
                    AppLog.Error("Game audio capture", ex);
                    _report($"ضبط صدای بازی ممکن نشد: {ex.Message}");
                }
                request.Buffer.Clear();
                _changed.WaitOne(5000);
            }
            finally { _active = null; }
        }
    }

    public void Dispose()
    {
        if (_stop) return;
        _stop = true;
        _changed.Set();
        if (_thread.Join(3500)) _changed.Dispose();
        else AppLog.Warn("Capture did not stop in time.");
    }
}

internal sealed class GameAudioCapture : IGameCapture
{
    private const int Rate = 48000;
    public WaitHandle Available => _event;
    private readonly Wasapi.IAudioClient _client;
    private readonly IAudioCaptureClient _capture;
    private readonly AutoResetEvent _event = new(false);
    private float[] _scratch = new float[2048];
    private readonly Biquad _lowPass = Biquad.LowPass(120, Rate), _dcBlock = Biquad.HighPass(25, Rate);

    private readonly SoundTap? _tap;

    /// <param name="tap">Gets all of the sound; without it only the bass goes to the buffer.</param>
    /// <param name="activate">Opens the sound of one process; tests pass their own.</param>
    public GameAudioCapture(uint processId, SoundTap? tap = null, Func<uint, Wasapi.IAudioClient>? activate = null)
    {
        _tap = tap;
        try { _client = (activate ?? ProcessLoopback.Activate)(processId); }
        catch { _event.Dispose(); throw; }
        try
        {
            var format = new Wasapi.WaveFormat
            {
                Tag = 3, Channels = 2, SamplesPerSec = Rate, AvgBytesPerSec = Rate * 8, BlockAlign = 8, BitsPerSample = 32, Size = 0,
            };
            const uint Loopback = 0x00020000, EventCallback = 0x00040000;
            HapticAudio.Check(_client.Initialize(Wasapi.Shared, Loopback | EventCallback | Wasapi.AutoConvert, 200_000, 0, ref format, 0));
            HapticAudio.Check(_client.SetEventHandle(_event.SafeWaitHandle.DangerousGetHandle()));
            _capture = Wasapi.Service<IAudioCaptureClient>(_client);
            HapticAudio.Check(_client.Start());
        }
        catch { if (_capture != null) HapticAudio.Release(_capture); HapticAudio.Release(_client); _event.Dispose(); throw; }
    }

    public void Pull(BassBuffer buffer)
    {
        // Return regularly to the request loop even if the producer never falls silent.
        for (var packets = 0; packets < 32; packets++)
        {
            HapticAudio.Check(_capture.GetNextPacketSize(out var packet));
            if (packet == 0) return;
            HapticAudio.Check(_capture.GetBuffer(out var data, out var frames, out var flags, out _, out _));
            try
            {
                const uint Silent = 0x2;
                var silent = (flags & Silent) != 0;
                if (_scratch.Length < frames * 2) _scratch = new float[frames * 2];
                if (!silent)
                {
                    Marshal.Copy(data, _scratch, 0, (int)frames * 2);
                }
                if (_tap != null)
                {
                    if (silent) Array.Clear(_scratch, 0, (int)frames * 2);
                    _tap(_scratch.AsSpan(0, (int)frames * 2));
                    continue;
                }
                for (var i = 0; i < frames; i++)
                {
                    var mono = silent ? 0f : (_scratch[i * 2] + _scratch[i * 2 + 1]) * .5f;
                    _scratch[i] = _lowPass.Next(_dcBlock.Next(mono));
                }
                buffer.Write(_scratch.AsSpan(0, (int)frames));
            }
            finally { HapticAudio.Check(_capture.ReleaseBuffer(frames)); }
        }
    }

    public void Dispose()
    {
        try { _client.Stop(); } catch (Exception ex) { AppLog.Error("Game audio: stop", ex); }
        HapticAudio.Release(_capture); HapticAudio.Release(_client);
        _event.Dispose();
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out nint data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}

/// <summary>
/// Lets the game's sound through only while the game commands vibration: opens within 5 ms of a rumble
/// command and closes over ~150 ms after it ends. The level follows the commanded strength.
/// </summary>
internal sealed class GameAudioGate
{
    private const float Open = .0042f, Close = .00014f; // per sample at 48 kHz
    private float _gate;
    public float Level => _gate;
    public void Reset() => _gate = 0;

    public void Apply(ReadOnlySpan<float> bass, float rumble, float gain, Span<float> left, Span<float> right)
    {
        var target = Math.Clamp(rumble, 0, 1);
        for (var i = 0; i < bass.Length; i++)
        {
            _gate += (target - _gate) * (target > _gate ? Open : Close);
            if (_gate < 1e-4f && target == 0) { _gate = 0; continue; }
            var v = bass[i] * _gate * gain;
            left[i] += v; right[i] += v;
        }
    }
}

/// <summary>A second-order IIR section (RBJ cookbook).</summary>
internal sealed class Biquad(double b0, double b1, double b2, double a1, double a2)
{
    private double _x1, _x2, _y1, _y2;

    public static Biquad LowPass(double hz, double rate) => Make(hz, rate, low: true);
    public static Biquad HighPass(double hz, double rate) => Make(hz, rate, low: false);

    private static Biquad Make(double hz, double rate, bool low)
    {
        var w = 2 * Math.PI * hz / rate;
        var alpha = Math.Sin(w) / (2 * Math.Sqrt(.5)); // Q = 0.707: Butterworth
        var cos = Math.Cos(w);
        var a0 = 1 + alpha;
        return low
            ? new((1 - cos) / 2 / a0, (1 - cos) / a0, (1 - cos) / 2 / a0, -2 * cos / a0, (1 - alpha) / a0)
            : new((1 + cos) / 2 / a0, -(1 + cos) / a0, (1 + cos) / 2 / a0, -2 * cos / a0, (1 - alpha) / a0);
    }

    public float Next(float x)
    {
        var y = b0 * x + b1 * _x1 + b2 * _x2 - a1 * _y1 - a2 * _y2;
        _x2 = _x1; _x1 = x; _y2 = _y1; _y1 = y;
        return (float)y;
    }
}

/// <summary>ActivateAudioInterfaceAsync on "VAD\Process_Loopback" for one process tree.</summary>
internal static class ProcessLoopback
{
    public static Wasapi.IAudioClient Activate(uint processId)
    {
        var parameters = new ActivationParams { ActivationType = 1, TargetProcessId = processId, Mode = 0 }; // include the process tree
        var size = Marshal.SizeOf<ActivationParams>();
        var blob = Marshal.AllocHGlobal(size);
        var variant = Marshal.AllocHGlobal(24);
        try
        {
            Marshal.StructureToPtr(parameters, blob, false);
            // PROPVARIANT { vt = VT_BLOB (65), reserved, blob { cbSize, pBlobData } }
            for (var i = 0; i < 24; i++) Marshal.WriteByte(variant, i, 0);
            Marshal.WriteInt16(variant, 0, 65);
            Marshal.WriteInt32(variant, 8, size);
            Marshal.WriteIntPtr(variant, 16, blob);
            var handler = new Completion();
            var iid = typeof(Wasapi.IAudioClient).GUID;
            HapticAudio.Check(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", ref iid, variant, handler, out var operation));
            try
            {
                if (!handler.Done.WaitOne(3000)) throw new TimeoutException("Process loopback activation timed out.");
                HapticAudio.Check(operation.GetActivateResult(out var result, out var activated));
                HapticAudio.Check(result);
                return (Wasapi.IAudioClient)activated;
            }
            finally { Marshal.ReleaseComObject(operation); }
        }
        finally { Marshal.FreeHGlobal(variant); Marshal.FreeHGlobal(blob); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ActivationParams { public int ActivationType; public uint TargetProcessId; public int Mode; }

    [DllImport("Mmdevapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int ActivateAudioInterfaceAsync(string path, ref Guid iid, nint parameters,
        IActivateAudioInterfaceCompletionHandler handler, out IActivateAudioInterfaceAsyncOperation operation);

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceAsyncOperation
    {
        [PreserveSig] int GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object activated);
    }

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceCompletionHandler
    {
        [PreserveSig] int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation);
    }

    // IAgileObject: the callback may arrive on any thread.
    [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject { }

    [ComVisible(true)]
    private sealed class Completion : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public readonly ManualResetEvent Done = new(false);
        public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation) { Done.Set(); return 0; }
    }
}
