using DualSenseStudio.App.Models;

namespace DualSenseStudio.App.Services;

/// <summary>
/// DualSense Edge extras for games that only know an Xbox pad: the back buttons become any standard
/// button, and Fn (or the mute button on a regular DualSense) + D-pad picks one of four profiles.
/// Fn + △○×□ is left to the Edge's own onboard profiles, so those combos never reach the game either.
/// </summary>
public sealed class EdgeButtons
{
    public static readonly string[] TargetNames =
    [
        "بدون کار", "× (A)", "○ (B)", "□ (X)", "△ (Y)", "L1", "R1", "L2 کامل", "R2 کامل", "L3", "R3",
        "جهت بالا", "جهت پایین", "جهت چپ", "جهت راست", "Options", "Create", "PS",
    ];
    // D-pad order for profiles 1-4: up, right, down, left (clockwise, like the Edge's own face-button order).
    private bool _modifierWasHeld;
    private int _heldDirection = -1;

    /// <summary>Profile 0-3 requested by a fresh Fn/mute + D-pad press on the raw state, otherwise -1.</summary>
    public int DetectProfileSwitch(PadState raw)
    {
        var modifier = raw.LeftFn || raw.RightFn || raw.Mic;
        var direction = raw.Up ? 0 : raw.Right ? 1 : raw.Down ? 2 : raw.Left ? 3 : -1;
        var request = modifier && direction >= 0 && direction != _heldDirection ? direction : -1;
        _heldDirection = modifier ? direction : -1;
        _modifierWasHeld = modifier;
        return request;
    }

    /// <summary>Hides modifier combos from the game and maps the back buttons onto standard buttons.</summary>
    public void Apply(PadState pad, int leftBack, int rightBack)
    {
        if (_modifierWasHeld)
        {
            pad.Up = pad.Down = pad.Left = pad.Right = false;
            pad.A = pad.B = pad.X = pad.Y = false;
        }
        if (pad.LeftBack) Press(pad, leftBack);
        if (pad.RightBack) Press(pad, rightBack);
    }

    private static void Press(PadState pad, int target)
    {
        switch (target)
        {
            case 1: pad.A = true; break;
            case 2: pad.B = true; break;
            case 3: pad.X = true; break;
            case 4: pad.Y = true; break;
            case 5: pad.LeftShoulder = true; break;
            case 6: pad.RightShoulder = true; break;
            case 7: pad.LeftTrigger = 1; break;
            case 8: pad.RightTrigger = 1; break;
            case 9: pad.LeftThumb = true; break;
            case 10: pad.RightThumb = true; break;
            case 11: pad.Up = true; break;
            case 12: pad.Down = true; break;
            case 13: pad.Left = true; break;
            case 14: pad.Right = true; break;
            case 15: pad.Start = true; break;
            case 16: pad.Back = true; break;
            case 17: pad.Guide = true; break;
        }
    }
}
