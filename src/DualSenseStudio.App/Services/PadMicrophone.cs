using Concentus;

namespace DualSenseStudio.App.Services;

/// <summary>
/// The pad's own microphone over Bluetooth: once report 0x32 switches it on, the pad sends 10 ms mono
/// Opus frames of 71 bytes inside input report 0x31 (flag bit 1). They are decoded to 48 kHz and held in
/// a short elastic buffer that the virtual pad's USB microphone drains one millisecond at a time. The
/// pad's clock and the USB clock drift, so the buffer drops its oldest sound when it grows too long and
/// plays silence while it refills. Protocol from DS5Dongle and the ds5bridge notes; Sony documents none.
/// </summary>
public sealed class PadMicrophone
{
    public const int FrameBytes = 71, FrameSamples = 480;
    private const int PrimeSamples = 48 * 30, TrimAbove = 48 * 140, TrimTo = 48 * 50;
    private readonly IOpusDecoder _decoder;
    private readonly short[] _frame = new short[FrameSamples];
    private readonly short[] _ring = new short[48 * 400];
    private readonly object _lock = new();
    private int _read, _count;
    private bool _primed;

    public long Frames { get; private set; }
    public long Failed { get; private set; }
    /// <summary>Largest sample of the last decoded frame, 0-1.</summary>
    public float Peak { get; private set; }
    /// <summary>First byte (Opus TOC) of the last frame: tells the pad's codec mode in diagnostics.</summary>
    public byte LastToc { get; private set; }

    public PadMicrophone()
    {
        OpusCodecFactory.AttemptToUseNativeLibrary = false;
        _decoder = OpusCodecFactory.CreateDecoder(48000, 1);
    }

    /// <summary>One Opus frame from the pad; false when it did not decode.</summary>
    public bool Push(ReadOnlySpan<byte> opus)
    {
        int n;
        if (opus.Length > 0) LastToc = opus[0];
        try { n = _decoder.Decode(opus, _frame.AsSpan(), FrameSamples, false); }
        catch (Exception ex) when (ex is OpusException or ArgumentException or IndexOutOfRangeException) { Failed++; return false; }
        if (n <= 0) { Failed++; return false; }
        var peak = 0;
        for (var i = 0; i < n; i++) peak = Math.Max(peak, Math.Abs((int)_frame[i]));
        Peak = peak / 32768f;
        Frames++;
        lock (_lock)
        {
            if (_count + n > TrimAbove) { var drop = _count + n - TrimTo; _read = (_read + drop) % _ring.Length; _count -= drop; }
            var write = (_read + _count) % _ring.Length;
            for (var i = 0; i < n; i++) _ring[(write + i) % _ring.Length] = _frame[i];
            _count += n;
            if (_count >= PrimeSamples) _primed = true;
        }
        return true;
    }

    /// <summary>Fills 48 kHz stereo s16le (the mono signal on both channels); silence while the buffer refills.</summary>
    public void Read(Span<byte> stereo16)
    {
        stereo16.Clear();
        lock (_lock)
        {
            if (!_primed) return;
            var frames = stereo16.Length / 4;
            for (var i = 0; i < frames && _count > 0; i++)
            {
                var s = _ring[_read];
                _read = (_read + 1) % _ring.Length; _count--;
                stereo16[i * 4] = stereo16[i * 4 + 2] = (byte)s;
                stereo16[i * 4 + 1] = stereo16[i * 4 + 3] = (byte)(s >> 8);
            }
            if (_count == 0) _primed = false;
        }
    }

    public void Reset() { lock (_lock) { _read = _count = 0; _primed = false; } }
}
