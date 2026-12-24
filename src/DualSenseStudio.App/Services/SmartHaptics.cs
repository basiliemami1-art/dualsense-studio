using System.Diagnostics;
using DualSenseStudio.App.Models;

namespace DualSenseStudio.App.Services;

/// <summary>Why smart haptics is or is not answering the game right now.</summary>
public enum SmartState { Off, Paused, NoPad, Native, NoHd, NoGame, Excluded, Starting, Listening }

/// <param name="Levels">How strongly each <see cref="SmartEffect"/> is playing, 0-1.</param>
public sealed record SmartStatus(SmartState State = SmartState.Off, string Game = "", float[]? Levels = null, bool Driving = false, bool Seeing = false, float Danger = 0,
    WeaponKind Weapon = WeaponKind.Unknown, int Rate = 0, bool Led = false, bool Pedal = false);

internal sealed record SmartOptions(bool On, SmartProfile Profile, bool Screen, int Port, int DelayMs);

/// <summary>
/// Joins what the player's own buttons, the game's vibration and sound, a driving game's data and the rim of the
/// picture say about the same moment, and hands the result to <see cref="SmartVoice"/>.
///
///   * A shot that follows from the fire button is the player's own. Each is felt once: <see cref="RecoilClock"/>.
///   * The player's own shots tell the weapon, and the weapon decides the recoil and how the triggers feel.
///   * What the game already answers with vibration of its own is left to it; its designers know what hit the player.
///   * A driving game's own data replaces guesses from the sound for engine, road and gears.
///   * Hits that keep the beat of music are nearly silenced.
/// </summary>
internal sealed class SmartHaptics : IDisposable
{
    /// <summary>Hits land this long after the sound: the time detection usually takes, so that their spacing stays true.</summary>
    private const int LandMs = 15, FeltMs = 18, DataMs = 300;
    private static readonly long Ms = Stopwatch.Frequency / 1000;

    private readonly Action<string> _report;
    private readonly Func<uint, SoundTap, IGameCapture> _open;
    private GameAudioWorker? _worker;
    private DriveTelemetry? _drive;
    private int _drivePort;
    private long _driveTried;
    internal int RetryMs { get; init; } = 5000;
    private ScreenSense? _screen;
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
    private readonly long[] _hitAt = new long[Enum.GetValues<SmartEffect>().Length];
    private readonly float[] _hitStrength = new float[Enum.GetValues<SmartEffect>().Length];
    private SmartState _state;
    private string _game = "";

    public SmartVoice Voice { get; } = new();
    internal RecoilClock Clock => _recoil;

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
        if (options is { On: true, Screen: true }) _screen ??= new ScreenSense();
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
        if (listen) _worker ??= new GameAudioWorker(_report, Open, "هپتیک هوشمند به صدای بازی گوش می‌دهد.");
        var ready = _worker?.Select(listen ? pid : 0) != null;
        _screen?.Watch(listen ? pid : 0);
        _state = listen && !ready ? SmartState.Starting : state;
        Volatile.Write(ref _game, game);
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
            profile is { Trigger: TriggerFeel.Gun, FireButton: 0 } && _recoil.Pedal);
    }

    // ---- Capture and data threads ------------------------------------------------------------------------

    private IGameCapture Open(uint pid)
    {
        Voice.Felt.Reset();
        var sense = new SoundSense(OnHit, OnScene, Voice.Felt.Write);
        _weapon = new(); _recoil.Reset();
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

    private void OnHit(SoundHit heard)
    {
        var profile = _options.Profile;
        var strength = .3f + .7f * heard.Strength;
        var kind = heard.Kind switch { SoundHitKind.Shot => SmartEffect.Shot, SoundHitKind.Blast => SmartEffect.Blast, SoundHitKind.Beat => SmartEffect.Heartbeat, _ => SmartEffect.Gear };
        switch (kind)
        {
            case SmartEffect.Shot:
                var weapon = _weapon;
                var round = _recoil.Heard(heard.At, new(heard.Balance, heard.Strength), weapon.Pace, out var skipped);
                if (round == Round.Other) { strength *= profile.OtherShots / 100f; break; }
                if (skipped != 0) weapon.Shot(heard.Weight, skipped, true);
                weapon.Shot(heard.Weight, heard.At, _recoil.Rounds > 1);
                if (round == Round.Now) Recoil(heard.At + LandMs * Ms, 1);
                return;
            // A blast the player is meant to feel comes with the game's own vibration; one without it is far away.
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
        Voice.Push(hit with { At = hit.At + _options.DelayMs * Ms });
    }

    private void OnScene(SoundScene scene, long at)
    {
        Volatile.Write(ref _sound, new(scene));
        Interlocked.Exchange(ref _soundAt, at);
        var ticks = Stopwatch.GetTimestamp();
        Voice.Hear(Merge(ticks), ticks);
    }

    private int _gear;
    private float _impact, _smash;
    private void OnDrive(DriveFrame f)
    {
        var ticks = Stopwatch.GetTimestamp();
        Volatile.Write(ref _driven, new(f));
        Interlocked.Exchange(ref _driveAt, ticks);
        if (f.Gear > 0)
        {
            if (_gear > 0 && f.Gear != _gear) Hit(new(SmartEffect.Gear, f.Gear > _gear ? 1 : .8f, .5f, f.Gear > _gear ? .6f : .4f, ticks));
            _gear = f.Gear;
        }
        // No tyre holds five g: that was a wall or another car.
        const float Crash = 50;
        if (f.Impact > Crash && _impact <= Crash) Hit(new(SmartEffect.Blast, Math.Clamp(f.Impact / 150, .45f, 1), .8f, .5f, ticks));
        else if (f.Smash > .5f && _smash <= .5f) Hit(new(SmartEffect.Shot, Math.Clamp(.3f + f.Smash / 15, .3f, 1), .6f, .5f, ticks));
        _impact = f.Impact; _smash = f.Smash;
        Voice.Hear(Merge(ticks), ticks);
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
        _worker?.Dispose(); _drive?.Dispose(); _screen?.Dispose();
    }
}

/// <summary>What the two triggers should do; equal states need no new message to the controller.</summary>
/// <param name="Weapon">The weapon the fire trigger stands for.</param>
/// <param name="Aim">The weapon the other trigger raises.</param>
/// <param name="Rate">Rounds a second while an automatic fires and the trigger should tremble with it, else 0.</param>
internal readonly record struct TriggerFeelState(TriggerFeel Feel, int Force, bool Swapped, int BrakeBuzz, int GasBuzz,
    WeaponKind Weapon = WeaponKind.Unknown, WeaponKind Aim = WeaponKind.Unknown, int Rate = 0);
