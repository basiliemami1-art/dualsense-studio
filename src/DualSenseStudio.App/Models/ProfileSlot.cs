namespace DualSenseStudio.App.Models;

/// <summary>
/// One of the four controller profiles switched with Fn + D-pad: everything that is about how the
/// controller feels in a particular game. Device choice, polling, native mode, HD audio routing and
/// the keyboard stay global.
/// </summary>
public sealed record ProfileSlot(
    int ProfileIndex = 0, double Deadzone = .12, double Sensitivity = 1, double TriggerThreshold = .05,
    bool InvertLeftY = false, bool InvertRightY = false, bool SwapSticks = false, bool SwapTriggers = false,
    int RumblePercent = 65, int LowRumblePercent = 100, int HighRumblePercent = 100, int RumbleTexture = 0,
    int AdaptiveTriggerMode = 0, int LightbarColor = 0, bool TouchpadAsBack = false,
    bool GyroAim = false, int GyroActivation = 0, int GyroSensitivity = 100, int GyroAntiDeadzone = 15, bool GyroInvertY = false,
    int LeftBackButton = 2, int RightBackButton = 1,
    int L2ResistStart = 2, int L2ResistEnd = 9, int L2ResistForce = 6,
    int R2ResistStart = 1, int R2ResistEnd = 9, int R2ResistForce = 2, StudioPatch? Studio = null, double CurvePower = 0,
    SmartProfile? Smart = null)
{
    public const int Count = 4;

    public static ProfileSlot From(AppSettings s) => new(
        s.ProfileIndex, s.Deadzone, s.Sensitivity, s.TriggerThreshold,
        s.InvertLeftY, s.InvertRightY, s.SwapSticks, s.SwapTriggers,
        s.RumblePercent, s.LowRumblePercent, s.HighRumblePercent, s.RumbleTexture,
        s.AdaptiveTriggerMode, s.LightbarColor, s.TouchpadAsBack,
        s.GyroAim, s.GyroActivation, s.GyroSensitivity, s.GyroAntiDeadzone, s.GyroInvertY,
        s.LeftBackButton, s.RightBackButton,
        s.L2ResistStart, s.L2ResistEnd, s.L2ResistForce, s.R2ResistStart, s.R2ResistEnd, s.R2ResistForce, s.Studio, s.CurvePower, s.Smart);

    public AppSettings ApplyTo(AppSettings s) => s with
    {
        Smart = Smart, Studio = Studio, CurvePower = CurvePower, ProfileIndex = ProfileIndex, Deadzone = Deadzone, Sensitivity = Sensitivity, TriggerThreshold = TriggerThreshold,
        InvertLeftY = InvertLeftY, InvertRightY = InvertRightY, SwapSticks = SwapSticks, SwapTriggers = SwapTriggers,
        RumblePercent = RumblePercent, LowRumblePercent = LowRumblePercent, HighRumblePercent = HighRumblePercent, RumbleTexture = RumbleTexture,
        AdaptiveTriggerMode = AdaptiveTriggerMode, LightbarColor = LightbarColor, TouchpadAsBack = TouchpadAsBack,
        GyroAim = GyroAim, GyroActivation = GyroActivation, GyroSensitivity = GyroSensitivity, GyroAntiDeadzone = GyroAntiDeadzone, GyroInvertY = GyroInvertY,
        LeftBackButton = LeftBackButton, RightBackButton = RightBackButton,
        L2ResistStart = L2ResistStart, L2ResistEnd = L2ResistEnd, L2ResistForce = L2ResistForce,
        R2ResistStart = R2ResistStart, R2ResistEnd = R2ResistEnd, R2ResistForce = R2ResistForce,
    };
}
