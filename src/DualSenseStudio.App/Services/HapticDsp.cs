using System.Diagnostics;
using System.Runtime.CompilerServices;
namespace DualSenseStudio.App.Services;

/// <summary>
/// 48 kHz to 3 kHz for the Bluetooth haptic lane: a Kaiser-windowed sinc low-pass (cutoff 1250 Hz)
/// before keeping every 16th sample, so content above the new 1.5 kHz Nyquist cannot alias into
/// the actuators as a buzz. Output is signed 8-bit, interleaved left/right.
///
/// The filter is the minimum-phase version of that low-pass: the same magnitude response, but its
/// energy comes first, so a hit reaches the pad about 3.5 ms sooner than with the linear-phase design
/// (192 samples, 4 ms). The 8-bit step keeps what plain rounding threw away: each output carries the
/// previous rounding error forward (first-order noise shaping), so textures below one step (rain,
/// sand, a bowstring) still reach the actuators as a pulse density, and exact silence stays silent.
/// Peaks above 0.9 pass a soft knee instead of a hard clip.
/// </summary>
public sealed class HapticDecimator
{
    public const int Factor = 16, Taps = 385;
    /// <summary>Filtered peak (full scale 1) below which a packet counts as silence: an eighth of an 8-bit step.</summary>
    public const float FeltThreshold = 1f / 1016;
    /// <summary>Level where the soft knee starts; the game's signal is untouched below it.</summary>
    public const float Knee = .9f;
    // Stored newest-sample-last, as the history window is read oldest first.
    private static readonly float[] Kernel = BuildKernel();
    // History is written twice so every window is one contiguous span.
    private readonly float[] _left = new float[Taps * 2], _right = new float[Taps * 2];
    private int _position, _phase;
    private float _errorLeft, _errorRight;

    /// <summary>Largest filtered sample (before the knee) of the last <see cref="Process"/> call.</summary>
    public float LastPeak { get; private set; }

    /// <summary>Consumes 48 kHz samples; returns how many stereo output frames were written.</summary>
    public int Process(ReadOnlySpan<float> left, ReadOnlySpan<float> right, Span<byte> output, float gain = 1)
    {
        var frames = 0;
        var peak = 0f;
        for (var i = 0; i < left.Length; i++)
        {
            _left[_position] = _left[_position + Taps] = left[i];
            _right[_position] = _right[_position + Taps] = right[i];
            _position = _position + 1 == Taps ? 0 : _position + 1;
            if (++_phase < Factor) continue;
            _phase = 0;
            var l = Dot(_left.AsSpan(_position, Taps)) * gain;
            var r = Dot(_right.AsSpan(_position, Taps)) * gain;
            peak = Math.Max(peak, Math.Max(Math.Abs(l), Math.Abs(r)));
            output[frames * 2] = Quantize(Saturate(l), ref _errorLeft);
            output[frames * 2 + 1] = Quantize(Saturate(r), ref _errorRight);
            frames++;
        }
        LastPeak = peak;
        return frames;
    }

    public void Reset() { Array.Clear(_left); Array.Clear(_right); _position = _phase = 0; _errorLeft = _errorRight = 0; LastPeak = 0; }

    /// <summary>
    /// 8-bit step with the previous rounding error carried forward. The error is bounded, so a clipped
    /// peak cannot wind it up, and zero input with no carried error gives exact zeros.
    /// </summary>
    internal static byte Quantize(float value, ref float error)
    {
        var target = value * 127 + error;
        var step = Math.Clamp(MathF.Round(target), -127, 127);
        error = Math.Clamp(target - step, -.5f, .5f);
        return (byte)(sbyte)step;
    }

    /// <summary>Linear up to <see cref="Knee"/>, then a tanh curve that meets it with the same slope and never passes 1.</summary>
    internal static float Saturate(float x)
    {
        var magnitude = Math.Abs(x);
        if (magnitude <= Knee) return x;
        return MathF.CopySign(Knee + (1 - Knee) * MathF.Tanh((magnitude - Knee) / (1 - Knee)), x);
    }

    /// <summary>A copy of the filter as stored (newest sample last), for the tests.</summary>
    internal static float[] Coefficients => (float[])Kernel.Clone();

    /// <summary>Index of the largest filter tap (the moment a hit is strongest after it arrives).</summary>
    internal static int PeakTap { get; } = Array.IndexOf(Kernel, Kernel.Max());

    /// <summary>Filter delay in 48 kHz samples: the centre of the kernel's energy, newest sample = 0.</summary>
    public static double DelaySamples { get; } = EnergyCentre();

    private static double EnergyCentre()
    {
        double sum = 0, weighted = 0;
        for (var i = 0; i < Taps; i++) { var e = (double)Kernel[i] * Kernel[i]; sum += e; weighted += e * (Taps - 1 - i); }
        return weighted / sum;
    }

    /// <summary>Kernel · window with SIMD lanes (8 floats with AVX2), the remainder scalar.</summary>
    internal static float Dot(ReadOnlySpan<float> window)
    {
        var length = Math.Min(window.Length, Kernel.Length);
        ref var k = ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(Kernel);
        ref var w = ref System.Runtime.InteropServices.MemoryMarshal.GetReference(window);
        var width = System.Numerics.Vector<float>.Count;
        var i = 0;
        var sum = 0f;
        if (System.Numerics.Vector.IsHardwareAccelerated && length >= width * 2)
        {
            // Two accumulators keep both multiply-add units busy; loads are unaligned and unchecked (length checked above).
            System.Numerics.Vector<float> a0 = default, a1 = default;
            for (; i <= length - width * 2; i += width * 2)
            {
                a0 += System.Numerics.Vector.LoadUnsafe(ref k, (nuint)i) * System.Numerics.Vector.LoadUnsafe(ref w, (nuint)i);
                a1 += System.Numerics.Vector.LoadUnsafe(ref k, (nuint)(i + width)) * System.Numerics.Vector.LoadUnsafe(ref w, (nuint)(i + width));
            }
            sum = System.Numerics.Vector.Sum(a0 + a1);
        }
        for (; i < length; i++) sum += Unsafe.Add(ref k, i) * Unsafe.Add(ref w, i);
        return sum;
    }

    /// <summary>The plain loop the SIMD version must match; kept for the tests.</summary>
    internal static float DotScalar(ReadOnlySpan<float> window)
    {
        var sum = 0f;
        for (var i = 0; i < window.Length; i++) sum += Kernel[i] * window[i];
        return sum;
    }

    internal static byte ToInt8(float value) => (byte)(sbyte)Math.Clamp(MathF.Round(value * 127), -128, 127);

    private static float[] BuildKernel()
    {
        var minimum = MinimumPhase(LinearPhaseKernel());
        var sum = minimum.Sum();
        // Reversed: the window passed to Dot runs oldest to newest, and tap 0 belongs to the newest sample.
        return minimum.Reverse().Select(k => (float)(k / sum)).ToArray(); // unity gain at DC
    }

    /// <summary>The Kaiser-windowed sinc (beta 5.65, cutoff 1250 Hz at 48 kHz), symmetric.</summary>
    internal static double[] LinearPhaseKernel()
    {
        const double beta = 5.65, cutoff = 1250d / 48000;
        var kernel = new double[Taps];
        for (var i = 0; i < Taps; i++)
        {
            var n = i - (Taps - 1) / 2d;
            var sinc = n == 0 ? 2 * cutoff : Math.Sin(2 * Math.PI * cutoff * n) / (Math.PI * n);
            var r = 2d * i / (Taps - 1) - 1;
            kernel[i] = sinc * BesselI0(beta * Math.Sqrt(1 - r * r)) / BesselI0(beta);
        }
        return kernel;
    }

    /// <summary>
    /// Minimum-phase filter with the same magnitude response (real cepstrum, folded onto positive
    /// quefrencies). The log magnitude is floored so the stopband zeros stay finite. Built once.
    /// </summary>
    internal static double[] MinimumPhase(double[] linear)
    {
        const int size = 1 << 15;
        var re = new double[size]; var im = new double[size];
        linear.CopyTo(re, 0);
        Fft(re, im, false);
        for (var k = 0; k < size; k++) { re[k] = Math.Log(Math.Max(Math.Sqrt(re[k] * re[k] + im[k] * im[k]), 1e-9)); im[k] = 0; }
        Fft(re, im, true); // real cepstrum
        for (var n = 1; n < size / 2; n++) { re[n] *= 2; im[n] = 0; }
        for (var n = size / 2 + 1; n < size; n++) { re[n] = 0; im[n] = 0; }
        im[0] = im[size / 2] = 0;
        Fft(re, im, false);
        for (var k = 0; k < size; k++)
        {
            var magnitude = Math.Exp(re[k]);
            (re[k], im[k]) = (magnitude * Math.Cos(im[k]), magnitude * Math.Sin(im[k]));
        }
        Fft(re, im, true);
        return re[..linear.Length];
    }

    /// <summary>In-place radix-2 FFT; the inverse divides by the length.</summary>
    private static void Fft(double[] re, double[] im, bool inverse)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (var length = 2; length <= n; length <<= 1)
        {
            var angle = 2 * Math.PI / length * (inverse ? 1 : -1);
            double wr = Math.Cos(angle), wi = Math.Sin(angle);
            for (var start = 0; start < n; start += length)
            {
                double cr = 1, ci = 0;
                for (var k = 0; k < length / 2; k++)
                {
                    int a = start + k, b = a + length / 2;
                    var tr = re[b] * cr - im[b] * ci; var ti = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - tr; im[b] = im[a] - ti;
                    re[a] += tr; im[a] += ti;
                    (cr, ci) = (cr * wr - ci * wi, cr * wi + ci * wr);
                }
            }
        }
        if (inverse) for (var i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
    }

    private static double BesselI0(double x)
    {
        double sum = 1, term = 1;
        for (var k = 1; k < 50; k++) { term *= x / (2 * k) * (x / (2 * k)); sum += term; }
        return sum;
    }
}

/// <summary>
/// Plays a multi-channel 48 kHz stream at 1:1 or slightly faster (step &gt; 1 input frames per output
/// frame), by linear interpolation between the previous and the current input frame. At step 1 every
/// frame passes unchanged, one frame late; returning to 1 after running faster snaps back to whole frames
/// (a shift of under one sample, 21 µs), so steady playback is exact again. Each input frame gives at
/// most one output frame, since the step is never below 1.
/// </summary>
internal sealed class FrameResampler(int channels)
{
    private readonly float[] _previous = new float[channels];
    private bool _hasPrevious;
    private double _position;

    /// <summary>Takes one input frame; true when <paramref name="output"/> holds the next output frame.</summary>
    public bool Next(ReadOnlySpan<float> current, double step, Span<float> output)
    {
        step = Math.Max(1, step);
        if (!_hasPrevious) { current.CopyTo(_previous); _hasPrevious = true; return false; }
        if (step == 1) _position = 0;
        var emitted = false;
        if (_position < 1)
        {
            var f = (float)_position;
            for (var ch = 0; ch < _previous.Length; ch++) output[ch] = _previous[ch] + (current[ch] - _previous[ch]) * f;
            _position += step;
            emitted = true;
        }
        _position -= 1;
        current.CopyTo(_previous);
        return emitted;
    }

    public void Reset() { _hasPrevious = false; _position = 0; Array.Clear(_previous); }
}

public enum HapticStyle { Classic = 0, Rich = 1 }

/// <summary>How the player wants plain rumble to feel as haptics: its grain, its two pitches, each motor's strength and the curve.</summary>
public sealed record RumbleFeel(HapticStyle Style = HapticStyle.Rich, double LowHz = RumbleSynth.DefaultLowHz, double HighHz = RumbleSynth.DefaultHighHz,
    int LowPercent = 100, int HighPercent = 100, int Texture = 0);

/// <summary>
/// Turns the two Xbox motor levels into voice-coil waveforms, the way a PS5 game would author
/// rumble as haptic audio: the heavy motor is a low thump on the left actuator, the light motor
/// a higher buzz on the right, each bleeding into the other side like a whole-body rumble.
///
/// Classic: two fixed sines (60 and 170 Hz), so every effect has the same grain.
/// Rich (default since 1.7): the same two lanes, but
///   * a short click on every sharp rise of a motor (an attack transient, ~6 ms, 230 Hz), so a hit,
///     a gunshot or a landing starts crisply instead of fading in;
///   * the pitch follows the strength (low lane 0.8-1.2 × its base, high lane 0.85-1.15 ×), so a
///     gentle engine idle and a full explosion no longer feel like one sound at two volumes;
///   * a little texture: slow random modulation on the high lane (grit) and a second harmonic on the
///     low lane at strength (body).
/// The base frequencies can be tuned to a particular controller with the sweep test.
/// </summary>
public sealed class RumbleSynth
{
    public const double DefaultLowHz = 60, DefaultHighHz = 170;
    private const double TwoPi = 2 * Math.PI;
    private const float Attack = .0045f, Release = .0011f; // per-sample smoothing at 48 kHz (~5 ms / ~20 ms)
    private const float TransientDecay = .99653f;          // e^(-1/(6 ms × 48 kHz))
    // Games often hold a motor at 1 or 2 of 255 after an effect. No one feels that, until "more detail" makes a hum of it.
    private const float Unfelt = 2.5f / 255;
    private const float TransientRise = .2f;                // a target jump this large starts a click
    private double _lowPhase, _highPhase, _clickPhase;
    private float _low, _high, _lowTarget, _highTarget, _click, _clickBalance = .5f, _grit;
    private uint _noise = 0x9E3779B9;

    private readonly StudioVoice _voice = new();
    internal DualSenseStudio.App.Models.StudioPatch? Patch { get; set; }
    public HapticStyle Style { get; set; } = HapticStyle.Classic;
    public double LowHz { get; set; } = DefaultLowHz;
    public double HighHz { get; set; } = DefaultHighHz;
    /// <summary>The player's strength per motor and curve for levels that come straight from the game (the bridge).</summary>
    internal RumbleFeel? Feel { get; set; }

    public void Render(float lowTarget, float highTarget, Span<float> left, Span<float> right)
    {
        if (Feel is { } feel)
        {
            lowTarget = lowTarget < Unfelt ? 0 : RumbleMixer.Scale(lowTarget, 100, feel.LowPercent, feel.Texture);
            highTarget = highTarget < Unfelt ? 0 : RumbleMixer.Scale(highTarget, 100, feel.HighPercent, feel.Texture);
        }
        if (Patch is { Enabled: true } patch)
        {
            _voice.Render(patch, lowTarget, highTarget, left, right);
            return;
        }
        var rich = Style == HapticStyle.Rich;
        if (rich)
        {
            // A sharp rise in either motor starts the click; its side follows the motor that rose more.
            var lowRise = lowTarget - _lowTarget;
            var highRise = highTarget - _highTarget;
            var rise = Math.Max(lowRise, highRise);
            if (rise >= TransientRise)
            {
                _click = Math.Min(1, Math.Max(_click, rise * 1.1f));
                _clickBalance = lowRise >= highRise ? .7f : .3f;
                _clickPhase = 0;
            }
        }
        _lowTarget = lowTarget; _highTarget = highTarget;
        for (var i = 0; i < left.Length; i++)
        {
            _low += (lowTarget - _low) * (lowTarget > _low ? Attack : Release);
            _high += (highTarget - _high) * (highTarget > _high ? Attack : Release);
            if (_low < 1e-4f && _high < 1e-4f && lowTarget == 0 && highTarget == 0 && _click < 1e-4f) { _low = _high = _click = 0; continue; }
            float l, r;
            if (!rich)
            {
                var low = (float)Math.Sin(_lowPhase) * _low;
                var high = (float)Math.Sin(_highPhase) * _high;
                _lowPhase = (_lowPhase + TwoPi * LowHz / 48000) % TwoPi;
                _highPhase = (_highPhase + TwoPi * HighHz / 48000) % TwoPi;
                l = low * .85f + high * .35f;
                r = high * .85f + low * .35f;
            }
            else
            {
                // Grit: white noise through a one-pole low-pass (~25 Hz), so it is felt as roughness, not hiss.
                _noise = _noise * 1664525 + 1013904223;
                var white = (_noise >> 8) / 8388608f - 1f;
                _grit += (white - _grit) * .0033f;
                var lowSine = (float)Math.Sin(_lowPhase);
                var low = (lowSine + .15f * _low * (float)Math.Sin(2 * _lowPhase)) * _low;
                var high = (float)Math.Sin(_highPhase) * _high * (1 + 2.5f * _grit * _high);
                _lowPhase = (_lowPhase + TwoPi * LowHz * (.8 + .4 * _low) / 48000) % TwoPi;
                _highPhase = (_highPhase + TwoPi * HighHz * (.85 + .3 * _high) / 48000) % TwoPi;
                var click = 0f;
                if (_click > 1e-4f)
                {
                    click = (float)Math.Sin(_clickPhase) * _click;
                    _clickPhase += TwoPi * 230 / 48000;
                    _click *= TransientDecay;
                }
                else _click = 0;
                l = low * .85f + high * .35f + click * _clickBalance;
                r = high * .85f + low * .35f + click * (1 - _clickBalance);
            }
            left[i] += l;
            right[i] += r;
        }
    }

    // A Studio patch keeps sounding through its release after the motors stop.
    public bool Active => _low > 0 || _high > 0 || _click > 0 || (Patch is { Enabled: true } && _voice.Active);

    internal void Reset()
    {
        _voice.Reset();
        _low = _high = _lowTarget = _highTarget = _click = _grit = 0;
        _lowPhase = _highPhase = _clickPhase = 0;
    }
}

/// <summary>
/// The game's rumble commands with the moment each arrived, rendered sample by sample. The haptic lane
/// used to read only the latest command once per packet (every 21.3 ms on Bluetooth), so a pulse shorter
/// than a packet could vanish, and every change started on a packet boundary. Here each block covers
/// the stretch of time that just ended, and a command lands at its own offset inside it: nothing is
/// lost and the spacing of hits is kept. The price is a constant delay of one block instead of a
/// delay that wandered between zero and one block.
/// </summary>
public sealed class RumbleTimeline
{
    public readonly record struct Command(float Low, float High, long Until, long At);
    private const int Capacity = 256;
    private readonly object _gate = new();
    private readonly Queue<Command> _pending = new();
    private Command _current;
    private double _windowEnd = double.NaN;

    /// <summary>Times in Stopwatch ticks. <paramref name="until"/>: when the command expires on its own.</summary>
    public void Push(float low, float high, long until, long at)
    {
        lock (_gate)
        {
            if (_pending.Count == Capacity) _pending.Dequeue();
            _pending.Enqueue(new(low, high, until, at));
        }
    }

    public int Pending { get { lock (_gate) return _pending.Count; } }

    // Render thread only. Skip silent periods without dropping commands racing the idle check.
    internal void RestartWindow() => _windowEnd = double.NaN;

    public void Clear()
    {
        lock (_gate) _pending.Clear();
        _current = default;
        Level = 0;
        _windowEnd = double.NaN;
    }

    /// <summary>
    /// Renders left.Length frames covering the time just before <paramref name="now"/>. Consecutive calls
    /// cover consecutive stretches; a gap or drift of more than four blocks starts again at now.
    /// </summary>
    public void Render(RumbleSynth synth, Span<float> left, Span<float> right, long now, double ticksPerFrame)
    {
        var frames = left.Length;
        var span = frames * ticksPerFrame;
        var start = _windowEnd;
        if (double.IsNaN(start) || Math.Abs(now - span - start) > span * 4 + Stopwatch.Frequency / 20) start = now - span;
        _windowEnd = start + span;
        var i = 0;
        lock (_gate)
        {
            while (i < frames)
            {
                var t = start + i * ticksPerFrame;
                while (_pending.Count > 0 && _pending.Peek().At <= t) _current = _pending.Dequeue();
                var next = frames;
                if (_pending.Count > 0) next = Math.Min(next, (int)Math.Ceiling((_pending.Peek().At - start) / ticksPerFrame));
                var live = _current.Until >= t;
                if (live && _current.Until < start + span) next = Math.Min(next, (int)Math.Floor((_current.Until - start) / ticksPerFrame) + 1);
                next = Math.Clamp(next, i + 1, frames);
                synth.Render(live ? _current.Low : 0, live ? _current.High : 0, left[i..next], right[i..next]);
                i = next;
            }
            Level = _current.Until >= start + span ? Math.Max(_current.Low, _current.High) : 0;
        }
    }

    /// <summary>The commanded strength (0-1) at the end of the last rendered block; 0 when expired or stopped.</summary>
    public float Level { get; private set; }
}

/// <summary>Short built-in patterns for the test buttons.</summary>
public static class HapticPatterns
{
    public const int HapticTestFrames = 48000 * 13 / 10;

    /// <summary>A PS5-style check: a sweep from left to right, then two heartbeat pulses on both actuators.</summary>
    public static (float Left, float Right) Haptic(int frame)
    {
        var t = frame / 48000d;
        if (t < .6)
        {
            var hz = 70 + 230 * t / .6;
            var v = (float)(Math.Sin(2 * Math.PI * hz * t) * .8 * Math.Sin(Math.PI * t / .6));
            return (v * (float)(1 - t / .6), v * (float)(t / .6));
        }
        var beat = (t - .7) % .3;
        if (t < .7 || t > 1.3 || beat > .09) return (0, 0);
        var pulse = (float)(Math.Sin(2 * Math.PI * 55 * beat) * Math.Exp(-beat * 35));
        return (pulse, pulse);
    }

    /// <summary>Length of n short ticks; the profile switch confirms its number by feel.</summary>
    public static int TickFrames(int count) => 48000 * (count * 110) / 1000;

    public static float Tick(int frame)
    {
        var t = frame / 48000d % .11;
        return t < .035 ? (float)(Math.Sin(2 * Math.PI * 150 * t) * .8) : 0;
    }

    /// <summary>
    /// The frequency sweep for tuning the synthesizer to a controller: each step is 0.5 s of one sine on
    /// both actuators at the same level, then 0.2 s of quiet. The step where the pad feels strongest is
    /// where its voice coils resonate; the rumble lanes can then be moved there.
    /// </summary>
    public static readonly int[] SweepSteps = [30, 40, 50, 60, 70, 80, 100, 125, 150, 175, 200, 250, 300, 400];
    private const int SweepStepFrames = 48000 * 7 / 10, SweepToneFrames = 48000 / 2;
    public static int SweepFrames => SweepSteps.Length * SweepStepFrames;
    /// <summary>The step playing at <paramref name="frame"/>, in Hz, or 0 past the end.</summary>
    public static int SweepFrequency(int frame) => frame >= 0 && frame < SweepFrames ? SweepSteps[frame / SweepStepFrames] : 0;

    public static float Sweep(int frame)
    {
        var hz = SweepFrequency(frame);
        var inStep = frame % SweepStepFrames;
        if (hz == 0 || inStep >= SweepToneFrames) return 0;
        // 10 ms fades so the step edges do not click; equal level on every step.
        var fade = Math.Min(1, Math.Min(inStep, SweepToneFrames - inStep) / 480f);
        return (float)Math.Sin(2 * Math.PI * hz * inStep / 48000d) * .7f * fade;
    }
}
