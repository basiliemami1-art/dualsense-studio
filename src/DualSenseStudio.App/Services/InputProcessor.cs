using DualSenseStudio.App.Models;

namespace DualSenseStudio.App.Services;

/// <summary>
/// Deadzone, response curve, sensitivity and stick/trigger options.
/// All physical + keyboard input passes through here before virtual output.
/// </summary>
public sealed class InputProcessor
{
    public double Deadzone { get; set; } = 0.12;
    public double Sensitivity { get; set; } = 1.0;
    public double ResponseCurve { get; set; } = 1.0; // 1=linear, <1 aggressive, >1 precise
    public bool InvertLeftY { get; set; }
    public bool InvertRightY { get; set; }
    public bool SwapSticks { get; set; }
    public bool SwapTriggers { get; set; }
    public double TriggerThreshold { get; set; } = 0.05;

    public void Process(PadState p)
    {
        if (SwapSticks) (p.LeftX, p.LeftY, p.RightX, p.RightY) = (p.RightX, p.RightY, p.LeftX, p.LeftY);
        if (InvertLeftY) p.LeftY = -p.LeftY;
        if (InvertRightY) p.RightY = -p.RightY;

        (p.LeftX, p.LeftY) = ShapeStick(p.LeftX, p.LeftY);
        (p.RightX, p.RightY) = ShapeStick(p.RightX, p.RightY);

        if (SwapTriggers) (p.LeftTrigger, p.RightTrigger) = (p.RightTrigger, p.LeftTrigger);
        p.LeftTrigger = ShapeTrigger(p.LeftTrigger);
        p.RightTrigger = ShapeTrigger(p.RightTrigger);
    }

    private (double X, double Y) ShapeStick(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y)) return (0, 0);
        var mag = Math.Sqrt(x * x + y * y);
        var deadzone = Math.Clamp(Deadzone, 0, .95);
        if (mag <= deadzone || mag == 0) return (0, 0);
        // Radial deadzone preserves direction, including fine diagonal aiming.
        var t = Math.Clamp((Math.Min(mag, 1) - deadzone) / (1 - deadzone) * Sensitivity, 0, 1);
        t = Math.Pow(t, Math.Clamp(ResponseCurve, .1, 4));
        return (x / mag * t, y / mag * t);
    }

    private double ShapeTrigger(double v)
    {
        if (!double.IsFinite(v)) return 0;
        var threshold = Math.Clamp(TriggerThreshold, 0, .95);
        if (v < threshold) return 0;
        return Math.Clamp((v - threshold) / (1 - threshold), 0, 1);
    }

    public void ApplyProfile(int index, bool adjustSensitivity = true)
    {
        switch (index)
        {
            case 1: // fast / FPS
                ResponseCurve = 0.8; if (adjustSensitivity) Sensitivity = 1.15; if (adjustSensitivity && Deadzone > 0.08) Deadzone = 0.08; break;
            case 2: // precise / racing
                ResponseCurve = 1.5; if (adjustSensitivity) Sensitivity = 0.95; break;
            case 3: // fighting (extra snappy digital feel)
                ResponseCurve = 0.65; if (adjustSensitivity) Sensitivity = 1.25; if (adjustSensitivity && Deadzone > 0.06) Deadzone = 0.06; break;
            default: // balanced
                ResponseCurve = 1.0; if (adjustSensitivity) Sensitivity = 1.0; break;
        }
    }
}
