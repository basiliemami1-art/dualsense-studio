using DualSenseStudio.App.Models;
using System.Numerics;

namespace DualSenseStudio.App.Services;

internal sealed class StudioVoice
{
    private struct Channel
    {
        double phase;
        float envelope, level, tail, bass, lowMid;
        int age, off;
        public readonly bool Active => level != 0;
        public float Next(float target, StudioPatch p, int hz, float gain, float lo, float mid, float hi)
        {
            if (target > 0)
            {
                if (off > 0 || level == 0) { age = 0; tail = envelope; }
                off = 0;
                level = target;
                var a = p.Attack * 48;
                var d = p.Decay * 48;
                envelope = age < a ? tail + (1 - tail) * (age + 1) / a
                    : 1 - (1 - p.Sustain / 100f) * Math.Min(1f, (age - a) / (float)d);
                if (age < a + d) age++;
            }
            else
            {
                if (level == 0) return 0;
                if (off == 0) tail = envelope;
                envelope = tail * (1 - ++off / (p.Release * 48f));
                if (envelope <= 0) { this = default; return 0; }
            }
            phase += Math.Tau * hz / 48000;
            if (phase >= Math.Tau) phase -= Math.Tau;
            float texture = p.Texture * .003f;
            float x = (float)(Math.Sin(phase) * (1 - texture) + Math.Sin(phase * 2) * texture) * level * gain * envelope;
            // Complementary bands split around 85 and 210 Hz.
            bass += .01107f * (x - bass);
            lowMid += .02711f * (x - lowMid);
            var signal = bass * lo + (lowMid - bass) * mid + (x - lowMid) * hi;
            return Math.Clamp(signal, -p.Ceiling / 100f, p.Ceiling / 100f);
        }
    }

    private Channel _left, _right;
    private StudioPatch? _last;
    private float _lo, _mid, _hi;
    public bool Active => _left.Active || _right.Active;
    public void Reset() { _left = _right = default; _last = null; }
    public void Render(StudioPatch p, float l, float r, Span<float> left, Span<float> right)
    {
        if (!ReferenceEquals(p, _last))
        {
            _last = p;
            _lo = MathF.Pow(10, p.Bass / 20f); _mid = MathF.Pow(10, p.Mid / 20f); _hi = MathF.Pow(10, p.Treble / 20f);
        }
        var gl = p.LeftGain * (100 - Math.Max(p.Balance, 0)) / 10000f;
        var gr = p.RightGain * (100 + Math.Min(p.Balance, 0)) / 10000f;
        for (int i = 0; i < left.Length; i++)
        {
            left[i] += _left.Next(l, p, p.LeftHz, gl, _lo, _mid, _hi);
            right[i] += _right.Next(r, p, p.RightHz, gr, _lo, _mid, _hi);
        }
    }
}

// Stereo actuator samples only. One writer, lock-free snapshot for the UI.
internal sealed class StudioMonitor
{
    private const int Size = 4096;
    private static readonly double[] Hann = Enumerable.Range(0,Size)
        .Select(i => .5 - .5 * Math.Cos(Math.Tau * i / Size)).ToArray();
    private readonly float[] _window = new float[Size * 2], _copy = new float[Size * 2];
    private int _cursor, _sequence, _seen;
    private readonly Complex[] _fft = new Complex[Size];
    public volatile bool Watching;
    public void Feed(ReadOnlySpan<float> l, ReadOnlySpan<float> r)
    {
        if (!Watching) return;
        Interlocked.Increment(ref _sequence);
        for (int i = 0; i < l.Length; i++)
        {
            _window[_cursor] = l[i]; _window[_cursor + Size] = r[i];
            _cursor = (_cursor + 1) & (Size - 1);
        }
        Interlocked.Increment(ref _sequence);
    }

    public void Spectrum(float[] output)
    {
        var seq = Volatile.Read(ref _sequence);
        if ((seq & 1) != 0) return;
        if (_seen == seq) { Array.Clear(output); return; }
        int start = _cursor;
        _window.CopyTo(_copy, 0);
        Thread.MemoryBarrier();
        if (Volatile.Read(ref _sequence) != seq) return;
        _seen = seq;
        Array.Clear(output);
        // Skip both FFTs when the entire stereo analysis window is silent.
        if (_copy.AsSpan().IndexOfAnyExcept(0f) < 0) return;
        for (int channel = 0; channel < 2; channel++)
        {
            int j = 0;
            for (int i = 0; i < Size; i++)
            {
                _fft[j] = _copy[channel * Size + ((start + i) % Size)] * Hann[i];
                int bit = Size >> 1;
                while ((j & bit) != 0) { j ^= bit; bit >>= 1; }
                j ^= bit;
            }
            for (int len = 2; len <= Size; len *= 2)
            {
                var step = Complex.FromPolarCoordinates(1, -Math.Tau / len);
                for (int i = 0; i < Size; i += len)
                {
                    var phase = Complex.One;
                    for (int k = i; k < i + len / 2; k++)
                    {
                        var b = _fft[k + len / 2] * phase;
                        _fft[k + len / 2] = _fft[k] - b;
                        _fft[k] += b;
                        phase *= step;
                    }
                }
            }
            for (int i = 0; i < output.Length; i++)
                output[i] = Math.Max(output[i], (float)_fft[i + 1].Magnitude * 4 / Size);
        }
    }
}
