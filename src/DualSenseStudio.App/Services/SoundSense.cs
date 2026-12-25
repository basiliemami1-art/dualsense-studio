using System.Diagnostics;

namespace DualSenseStudio.App.Services;

internal enum SoundHitKind { Shot, Blast, Beat, Gear }

/// <summary>
/// One sudden event heard in the game. Strength 0-1 relative to the loudest recent sounds, Weight 0 (light, sharp)
/// to 1 (deep), Balance 0 (left) to 1 (right), At in Stopwatch ticks. Musical: it fell on a steady beat. Sure 0-1: how
/// much it sounds like a gun or a blast rather than like a drum, a note or a word (see <see cref="SoundSense.Doubt"/>).
/// </summary>
internal readonly record struct SoundHit(SoundHitKind Kind, float Strength, float Weight, float Balance, long At, bool Musical = false, float Sure = 1)
{
    /// <summary>What a hit needs to be acted on when nothing but its sound speaks for it.</summary>
    public const float Enough = .25f;
}

/// <summary>
/// What goes on for longer, each 0-1: rain, an engine and its pitch, road noise and its roughness, the boom after a
/// blast, wind with its gusts.
/// </summary>
internal readonly record struct SoundScene(float Rain = 0, float Engine = 0, float EngineHz = 0, float Road = 0, float Rough = 0, float Boom = 0,
    float Wind = 0);

/// <summary>5 ms of the game's lows as an actuator plays them, left and right; the last frame was heard at that moment.</summary>
internal delegate void FeltTap(ReadOnlySpan<float> left, ReadOnlySpan<float> right, long endsAt);

/// <summary>
/// Hears gameplay events in a game's own sound, 5 ms at a time. No recording is kept: the last 1.5 s exist only
/// as band levels. Each decision uses at most 10 ms of sound after the event, because a haptic that comes later
/// than that no longer feels like part of it.
///
///   * Shot: every band from 110 Hz to 16 kHz jumps within 15 ms, and by similar amounts. A voice lacks the top or
///     the bottom, a beep has one band, a bass note has only the lowest.
///   * Blast: the lowest bands jump together with the middle; the boom that follows is measured, not assumed.
///   * Heartbeat: dull thumps with nothing above 400 Hz, once their spacing has repeated.
///   * Rain and road: the level that is never undercut for 1.5 s, which speech, music and shots all undercut.
///   * Wind: dark noise whose strength swells and sinks over seconds, with no pitch in it.
///   * Engine: a pitch between 27 and 250 Hz that glides without breaking off; a sudden drop or jump is a gear change.
/// </summary>
internal sealed class SoundSense
{
    public const int Rate = 48000, HopFrames = 240;
    private const int Bands = 5, History = 64, HopsPerSecond = Rate / HopFrames;
    private const int Sub = 0, Low = 1, Mid = 2, High = 3, Air = 4;
    private static readonly double[] Edges = [25, 110, 400, 2000, 7000, 16000];
    private const float Quiet = -100;

    private readonly Action<SoundHit> _hit;
    private readonly Action<SoundScene, long>? _changed;
    private readonly FeltTap? _felt;
    private readonly FilterChain[] _filters = new FilterChain[Bands * 2];
    private readonly float[] _left = new float[HopFrames], _right = new float[HopFrames], _work = new float[HopFrames];
    private int _filled;
    private long _hops;
    private readonly float[,] _db = new float[Bands, History];
    private readonly float[] _now = new float[Bands];

    private float _peak = -36, _lowPeak = -36;
    private long _lastHit = -1000, _lastBlast = -1000, _lastThump = -1000, _pendingAt = -1;
    private long _pendingTime;
    private float _boom, _boomTop;
    private long _boomFrom = -10000;
    private SoundScene _scene;

    /// <summary>-1 (only clear events) to 1 (faint ones too).</summary>
    public float Sensitivity { get; set; }
    public SoundScene Scene => _scene;

    public SoundSense(Action<SoundHit> hit, Action<SoundScene, long>? changed = null, FeltTap? felt = null)
    {
        _hit = hit; _changed = changed; _felt = felt;
        for (var b = 0; b < Bands; b++)
            _filters[b] = FilterChain.Band(Edges[b], Edges[b + 1]);
        for (var b = 0; b < Bands; b++) _filters[Bands + b] = FilterChain.Band(Edges[b], Edges[b + 1]);
        for (var b = 0; b < Bands; b++) for (var i = 0; i < History; i++) _db[b, i] = Quiet;
        _pitch = new PitchTrack();
    }

    /// <summary>Interleaved 48 kHz stereo; <paramref name="endsAt"/>: when its last frame was heard (Stopwatch ticks).</summary>
    public void Write(ReadOnlySpan<float> stereo, long endsAt)
    {
        var frames = stereo.Length / 2;
        for (var i = 0; i < frames; i++)
        {
            var l = stereo[i * 2]; var r = stereo[i * 2 + 1];
            // One bad sample would stay in the filters for good.
            _left[_filled] = float.IsFinite(l) ? Math.Clamp(l, -4, 4) : 0;
            _right[_filled] = float.IsFinite(r) ? Math.Clamp(r, -4, 4) : 0;
            if (++_filled < HopFrames) continue;
            _filled = 0;
            Hop(endsAt - (long)((frames - 1 - i) * (double)Stopwatch.Frequency / Rate));
        }
    }

    private float At(int band, int hopsAgo) => _db[band, (int)((_hops - hopsAgo) & (History - 1))];

    private float Max(int band, int from, int to)
    {
        var max = Quiet;
        for (var i = from; i <= to; i++) max = Math.Max(max, At(band, i));
        return max;
    }

    private static float Db(double power) => (float)(10 * Math.Log10(power + 1e-10));
    private static double Power(float db) => Math.Pow(10, db / 10);
    private static float Ramp(float x, float zero, float one)
    {
        var t = Math.Clamp((x - zero) / (one - zero), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private void Hop(long at)
    {
        _hops++;
        double total = 0;
        Array.Clear(_feltLeft); Array.Clear(_feltRight);
        for (var b = 0; b < Bands; b++)
        {
            _left.CopyTo(_work, 0);
            var l = _filters[b].Energy(_work);
            if (b <= Low) Add(_work, _feltLeft);
            _right.CopyTo(_work, 0);
            var r = _filters[Bands + b].Energy(_work);
            if (b <= Low) Add(_work, _feltRight);
            var both = (l + r) / 2;
            _db[b, (int)(_hops & (History - 1))] = _now[b] = Db(both);
            total += both;
            if (b is Mid or High) { _sideTotal += l + r; _sideRight += r; }
        }
        _sideTotal *= .8; _sideRight *= .8;
        var loud = Db(total);
        // The loudest recent sound is the yardstick, so the game's own volume setting does not matter.
        _peak = Math.Max(Math.Max(loud, _peak - .5f / HopsPerSecond), -36);
        var low = Db(Power(_now[Sub]) + Power(_now[Low]));
        _lowPeak = Math.Max(Math.Max(low, _lowPeak - .5f / HopsPerSecond), -40);

        if (_felt != null) Feel(at);
        Beat();
        Hits(loud, low, at);
        Boom();
        _pitch.Feed(_left, _right);
        if (_hops % 4 == 0) Sustained(at);
    }

    // ---- The sound itself, for the hands ---------------------------------------------------------------

    private readonly float[] _feltLeft = new float[HopFrames], _feltRight = new float[HopFrames];
    private readonly FilterChain _softLeft = FilterChain.LowPass(150), _softRight = FilterChain.LowPass(150);
    private static void Add(float[] from, float[] to) { for (var i = 0; i < to.Length; i++) to[i] += from[i]; }

    /// <summary>
    /// Only the lows, measured against the loudest recent sound. Higher up an actuator is heard more than it is felt,
    /// as a rattle in the controller.
    /// </summary>
    private void Feel(long at)
    {
        _softLeft.Run(_feltLeft); _softRight.Run(_feltRight);
        var scale = MathF.Pow(10, -_peak / 20) * .9f;
        for (var i = 0; i < HopFrames; i++)
        {
            _feltLeft[i] = Math.Clamp(_feltLeft[i] * scale, -1, 1);
            _feltRight[i] = Math.Clamp(_feltRight[i] * scale, -1, 1);
        }
        _felt!(_feltLeft, _feltRight, at);
    }

    private double _sideTotal, _sideRight;
    private float Balance => _sideTotal < 1e-9 ? .5f : (float)Math.Clamp(_sideRight / _sideTotal, 0, 1);

    // ---- Sudden events -------------------------------------------------------------------------------

    private void Hits(float loud, float low, long at)
    {
        if (_hops < 16) return;
        Confirm(at);
        // A shot is announced one hop after it is first seen, when its full level is known.
        if (_pendingAt >= 0)
        {
            _pendingAt = -1;
            Announce(SoundHitKind.Shot, Math.Max(loud, Db(PowerAgo(1))), _pendingTime);
            return;
        }
        if (_hops - _lastHit < 11) return;
        if (IsShot(loud)) { _pendingAt = _hops; _pendingTime = at; _lastHit = _hops; return; }
        if (_hops - _lastHit > 16 && _hops - _lastBlast > 30 && IsBlast(loud, low))
        {
            _lastBlast = _hops; _lastHit = _hops;
            Announce(SoundHitKind.Blast, Math.Max(low, Db(LowAgo(3))), at);
            return;
        }
        if (_hops - _lastThump > 20 && _hops - _lastHit > 16 && IsThump()) { _lastThump = _hops; Thump(at); }
    }

    private double PowerAgo(int hops) { double p = 0; for (var b = 0; b < Bands; b++) p += Power(At(b, hops)); return p; }
    private double LowAgo(int hops) { double p = 0; for (var i = 1; i <= hops; i++) p = Math.Max(p, Power(At(Sub, i)) + Power(At(Low, i))); return p; }

    /// <summary>How far a band rose above everything it held in the hops before, and the sound that came in with it.</summary>
    private (float Rise, float Added) Jump(int band, int attack, int before)
    {
        var now = Max(band, 0, attack);
        var then = Max(band, attack + 3, before);
        return (now - then, Db(Math.Max(0, Power(now) - Power(then))));
    }

    private bool IsShot(float loud)
    {
        if (Math.Max(loud, Db(PowerAgo(1))) < Math.Max(_peak - 16 - 5 * Sensitivity, -52)) return false;
        // In automatic fire a round is measured against the fading of the one before, not against its bang, and
        // rises less above it.
        var since = _hops - _lastHit;
        var rapid = since < 28 && _lastHit != _lastBlast;
        var before = rapid ? 7 : 12;
        var low = Jump(Low, 1, before); var mid = Jump(Mid, 1, before); var high = Jump(High, 1, before); var air = Jump(Air, 1, before);
        var smallest = Math.Min(Math.Min(low.Rise, mid.Rise), Math.Min(high.Rise, air.Rise));
        if (smallest < (rapid ? 2 : 3.5f) || low.Rise + mid.Rise + high.Rise + air.Rise < (rapid ? 20 : 30) - 6 * Sensitivity) return false;
        var strongest = Math.Max(Math.Max(low.Added, mid.Added), Math.Max(high.Added, air.Added));
        // The hard consonants of speech fill all four bands too, but with little below 400 Hz.
        var top = 16 - 4 * _voice + 2 * Sensitivity;
        return low.Added > strongest - 9 - Sensitivity && mid.Added > strongest - top && high.Added > strongest - top
            && air.Added > strongest - (25 - 7 * _voice + 2 * Sensitivity);
    }

    private bool IsBlast(float loud, float low)
    {
        var level = Math.Max(low, Db(LowAgo(3)));
        if (level < Math.Max(_lowPeak - 13 - 4 * Sensitivity, -48) || level < loud - 4) return false;
        var sub = Jump(Sub, 3, 24); var bass = Jump(Low, 3, 24); var mid = Jump(Mid, 3, 24);
        return sub.Rise >= 10 - 3 * Sensitivity && bass.Rise >= 7 - 2 * Sensitivity && mid.Rise >= 5 - Sensitivity
            && sub.Added > bass.Added - 5 && sub.Added > mid.Added - 3 && mid.Added > sub.Added - Dull;
    }

    /// <summary>A thump whose middle band is this many dB below its bass is a heartbeat's; a blast has more.</summary>
    private const float Dull = 22;

    private bool IsThump()
    {
        var sub = Jump(Sub, 3, 20);
        if (Max(Sub, 0, 3) < -54 || sub.Rise < 8 - 2 * Sensitivity) return false;
        for (var b = Mid; b <= Air; b++) if (Jump(b, 3, 20).Added > sub.Added - Dull) return false;
        return true;
    }

    private void Announce(SoundHitKind kind, float level, long at)
    {
        var reference = kind == SoundHitKind.Blast ? _lowPeak : _peak;
        var strength = Math.Clamp(1 - (reference - level) / 22, .15f, 1);
        double lows = 0, all = 0;
        for (var b = 0; b < Bands; b++) { var p = Power(Max(b, 0, 3)); all += p; if (b <= Low) lows += p; }
        var weight = kind == SoundHitKind.Blast ? Math.Clamp((float)(lows / all), .55f, 1) : Ramp((float)(lows / all), .05f, .8f);
        _boomTop = Math.Max(Max(Sub, 0, 3), -60);
        _boomFrom = _hops;
        var musical = OnBeat();
        var sure = Doubt(level, musical);
        // The rounds of a burst come faster than any drummer plays, and the first one has shown what they are.
        if (_hops - _sureAt < 32) sure = Math.Max(sure, .9f * _sure);
        (_sure, _sureAt) = (sure, _hops);
        if (sure < SoundHit.Enough) { _drums[0] = _drums[1]; _drums[1] = _drums[2]; _drums[2] = _hops; }
        if (sure < SoundHit.Enough && weight > .45f && !musical && _pulse.Expected < 2.5f)
            _unsure = new(_hops, at, Max(Low, 0, 3), Max(Mid, 0, 3), Max(Low, 6, 20), Max(Mid, 6, 20), Math.Max(strength, .5f), Math.Max(weight, .7f), Balance);
        _hit(new(kind, strength, weight, Balance, at, musical, sure));
    }

    // When the last three hits that were probably drums fell.
    private readonly long[] _drums = [-10000, -10000, -10000];
    private float _sure;
    private long _sureAt = -1000;

    /// <summary>
    /// The clues that a hit is no drum, weighed into one number. A gun or a blast fills the middle of the spectrum as
    /// much as the lows, is among the loudest things of late, and comes unannounced; a drum stands out in the lows, in
    /// the middle of notes, at a moment when something always begins. The weights were fitted to the tuning half of the
    /// made-up sounds in the tests and measured on the other half; docs/SMART-HAPTICS.md has the numbers.
    /// </summary>
    private float Doubt(float level, bool musical)
    {
        static float Part(float v, float from, float to) => Math.Clamp((v - from) / (to - from), 0, 1);
        var low = Jump(Low, 2, 12).Added; var mid = Jump(Mid, 2, 12).Added; var high = Jump(High, 2, 12).Added; var air = Jump(Air, 2, 12).Added;
        var strongest = Math.Max(Math.Max(low, mid), Math.Max(high, air));
        double before = 0;
        for (var i = 4; i < 44; i++) before += PowerAgo(i);
        var clues = -4.3f + 4.1f * Part(mid - strongest, -14, 0) + .7f * Part(high - strongest, -18, 0)
            + 3.7f * Part(level - _peak, -14, 0) + .5f * Part(level - Db(before / 40), 0, 25)
            - .7f * Part(_pulse.Expected, 0, 3) - 2.9f * _tonal - (musical ? 1 : 0);
        return 1 / (1 + MathF.Exp(-clues));
    }

    // A deep hit that might have been a drum. After 60 ms a drum has nearly died away, and a blast has hardly begun to.
    private readonly record struct Unsure(long Hop, long At, float Low, float Mid, float LowBefore, float MidBefore, float Strength, float Weight, float Balance);
    private Unsure? _unsure;
    private const int WaitHops = 12;
    private void Confirm(long at)
    {
        if (_unsure is not { } u || _hops - u.Hop < WaitHops) return;
        _unsure = null;
        var low = Max(Low, 0, 3); var mid = Max(Mid, 0, 3);
        if (low < u.Low - 7 || mid < u.Mid - 7 || low < u.LowBefore + 6 || mid < u.MidBefore + 6) return;
        _lastBlast = _hops;
        _hit(new(SoundHitKind.Blast, u.Strength, u.Weight, u.Balance, u.At, false, .5f));
    }

    // ---- What surrounds a hit ------------------------------------------------------------------------------

    private readonly Pulse _pulse = new();
    private float _onset;
    // How suddenly each band rises, 0-1 a band: the notes and drums between the hits as well as the hits themselves.
    private void Beat()
    {
        float rise = 0;
        for (var b = 0; b < Bands; b++)
        {
            if (_now[b] < Math.Max(_peak - 45, -70)) continue;
            rise += Math.Clamp((_now[b] - Max(b, 2, 7) - 3) / 12, 0, 1);
        }
        _onset = Math.Max(_onset, rise);
        if (_hops % 2 != 0) return;
        _pulse.Feed(_onset);
        _onset = 0;
    }

    // Drums are as sudden as shots, but they keep time: eight hits whose gaps are whole or half beats of one
    // tempo are music. Automatic fire is faster than any beat, and people do not tap a trigger that evenly.
    private readonly long[] _hitTimes = new long[9];
    private int _hitCount;
    private bool OnBeat()
    {
        Array.Copy(_hitTimes, 1, _hitTimes, 0, _hitTimes.Length - 1);
        _hitTimes[^1] = _hops;
        _hitCount = Math.Min(_hitCount + 1, _hitTimes.Length);
        if (_hitCount < 7) return false;
        Span<float> gaps = stackalloc float[_hitCount - 1];
        for (var i = 0; i < gaps.Length; i++) gaps[i] = _hitTimes[^(i + 1)] - _hitTimes[^(i + 2)];
        float lately = 0;
        foreach (var gap in gaps[..6]) lately += gap;
        if (lately > 7 * HopsPerSecond) return false;
        Span<float> sorted = stackalloc float[gaps.Length];
        gaps.CopyTo(sorted); sorted.Sort();
        var beat = sorted[sorted.Length / 2];
        if (beat < .24f * HopsPerSecond || beat > 1.1f * HopsPerSecond) return false;
        float error = 0;
        foreach (var gap in gaps)
        {
            var halves = Math.Max(1, MathF.Round(gap / beat * 2));
            error += Math.Abs(gap / beat * 2 - halves) / 2;
        }
        if (error / gaps.Length >= .035f) return false;
        _musicUntil = _hops + 3 * HopsPerSecond;
        return true;
    }

    // ---- Heartbeat -----------------------------------------------------------------------------------

    private readonly long[] _thumps = new long[6];
    private int _thumpCount;
    private long _heartUntil = -1, _musicUntil = -1;
    private void Thump(long at)
    {
        Array.Copy(_thumps, 1, _thumps, 0, _thumps.Length - 1);
        _thumps[^1] = _hops;
        _thumpCount = Math.Min(_thumpCount + 1, _thumps.Length);
        // Once the rhythm is known, a beat it missed does not start the count again. Drums are no heart.
        if (_hops < _musicUntil || _hops - _drums[0] < 4 * HopsPerSecond) return;
        if (IsHeartbeat(out var second)) _heartUntil = _hops + 5 * HopsPerSecond / 2;
        else if (_hops > _heartUntil) return;
        _hit(new(SoundHitKind.Beat, second ? .7f : 1, 1, .5f, at));
    }

    private bool IsHeartbeat(out bool second)
    {
        second = false;
        if (_thumpCount < 5) return false;
        float Gap(int i) => (_thumps[^i] - _thumps[^(i + 1)]) / (float)HopsPerSecond;
        static bool Same(float a, float b, float tolerance) => Math.Abs(a - b) <= tolerance * Math.Max(a, b);
        float g1 = Gap(1), g2 = Gap(2), g3 = Gap(3), g4 = Gap(4);
        // Lub-dub: a short and a long gap take turns.
        if (Same(g1, g3, .22f) && Same(g2, g4, .22f))
        {
            var (small, large) = (Math.Min(g1, g2), Math.Max(g1, g2));
            if (small is > .1f and < .5f && large > small * 1.1f && small + large is > .35f and < 1.7f) { second = g1 < g2; return true; }
        }
        // Or one even thump per beat.
        var mean = (g1 + g2 + g3 + g4) / 4;
        return mean is > .38f and < 1.4f && Same(g1, mean, .08f) && Same(g2, mean, .08f) && Same(g3, mean, .08f) && Same(g4, mean, .08f);
    }

    // The sound of a blast after its first moment: how far the lowest band still stands above its own decay.
    private void Boom()
    {
        var age = _hops - _boomFrom;
        _boom = age > 1.2 * HopsPerSecond || _boomTop <= -60 ? 0 : Math.Clamp(1 - (_boomTop - Max(Sub, 0, 3)) / 24, 0, 1);
        _scene = _scene with { Boom = _boom };
    }

    // ---- Lasting sounds ------------------------------------------------------------------------------

    private const int Blocks = 75; // 1.5 s of 20 ms blocks
    private readonly float[,] _blocks = new float[Bands, Blocks];
    private readonly float[] _sorted = new float[Blocks];
    private int _block, _blockCount;
    private readonly PitchTrack _pitch;
    private float _rain, _road, _rough, _voice;

    private (float Floor, float Spread) Floor(int band)
    {
        for (var i = 0; i < Blocks; i++) _sorted[i] = _blocks[band, i];
        Array.Sort(_sorted);
        return (_sorted[Blocks * 15 / 100], _sorted[Blocks * 40 / 100] - _sorted[Blocks * 15 / 100]);
    }

    private void Sustained(long at)
    {
        for (var b = 0; b < Bands; b++)
        {
            double p = 0;
            for (var i = 0; i < 4; i++) p += Power(At(b, i));
            _blocks[b, _block] = Db(p / 4);
        }
        _block = (_block + 1) % Blocks;
        _blockCount = Math.Min(_blockCount + 1, Blocks);

        var ready = _blockCount == Blocks;
        var (low, _) = Floor(Low); var (mid, midSpread) = Floor(Mid); var (high, highSpread) = Floor(High); var (air, _) = Floor(Air);
        // Rain is bright and reaches the top band; road noise is darkest at the top.
        var rain = !ready ? 0 : Ramp(high, -64, -40) * Ramp(high - low, -9, 0) * Ramp(air - high, -20, -10) * (1 - Ramp(highSpread, 3, 7));
        var road = !ready ? 0 : Ramp(mid, -62, -36) * Ramp(mid - high, -2, 5) * (1 - Ramp(midSpread, 6, 12));
        _rain += (rain - _rain) * (rain > _rain ? .06f : .12f);
        _road += (road - _road) * (road > _road ? .06f : .12f);
        if (_rain < .01f && rain == 0) _rain = 0;
        if (_road < .01f && road == 0) _road = 0;

        // How uneven the road is: the spread of the middle band's strength over the last 0.6 s.
        double sum = 0, squares = 0;
        for (var i = 1; i <= 30; i++) { var a = Math.Sqrt(Power(_blocks[Mid, (_block - i + Blocks) % Blocks])); sum += a; squares += a * a; }
        var mean = sum / 30;
        var uneven = mean < 1e-5 ? 0 : (float)(Math.Sqrt(Math.Max(0, squares / 30 - mean * mean)) / mean);
        _rough += (Ramp(uneven, .14f, .42f) - _rough) * .1f;

        _pitch.Update();
        Wind(ready, low, mid, midSpread, high);
        // A voice: a clear pitch from 70 Hz up, with nothing much below it.
        var voiced = _pitch.Clarity > .7f && _pitch.Heard > 70 && Max(Low, 0, 3) > Max(Sub, 0, 3) + 6 && Max(Mid, 0, 3) > -55;
        _voice = Math.Clamp(_voice + (voiced ? .12f : -.015f), 0, 1);
        if (_pitch.TakeGearChange(out var up)) _hit(new(SoundHitKind.Gear, up ? 1 : .8f, .5f, .5f, at));
        _scene = new(_rain, _pitch.Level, _pitch.Hz, _road, _rough, _boom, _wind);
        _changed?.Invoke(_scene, at);
    }

    // Wind is known by its slow gusts, so four seconds are looked at. Once known, it is followed from gust to gust.
    private readonly float[] _gusts = new float[200];
    private int _gust, _gustCount;
    private float _wind, _windy, _windTop = -99, _tonal = 1;
    private void Wind(bool ready, float low, float mid, float midSpread, float high)
    {
        // The least of the last 200 ms: shots and words stand above it.
        float quietLow = 0, quietMid = 0;
        for (var i = 1; i <= 10; i++)
        {
            var k = (_block - i + Blocks) % Blocks;
            quietLow = Math.Min(quietLow, _blocks[Low, k]); quietMid = Math.Min(quietMid, _blocks[Mid, k]);
        }
        var level = Db(Power(quietLow) + Power(quietMid));
        _gusts[_gust] = level; _gust = (_gust + 1) % _gusts.Length; _gustCount = Math.Min(_gustCount + 1, _gusts.Length);
        _tonal += (_pitch.Clarity - _tonal) * .02f;
        if (!ready || _gustCount < _gusts.Length / 2) return;
        double sum = 0, squares = 0;
        for (var i = 0; i < _gustCount; i++) { sum += _gusts[i]; squares += (double)_gusts[i] * _gusts[i]; }
        var sway = (float)Math.Sqrt(Math.Max(0, squares / _gustCount - sum / _gustCount * (sum / _gustCount)));
        WindClues = (mid - high, sway, _tonal, midSpread, level);
        var likely = Ramp(mid - high, 2.5f, 6) * Ramp(sway, 1, 2) * (1 - Ramp(sway, 7, 11)) * (1 - Ramp(_tonal, .42f, .58f)) * (1 - Ramp(midSpread, 7, 12))
            * (1 - Ramp(_rough, .45f, .85f));
        _windy += (likely - _windy) * (likely > _windy ? .012f : .03f);
        // Its strength is the gust against the strongest of the last half minute, so that a storm swells as well.
        _windTop = Math.Max(level, _windTop - .01f);
        var wind = Ramp(_windy, .3f, .7f) * Ramp(level, -62, -42) * (.2f + .8f * Ramp(level, _windTop - 13, _windTop - 1));
        _wind += (wind - _wind) * .12f;
        if (_wind < .01f && wind < .005f) _wind = 0;
    }
    internal (float Dark, float Sway, float Tonal, float Spread, float Level) WindClues { get; private set; }
}

/// <summary>
/// The rhythm of everything that starts suddenly, in steps of 10 ms: how well it repeats itself after a tenth of a
/// second to 1.2 s, and whether something was due at this moment.
/// </summary>
internal sealed class Pulse
{
    private const int Shortest = 18, Longest = 125, Ring = 512;
    private const float Fade = .9976f; // about 4 s
    private readonly float[] _past = new float[Ring], _again = new float[Longest + 1];
    private int _at;
    private float _mean, _power, _strength;

    /// <summary>0: no rhythm; 1: it repeats itself exactly.</summary>
    public float Clarity { get; private set; }
    /// <summary>How much began one and two beats ago, beside what usually begins at any moment.</summary>
    public float Expected { get; private set; }
    /// <summary>How much begins at any moment.</summary>
    public float Density => _mean;

    private float Ago(int steps) => _past[(_at - steps) & (Ring - 1)];

    public void Feed(float onset)
    {
        _at = (_at + 1) & (Ring - 1);
        _past[_at] = onset;
        _mean = _mean * Fade + onset * (1 - Fade);
        // Compared a step later, when the neighbours on both sides are known: hands are not exact to 10 ms.
        var now = (Ago(2) + 2 * Ago(1) + onset) / 4 - _mean;
        _smooth[_at] = now;
        _power = _power * Fade + now * now;
        var best = 0f; var lag = 0;
        for (var i = Shortest; i <= Longest; i++)
        {
            _again[i] = _again[i] * Fade + now * _smooth[(_at - i) & (Ring - 1)];
            if (_again[i] > best) { best = _again[i]; lag = i; }
        }
        _strength = _power < 1e-3f ? 0 : best / _power;
        Clarity = Math.Clamp(_strength, 0, 1);
        if (lag == 0) { Expected = 0; return; }
        float Near(int steps) => Math.Max(Ago(steps), Math.Max(Ago(steps - 1), Ago(steps + 1)));
        Expected = Math.Min(Near(lag), Near(2 * lag));
    }
    private readonly float[] _smooth = new float[Ring];
}

/// <summary>A fourth-order band-pass (two Butterworth high-passes, two low-passes) that leaves its output in the buffer.</summary>
internal sealed class FilterChain
{
    private readonly double[] _b0, _b1, _b2, _a1, _a2, _s1, _s2;

    private FilterChain((double b0, double b1, double b2, double a1, double a2)[] sections)
    {
        _b0 = [.. sections.Select(s => s.b0)]; _b1 = [.. sections.Select(s => s.b1)]; _b2 = [.. sections.Select(s => s.b2)];
        _a1 = [.. sections.Select(s => s.a1)]; _a2 = [.. sections.Select(s => s.a2)];
        _s1 = new double[sections.Length]; _s2 = new double[sections.Length];
    }

    public static FilterChain Band(double from, double to) => new([Section(from, false), Section(from, false), Section(to, true), Section(to, true)]);
    public static FilterChain LowPass(double hz) => new([Section(hz, true), Section(hz, true)]);

    // RBJ cookbook, Q = 0.707.
    private static (double, double, double, double, double) Section(double hz, bool low)
    {
        var w = 2 * Math.PI * hz / SoundSense.Rate;
        var alpha = Math.Sin(w) / Math.Sqrt(2);
        var cos = Math.Cos(w);
        var a0 = 1 + alpha;
        var edge = low ? (1 - cos) / 2 : (1 + cos) / 2;
        return (edge / a0, (low ? 2 : -2) * edge / a0, edge / a0, -2 * cos / a0, (1 - alpha) / a0);
    }

    public void Run(Span<float> x)
    {
        for (var k = 0; k < _b0.Length; k++)
        {
            double b0 = _b0[k], b1 = _b1[k], b2 = _b2[k], a1 = _a1[k], a2 = _a2[k], s1 = _s1[k], s2 = _s2[k];
            for (var i = 0; i < x.Length; i++)
            {
                double v = x[i];
                var y = b0 * v + s1;
                s1 = b1 * v - a1 * y + s2;
                s2 = b2 * v - a2 * y;
                x[i] = (float)y;
            }
            // Silence would otherwise decay into denormal numbers, which are slow.
            _s1[k] = Math.Abs(s1) < 1e-15 ? 0 : s1; _s2[k] = Math.Abs(s2) < 1e-15 ? 0 : s2;
        }
    }

    /// <summary>Filters the buffer and returns its mean square.</summary>
    public double Energy(Span<float> x)
    {
        Run(x);
        double sum = 0;
        foreach (var v in x) sum += (double)v * v;
        return sum / x.Length;
    }
}

/// <summary>
/// Follows an engine's pitch (27-250 Hz) with the normalised autocorrelation of 107 ms of sound at 3 kHz, every
/// 20 ms. An engine is a pitch that has glided on for most of a second; notes and words break off sooner.
/// </summary>
internal sealed class PitchTrack
{
    private const int Factor = 16, Size = 320, MinLag = 12, MaxLag = 110;
    private readonly FilterChain _lowPass = FilterChain.LowPass(450);
    private readonly float[] _mono = new float[SoundSense.HopFrames], _ring = new float[Size], _window = new float[Size];
    private readonly double[] _peaks = new double[MaxLag + 2];
    private int _position, _phase;
    private readonly float[] _past = new float[24];   // 480 ms of pitch
    private float _hz, _level;
    private int _run, _missed, _cool, _sinceGear = 100, _sinceJump = 100;
    private int _gear, _jumps;
    private bool _still;
    private float _restHz;

    public float Hz => _hz;
    /// <summary>The pitch and its clarity (0-1) in the last 107 ms alone, engine or not.</summary>
    public float Heard { get; private set; }
    public float Clarity { get; private set; }
    public float Level => _level;

    public void Feed(ReadOnlySpan<float> left, ReadOnlySpan<float> right)
    {
        for (var i = 0; i < _mono.Length; i++) _mono[i] = (left[i] + right[i]) * .5f;
        _lowPass.Run(_mono);
        for (; _phase < _mono.Length; _phase += Factor) { _ring[_position] = _mono[_phase]; _position = (_position + 1) % Size; }
        _phase -= _mono.Length;
    }

    public bool TakeGearChange(out bool up)
    {
        up = _gear > 0;
        var changed = _gear != 0;
        _gear = 0;
        return changed;
    }

    public void Update()
    {
        for (var i = 0; i < Size; i++) _window[i] = _ring[(_position + i) % Size];
        var (hz, clarity, power) = Pitch();
        (Heard, Clarity) = (hz, clarity);
        _sinceGear++; _sinceJump++;
        if (_jumps > 0 && --_cool <= 0) { _jumps--; _cool = 50; }
        var loud = (float)Math.Clamp((10 * Math.Log10(power + 1e-10) + 52) / 26, 0, 1);
        if (hz > 0 && clarity > .68 && loud > 0)
        {
            // The first or second harmonic may win for a moment; it is still the same engine.
            if (_hz > 0) foreach (var factor in new[] { .5f, 2f, 1 / 3f, 3f }) if (Near(hz * factor, _hz, .07f) && !Near(hz, _hz, .07f)) { hz *= factor; break; }
            var glides = _hz <= 0 || Near(hz, _hz, .07f);
            var established = _run > 40;
            var stood = _past[^8] > 0 && Near(_past[^1], _past[^8], .004f);
            if (!glides && (established || stood) && _sinceJump > 10) { _jumps = Math.Min(8, _jumps + (stood ? 3 : 1)); _sinceJump = 0; }
            // Notes that run into each other: the pitch rests, moves a step and rests again.
            var still = _past[^5] > 0 && Near(hz, _past[^5], .0025f);
            if (still && !_still)
            {
                if (_restHz > 0 && !Near(hz, _restHz, .04f)) _jumps = Math.Min(8, _jumps + 1);
                _restHz = hz;
            }
            _still = still;
            // A pitch that keeps jumping, and most of all one that stood still before each jump, is a tune.
            if ((glides || established) && _jumps < 4) { _run++; _missed = 0; }
            else _run = 0;
            _hz = hz;
        }
        else if (++_missed > 5) { _run = 0; _hz = 0; Array.Clear(_past); }

        var target = _run > 40 ? loud : 0;
        _level += (target - _level) * (target > _level ? .15f : .2f);
        if (_level < .01f && target == 0) _level = 0;

        if (_hz > 0)
        {
            Array.Copy(_past, 1, _past, 0, _past.Length - 1);
            _past[^1] = _hz;
            // Both sides of the jump must be steady, or a slipping estimate would count as a gear. The engine speeds up
            // before a gear up and slows down before a gear down; a note stays where it is.
            if (_run > 50 && _missed == 0 && _sinceGear > 25 && Near(_past[^1], _past[^3], .08f))
                for (var back = 9; back <= 14 && _gear == 0; back++)
                {
                    var (earlier, before) = (_past[^(back + 9)], _past[^back]);
                    if (earlier <= 0) break;
                    var ratio = _hz / before; var trend = before / earlier;
                    if (ratio is > .5f and < .86f && trend is > 1.004f and < 1.3f) _gear = 1;
                    else if (ratio is > 1.17f and < 1.9f && trend is < .997f and > .7f) _gear = -1;
                }
            if (_gear != 0 && _sinceGear > 25) { _sinceGear = 0; Array.Clear(_past); }
        }
    }

    private static bool Near(float a, float b, float tolerance) => Math.Abs(a - b) <= tolerance * b;

    private (float Hz, float Clarity, double Power) Pitch()
    {
        double power = 0;
        foreach (var v in _window) power += (double)v * v;
        power /= Size;
        if (power < 1e-7) return (0, 0, power);
        double best = 0;
        for (var lag = MinLag - 1; lag <= MaxLag + 1; lag++)
        {
            double cross = 0, energy = 0;
            for (int i = 0, j = lag; j < Size; i++, j++) { double a = _window[i], b = _window[j]; cross += a * b; energy += a * a + b * b; }
            _peaks[lag] = energy < 1e-12 ? 0 : 2 * cross / energy;
        }
        for (var lag = MinLag; lag <= MaxLag; lag++)
            if (_peaks[lag] >= _peaks[lag - 1] && _peaks[lag] >= _peaks[lag + 1]) best = Math.Max(best, _peaks[lag]);
        if (best <= 0) return (0, 0, power);
        for (var lag = MinLag; lag <= MaxLag; lag++)
        {
            double a = _peaks[lag - 1], b = _peaks[lag], c = _peaks[lag + 1];
            if (b < a || b < c || b < best * .9) continue;
            var curve = a - 2 * b + c;
            var offset = curve == 0 ? 0 : Math.Clamp(.5 * (a - c) / curve, -.5, .5);
            return ((float)(SoundSense.Rate / Factor / (lag + offset)), (float)b, power);
        }
        return (0, 0, power);
    }
}
