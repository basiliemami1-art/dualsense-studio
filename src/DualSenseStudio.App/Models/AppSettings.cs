namespace DualSenseStudio.App.Models;

public sealed record AppSettings(
    int RumblePercent = 65,
    int ResponseWeight = 50,
    int ProfileIndex = 0,
    int SoundIndex = 0,
    bool NativeHapticsPassthrough = false,
    bool CompatibilityModeMigrationCompleted = false,
    double Deadzone = 0.12,
    double Sensitivity = 1.0,
    bool InvertLeftY = false,
    bool InvertRightY = false,
    bool SwapSticks = false,
    bool SwapTriggers = false,
    int PollingHz = 120,
    bool MuteGameRumble = false,
    int RumbleBoost = 0,
    double TriggerThreshold = 0.05,
    int LowRumblePercent = 100,
    int HighRumblePercent = 100,
    int RumbleTexture = 0,
    int AdaptiveTriggerMode = 0,
    int LightbarColor = 0,
    bool TouchpadAsBack = false,
    bool KeyboardEnabled = false,
    bool AutoNativeForGames = true,
    string ExtraNativeGames = "",
    bool ManageHapticLevels = false,
    int HapticLevel = 100,
    int ControllerSpeakerLevel = 100,
    bool HdHaptics = true,
    bool BluetoothBridge = true,
    bool GyroAim = false,
    int GyroActivation = 0,
    int GyroSensitivity = 100,
    int GyroAntiDeadzone = 15,
    bool GyroInvertY = false,
    int LeftBackButton = 2,
    int RightBackButton = 1,
    int ActiveProfile = 0,
    ProfileSlot?[]? Profiles = null,
    // Native mode over Bluetooth: a game that only sends plain rumble has its motor levels played as HD haptics.
    bool NativeHdRumble = true,
    // Learn per game whether it drives the DualSense itself, and switch mode automatically.
    bool LearnGames = true,
    // Turn the Bluetooth pad off after this many idle minutes (0 = never).
    int IdleOffMinutes = 0,
    bool LowBatteryWarning = true,
    // Velopack update feed: a folder or https URL; empty = the default release folder.
    string UpdateSource = "",
    bool CheckForUpdates = true,
    // Native mode, as a PS5's system menu has them: 0 strong, 1 medium, 2 weak, 3 off.
    int NativeVibration = 0,
    int NativeTrigger = 0,
    // Native mode: the profile's deadzone, curve and trigger threshold also apply (the game has its own).
    bool NativeStickShaping = false,
    // The mute button mutes the microphone and lights up, as on a PS5.
    bool MuteButtonMic = true,
    // The pad's own microphone for games, over Bluetooth.
    bool PadMicrophone = true,
    // Headphones in the pad's jack get the sound instead of the pad's speaker.
    bool HeadphoneAuto = true,
    int HeadphoneVolume = 70,
    // Compatibility mode, AdaptiveTriggerMode 3 (custom): each trigger's own resistance zone, in tenths of
    // its travel (start and end 0-9) and force 1-8. Native mode leaves the triggers to the game.
    int L2ResistStart = 2, int L2ResistEnd = 9, int L2ResistForce = 6,
    int R2ResistStart = 1, int R2ResistEnd = 9, int R2ResistForce = 2,
    // 1.7 haptics: 0 classic (two fixed sines), 1 rich (attack clicks, pitch follows strength, texture).
    int HapticStyle = 1,
    // Base frequencies of the two rumble lanes, tuned per controller with the sweep test.
    int HapticLowHz = 60, int HapticHighHz = 170,
    // The game's own bass adds texture while the game commands vibration (process loopback); 0-300 %.
    bool GameAudioHaptics = false, int GameAudioGain = 100,
    // What games see in compatibility mode: 0 Xbox 360, 1 DualShock 4.
    int VirtualPadType = 0,
    // Cemuhook/DSU motion server for emulators (Cemu, Yuzu forks, Dolphin…), on 127.0.0.1.
    bool DsuServer = false, int DsuPort = 26760,
    // "" follows Windows (Persian when Windows is Persian, otherwise English), "fa" or "en".
    string Language = "", StudioPatch? Studio = null, double CurvePower = 0,
    int Theme = 0, bool ReduceMotion = false, bool SyncLight = false, bool Tray = false,
    bool ModelView = false, string Accent = "", bool MultiPad = false, bool MemorySaver = true,
    // Smart haptics: effects made from what happens in the game. The switch, what else it may look at, and a
    // delay for wireless headphones are this PC's; the profile itself belongs to the controller profile.
    bool SmartHaptics = false, SmartProfile? Smart = null, bool SmartScreen = false,
    bool SmartTelemetry = false, int SmartTelemetryPort = 5657, int SmartDelayMs = 0,
    // The three-dimensional view: 0 automatic, 1 low power, 2 high quality; at most 30 or 60 pictures a second, 0 as it suits.
    int ModelQuality = 0, int ModelRate = 0,
    // Only the pages and sections most people need are shown. Hides, and changes nothing.
    bool SimpleView = false);
