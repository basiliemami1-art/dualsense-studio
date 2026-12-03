using System.Runtime.InteropServices;

namespace GenericPad.App.Services;

/// <summary>
/// The low end of one game's own sound, captured with Windows' process loopback (Windows 10 2004 and
/// later): only the game and the processes it started are heard, never a film, music or a browser.
/// Haptics made from sound were removed in 1.4 because they made the pad shake for any audio; here the
/// sound only adds texture while the game itself is commanding vibration (see <see cref="GameAudioGate"/>),
/// so an explosion feels like its own rumble and silence in the game stays silent in the hands.
///
/// Read() is called from the haptic thread (MTA) and pulls whatever Windows has captured; it never blocks.
/// </summary>
internal sealed class GameAudioCapture : IDisposable
{
    private const int Rate = 48000, MaxBuffered = Rate / 20; // keep at most 50 ms: older sound is dropped
    private readonly Wasapi.IAudioClient _client;
    private readonly IAudioCaptureClient _capture;
    private readonly AutoResetEvent _event = new(false);
    private readonly float[] _ring = new float[Rate];
    private int _read, _count;
    private float[] _scratch = new float[2048];
    private readonly Biquad _lowPass = Biquad.LowPass(120, Rate), _dcBlock = Biquad.HighPass(25, Rate);
    public uint ProcessId { get; }

    public GameAudioCapture(uint processId)
    {
        ProcessId = processId;
        _client = ProcessLoopback.Activate(processId);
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
        catch { HapticAudio.Release(_client); _event.Dispose(); throw; }
    }

    /// <summary>Fills <paramref name="output"/> with the newest bass (mono, 48 kHz); zeros where nothing was captured.</summary>
    public void Read(Span<float> output)
    {
        Pull();
        var take = Math.Min(output.Length, _count);
        // Too much waiting means we fell behind; play the newest sound, not old sound.
        if (_count - take > MaxBuffered) { var drop = _count - take - MaxBuffered; _read = (_read + drop) % _ring.Length; _count -= drop; }
        output.Clear();
        var start = output.Length - take;
        for (var i = 0; i < take; i++)
        {
            output[start + i] = _ring[_read];
            _read = (_read + 1) % _ring.Length;
        }
        _count -= take;
    }

    private void Pull()
    {
        while (true)
        {
            HapticAudio.Check(_capture.GetNextPacketSize(out var packet));
            if (packet == 0) return;
            HapticAudio.Check(_capture.GetBuffer(out var data, out var frames, out var flags, out _, out _));
            try
            {
                const uint Silent = 0x2;
                var silent = (flags & Silent) != 0;
                if (!silent)
                {
                    if (_scratch.Length < frames * 2) _scratch = new float[frames * 2];
                    Marshal.Copy(data, _scratch, 0, (int)frames * 2);
                }
                for (var i = 0; i < frames; i++)
                {
                    var mono = silent ? 0f : (_scratch[i * 2] + _scratch[i * 2 + 1]) * .5f;
                    var bass = _lowPass.Next(_dcBlock.Next(mono));
                    if (_count == _ring.Length) { _read = (_read + 1) % _ring.Length; _count--; }
                    _ring[(_read + _count) % _ring.Length] = bass;
                    _count++;
                }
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
