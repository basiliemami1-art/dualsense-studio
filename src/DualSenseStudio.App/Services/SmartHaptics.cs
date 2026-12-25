using System.Diagnostics;
using DualSenseStudio.App.Models;

namespace DualSenseStudio.App.Services;

/// <summary>Why smart haptics is or is not answering the game right now.</summary>
public enum SmartState { Off, Paused, NoPad, Native, NoHd, NoGame, Excluded, Starting, Listening }

/// <param name="Game">The program the player can switch smart haptics off for: in front, or still open behind this window.</param>
/// <param name="Levels">How strongly each <see cref="SmartEffect"/> is playing, 0-1.</param>
/// <param name="LeftOut">The player switched it off for <paramref name="Game"/>. Says nothing about who is listened to: that is the state's.</param>
public sealed record SmartStatus(SmartState State = SmartState.Off, string Game = "", float[]? Levels = null, bool Driving = false, bool Seeing = false, float Danger = 0,
    WeaponKind Weapon = WeaponKind.Unknown, int Rate = 0, bool Led = false, bool Pedal = false, bool LeftOut = false, SmartMeter? Meter = null);

/// <summary>
/// The three steps from the game's sound to the hands, each measured by itself, and what became of what was heard.
/// Times in ms; none of them includes Windows' own sound queue, the radio or the actuators.
/// </summary>
/// <param name="SoundAge">Since sound last arrived; below 0: none has.</param>
/// <param name="Found">From the sound's arrival until the event in it was recognised: the usual time and the slowest twentieth.</param>
/// <param name="Sent">From there until it was in the waveform for the controller, the wait for its own moment included.</param>
/// <param name="Heard">Sudden sounds noticed = <paramref name="Unsure"/> (no shot or blast after all) + <paramref name="Others"/> + <paramref name="Own"/> + the rest.</param>
/// <param name="Knocks">What was played, whatever it came from: vibration and rhythm give shots that were not heard.</param>
public sealed record SmartMeter(float SoundAge, (float Usual, float Slow) Found, (float Usual, float Slow) Sent, int Heard, int Unsure, int Others, int Own, int Knocks);

internal sealed record SmartOptions(bool On, SmartProfile Profile, bool Screen, int Port, int DelayMs);

/// <summary>
/// Joins what the player's own buttons, the game's vibration and sound, a driving game's data and the rim of the
/// picture say about the same moment, and hands the result to <see cref="SmartVoice"/>.
///
///   * A shot that follows from the fire button is the player's own. Each is felt once: <see cref="RecoilClock"/>.
///   * The player's own shots tell the weapon, and the weapon decides the recoil and how the triggers feel.
///   * What the game already answers with vibration of its own is left to it; its designers know what hit the player.
///   * A driving game's own data replaces guesses from the sound for engine, road and gears.
///   * Every hit comes with how sure it is. Drums, notes and words are heard too, and stay below what is needed.
/// </summary>
internal sealed class SmartHaptics : IDisposable
{
    /// <summary>Hits land this long after the sound: the time detection usually takes, so that their spacing stays true.</summary>
    private const int LandMs = 15, FeltMs = 18;
    /// <summary>Data older than this is over: the game closed or stopped sending without saying so.</summary>
    internal int DataMs { get; init; } = 300;
    private static readonly long Ms = Stopwatch.Frequency / 1000;

    private readonly Action<string> _report;
    private readonly Func<uint, SoundTap, IGameCapture> _open;
    private GameAudioWorker? _worker;
    private DriveTelemetry? _drive;
    private int _drivePort;
    private long _driveTried;
    internal int RetryMs { get; init; } = 5000;
    private ScreenSense? _screen;
    internal Func<ScreenSense> Look { get; init; } = () => new();
    private SmartOptions _options = new(false, new(), false, 0, 0);
    private volatile SoundSense? _sense;
    private volatile WeaponSense _weapon = new();
    private readonly TriggerSear _sear = new();
    private readonly RecoilClock _recoil = new();
    // The weapon whose triggers are under the fingers; each changes only while it is let go.
    private WeaponKind _wall, _aim;
    private long _driveAt, _soundAt, _heartAt;
    private volatile bool _firing;
    private sealed record Heard(SoundScene Scene);
    private Heard _sound = new(default);
    private sealed record Driven(DriveFrame Frame);
    private Driven _driven = new(default);
    // Sound and driving data arrive on threads of their own. Joining them and handing the result on is one step, or a
    // scene from just before a menu could follow the one that ends it.
    private readonly object _joining = new();
    private readonly long[] _hitAt = new long[Enum.GetValues<SmartEffect>().Length];
    private readonly float[] _hitStrength = new float[Enum.GetValues<SmartEffect>().Length];
    private SmartState _state;
    private string _game = "";

    public SmartVoice Voice { get; } = new();
    internal RecoilClock Clock => _recoil;

    /// <summary>What is known about a game from earlier, and where to keep what was learned now.</summary>
    internal Func<string, SmartCalibration?> Recall { get; init; } = _ => null;
    internal Action<string, SmartCalibration> Keep { get; init; } = (_, _) => { };
    /// <summary>The player's wish for the game in front: <see cref="SmartCalibration.Care"/>.</summary>
    internal int Care { get => Volatile.Read(ref _care); set => Volatile.Write(ref _care, value); }
    private int _care;
    private string _learning = "";

    // Diagnosis: written where it happens, without waiting; read for the page.
    private readonly Delays _found = new();
    private int _heard, _unsure, _others, _own;
    private long _ownAt;
    private SmartMeter Meter(long ticks) => new(_soundAt == 0 ? -1 : Math.Max(0, (ticks - Interlocked.Read(ref _soundAt)) * 1000f / Stopwatch.Frequency),
        _found.Read(), Voice.Sent.Read(), _heard, _unsure, _others, _own, Voice.Sent.Count);

    /// <summary>Forgets what was learned about the game in front.</summary>
    internal void Forget() { _learning = ""; _weapon = new(); _recoil.Reset(); }

    // Kept when the game is left, not while it is played.
    private void Settle(string game)
    {
        if (_learning == game) return;
        if (_learning.Length > 0 && _recoil.Learned() is { } learned) Keep(_learning, learned);
        _learning = game;
    }

    /// <param name="open">Opens the sound of one process; tests pass their own.</param>
    public SmartHaptics(Action<string> report, Func<uint, SoundTap, IGameCapture>? open = null)
    {
        _report = report;
        _open = open ?? ((pid, tap) => new GameAudioCapture(pid, tap));
    }

    // ---- Input thread ----------------------------------------------------------------------------------

    public void Configure(SmartOptions options)
    {
        Volatile.Write(ref _options, options);
        Voice.Configure(options.Profile);
        Voice.FeltDelay = (FeltMs + options.DelayMs) * Ms;
        var port = options.On ? options.Port : 0;
        if (port != _drivePort)
        {
            _drive?.Dispose(); _drive = null; _drivePort = port;
            if (port != 0) OpenDrive(true);
        }
        if (options is { On: true, Screen: true }) _screen ??= Look();
        else { _screen?.Dispose(); _screen = null; }
    }

    // Another program may hold the port for now, so it is tried again until it is free.
    private void OpenDrive(bool first)
    {
        _driveTried = Environment.TickCount64;
        try { _drive = new DriveTelemetry(_drivePort, OnDrive); _report($"منتظر دادهٔ بازی رانندگی روی 127.0.0.1:{_drivePort}."); }
        catch (Exception ex) when (first) { AppLog.Error("Driving data", ex); _report($"دریافت دادهٔ رانندگی شروع نشد (درگاه {_drivePort}): {ex.Message}"); }
        catch (System.Net.Sockets.SocketException) { }
    }

    /// <summary>Follows the game in front; pid 0 or any state but Listening means there is nothing to listen to.</summary>
    /// <param name="pull">The fire trigger's real travel, before <see cref="Click"/>.</param>
    public void Update(SmartState state, uint pid, string game, PadState pad, long now, double pull = -1)
    {
        if (_drive == null && _drivePort != 0 && Environment.TickCount64 - _driveTried >= RetryMs) OpenDrive(false);
        var listen = state == SmartState.Listening && pid != 0;
        // Before its sound is opened: that starts from what is known about this game.
        Settle(listen ? game : "");
        Volatile.Write(ref _game, game);
        if (listen) _worker ??= new GameAudioWorker(_report, Open, "هپتیک هوشمند به صدای بازی گوش می‌دهد.");
        var ready = _worker?.Select(listen ? pid : 0) != null;
        _screen?.Watch(listen ? pid : 0);
        _state = listen && !ready ? SmartState.Starting : state;
        if (state is not (SmartState.Listening or SmartState.NoGame)) { _draw = _peak = 0; return; }

        var profile = _options.Profile;
        var ticks = Stopwatch.GetTimestamp();
        var fire = profile.FireButton == 1 ? pad.RightShoulder : pad.RightTrigger > .25;
        _firing = fire;
        _recoil.Hold(fire, ticks);
        if (profile.Shots > 0 && _recoil.Due(ticks, _weapon.Period, out var due, out var sure)) Recoil(due + LandMs * Ms, .85f * sure);
        if ((pull < 0 ? pad.RightTrigger : pull) < .1) _wall = _weapon.Kind;
        if (pad.LeftTrigger < .1) _aim = _weapon.Kind;
        if (_sense is { } sense) sense.Sensitivity = Math.Clamp((profile.Sensitivity - 50) / 50f + (fire ? .7f : 0), -1, 1);
        if (profile.Trigger == TriggerFeel.Bow) DrawBow(pad.RightTrigger, now, ticks);
        // A heart that can be heard beats for itself.
        if (_screen is { Danger: > 0 } screen && ticks - Interlocked.Read(ref _heartAt) > 3 * Stopwatch.Frequency) Pound(screen.Danger, ticks);
        else if (_screen is not { Danger: > 0 }) _nextBeat = 0;
    }

    /// <summary>The game set its motors to this level (0-1), at this moment.</summary>
    public void Vibration(float level, long at)
    {
        if (_options is { On: true, Profile.Shots: > 0 } && _recoil.Vibration(level, at, _weapon.Pace))
            // Beside the game's own vibration, which knows no delay either.
            Recoil(at - _options.DelayMs * Ms, 1);
    }

    /// <summary>One round of the player's own weapon. It is always the same push; only the weapon changes it.</summary>
    private void Recoil(long at, float strength)
    {
        var weapon = _weapon;
        Hit(new(SmartEffect.Shot, strength, weapon.Depth, .5f, at, true, weapon.Period > 0 ? weapon.Period / 1000 : 1));
    }

    private bool _held;
    /// <summary>
    /// What the game should see of the fire trigger, given its real travel and what it would have seen. The pull is
    /// held back only once the trigger was heard to fire a gun: an accelerator must answer from the first millimetre.
    /// </summary>
    public double Click(double pull, double shaped)
    {
        // Never changes while the trigger is pulled.
        if (pull < .1) _held = _recoil.Gun;
        if (_held && _options is { On: true, Profile: { Trigger: TriggerFeel.Gun, Click: true, FireButton: 0 } profile })
            return _sear.Apply(pull, DualSenseEffects.GunWall(_wall, profile.TriggerForce).Normalized(true));
        _sear.Reset();
        return shaped;
    }

    private long _nextBeat;
    private bool _second;
    private void Pound(float danger, long ticks)
    {
        if (ticks < _nextBeat) return;
        Hit(new(SmartEffect.Heartbeat, _second ? .65f : .95f, 1, .5f, ticks, true));
        var period = (long)((900 - 330 * danger) * Ms);
        _nextBeat = ticks + (_second ? period - 230 * Ms : 230 * Ms);
        _second = !_second;
    }

    private double _draw, _peak;
    private long _peakAt;
    // The string creaks as it is drawn, and snaps when the trigger is let go from more than half way.
    private void DrawBow(double pull, long now, long ticks)
    {
        if (pull >= _peak - .02) { _peak = Math.Max(_peak, pull); _peakAt = now; }
        if (pull > .12 && pull >= _draw + .055)
        {
            _draw = pull;
            Hit(new(SmartEffect.Bow, (float)(.08 + .22 * pull), 0, .6f, ticks));
        }
        if (_peak > .5 && pull < _peak * .4)
        {
            if (now - _peakAt < 160) Hit(new(SmartEffect.Bow, (float)(.55 + .45 * _peak), .4f, .6f, ticks));
            _peak = _draw = 0;
        }
        else if (pull < .08) _peak = _draw = 0;
        else if (pull < _draw - .12) _draw = pull;
    }

    /// <summary>The trigger effects for this moment; null leaves the player's own trigger setting in place.</summary>
    public TriggerFeelState? Triggers(bool swapped)
    {
        var profile = _options.Profile;
        if (!_options.On || profile.Trigger == TriggerFeel.Same) return null;
        var ticks = Stopwatch.GetTimestamp();
        int brake = 0, gas = 0;
        if (profile.Trigger == TriggerFeel.Pedals && Fresh(ticks))
        {
            var drive = Volatile.Read(ref _driven).Frame;
            var slipping = Math.Clamp((int)((drive.Slip - 1) * 4) + 2, 2, 6);
            if (drive.Slip > 1.05f && drive.Speed > 3) { if (drive.Brake > .3f) brake = slipping; else if (drive.Throttle > .3f) gas = slipping; }
        }
        if (profile.Trigger != TriggerFeel.Gun) return new(profile.Trigger, profile.TriggerForce, swapped, brake, gas);
        var rate = profile is { Tremble: true, FireButton: 0 } ? _weapon.Firing(ticks, _firing) : 0;
        return new(profile.Trigger, profile.TriggerForce, swapped, 0, 0, _wall, _aim, rate);
    }

    public SmartStatus Status()
    {
        var ticks = Stopwatch.GetTimestamp();
        var levels = new float[_hitAt.Length];
        for (var i = 0; i < levels.Length; i++)
        {
            var age = (ticks - Interlocked.Read(ref _hitAt[i])) / (float)Stopwatch.Frequency;
            levels[i] = _hitAt[i] == 0 ? 0 : Volatile.Read(ref _hitStrength[i]) * Math.Clamp(1.25f - age * 2.5f, 0, 1);
        }
        var scene = Merge(ticks);
        var profile = _options.Profile;
        if (profile.Rain > 0) levels[(int)SmartEffect.Rain] = scene.Rain;
        if (profile.Road > 0) levels[(int)SmartEffect.Road] = scene.Road;
        if (profile.Engine > 0) levels[(int)SmartEffect.Engine] = scene.Engine;
        if (profile.Wind > 0) levels[(int)SmartEffect.Wind] = scene.Wind;
        var weapon = _weapon;
        return new(_state, _game, levels, Fresh(ticks), _screen?.Seeing == true, _screen?.Danger ?? 0, weapon.Kind, weapon.Kind == WeaponKind.Automatic ? weapon.Rate : 0, _recoil.Led,
            profile is { Trigger: TriggerFeel.Gun, FireButton: 0 } && _recoil.Pedal, Meter: Meter(ticks));
    }

    // ---- Capture and data threads ------------------------------------------------------------------------

    private IGameCapture Open(uint pid)
    {
        Voice.Felt.Reset();
        var sense = new SoundSense(OnHit, OnScene, Voice.Felt.Write);
        _weapon = new(); _recoil.Reset();
        if (Recall(Volatile.Read(ref _game)) is { } known) _recoil.Restore(known.Safe());
        long end = 0;
        var capture = _open(pid, samples =>
        {
            // Packets arrive in small bursts; their own length is the better clock, pulled gently towards the real one.
            var now = Stopwatch.GetTimestamp();
            end += (long)(samples.Length / 2 * (double)Stopwatch.Frequency / SoundSense.Rate);
            end = Math.Abs(now - end) > 40 * Ms ? now : Math.Min(now, end + (now - end) / 20);
            sense.Write(samples, end);
        });
        _sense = sense;
        return capture;
    }

    private bool Fresh(long ticks) => _drive != null && Interlocked.Read(ref _driveAt) is var at && at != 0 && ticks - at < DataMs * Ms;

    internal void OnHit(SoundHit heard)
    {
        var profile = _options.Profile;
        _heard++;
        _found.Add(Stopwatch.GetTimestamp() - heard.At);
        var enough = Math.Clamp(SoundHit.Enough + Care * .004f - (profile.Sensitivity - 50) * .002f, .05f, .6f);
        var strength = .3f + .7f * heard.Strength;
        var kind = heard.Kind switch { SoundHitKind.Shot => SmartEffect.Shot, SoundHitKind.Blast => SmartEffect.Blast, SoundHitKind.Beat => SmartEffect.Heartbeat, _ => SmartEffect.Gear };
        switch (kind)
        {
            case SmartEffect.Shot:
                var weapon = _weapon;
                var round = _recoil.Heard(heard.At, new(heard.Balance, heard.Strength, heard.Sure), weapon.Pace, out var skipped, enough);
                if (round == Round.Other)
                {
                    if (heard.Sure < enough) { _unsure++; return; }
                    _others++; strength *= profile.OtherShots / 100f;
                    break;
                }
                _own++; _ownAt = heard.At;
                if (skipped != 0) weapon.Shot(heard.Weight, skipped, true);
                weapon.Shot(heard.Weight, heard.At, _recoil.Rounds > 1);
                if (round == Round.Now) Recoil(heard.At + LandMs * Ms, 1);
                return;
            // A blast the player is meant to feel comes with the game's own vibration; one without it is far away.
            case SmartEffect.Blast when heard.Sure < enough: _unsure++; return;
            // The second look at a sound that was the player's own shot (SoundSense.Confirm): that has been felt.
            case SmartEffect.Blast when heard.At == _ownAt: return;
            case SmartEffect.Blast when _recoil.GameVibrates: return;
            case SmartEffect.Gear when Fresh(heard.At): return;
            case SmartEffect.Heartbeat when profile.Heartbeat > 0: Interlocked.Exchange(ref _heartAt, heard.At); break;
        }
        if (heard.Musical) strength *= .2f;
        Hit(new(kind, strength, heard.Weight, heard.Balance, heard.At + LandMs * Ms));
    }

    private void Hit(SmartHit hit)
    {
        var profile = _options.Profile;
        var percent = SmartVoice.Percent(profile, hit);
        if (percent == 0 || hit.Strength < .02f) return;
        Volatile.Write(ref _hitStrength[(int)hit.Kind], Math.Min(1, hit.Strength));
        Interlocked.Exchange(ref _hitAt[(int)hit.Kind], Stopwatch.GetTimestamp());
        Voice.Push(hit with { At = hit.At + _options.DelayMs * Ms, Told = Stopwatch.GetTimestamp() });
    }

    private void OnScene(SoundScene scene, long at)
    {
        Volatile.Write(ref _sound, new(scene));
        Interlocked.Exchange(ref _soundAt, at);
        var ticks = Stopwatch.GetTimestamp();
        lock (_joining) Voice.Hear(Merge(ticks), ticks);
    }

    private int _gear;
    private float _impact, _smash;
    private void OnDrive(DriveFrame? heard)
    {
        var ticks = Stopwatch.GetTimestamp();
        if (heard is not { } f) { Park(ticks); return; }
        // The first packet after a menu or a gap says where the car is, not what just happened to it.
        var running = Fresh(ticks);
        Volatile.Write(ref _driven, new(f));
        Interlocked.Exchange(ref _driveAt, ticks);
        if (!running) { _gear = f.Gear; _impact = f.Impact; _smash = f.Smash; }
        void Felt(SmartEffect kind, float strength, float weight, float balance) => Hit(new(kind, strength, weight, balance, ticks) { Drive = Voice.Drive });
        if (f.Gear > 0)
        {
            if (_gear > 0 && f.Gear != _gear) Felt(SmartEffect.Gear, f.Gear > _gear ? 1 : .8f, .5f, f.Gear > _gear ? .6f : .4f);
            _gear = f.Gear;
        }
        // No tyre holds five g: that was a wall or another car.
        const float Crash = 50;
        if (f.Impact > Crash && _impact <= Crash) Felt(SmartEffect.Blast, Math.Clamp(f.Impact / 150, .45f, 1), .8f, .5f);
        else if (f.Smash > .5f && _smash <= .5f) Felt(SmartEffect.Shot, Math.Clamp(.3f + f.Smash / 15, .3f, 1), .6f, .5f);
        _impact = f.Impact; _smash = f.Smash;
        lock (_joining) Voice.Hear(Merge(ticks), ticks);
    }

    // The game says that nobody drives: engine, road and slipping tyres end now rather than when the data goes stale,
    // and a knock still waiting for its delay is dropped. What is heard in the sound goes on.
    private void Park(long ticks)
    {
        if (Interlocked.Exchange(ref _driveAt, 0) == 0) return;
        Voice.EndDrive();
        lock (_joining) Voice.Hear(Merge(ticks), ticks);
    }

    private SoundScene Merge(long ticks)
    {
        var scene = ticks - Interlocked.Read(ref _soundAt) < DataMs * Ms ? Volatile.Read(ref _sound).Scene : default;
        if (!Fresh(ticks)) return scene;
        var f = Volatile.Read(ref _driven).Frame;
        var moving = Math.Clamp((f.Speed - 1) / 30, 0, 1);
        return scene with
        {
            // A four-stroke engine fires every second turn. Electric cars report no cylinders and hum on their own.
            Engine = f.Cylinders == 0 || f.Rpm < 100 ? 0 : .35f + .65f * f.Throttle,
            EngineHz = f.Rpm / 60 * Math.Max(1, f.Cylinders) / 2,
            Road = f.Kerb ? Math.Max(.6f, moving) * Math.Sign(moving) : moving * (.45f + .55f * f.Rough),
            Rough = f.Kerb ? 1 : f.Rough,
            Rain = Math.Max(scene.Rain, f.Puddle * moving),
        };
    }

    public void Dispose()
    {
        Settle("");
        _worker?.Dispose(); _drive?.Dispose(); _screen?.Dispose();
    }
}

/// <summary>What the two triggers should do; equal states need no new message to the controller.</summary>
/// <param name="Weapon">The weapon the fire trigger stands for.</param>
/// <param name="Aim">The weapon the other trigger raises.</param>
/// <param name="Rate">Rounds a second while an automatic fires and the trigger should tremble with it, else 0.</param>
internal readonly record struct TriggerFeelState(TriggerFeel Feel, int Force, bool Swapped, int BrakeBuzz, int GasBuzz,
    WeaponKind Weapon = WeaponKind.Unknown, WeaponKind Aim = WeaponKind.Unknown, int Rate = 0);
