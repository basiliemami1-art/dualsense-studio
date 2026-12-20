using Concentus;
using Concentus.Enums;

namespace DualSenseStudio.App.Services;

/// <summary>
/// The game's own speaker channels over Bluetooth: two 10 ms Opus frames (48 kHz stereo, CBR
/// 160 kbit/s = exactly 200 bytes) per 0x39 packet. One packet spans 21.33 ms of haptics, so like the
/// DS5Dongle and ds5bridge each 1024 input frames are squeezed into 960 to keep the pad's buffer fed.
/// </summary>
public sealed class OpusSpeaker
{
    public const int InputFrames = 1024, FrameSamples = 480;
    private readonly IOpusEncoder _encoder;
    private readonly float[] _squeezed = new float[FrameSamples * 2 * 2];
    private readonly byte[] _scratch = new byte[400];

    public OpusSpeaker()
    {
        OpusCodecFactory.AttemptToUseNativeLibrary = false;
        _encoder = OpusCodecFactory.CreateEncoder(48000, 2, OpusApplication.OPUS_APPLICATION_AUDIO);
        _encoder.Bitrate = 160000;
        _encoder.UseVBR = false;
        _encoder.Complexity = 5;
    }

    /// <summary>Encodes 1024 interleaved stereo frames into the 400-byte speaker block of one packet;
    /// false when a frame did not come out at exactly 200 bytes (the pad expects CBR).</summary>
    public bool Encode(ReadOnlySpan<float> stereo1024, Span<byte> output400)
    {
        var exact = true;
        const int outFrames = FrameSamples * 2;
        for (var k = 0; k < outFrames; k++)
        {
            var x = k * (InputFrames - 1) / (double)(outFrames - 1);
            var i = Math.Min((int)x, InputFrames - 2);
            var f = (float)(x - i);
            for (var ch = 0; ch < 2; ch++)
                _squeezed[k * 2 + ch] = Math.Clamp(stereo1024[i * 2 + ch] * (1 - f) + stereo1024[(i + 1) * 2 + ch] * f, -1, 1);
        }
        for (var frame = 0; frame < 2; frame++)
        {
            var target = output400.Slice(frame * Ds5Bluetooth.OpusFrameBytes, Ds5Bluetooth.OpusFrameBytes);
            target.Clear();
            var n = _encoder.Encode(_squeezed.AsSpan(frame * FrameSamples * 2, FrameSamples * 2), FrameSamples, _scratch, _scratch.Length);
            if (n > 0) _scratch.AsSpan(0, Math.Min(n, target.Length)).CopyTo(target);
            exact &= n == Ds5Bluetooth.OpusFrameBytes;
        }
        return exact;
    }
}
