using System.Collections.Concurrent;
using System.Diagnostics;
using DualSenseStudio.App.Models;

namespace DualSenseStudio.App.Services;

/// <summary>The effects smart haptics can play, in the order the page lists them.</summary>
public enum SmartEffect { Shot, Blast, Heartbeat, Rain, Road, Engine, Gear, Bow, Wind }

/// <summary>
/// One short effect. Strength 0-1.5, Weight 0 (light) to 1 (deep), Balance 0 (left) to 1 (right), At in Stopwatch ticks.
/// Own: the player's own shot, which takes the place of the game's own vibration, or their own heart, which has a switch of its own. Room: seconds until the next one.
/// </summary>
internal readonly record struct SmartHit(SmartEffect Kind, float Strength, float Weight, float Balance, long At, bool Own = false, float Room = 1)
{
    /// <summary>The drive this came from (<see cref="SmartVoice.Drive"/>); 0 = not from a driving game's data.</summary>
    public int Drive { get; init; }
    /// <summary>When it was handed over to be played, in Stopwatch ticks; 0 = not measured.</summary>
    public long Told { get; init; }
}

/// <summary>The last 128 delays of one step, in ms. Written on one thread without waiting or allocating; read on another.</summary>
internal sealed class Delays
{
    private readonly float[] _ms = new float[128];
    private int _count;
    public int Count => Volatile.Read(ref _count);
    public void Add(long ticks) { _ms[_count & (_ms.Length - 1)] = ticks * 1000f / Stopwatch.Frequency; Volatile.Write(ref _count, _count + 1); }
    public (float Median, float P95) Read()
    {
        var known = _ms.Take(Math.Min(Count, _ms.Length)).Order().ToArray();
        return known.Length == 0 ? default : (known[known.Length / 2], known[Math.Min(known.Length - 1, known.Length * 95 / 100)]);
    }
}

/// <summary>
/// Turns events and lasting sounds into waveforms for the two voice coils, added to whatever is already playing.
/// Hits land at their own moment inside a block, as rumble commands do (see <see cref="RumbleTimeline"/>), so
/// the rhythm of automatic fire or a heartbeat survives the 21 ms Bluetooth packets.
///
/// A recoil is one push and nothing else: the same for every round of a weapon, deeper and longer the heavier it is.
/// The game's own vibration steps back under it, or one shot would knock twice. Everything stays below about 200 Hz;
/// above that an actuator is heard as a rattle rather than felt. A blast is a thump, followed by the game's own lows
/// (<see cref="FeltSound"/>) for as long as it lasts.
/// </summary>
internal sealed class SmartVoice
{
    private const double Rate = 48000, TwoPi = 2 * Math.PI;
    /// <summary>A scene older than this is over: the game fell silent, closed or lost the foreground.</summary>
    private const int StaleMs = 250;

    /// <summary>The game's sound while it is listened to.</summary>
    public FeltSound Felt { get; } = new();
    /// <summary>How long after it was heard the felt sound is played, in Stopwatch ticks.</summary>
    public long FeltDelay { get; set; } = Stopwatch.Frequency * 18 / 1000;

    private readonly ConcurrentQueue<SmartHit> _hits = new();
    private int _drive = 1;
    /// <summary>Counts the times someone drove; hits of an earlier one are no longer played.</summary>
    public int Drive => Volatile.Read(ref _drive);
    public void EndDrive() => Interlocked.Increment(ref _drive);
    private sealed record Scene(SoundScene Sound, long At);
    private Scene _scene = new(default, 0);
    private SmartProfile _profile = new();

    private struct Voice
    {
        public int Wait, Age, Length;
        public float Amp, Step, Drop, Decay, Attack, Left, Right;
        public double Phase;
    }
    private readonly Voice[] _voices = new Voice[10];
    private uint _noise = 0x2545F491;
    private float _rain, _engine, _engineHz = 60, _road, _rough, _boom, _boomGain, _duck = 1;
    private double _enginePhase, _boomPhase;
    private float _boomNoise;
    // The boom belongs to the blast it began with: a shot fired later must not bring it back.
    private int _boomLeft;
    private Grains _rainLeft = new(150, .005), _rainRight = new(165, .005), _roadLeft = new(125, .006), _roadRight = new(135, .006),
        _bumpLeft = new(62, .016), _bumpRight = new(70, .016),
        _windLeft = new(56, .018), _windRight = new(63, .018);
    private float _wind, _sweep;
    private double _sweepPhase;
    // The felt sound's gate: closed, opened by an event, held, then closing at that event's pace.
    private float _gate, _gateTop, _gateFall = .999f, _nextTop, _nextFall;
    private int _gateHold, _nextWait = -1, _nextHold;
    private bool _feltAlive;
    // How much of the game's own vibration is left while a recoil takes its place.
    private float _yield = 1, _rumbleFloor;
    private int _yieldWait = -1, _yieldNext, _yieldHold, _yieldAge;
    private bool _yieldOver = true;
    private float[] _feltLeft = new float[1440], _feltRight = new float[1440];

    /// <summary>Whether the last block had anything in it.</summary>
    public bool Active { get; private set; }
    /// <summary>From handing a hit over until it is in the waveform that goes to the controller next. Counts what was played.</summary>
    public Delays Sent { get; } = new();

    public void Configure(SmartProfile profile) { Volatile.Write(ref _profile, profile); }
    public void Push(SmartHit hit) { if (_hits.Count < 64) _hits.Enqueue(hit); }
    public void Hear(SoundScene scene, long at) { Volatile.Write(ref _scene, new(scene, at)); }

    public void Reset()
    {
        _hits.Clear();
        Volatile.Write(ref _scene, new(default, 0));
        Array.Clear(_voices);
        _rain = _engine = _road = _rough = _boom = _boomGain = _wind = _gate = _gateTop = 0;
        _gateHold = _boomLeft = 0; _nextWait = -1;
        _yield = 1; _yieldWait = -1; _yieldHold = 0; _yieldOver = true;
        _rainLeft.Reset(); _rainRight.Reset(); _roadLeft.Reset(); _roadRight.Reset(); _bumpLeft.Reset(); _bumpRight.Reset();
        _windLeft.Reset(); _windRight.Reset();
        Active = false;
    }

    // A grain is one impulse into a two-pole resonator: a short ring at one pitch that costs two multiplications.
    internal struct Grains(double hz, double seconds)
    {
        private readonly float _a = (float)(2 * Math.Exp(-1 / (seconds * Rate)) * Math.Cos(TwoPi * hz / Rate)),
            _b = (float)Math.Exp(-2 / (seconds * Rate)), _gain = (float)Math.Sin(TwoPi * hz / Rate);
        private float _y1, _y2;
        public float Next(float impulse)
        {
            var y = _a * _y1 - _b * _y2 + impulse * _gain;
            if (Math.Abs(y) < 1e-12f) y = 0;
            _y2 = _y1; _y1 = y;
            return y;
        }
        public void Reset() => _y1 = _y2 = 0;
    }

    private float Random() { _noise ^= _noise << 13; _noise ^= _noise >> 17; _noise ^= _noise << 5; return _noise / 4294967296f; }

    /// <summary>
    /// Adds left.Length frames covering the time up to <paramref name="now"/>. <paramref name="rumble"/>: how strongly the
    /// game itself is vibrating (0-1); lasting effects make room for it.
    /// </summary>
    public void Render(Span<float> left, Span<float> right, long now, double ticksPerFrame, float rumble = 0)
    {
        var profile = Volatile.Read(ref _profile);
        var frames = left.Length;
        var start = now - (long)(frames * ticksPerFrame);
        // Asked for in every block, so that it is already running when an event opens the gate.
        if (_feltLeft.Length < frames) { _feltLeft = new float[frames]; _feltRight = new float[frames]; }
        var texture = profile.Texture / 100f;
        _feltAlive = texture > 0 && Felt.Read(_feltLeft.AsSpan(0, frames), _feltRight.AsSpan(0, frames), start - FeltDelay, ticksPerFrame, _gate < .02f && _nextWait < 0);
        for (var n = _hits.Count; n > 0 && _hits.TryDequeue(out var hit); n--)
        {
            if (hit.Drive != 0 && hit.Drive != Drive) continue;
            if (hit.At > now) { _hits.Enqueue(hit); continue; }
            // Left over from a time without a controller: too late to be part of anything.
            if (start - hit.At > Stopwatch.Frequency / 7) continue;
            Start(hit, Math.Max(0, (int)((hit.At - start) / ticksPerFrame)));
            if (hit.Told != 0) Sent.Add(Stopwatch.GetTimestamp() - hit.Told);
        }
        GiveWay(left, right, rumble);
        if (_boomLeft > 0 && (_boomLeft -= frames) <= 0) { _boomLeft = 0; _boomGain = 0; }
        var master = profile.Strength / 100f;
        var scene = Volatile.Read(ref _scene);
        var sound = scene.At != 0 && now - scene.At < Stopwatch.Frequency * StaleMs / 1000 ? scene.Sound : default;
        float rain = sound.Rain * profile.Rain / 100f, engine = sound.Engine * profile.Engine / 100f, road = sound.Road * profile.Road / 100f,
            boom = sound.Boom * _boomGain * (_feltAlive ? 1 - .7f * Math.Min(1, texture) : 1), wind = sound.Wind * profile.Wind / 100f;
        // An actuator is strongest between 40 and 110 Hz, an engine runs from 27 to 250: the span is squeezed, not
        // folded, so rising revs always feel as rising.
        var hz = sound.EngineHz > 0 ? Math.Clamp(38 * MathF.Sqrt(sound.EngineHz / 27), 34, 120) : _engineHz;
        var duck = 1 - .6f * Math.Clamp(rumble, 0, 1);

        var active = rain + engine + road + boom + wind + _rain + _engine + _road + _boom + _wind > 1e-3f;
        if (active)
        {
            for (var i = 0; i < frames; i++)
            {
                const float Slow = .0006f; // ~35 ms
                _rain += (rain - _rain) * Slow; _engine += (engine - _engine) * Slow; _road += (road - _road) * Slow;
                _rough += (sound.Rough - _rough) * Slow; _boom += (boom - _boom) * .002f;
                _engineHz += (hz - _engineHz) * .0012f; _duck += (duck - _duck) * Slow;
                float l = 0, r = 0;
                if (_rain > 1e-3f)
                {
                    // Drops: rare and light in a drizzle, dense in a downpour, each on its own side.
                    var chance = (14 + 110 * _rain) / (float)Rate;
                    var amp = .2f + .3f * _rain;
                    l += _rainLeft.Next(Random() < chance ? amp * (.25f + Random()) : 0);
                    r += _rainRight.Next(Random() < chance ? amp * (.25f + Random()) : 0);
                }
                if (_road > 1e-3f)
                {
                    // Asphalt is a fine even hum; the rougher the ground, the more of it turns into uneven bumps.
                    var smooth = 1 - .7f * _rough;
                    l += _roadLeft.Next((Random() * 2 - 1) * .032f) * _road * smooth;
                    r += _roadRight.Next((Random() * 2 - 1) * .032f) * _road * smooth;
                    var chance = 17 * _rough * _rough / (float)Rate;
                    l += _bumpLeft.Next(Random() < chance ? .25f + .5f * Random() : 0) * _road;
                    r += _bumpRight.Next(Random() < chance ? .25f + .5f * Random() : 0) * _road;
                }
                _wind += (wind - _wind) * .00025f;
                if (_wind > 1e-3f)
                {
                    // Pressure more than vibration: slow, soft, and wandering from one hand to the other.
                    _sweepPhase += TwoPi * .11 / Rate;
                    if (_sweepPhase > TwoPi) _sweepPhase -= TwoPi;
                    if (i % 960 == 0) _sweep += ((float)Math.Sin(_sweepPhase) * .5f + (Random() - .5f) * .5f - _sweep) * .1f;
                    l += _windLeft.Next((Random() * 2 - 1) * .018f) * _wind * (1 + _sweep);
                    r += _windRight.Next((Random() * 2 - 1) * .018f) * _wind * (1 - _sweep);
                }
                if (_engine > 1e-3f)
                {
                    _enginePhase += TwoPi * _engineHz / Rate;
                    if (_enginePhase > 2 * TwoPi) _enginePhase -= 2 * TwoPi;
                    // Every second stroke a little stronger, as cylinders are never equal.
                    var v = (float)(Math.Sin(_enginePhase) * (.8 + .2 * Math.Sin(_enginePhase / 2))) * _engine * .3f;
                    l += v; r += v * .85f;
                }
                if (_boom > 1e-3f)
                {
                    _boomPhase += TwoPi * 43 / Rate;
                    if (_boomPhase > TwoPi) _boomPhase -= TwoPi;
                    _boomNoise += (Random() * 2 - 1 - _boomNoise) * .002f;
                    var v = (float)Math.Sin(_boomPhase) * _boom * .75f * Math.Clamp(1 + 9 * _boomNoise, .4f, 1.6f);
                    l += v; r += v;
                }
                left[i] += l * _duck * master; right[i] += r * _duck * master;
            }
            if (_rain < 1e-3f && rain == 0) _rain = 0;
            if (_engine < 1e-3f && engine == 0) _engine = 0;
            if (_road < 1e-3f && road == 0) _road = 0;
            if (_boom < 1e-3f && boom == 0) _boom = 0;
            if (_wind < 1e-3f && wind == 0) _wind = 0;
        }
        if (_gate > 1e-3f || _nextWait >= 0) { active = true; LetThrough(left, right, texture * master); }

        for (var v = 0; v < _voices.Length; v++)
        {
            ref var voice = ref _voices[v];
            if (voice.Length == 0) continue;
            active = true;
            Play(ref voice, left, right, master);
        }
        Active = active;
    }

    /// <summary>
    /// The vibration that came with a shot is replaced as a whole: if what is left of it were to return after the
    /// recoil, that would be a second knock. A new one, such as a hit the player takes, comes through at once.
    /// </summary>
    private void GiveWay(Span<float> left, Span<float> right, float rumble)
    {
        if (_yieldWait < 0 && _yieldHold == 0 && _yield > .999f) { _yield = 1; _yieldOver = true; return; }
        if (!_yieldOver)
        {
            _rumbleFloor = _yieldAge < Rate * 3 / 50 ? rumble : Math.Min(_rumbleFloor, rumble);
            if (rumble > _rumbleFloor + .12f || _yieldAge > Rate * 3 / 10) _yieldOver = true;
            else if (rumble > .05f) _yieldHold = Math.Max(_yieldHold, (int)Rate / 20);
        }
        var back = rumble > .05f && rumble <= _rumbleFloor + .12f ? .00012f : .0006f;
        for (var i = 0; i < left.Length; i++, _yieldAge++)
        {
            if (_yieldWait >= 0 && _yieldWait-- == 0) { _yieldHold = Math.Max(_yieldHold, _yieldNext); _yieldWait = -1; _yieldAge = 0; _yieldOver = false; }
            if (_yieldHold > 0) { _yieldHold--; _yield += (.12f - _yield) * .02f; } else _yield += (1 - _yield) * back;
            left[i] *= _yield; right[i] *= _yield;
        }
    }

    private void LetThrough(Span<float> left, Span<float> right, float gain)
    {
        for (var i = 0; i < left.Length; i++)
        {
            if (_nextWait >= 0 && _nextWait-- == 0)
            {
                // A small shot during a big blast does not cut the blast short.
                if (_nextTop >= _gate * .8f) { _gateTop = _nextTop; _gateHold = _nextHold; _gateFall = _nextFall; }
                _nextWait = -1;
            }
            if (_gateHold > 0) { _gateHold--; _gate += (_gateTop - _gate) * .03f; }
            else _gate *= _gateFall;
            if (!_feltAlive) continue;
            left[i] += _feltLeft[i] * _gate * gain; right[i] += _feltRight[i] * _gate * gain;
        }
        if (_gate < 1e-3f && _gateHold == 0) _gate = 0;
    }

    private void Open(int wait, float top, double hold, double fall) =>
        (_nextWait, _nextTop, _nextHold, _nextFall) = (Math.Max(0, wait), top, (int)(hold * Rate), (float)Math.Exp(-1 / (fall * Rate)));

    /// <summary>How strong the profile wants this hit, in percent.</summary>
    internal static int Percent(SmartProfile profile, SmartHit hit) => hit.Kind switch
    {
        SmartEffect.Shot => profile.Shots,
        SmartEffect.Blast => profile.Blasts,
        // Heartbeats that are heard are off at first; whoever turns on the one for a red picture edge wants to feel it.
        SmartEffect.Heartbeat => profile.Heartbeat == 0 && hit.Own ? 100 : profile.Heartbeat,
        SmartEffect.Gear => profile.Gear,
        _ => 100,
    };

    private void Start(SmartHit hit, int wait)
    {
        var profile = _profile;
        var strength = Math.Clamp(hit.Strength, 0, 1.5f) * Percent(profile, hit) / 100;
        if (strength < .02f) return;
        // Felt on the side it was heard, but never on one side alone: a hand resting off one grip would miss it.
        var left = Math.Clamp(2 * (1 - hit.Balance), .35f, 1); var right = Math.Clamp(2 * hit.Balance, .35f, 1);
        var w = Math.Clamp(hit.Weight, 0, 1);
        // With the real sound to follow, the drawn thump steps back.
        var drawn = _feltAlive ? 1 - .5f * Math.Min(1, profile.Texture / 100f) : 1;
        switch (hit.Kind)
        {
            // Most weapons stay in the middle; the full force is kept for the heavy ones.
            case SmartEffect.Shot:
                // Rounds that follow each other quickly must have ended before the next, or they blur into a buzz.
                var decay = Math.Min((.013f + .042f * w * w) * profile.Length / 100f, hit.Room * .17f);
                Add(wait, strength * (.62f + .33f * w), (112 - 50 * w) * profile.Pitch / 100f, .3f, decay, .0022f + .0015f * w, left, right);
                if (hit.Own) (_yieldWait, _yieldNext) = (wait, (int)(Rate * Math.Min(.05 + 4 * decay, hit.Room * .9)));
                break;
            case SmartEffect.Blast:
                Add(wait, strength * drawn, 64, .5f, .11f, .004f, left, right);
                _boomGain = strength; _boomLeft = wait + (int)(1.2 * Rate);
                Open(wait, strength, .16, .38);
                break;
            case SmartEffect.Heartbeat:
                Add(wait, strength * .9f, 50, .1f, .042f, .008f, 1, 1);
                break;
            // Out of one gear, into the next.
            case SmartEffect.Gear:
                Add(wait, strength * .5f, 105, 0, .009f, .002f, left, right);
                Add(wait + 1700, strength * .9f, 62, .3f, .026f, .0025f, left, right);
                break;
            // The arrow leaves: a push and the string's hum.
            case SmartEffect.Bow:
                Add(wait, strength * .9f, 100, .25f, .012f + .035f * Math.Min(1, strength), .002f, left, right);
                break;
        }
    }

    private void Add(int wait, float amp, float hz, float drop, float seconds, float attack, float left, float right)
    {
        // The oldest voice gives way when all are busy.
        var slot = 0;
        for (var v = 0; v < _voices.Length; v++)
        {
            if (_voices[v].Length == 0) { slot = v; break; }
            if (_voices[v].Age > _voices[slot].Age) slot = v;
        }
        _voices[slot] = new()
        {
            Wait = wait, Length = (int)(Rate * Math.Min(.6, attack + 7 * seconds)), Amp = amp, Step = (float)(TwoPi * hz / Rate), Drop = drop,
            Decay = (float)Math.Exp(-1 / (seconds * Rate)), Attack = 1 / (float)(attack * Rate), Left = left, Right = right,
        };
    }

    private static void Play(ref Voice v, Span<float> left, Span<float> right, float master)
    {
        var i = Math.Min(v.Wait, left.Length);
        v.Wait -= i;
        for (; i < left.Length && v.Age < v.Length; i++, v.Age++)
        {
            var y = (float)Math.Sin(v.Phase) * v.Amp;
            // It starts higher and settles, as anything struck does.
            v.Phase += v.Step * (1 + v.Drop * Math.Exp(-v.Age / 700d));
            var rise = Math.Min(1, v.Age * v.Attack);
            if (rise >= 1) v.Amp *= v.Decay;
            y *= rise * rise * (3 - 2 * rise) * Math.Min(1, (v.Length - v.Age) / 240f) * master;
            left[i] += y * v.Left; right[i] += y * v.Right;
        }
        if (v.Age >= v.Length) v = default;
    }

    /// <summary>Two to four seconds of one effect as the profile plays it, for the page's try buttons.</summary>
    public static ControllerAudio.Clip Sample(SmartEffect effect, SmartProfile profile)
    {
        // An effect that is switched off can still be tried, at its designed strength.
        static int On(int v) => v == 0 ? 100 : v;
        profile = profile with { Strength = On(profile.Strength), Shots = On(profile.Shots), Blasts = On(profile.Blasts), Heartbeat = On(profile.Heartbeat),
            Rain = On(profile.Rain), Road = On(profile.Road), Engine = On(profile.Engine), Gear = On(profile.Gear), Wind = On(profile.Wind) };
        var voice = new SmartVoice();
        voice.Configure(profile);
        const double Ticks = 1; // the clip has its own clock: one tick is one frame
        long At(double seconds) => 1 + (long)(seconds * Rate);
        void Hit(double at, float strength, float weight, float room = 1) => voice.Push(new(effect, strength, weight, .5f, At(at), true, room));
        double length = 2.4;
        switch (effect)
        {
            // A pistol twice, a burst from a rifle, a shotgun.
            case SmartEffect.Shot: Hit(.05, 1, .2f); Hit(.45, 1, .2f); for (var i = 0; i < 6; i++) Hit(1 + i * .09, i == 0 ? 1 : .85f, .45f, .09f); Hit(2, 1, 1); length = 2.7; break;
            case SmartEffect.Blast: Hit(.05, 1, 1); length = 2.4; break;
            case SmartEffect.Heartbeat: for (var i = 0; i < 3; i++) { Hit(.05 + i * .8, 1, 1); Hit(.3 + i * .8, .7f, 1); } length = 2.5; break;
            case SmartEffect.Gear: Hit(.05, 1, .5f); Hit(.9, 1, .5f); length = 1.6; break;
            case SmartEffect.Bow: for (var i = 0; i < 8; i++) Hit(.05 + i * .11, .12f + .03f * i, 0); Hit(1.3, 1, .4f); length = 1.9; break;
            case SmartEffect.Wind: length = 5; break;
            default: length = effect == SmartEffect.Road ? 4 : 3; break;
        }
        var clip = new ControllerAudio.Clip();
        voice.FeltDelay = 0;
        var stand = new StandIn();
        float[] left = new float[480], right = new float[480];
        for (var at = 0; at < length * Rate; at += left.Length)
        {
            Array.Clear(left); Array.Clear(right);
            var t = (float)(at / Rate / length);
            var fade = Math.Clamp(Math.Min(t, .92f - t) * 8, 0, 1);
            var scene = effect switch
            {
                SmartEffect.Rain => new SoundScene(Rain: fade * .8f),
                // Two gusts, the second one stronger.
                SmartEffect.Wind => new SoundScene(Wind: fade * (.25f + .75f * MathF.Pow(MathF.Sin(t * 6.8f), 2) * (.55f + .6f * t))),
                // Two seconds of asphalt, then two of dirt.
                SmartEffect.Road => new SoundScene(Road: fade, Rough: t < .5f ? 0 : 1),
                SmartEffect.Engine => new SoundScene(Engine: fade, EngineHz: t < .55f ? 45 + 300 * t : 140 + 180 * (t - .55f)),
                SmartEffect.Blast => new SoundScene(Boom: Math.Clamp(1.1f - 1.6f * t, 0, 1)),
                _ => default,
            };
            var now = 1 + at + left.Length;
            voice.Hear(scene, now);
            if (effect == SmartEffect.Blast) stand.Write(voice.Felt, at, now);
            voice.Render(left, right, now, Ticks);
            for (var i = 0; i < left.Length; i++) { left[i] = ControllerAudio.SoftClip(left[i]); right[i] = ControllerAudio.SoftClip(right[i]); }
            clip.Append(left, right);
        }
        return clip;
    }

    /// <summary>The lows of a blast, for a try button that has no game to listen to.</summary>
    private sealed class StandIn
    {
        private readonly Random _random = new(4);
        private readonly float[] _left = new float[480], _right = new float[480];
        private float _slow, _smooth;

        public void Write(FeltSound to, int at, long now)
        {
            for (var i = 0; i < _left.Length; i++)
            {
                var age = (float)((at + i) / Rate - .05);
                _slow += ((float)_random.NextDouble() * 2 - 1 - _slow) * .012f; _smooth += (_slow - _smooth) * .012f;
                _left[i] = _right[i] = age < 0 ? 0 : _smooth * 24 * MathF.Exp(-age / .34f);
            }
            to.Write(_left, _right, now);
        }
    }
}
