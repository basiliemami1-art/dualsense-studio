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
