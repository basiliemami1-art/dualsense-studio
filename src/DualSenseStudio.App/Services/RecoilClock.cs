using System.Diagnostics;
using DualSenseStudio.App.Models;

namespace DualSenseStudio.App.Services;

/// <summary>What a shot that was heard means for the hands.</summary>
internal enum Round
{
    /// <summary>Not fired by the player.</summary>
    Other,
    /// <summary>The player's own, to be felt now.</summary>
    Now,
    /// <summary>The player's own, and felt already.</summary>
    Known,
}

/// <summary>
/// Where a shot was heard, 0 (left) to 1 (right), how loud it was beside the loudest of late, 0-1, and how surely it was
/// a shot at all (<see cref="SoundHit.Sure"/>).
/// </summary>
internal readonly record struct Tone(float Balance, float Strength, float Sure = 1)
{
    /// <summary>The player's own gun goes off in the middle and is seldom fainter than anything else.</summary>
    public static readonly Tone Own = new(.5f, .95f);
    /// <summary>Whether it may be the same gun. Its depth tells nothing: that varies as much from shot to shot as between guns.</summary>
    public bool Like(Tone gun) => Math.Abs(Balance - gun.Balance) <= .16f && Strength >= gun.Strength - .3f;
    public Tone Towards(Tone gun, float by) => new(Balance + (gun.Balance - Balance) * by, Strength + (gun.Strength - Strength) * by);
}

/// <summary>
/// Makes sure that every round the player fires is felt once, and at its own moment.
///
///   * A shot is the player's own only if it follows from pulling the trigger. One pull is one round, unless the gun
///     goes on by itself; while the trigger is down, any other shot is someone else's.
///   * Most games vibrate with a shot, and that command comes before the sound of it has been recognised. Such a
///     shot has been felt by then, so the sound adds nothing. Once the two have come together twice, the command
///     alone gives the moment, and the weapon's own recoil takes the place of the vibration.
///   * A second vibration within a pull is a round only if it is as strong as the gun's and comes in its rhythm.
///     Otherwise the player was hit, and that is left to the game.
///   * A drum falls after a pull as easily as before one, so the sound has to prove itself; the less, the better its
///     moment fits: at the gun's usual time after the pull, or in its rhythm, a quarter of the proof is enough.
///   * In automatic fire some rounds drown in other noise. The clock keeps the gun's own rhythm, follows every round
///     that is heard, and stops with the trigger or when the gun falls silent.
/// </summary>
internal sealed class RecoilClock
{
    private const int TailMs = 220, SpinUpMs = 1200, PauseMs = 1000, SameMs = 45, LateMs = 140, EarlyMs = 20, HearingMs = 45, Trusted = 2;
    // A shot later than this after the pull has to sound like the player's gun. The slowest automatic. The longest gap in a burst that goes on after the trigger was let go.
    private const int PromptMs = 350, SlowMs = 260, BurstMs = 100, FastMs = 50, LagMs = 25;
    private const float Rise = .12f, SameLevel = .15f;
    private static readonly long Ms = Stopwatch.Frequency / 1000;

    private readonly object _lock = new();
    private long _pulledAt, _releasedAt, _heardAt, _feltAt, _ledAt;
    private bool _held;
    private float _floor;
    private int _trust, _vibrations;
    // This pull: the rounds heard, the last of them, and the last vibration that was one.
    private int _rounds;
    private long _roundAt, _shookAt;
    // The gun: how its shots sound, how strongly the game vibrates with them, whether each round does so anew, and
    // whether it was seen to fire only once with the trigger held.
    private Tone _tone = Tone.Own;
    private int _likely, _doubts;
    private bool _doubted, _each, _single;
    private float _level;
    // Shots that may be further rounds of a gun not known to go on by itself: even gaps prove it.
    private long _askedAt, _gap;
    private int _even;
    // The usual time from the pull to the first sound.
    private long _lag;
    private struct Vibrated { public long At; public bool Felt, Sure, Heard; }
    private readonly Vibrated[] _shaken = new Vibrated[4];
    private int _shakes, _lastSure = -1;
    private double _next, _period, _given;
    // Rounds of the player's own since the game was opened.
    private int _learnt;
    // Pulls that ended in a shot, and long ones that did not.
    private int _shots, _idle;
    private bool _counted;

    /// <summary>The game makes vibration of its own, so it has its own idea of what should be felt.</summary>
    public bool GameVibrates { get { lock (_lock) return _vibrations >= 3; } }
    /// <summary>The game's vibration gives the moment of each shot.</summary>
    public bool Led { get { lock (_lock) return _trust >= Trusted; } }
    /// <summary>The fire button was seen to fire a gun, and not to be held for long without a shot since.</summary>
    public bool Gun { get { lock (_lock) return _shots >= 2; } }
    /// <summary>The fire button is held for long and nothing goes off: an accelerator.</summary>
    public bool Pedal { get { lock (_lock) return _idle >= 2; } }

    /// <summary>Whether the fire button is down; asked for on every input tick.</summary>
    public void Hold(bool down, long now)
    {
        lock (_lock)
        {
            if (down && _held && !_counted && _rounds == 0 && now - _pulledAt > SpinUpMs * Ms) { _counted = true; _idle++; _shots = 0; }
            if (down == _held) return;
            _held = down;
            if (down)
            {
                _doubts = _rounds == 0 && _doubted ? _doubts + 1 : 0;
                _pulledAt = now; _rounds = 0; _askedAt = _gap = _shookAt = 0; _even = 0; _counted = _doubted = false;
            }
            else
            {
                _releasedAt = now; _next = 0;
                Lone(now);
            }
        }
    }

    // Held well past the time of a second round that did not come.
    private void Lone(long at) { if (_rounds == 1 && at - _roundAt > (SlowMs + 60) * Ms) _single = true; }

    /// <summary>Rounds heard in this pull. The sound of the last one often comes after the button was let go.</summary>
    public int Rounds { get { lock (_lock) return _rounds; } }

    private bool Own(long at) => _pulledAt != 0 && at >= _pulledAt && (_held || at < _releasedAt + TailMs * Ms)
        // A trigger that is down for long without a shot is an accelerator, not a gun's.
        && (at - _pulledAt < SpinUpMs * Ms || _heardAt >= _pulledAt && at - _heardAt < PauseMs * Ms);

    /// <summary>
    /// The game set its motors to this level (0-1). True: this is a shot of the player's, to be felt now.
    /// <paramref name="pace"/>: ms between rounds if the weapon is known to fire on its own, else 0.
    /// </summary>
    public bool Vibration(float level, long at, float pace)
    {
        lock (_lock)
        {
            if (level < _floor + Rise) { _floor = Math.Min(_floor, level); return false; }
            _floor = level;
            _vibrations = Math.Min(_vibrations + 1, 1000);
            if (!Own(at)) return false;
            var usual = _level == 0 || Math.Abs(level - _level) <= SameLevel;
            var first = _shookAt == 0;
            var shot = first
                // After the bang: the gun itself does not vibrate, something else does.
                ? _rounds == 0 ? usual || at - _pulledAt < PromptMs * Ms : at - _roundAt < LateMs * Ms
                : pace > 0 && !_single && usual && at - _shookAt >= .6 * pace * Ms;
            if (!shot)
            {
                // Perhaps the second round of an automatic that is not known yet; its sound will tell.
                if (!first && pace <= 0 && !_single && usual) Shake(at, false, false);
                return false;
            }
            // The last one belonged to no shot: the game vibrates for other things too.
            if (_lastSure >= 0 && !_shaken[_lastSure].Heard) _trust = Math.Max(0, _trust - 1);
            // Felt by its sound or by the rhythm a moment ago.
            var known = _feltAt != 0 && at - _feltAt < (first && _rounds > 0 ? LateMs : SameMs) * Ms;
            var led = !known && _trust >= Trusted;
            Shake(at, known || led, true);
            _shookAt = at;
            _level = _level == 0 || !usual ? level : _level + (level - _level) * .3f;
            if (!first) _each = true;
            if (!led) return false;
            _ledAt = _feltAt = at; _next = 0;
            return true;
        }
    }

    private void Shake(long at, bool felt, bool sure)
    {
        var slot = _shakes++ & (_shaken.Length - 1);
        if (sure) _lastSure = slot; else if (_lastSure == slot) _lastSure = -1;
        _shaken[slot] = new() { At = at, Felt = felt, Sure = sure };
    }

    /// <summary>
    /// A shot was heard. <paramref name="skipped"/>: the time of the one before, if only this one proves that it was
    /// a round too (else 0).
    /// </summary>
    /// <param name="enough">How sure a sound must be when its moment says nothing.</param>
    public Round Heard(long at, Tone tone, float pace, out long skipped, float enough = SoundHit.Enough)
    {
        lock (_lock)
        {
            skipped = 0;
            if (!Own(at)) return Round.Other;
            var like = tone.Like(_tone);
            // The latest vibration it can belong to, and rather one that was surely a shot's.
            var match = -1;
            for (var i = 0; i < _shaken.Length; i++)
                if (_shaken[i] is { At: not 0, Heard: false } v && at - v.At > -EarlyMs * Ms && at - v.At < LateMs * Ms
                    && (match < 0 || (v.Sure, v.At).CompareTo((_shaken[match].Sure, _shaken[match].At)) > 0)) match = i;
            // What the game itself vibrates with needs no other proof.
            if (match < 0 && tone.Sure < (Fits(at, pace) ? enough / 4 : enough)) return Round.Other;
            if (match >= 0 && (like || _rounds == 0))
            {
                _shaken[match].Heard = true;
                _trust = Math.Min(4, _trust + 1);
                if (!_shaken[match].Felt) _feltAt = _shaken[match].At;
                if (_next != 0) Follow(at);
                Accept(at, tone);
                return Round.Known;
            }
            if (_rounds == 0)
            {
                // Not where the gun was heard so far: someone else's, unless it goes on like that.
                if (!like && (at - _pulledAt > PromptMs * Ms || _likely >= 3 && _doubts < 3)) { _doubted = true; return Round.Other; }
                _trust = Math.Max(0, _trust - 1);
            }
            else if (_next != 0)
            {
                if (!like || !Follow(at)) return Round.Other;
                Accept(at, tone);
                return Round.Known;
            }
            else
            {
                // The first one was someone else's a moment before. That one was felt, so this one is not.
                if (_rounds == 1 && like && _roundAt < _pulledAt + _lag - LagMs * Ms && Math.Abs(at - _pulledAt - _lag) <= LagMs * Ms)
                { _roundAt = _heardAt = at; return Round.Known; }
                Lone(at);
                if (_feltAt != 0 && Math.Abs(at - _feltAt) < SameMs * Ms) return Round.Other;
                // Each of its rounds announces itself, and the next one is not late.
                if (_each && pace > 0 && at - _ledAt < (pace + 15) * Ms) return Round.Other;
                if (!like || !Goes(at, pace))
                {
                    var step = at - (_askedAt != 0 ? _askedAt : _roundAt);
                    var even = step < PauseMs * Ms && (_gap != 0 && Math.Abs(step - _gap) < .12 * _gap
                        || pace > 0 && _askedAt != 0 && Math.Abs(step - pace * Ms) < .15 * pace * Ms);
                    if (!like) return Round.Other;
                    _even = even ? _even + 1 : 0;
                    // One even gap may be chance, so a gun that looked like firing once has to show two.
                    if (_even < (_single || step > SlowMs * Ms || _trust >= Trusted ? 2 : 1)) { _gap = step; _askedAt = at; return Round.Other; }
                    skipped = _askedAt; _single = false;
                }
            }
            if (_rounds > 0) _each = false;
            Accept(at, tone);
            _feltAt = at;
            return Round.Now;
        }
    }

    // Whether the player's gun was expected at this moment.
    private bool Fits(long at, float pace) => _rounds == 0
        ? _lag != 0 && Math.Abs(at - _pulledAt - _lag) <= LagMs * Ms
        : _next != 0 ? Math.Abs(Math.IEEERemainder(at - _next, _period)) <= .2 * _period : pace > 0 && Goes(at, pace);

    // Whether the gun may have fired again by itself at this moment.
    private bool Goes(long at, float pace)
    {
        var gap = at - _roundAt;
        if (_single) return false;
        if (pace > 0)
        {
            var steps = Math.Round(gap / (pace * (double)Ms));
            return steps is >= 1 and <= 3 && Math.Abs(gap - steps * pace * Ms) < .25 * pace * Ms;
        }
        return _trust < Trusted && gap >= FastMs * Ms && gap < SlowMs * Ms && (_held || at < _releasedAt || gap < BurstMs * Ms);
    }

    private void Accept(long at, Tone tone)
    {
        if (_rounds > 0) _gap = at - (_askedAt != 0 ? _askedAt : _roundAt);
        else
        {
            _idle = 0; _shots = Math.Min(_shots + 1, 4);
            _lag = _lag == 0 ? at - _pulledAt : _lag + (at - _pulledAt - _lag) / 4;
        }
        if (tone.Like(_tone)) _likely = Math.Min(_likely + 1, 4); else if (_doubts >= 3) _likely = 0;
        _tone = _tone.Towards(tone, _rounds == 0 ? .3f : .1f);
        _learnt++;
        _rounds++; _askedAt = 0;
        _roundAt = _heardAt = at;
    }

    // Pulled gently towards what is heard: a round is measured to 5 ms, the rhythm is steadier than that.
    private bool Follow(long at)
    {
        var off = Math.IEEERemainder(at - _next, _period);
        if (Math.Abs(off) > .3 * _period) return false;
        _next += .3 * off;
        _period = Math.Clamp(_period + .08 * off, _given * .85, _given * 1.15);
        return true;
    }

    /// <summary>
    /// The next round of automatic fire, if its time has come. <paramref name="period"/>: ms between rounds while the
    /// weapon fires on its own, else 0. <paramref name="sure"/> is less than 1 when the last one was not heard.
    /// </summary>
    public bool Due(long now, float period, out long at, out float sure)
    {
        lock (_lock)
        {
            at = 0; sure = 1;
            if (!_held || period <= 0 || _heardAt < _pulledAt || _ledAt != 0 && now - _ledAt < 1.6 * period * Ms) { _next = 0; return false; }
            if (_next == 0)
            {
                _given = _period = period * Ms;
                _next = _feltAt + _period;
                if (_next < now - 30 * Ms) { _next = 0; return false; }
            }
            if (now < _next) return false;
            // Rounds that should have been heard by now and were not: one may be drowned, two mean it has stopped.
            var missing = (int)Math.Max(0, (_next - _heardAt - HearingMs * Ms) / _period);
            if (missing >= 2) { _next = 0; return false; }
            sure = missing == 0 ? 1 : .6f;
            at = _feltAt = (long)_next;
            _next += _period;
            return true;
        }
    }

    /// <summary>What is worth keeping for the next time, once a few shots have been heard; else null.</summary>
    public SmartCalibration? Learned()
    {
        lock (_lock) return _learnt < 5 ? null : new SmartCalibration((int)(_lag / Ms), _trust, (int)MathF.Round(_level * 100)).Safe();
    }

    /// <summary>Starts from what was known about this game, as it may have changed since: one or two shots tell.</summary>
    public void Restore(SmartCalibration known)
    {
        lock (_lock)
        {
            _lag = known.Lag * Ms;
            if (known.Trust < Trusted) return;
            (_trust, _level, _vibrations) = (Trusted, known.Level / 100f, 3);
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _learnt = 0;
            _pulledAt = _releasedAt = _heardAt = _feltAt = _ledAt = _roundAt = _shookAt = _askedAt = _gap = _lag = 0;
            _held = _doubted = _each = _single = _counted = false;
            _floor = _level = 0; _trust = _vibrations = _rounds = _even = _likely = _doubts = _shots = _idle = 0; _next = 0;
            _tone = Tone.Own; _shakes = 0; _lastSure = -1;
            Array.Clear(_shaken);
        }
    }
}
