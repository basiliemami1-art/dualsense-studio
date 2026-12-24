namespace DualSenseStudio.App.Services;

/// <summary>One trigger's resistance zone: start and end in tenths of its travel (0-9), force 1-8.</summary>
public readonly record struct TriggerZone(int Start, int End, int Force)
{
    public TriggerZone Normalized(bool weapon)
    {
        var start = weapon ? Math.Clamp(Start, 2, 7) : Math.Clamp(Start, 0, 9);
        return new(start, weapon ? Math.Clamp(End, start + 1, 8) : Math.Clamp(End, start, 9), Math.Clamp(Force, 1, 8));
    }

    public static (TriggerZone Left, TriggerZone Right) From(DualSenseStudio.App.Models.AppSettings s) =>
        (new(s.L2ResistStart, s.L2ResistEnd, s.L2ResistForce), new(s.R2ResistStart, s.R2ResistEnd, s.R2ResistForce));
}

public static class DualSenseEffects
{
    // Layout adapted from SDL 3.4.10 testcontroller.c, DS5EffectsState_t.
    // Only trigger enable bits are set: audio, microphone and LEDs are untouched.
    // Manual resistance is not game-authored adaptive feedback.
    public static byte[] TriggerPreset(int mode, TriggerZone left = default, TriggerZone right = default)
    {
        var report = new byte[47];
        report[0] = 0x0c;
        if (mode == 3)
        {
            Zone(report.AsSpan(10, 11), right);
            Zone(report.AsSpan(21, 11), left);
            return report;
        }
        // Weapon: R2 is a gun trigger that breaks with a click at the end of its zone; L2 keeps its zone (aim).
        if (mode == 4)
        {
            Weapon(report.AsSpan(10, 11), right);
            Zone(report.AsSpan(21, 11), left);
            return report;
        }
        // Rumble-driven vibration (mode 5) starts released; the engine sends TriggerVibration as the game rumbles.
        if (mode == 5) mode = 0;
        foreach (var offset in new[] { 10, 21 })
        {
            report[offset] = mode is 1 or 2 ? (byte)0x01 : (byte)0x05;
            if (mode is 1 or 2) report[offset + 2] = mode == 1 ? (byte)55 : (byte)110;
        }
        return report;
    }

    /// <summary>
    /// Zoned resistance (effect 0x21): the trigger pushes back with one force from Start to End, in tenths
    /// of its travel, and is free before and after. Ten zones, a 10-bit mask of active zones and 3 bits of
    /// force per zone, as in Nielk1's public trigger-effect notes.
    /// </summary>
    internal static void Zone(Span<byte> effect, TriggerZone z)
    {
        effect.Clear();
        var (start, end, level) = z.Normalized(false);
        var force = (uint)(level - 1);
        uint active = 0, forces = 0;
        for (var i = start; i <= end; i++) { active |= 1u << i; forces |= force << (3 * i); }
        effect[0] = 0x21;
        effect[1] = (byte)active; effect[2] = (byte)(active >> 8);
        effect[3] = (byte)forces; effect[4] = (byte)(forces >> 8); effect[5] = (byte)(forces >> 16); effect[6] = (byte)(forces >> 24);
    }

    /// <summary>
    /// Weapon (effect 0x25), as in Nielk1's trigger-effect reference: resistance from Start, which gives
    /// way with a snap at End, like a gun's trigger break. Start 2-7 and End Start+1 to 8, in tenths of the
    /// travel; force 1-8. Values outside the ranges are pulled into them.
    /// </summary>
    internal static void Weapon(Span<byte> effect, TriggerZone z)
    {
        effect.Clear();
        var (start, end, level) = z.Normalized(true);
        var zones = (ushort)((1 << start) | (1 << end));
        effect[0] = 0x25;
        effect[1] = (byte)zones; effect[2] = (byte)(zones >> 8);
        effect[3] = (byte)(level - 1);
    }

    /// <summary>
    /// Vibration (effect 0x26): the trigger buzzes from <paramref name="position"/> (0-9) to the end of its
    /// travel at <paramref name="amplitude"/> (1-8) and <paramref name="frequency"/> Hz. Amplitude 0 or
    /// frequency 0 releases the trigger (effect 0x05).
    /// </summary>
    internal static void Vibration(Span<byte> effect, int position, int amplitude, int frequency)
    {
        effect.Clear();
        if (amplitude <= 0 || frequency <= 0) { effect[0] = 0x05; return; }
        var start = Math.Clamp(position, 0, 9);
        var strength = (uint)(Math.Clamp(amplitude, 1, 8) - 1);
        uint active = 0, amplitudes = 0;
        for (var i = start; i < 10; i++) { active |= 1u << i; amplitudes |= strength << (3 * i); }
        effect[0] = 0x26;
        effect[1] = (byte)active; effect[2] = (byte)(active >> 8);
        effect[3] = (byte)amplitudes; effect[4] = (byte)(amplitudes >> 8); effect[5] = (byte)(amplitudes >> 16); effect[6] = (byte)(amplitudes >> 24);
        effect[9] = (byte)Math.Clamp(frequency, 1, 255);
    }

    /// <summary>Both triggers buzzing with the game's rumble: L2 from the heavy motor, R2 from the light one (amplitude 0-8).</summary>
    public static byte[] TriggerVibration(int leftAmplitude, int rightAmplitude)
    {
        var report = new byte[47];
        report[0] = 0x0c;
        Vibration(report.AsSpan(10, 11), 2, rightAmplitude, 70);
        Vibration(report.AsSpan(21, 11), 2, leftAmplitude, 35);
        return report;
    }

    /// <summary>
    /// Resistance that grows as the trigger goes in (effect 0x21 again, with a force of its own for every zone):
    /// from <paramref name="first"/> at zone <paramref name="start"/> to <paramref name="last"/> at the end, 1-8.
    /// </summary>
    internal static void Slope(Span<byte> effect, int start, int first, int last)
    {
        effect.Clear();
        start = Math.Clamp(start, 0, 8);
        uint active = 0, forces = 0;
        for (var i = start; i < 10; i++)
        {
            var force = Math.Clamp((int)Math.Round(first + (last - first) * (i - start) / (9d - start)), 1, 8);
            active |= 1u << i; forces |= (uint)(force - 1) << (3 * i);
        }
        effect[0] = 0x21;
        effect[1] = (byte)active; effect[2] = (byte)(active >> 8);
        effect[3] = (byte)forces; effect[4] = (byte)(forces >> 8); effect[5] = (byte)(forces >> 16); effect[6] = (byte)(forces >> 24);
    }

    /// <summary>
    /// Where a gun's trigger resists and how hard. As on a real one the finger first takes up some free travel, then
    /// meets a short stiff stretch, and the shot breaks at its end. A pistol's is light, an automatic's early, a
    /// shotgun's or sniper rifle's late and heavy.
    /// </summary>
    internal static TriggerZone GunWall(WeaponKind weapon, int force) => weapon switch
    {
        WeaponKind.Light => new(3, 5, Math.Max(1, force - 1)),
        WeaponKind.Automatic => new(2, 4, Math.Max(1, force - 1)),
        WeaponKind.Heavy => new(4, 6, Math.Min(8, force + 2)),
        _ => new(3, 5, force),
    };

    /// <summary>How heavy the aiming trigger is: as heavy as the weapon that is raised with it.</summary>
    internal static TriggerZone AimWeight(WeaponKind weapon) => new(1, 9, weapon switch { WeaponKind.Heavy => 4, WeaponKind.Automatic => 3, _ => 2 });

    /// <summary>
    /// The triggers while smart haptics is on. Gun: the fire trigger stiffens and breaks, and is left alone while the
    /// shot goes off, for its motor would knock beside the recoil in the hands. Only if the player wants it does it
    /// tremble softly at an automatic's rate. The other trigger is as heavy as the weapon.
    /// Bow: it gets heavier the further the string is drawn. Pedals: a light accelerator and a firm brake, and
    /// each buzzes while its tyres slip.
    /// </summary>
    internal static byte[] Feel(TriggerFeelState s)
    {
        var report = new byte[47];
        report[0] = 0x0c;
        var main = report.AsSpan(s.Swapped ? 21 : 10, 11); var other = report.AsSpan(s.Swapped ? 10 : 21, 11);
        switch (s.Feel)
        {
            case Models.TriggerFeel.Gun:
                if (s.Rate > 0) Vibration(main, GunWall(s.Weapon, s.Force).End, 2, s.Rate);
                else Weapon(main, GunWall(s.Weapon, s.Force));
                Zone(other, AimWeight(s.Aim));
                break;
            case Models.TriggerFeel.Bow:
                Slope(main, 1, 1, s.Force);
                Zone(other, new(2, 9, 2));
                break;
            case Models.TriggerFeel.Pedals:
                if (s.GasBuzz > 0) Vibration(main, 1, s.GasBuzz, 45); else Slope(main, 0, 1, Math.Max(1, s.Force - 2));
                if (s.BrakeBuzz > 0) Vibration(other, 1, s.BrakeBuzz, 24); else Slope(other, 1, 2, Math.Min(8, s.Force + 2));
                break;
            default: main[0] = other[0] = 0x05; break;
        }
        return report;
    }

    /// <summary>Only the mute button's light (valid_flag1 bit 0): on while the microphone is muted, as on a PS5.</summary>
    public static byte[] MuteLight(bool muted)
    {
        var report = new byte[47];
        report[1] = 0x01;
        report[8] = muted ? (byte)1 : (byte)0;
        return report;
    }

    // SDL's own player-light patterns for players 1-4 (centre, two, three, four LEDs).
    private static readonly byte[] PlayerPatterns = [0x04, 0x0A, 0x15, 0x1B];

    /// <summary>Only the touchpad player lights, showing profile 1-4; triggers, audio and lightbar untouched.</summary>
    public static byte[] PlayerLights(int profile)
    {
        var report = new byte[47];
        report[1] = 0x10;
        report[43] = PlayerPatterns[Math.Clamp(profile, 0, PlayerPatterns.Length - 1)];
        return report;
    }
}
