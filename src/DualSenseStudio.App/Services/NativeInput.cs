using DualSenseStudio.App.Models;

namespace DualSenseStudio.App.Services;

/// <summary>
/// What the active profile changes on the way to a game that reads the DualSense itself (native mode):
/// back buttons, inversions and swaps always; deadzone, curve and trigger threshold only when asked,
/// because such a game applies its own.
/// </summary>
public sealed record NativeMapping(int LeftBack = 0, int RightBack = 0, bool InvertLeftY = false, bool InvertRightY = false,
    bool SwapSticks = false, bool SwapTriggers = false, bool Shape = false, double Deadzone = .12, double Sensitivity = 1,
    int Curve = 0, double TriggerThreshold = .05, bool HideMute = true, double Power = 0)
{
    public static NativeMapping From(AppSettings s) => new(s.LeftBackButton, s.RightBackButton, s.InvertLeftY, s.InvertRightY,
        s.SwapSticks, s.SwapTriggers, s.NativeStickShaping, s.Deadzone, s.Sensitivity, s.ProfileIndex, s.TriggerThreshold, s.MuteButtonMic, s.CurvePower);
}

/// <summary>A short press of the mute button on its own, as opposed to holding it as the profile modifier.</summary>
public sealed class MuteTap
{
    private const int MaxMs = 800;
    private long _downAt;
    private bool _down, _combo;

    /// <summary>True on the release that ends a tap. otherInput: a D-pad direction was pressed meanwhile.</summary>
    public bool Update(bool pressed, bool otherInput, long now)
    {
        if (pressed && !_down) { _down = true; _combo = false; _downAt = now; }
        if (_down && otherInput) _combo = true;
        if (pressed || !_down) return false;
        _down = false;
        return !_combo && now - _downAt <= MaxMs;
    }
}

/// <summary>
/// Rewrites the pad's USB-format input report (id 0x01) before the virtual DualSense hands it to a game:
/// the Edge's back buttons become standard buttons, Fn or mute + D-pad asks for a profile and never
/// reaches the game, and the profile's stick and trigger options apply. Bytes 1-4 sticks, 5-6 triggers,
/// 8 hat and face buttons, 9 shoulders/sticks/menu, 10 PS, touchpad, mute and the Edge's Fn and paddles.
/// </summary>
public sealed class NativeInputMapper
{
    private readonly InputProcessor _processor = new();
    private readonly PadState _shape = new();
    private readonly MuteTap _mute = new();
    private int _heldDirection = -1;

    /// <summary>Profile 0-3 asked for by a fresh modifier + D-pad press (else -1), and whether mute was tapped.</summary>
    public (int Profile, bool MuteTapped) Apply(Span<byte> usb, NativeMapping m, long now)
    {
        if (usb.Length < 11) return (-1, false);
        var hat = usb[8] & 0x0F;
        bool up = hat is 0 or 1 or 7, right = hat is 1 or 2 or 3, down = hat is 3 or 4 or 5, left = hat is 5 or 6 or 7;
        var mute = (usb[10] & 0x04) != 0;
        var modifier = mute || (usb[10] & 0x30) != 0;
        var direction = up ? 0 : right ? 1 : down ? 2 : left ? 3 : -1;
        var request = modifier && direction >= 0 && direction != _heldDirection ? direction : -1;
        _heldDirection = modifier ? direction : -1;
        var tapped = _mute.Update(mute, direction >= 0, now);

        if (m.SwapSticks) { (usb[1], usb[3]) = (usb[3], usb[1]); (usb[2], usb[4]) = (usb[4], usb[2]); }
        if (m.InvertLeftY) usb[2] = Mirror(usb[2]);
        if (m.InvertRightY) usb[4] = Mirror(usb[4]);
        if (m.SwapTriggers)
        {
            (usb[5], usb[6]) = (usb[6], usb[5]);
            var bits = usb[9] & 0x0C;
            usb[9] = (byte)(usb[9] & ~0x0C | (bits & 0x04) << 1 | (bits & 0x08) >> 1);
        }
        if (m.Shape) Shape(usb, m);

        // Modifier combos belong to the app (profiles) or to the Edge itself (Fn + face buttons).
        if (modifier) { up = right = down = left = false; usb[8] &= 0x0F; }
        if ((usb[10] & 0x40) != 0) Press(usb, m.LeftBack, ref up, ref right, ref down, ref left);
        if ((usb[10] & 0x80) != 0) Press(usb, m.RightBack, ref up, ref right, ref down, ref left);
        // The virtual pad is a plain DualSense: no Fn or paddle bits. Mute is the system's button, as on a PS5.
        usb[10] &= m.HideMute ? (byte)0x0B : (byte)0x0F;
        var encoded = up && right ? 1 : right && down ? 3 : down && left ? 5 : left && up ? 7 : up ? 0 : right ? 2 : down ? 4 : left ? 6 : 8;
        usb[8] = (byte)(usb[8] & 0xF0 | encoded);
        return (request, tapped);
    }

    private static byte Mirror(byte v) => (byte)Math.Clamp(256 - v, 0, 255);

    private void Shape(Span<byte> usb, NativeMapping m)
    {
        _processor.Deadzone = m.Deadzone; _processor.Sensitivity = m.Sensitivity; _processor.TriggerThreshold = m.TriggerThreshold;
        _processor.ApplyProfile(m.Curve, false);
        if (m.Power is >= .4 and <= 3) _processor.ResponseCurve = m.Power;
        _shape.LeftX = Axis(usb[1]); _shape.LeftY = Axis(usb[2]); _shape.RightX = Axis(usb[3]); _shape.RightY = Axis(usb[4]);
        _shape.LeftTrigger = usb[5] / 255d; _shape.RightTrigger = usb[6] / 255d;
        _processor.Process(_shape);
        usb[1] = Stick(_shape.LeftX); usb[2] = Stick(_shape.LeftY); usb[3] = Stick(_shape.RightX); usb[4] = Stick(_shape.RightY);
        usb[5] = (byte)Math.Round(_shape.LeftTrigger * 255); usb[6] = (byte)Math.Round(_shape.RightTrigger * 255);
        usb[9] = (byte)(usb[9] & ~0x0C | (usb[5] > 0 ? 0x04 : 0) | (usb[6] > 0 ? 0x08 : 0));
    }

    private static double Axis(byte v) => Math.Clamp((v - 128) / 127d, -1, 1);
    private static byte Stick(double v) => (byte)Math.Clamp(Math.Round(v * 127 + 128), 0, 255);

    // Targets in the order of EdgeButtons.TargetNames.
    private static void Press(Span<byte> usb, int target, ref bool up, ref bool right, ref bool down, ref bool left)
    {
        switch (target)
        {
            case 1: usb[8] |= 0x20; break;                  // cross
            case 2: usb[8] |= 0x40; break;                  // circle
            case 3: usb[8] |= 0x10; break;                  // square
            case 4: usb[8] |= 0x80; break;                  // triangle
            case 5: usb[9] |= 0x01; break;                  // L1
            case 6: usb[9] |= 0x02; break;                  // R1
            case 7: usb[9] |= 0x04; usb[5] = 255; break;    // L2 fully pressed
            case 8: usb[9] |= 0x08; usb[6] = 255; break;    // R2 fully pressed
            case 9: usb[9] |= 0x40; break;                  // L3
            case 10: usb[9] |= 0x80; break;                 // R3
            case 11: up = true; break;
            case 12: down = true; break;
            case 13: left = true; break;
            case 14: right = true; break;
            case 15: usb[9] |= 0x20; break;                 // Options
            case 16: usb[9] |= 0x10; break;                 // Create
            case 17: usb[10] |= 0x01; break;                // PS
        }
    }
}
