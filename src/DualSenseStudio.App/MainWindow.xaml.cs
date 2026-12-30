using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Interop;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;

namespace DualSenseStudio.App;

public partial class MainWindow : Window
{
    private PadState _pad = new();
    private PadState? _lastDrawn;
    private readonly HashSet<Key> _pressed = [];
    private readonly SettingsStore _settings = new();
    private readonly InputProcessor _processor = new();
    private ControllerEngine? _engine;
    private Window? _previewWindow;
    private Controls.ControllerPreview? _largePreview;
    private readonly DispatcherTimer _frameTimer;
    private readonly DispatcherTimer _saveTimer;
    // These three carry words and small signs, so they follow the theme.
    private Brush ActiveControlBrush => (Brush)FindResource("P_53E6B6");
    private static readonly Brush InactiveControlBrush = Frozen(29, 42, 62);
    private static readonly Brush FaceOffBrush = Frozen(244, 246, 251);
    private static readonly Brush RingOffBrush = Frozen(42, 53, 77);
    private static readonly Brush GuideOnBrush = Frozen(255, 213, 74);
    private static readonly Brush GuideOffBrush = Frozen(43, 57, 79);
    private static readonly Brush L3OnBrush = Frozen(139, 124, 255);
    private Brush WarningBrush => (Brush)FindResource("P_FFB454");
    private Brush ErrorBrush => (Brush)FindResource("P_FF6B81");
    private DateTime _previewTestUntil;
    private bool _wasPreview;
    private bool _nativeHapticsPassthrough;
    private string _autoNativeGame = "";
    private readonly record struct HapticKey(AudioEndpointInfo? Endpoint, string? Bridge, string Game, bool FromAudio,
        bool Mono, string[]? Conflicts, bool Steam, string Error, string Transport, bool Native, bool Bluetooth);
    private HapticKey? _hapticSignature;
    /// <summary>What the HD status line was last drawn from; compared field by field, no text built first.</summary>
    private readonly record struct HdKey(string Transport, bool Ready, bool Streaming, string Error, long WriteErrors,
        bool Connected, bool Native, string PadTransport, bool HdRumble, bool On, int Rate,
        BridgeState Bridge, FeedbackSource Source, QueueDelay? QueueDelay, long Dropped, long Underruns, bool Paused, bool Hidden, bool PadOutput, string BridgeDetail);
    private HdKey? _hdKey;
    private GyroState? _lastGyro;
    private ProfileSlot?[] _profiles = new ProfileSlot?[ProfileSlot.Count];
    private int _activeProfile;
    private bool? _actualNative;
    private bool EffectiveNative => _actualNative ?? _nativeHapticsPassthrough;
    private bool _effectsPaused;
    private bool _uiReady;
    private string _updateSource = "";
    private volatile bool _gamesDirty = true;
    private string _shownTrialRequest = "";
    private readonly List<ComboBox> _gameBoxes = [];
    private bool _refreshingDevices;
    private string _deviceSignature = "";
    private string _lastActiveSignature = "";
    private EngineStatus? _lastStatus;
    private DateTime _noticeUntil;
    private DateTime _calibrationUntil;
    private double _calibrationPeak;
    private int _calibrationSamples;
    private uint _calibrationDevice;
    private static Brush Frozen(byte r, byte g, byte b) { var brush = new SolidColorBrush(Color.FromRgb(r, g, b)); brush.Freeze(); return brush; }

    private static readonly int[] HzChoices = HapticPatterns.SweepSteps.Append(170).Distinct().Order().ToArray();

    public MainWindow() : this(null) { }

    internal MainWindow(AppSettings? initial)
    {
        var saved = initial ?? _settings.Load();
        Loc.Init(saved.Language);
        InitializeComponent();
        if (Loc.English) FlowDirection = FlowDirection.LeftToRight;
        ProductVersion.Text = $"{UpdateService.Version}";
        UiLocalizer.Attach(this);
        SizeChanged += (_, _) => UpdateRail();
        UpdateRail();
        foreach (var box in new[] { LowHzBox, HighHzBox }) box.ItemsSource = HzChoices.Select(hz => $"{hz} Hz").ToArray();
        ControllerView.DetailChanged += detail =>
        {
            PreviewDetailText.Text = detail;
            PreviewDetailText.Visibility = detail.StartsWith("برای دیدن") ? Visibility.Collapsed : Visibility.Visible;
        };
        foreach (var box in new[] { LeftBackBox, RightBackBox }) box.ItemsSource = EdgeButtons.TargetNames.Select(Loc.T).ToArray();
        InitWorkspace();
        var config = saved;
        LoadControls(config);
        _historyState = CaptureSettings();
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveSettings(); };
        _frameTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
        _frameTimer.Tick += Tick;
        SourceInitialized += (_, _) =>
        {
            var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            if (source != null) HookMaximizeWorkArea(source);
        };
        Loaded += (_, _) =>
        {
            if (initial != null || _engine != null) return;
            EnsureVisibleOnScreen();
            _engine = new(CaptureSettings());
            _engine.Games.Changed += () => _gamesDirty = true;
            _frameTimer.Start();
            if (saved.MemorySaver) _ = SettleAfterStartupAsync();
            PrerequisitePanel.IsVisibleChanged += (_, _) =>
            {
                if (PrerequisitePanel.IsVisible && PrerequisitePanel.Children.Count == 0) RefreshPrerequisites();
            };
            if (PrerequisitePanel.IsVisible) RefreshPrerequisites();
            ApplyTheme();
            if (App.FirstRun) Welcome_Click(this, new());
            UpdateStatusText.Text = $"نسخهٔ {UpdateService.Version}";
            if (CheckUpdatesToggle.IsChecked == true) _ = CheckUpdatesAsync();
        };
        Deactivated += (_, _) => { _pressed.Clear(); _engine?.SetKeyboard(new()); _lastDrawn = null; };
        _uiReady = true;
        DescribeMenu();
        ApplyTheme();
        RefreshSettingLabels();
        ShowSmart(new(config.SmartHaptics ? SmartState.NoPad : SmartState.Off));
        UpdateConnectionUi(new(Native: _nativeHapticsPassthrough, OutputKind: (VirtualPadKind)Math.Clamp(config.VirtualPadType,0,1)));
        Log("DualSense Studio آماده است؛ دسته را با USB یا Bluetooth وصل کنید.");
        if (_settings.LoadNote.Length > 0) Log(_settings.LoadNote);
    }

    // Once after startup, outside any active input session. Never trim on a timer or cap the game.
    private async Task SettleAfterStartupAsync()
    {
        await Task.Delay(2200);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (!IsLoaded || _engine?.Frame is not { } frame || !MemoryBudget.CanSettle(frame) ||
            _recording || IsMouseCaptureWithin || _wasPreview) return;
        MemoryBudget.ReleaseStartupData();
    }

    /// <summary>Puts settings on screen without echoing each control change back to the engine.</summary>
    private void LoadControls(AppSettings config)
    {
        var ready = _uiReady;
        _uiReady = false;
        MultiToggle.IsChecked = config.MultiPad;
        LoadPatch(config.Studio ?? new());
        RumbleSlider.Value = config.RumblePercent;
        WeightSlider.Value = config.ResponseWeight;
        ProfileBox.SelectedIndex = Math.Clamp(config.ProfileIndex, 0, 3);
        LoadWorkspace(config);
        SoundBox.SelectedIndex = Math.Clamp(config.SoundIndex, 0, 2);
        DeadzoneSlider.Value = config.Deadzone * 100;
        SensitivitySlider.Value = config.Sensitivity * 100;
        TriggerThresholdSlider.Value = config.TriggerThreshold * 100;
        InvertLeftYToggle.IsChecked = config.InvertLeftY;
        InvertRightYToggle.IsChecked = config.InvertRightY;
        SwapSticksToggle.IsChecked = config.SwapSticks;
        SwapTriggersToggle.IsChecked = config.SwapTriggers;
        MuteRumbleToggle.IsChecked = config.MuteGameRumble;
        TouchpadToggle.IsChecked = config.TouchpadAsBack;
        KeyboardToggle.IsChecked = config.KeyboardEnabled;
        LowRumbleSlider.Value = config.LowRumblePercent;
        HighRumbleSlider.Value = config.HighRumblePercent;
        RumbleTextureBox.SelectedIndex = Math.Clamp(config.RumbleTexture, 0, 2);
        AdaptiveTriggerBox.SelectedIndex = Math.Clamp(config.AdaptiveTriggerMode, 0, 5);
        HapticStyleBox.SelectedIndex = Math.Clamp(config.HapticStyle, 0, 1);
        LowHzBox.SelectedIndex = NearestHz(config.HapticLowHz);
        HighHzBox.SelectedIndex = NearestHz(config.HapticHighHz);
        GameAudioToggle.IsChecked = config.GameAudioHaptics;
        GameAudioSlider.Value = Math.Clamp(config.GameAudioGain, 0, 300);
        VirtualPadBox.SelectedIndex = Math.Clamp(config.VirtualPadType, 0, 1);
        DsuToggle.IsChecked = config.DsuServer;
        _dsuPort = config.DsuPort;
        _language = config.Language;
        LanguageBox.SelectedIndex = config.Language switch { "fa" => 1, "en" => 2, _ => 0 };
        OfferRestart();
        L2ResistStartSlider.Value = config.L2ResistStart; L2ResistEndSlider.Value = config.L2ResistEnd; L2ResistForceSlider.Value = config.L2ResistForce;
        R2ResistStartSlider.Value = config.R2ResistStart; R2ResistEndSlider.Value = config.R2ResistEnd; R2ResistForceSlider.Value = config.R2ResistForce;
        LightbarBox.SelectedIndex = Math.Clamp(config.LightbarColor, 0, 4);
        PollingBox.SelectedIndex = config.PollingHz >= 400 ? 3 : config.PollingHz >= 200 ? 2 : config.PollingHz <= 70 ? 0 : 1;
        HdHapticsToggle.IsChecked = config.HdHaptics;
        BridgeToggle.IsChecked = config.BluetoothBridge;
        NativeHdRumbleToggle.IsChecked = config.NativeHdRumble;
        LearnGamesToggle.IsChecked = config.LearnGames;
        IdleOffBox.SelectedIndex = Math.Max(0, Array.IndexOf(IdleOffMinutes, config.IdleOffMinutes));
        LowBatteryToggle.IsChecked = config.LowBatteryWarning;
        NativeVibrationBox.SelectedIndex = Math.Clamp(config.NativeVibration, 0, 3);
        NativeTriggerBox.SelectedIndex = Math.Clamp(config.NativeTrigger, 0, 3);
        NativeShapingToggle.IsChecked = config.NativeStickShaping;
        MuteButtonToggle.IsChecked = config.MuteButtonMic;
        PadMicToggle.IsChecked = config.PadMicrophone;
        HeadphoneAutoToggle.IsChecked = config.HeadphoneAuto;
        HeadphoneVolumeSlider.Value = Math.Clamp(config.HeadphoneVolume, 0, 100);
        CheckUpdatesToggle.IsChecked = config.CheckForUpdates;
        _updateSource = config.UpdateSource;
        GyroToggle.IsChecked = config.GyroAim;
        GyroActivationBox.SelectedIndex = Math.Clamp(config.GyroActivation, 0, 2);
        GyroSensitivitySlider.Value = config.GyroSensitivity;
        GyroAntiDeadzoneSlider.Value = config.GyroAntiDeadzone;
        GyroInvertYToggle.IsChecked = config.GyroInvertY;
        AutoNativeToggle.IsChecked = config.AutoNativeForGames;
        ManageHapticToggle.IsChecked = config.ManageHapticLevels;
        HapticLevelSlider.Value = config.HapticLevel;
        SpeakerLevelSlider.Value = config.ControllerSpeakerLevel;
        ExtraGamesBox.Text = config.ExtraNativeGames;
        _nativeHapticsPassthrough = config.NativeHapticsPassthrough;
        NativeHapticsToggle.IsChecked = _nativeHapticsPassthrough;
        LeftBackBox.SelectedIndex = Math.Clamp(config.LeftBackButton, 0, EdgeButtons.TargetNames.Length - 1);
        RightBackBox.SelectedIndex = Math.Clamp(config.RightBackButton, 0, EdgeButtons.TargetNames.Length - 1);
        SmartSwitch.IsChecked = config.SmartHaptics;
        SmartScreenToggle.IsChecked = config.SmartScreen;
        SmartDataToggle.IsChecked = config.SmartTelemetry;
        SmartDelay.Value = Math.Clamp(config.SmartDelayMs, 0, 300);
        _smartPort = Math.Clamp(config.SmartTelemetryPort, 1024, 65535);
        LoadSmart(config.Smart ?? SmartProfile.Shooter);
        _profiles = new ProfileSlot?[ProfileSlot.Count];
        if (config.Profiles != null) Array.Copy(config.Profiles, _profiles, Math.Min(config.Profiles.Length, ProfileSlot.Count));
        _activeProfile = Math.Clamp(config.ActiveProfile, 0, ProfileSlot.Count - 1);
        ActiveProfileBox.SelectedIndex = _activeProfile;
        _uiReady = ready;
    }

    private AppSettings CaptureSettings()
    {
        var settings = new AppSettings(
        RumblePercent: (int)RumbleSlider.Value, ResponseWeight: (int)WeightSlider.Value,
        ProfileIndex: Math.Max(0, ProfileBox.SelectedIndex), SoundIndex: Math.Max(0, SoundBox.SelectedIndex),
        NativeHapticsPassthrough: NativeHapticsToggle.IsChecked == true, CompatibilityModeMigrationCompleted: true,
        Deadzone: DeadzoneSlider.Value / 100, Sensitivity: SensitivitySlider.Value / 100,
        InvertLeftY: InvertLeftYToggle.IsChecked == true, InvertRightY: InvertRightYToggle.IsChecked == true,
        SwapSticks: SwapSticksToggle.IsChecked == true, SwapTriggers: SwapTriggersToggle.IsChecked == true,
        PollingHz: PollingBox.SelectedIndex switch { 0 => 60, 2 => 240, 3 => 500, _ => 120 },
        MuteGameRumble: MuteRumbleToggle.IsChecked == true, TriggerThreshold: TriggerThresholdSlider.Value / 100,
        LowRumblePercent: (int)LowRumbleSlider.Value, HighRumblePercent: (int)HighRumbleSlider.Value,
        RumbleTexture: Math.Max(0, RumbleTextureBox.SelectedIndex), AdaptiveTriggerMode: Math.Max(0, AdaptiveTriggerBox.SelectedIndex),
        LightbarColor: Math.Max(0, LightbarBox.SelectedIndex), TouchpadAsBack: TouchpadToggle.IsChecked == true,
        KeyboardEnabled: KeyboardToggle.IsChecked == true, AutoNativeForGames: AutoNativeToggle.IsChecked == true,
        ExtraNativeGames: ExtraGamesBox.Text, ManageHapticLevels: ManageHapticToggle.IsChecked == true,
        HapticLevel: (int)HapticLevelSlider.Value, ControllerSpeakerLevel: (int)SpeakerLevelSlider.Value,
        HdHaptics: HdHapticsToggle.IsChecked == true, BluetoothBridge: BridgeToggle.IsChecked == true,
        GyroAim: GyroToggle.IsChecked == true, GyroActivation: Math.Max(0, GyroActivationBox.SelectedIndex),
        GyroSensitivity: (int)GyroSensitivitySlider.Value, GyroAntiDeadzone: (int)GyroAntiDeadzoneSlider.Value,
        GyroInvertY: GyroInvertYToggle.IsChecked == true,
        LeftBackButton: Math.Max(0, LeftBackBox.SelectedIndex), RightBackButton: Math.Max(0, RightBackBox.SelectedIndex),
        ActiveProfile: _activeProfile, NativeHdRumble: NativeHdRumbleToggle.IsChecked == true,
        LearnGames: LearnGamesToggle.IsChecked == true, UpdateSource: _updateSource,
        IdleOffMinutes: IdleOffMinutes[Math.Clamp(IdleOffBox.SelectedIndex, 0, IdleOffMinutes.Length - 1)], LowBatteryWarning: LowBatteryToggle.IsChecked == true,
        CheckForUpdates: CheckUpdatesToggle.IsChecked == true,
        NativeVibration: Math.Max(0, NativeVibrationBox.SelectedIndex), NativeTrigger: Math.Max(0, NativeTriggerBox.SelectedIndex),
        NativeStickShaping: NativeShapingToggle.IsChecked == true, MuteButtonMic: MuteButtonToggle.IsChecked == true,
        PadMicrophone: PadMicToggle.IsChecked == true, HeadphoneAuto: HeadphoneAutoToggle.IsChecked == true,
        HeadphoneVolume: (int)HeadphoneVolumeSlider.Value,
        L2ResistStart: (int)L2ResistStartSlider.Value, L2ResistEnd: (int)Math.Max(L2ResistEndSlider.Value, L2ResistStartSlider.Value), L2ResistForce: (int)L2ResistForceSlider.Value,
        R2ResistStart: (int)R2ResistStartSlider.Value, R2ResistEnd: (int)Math.Max(R2ResistEndSlider.Value, R2ResistStartSlider.Value), R2ResistForce: (int)R2ResistForceSlider.Value,
        HapticStyle: Math.Max(0, HapticStyleBox.SelectedIndex),
        HapticLowHz: HzChoices[Math.Clamp(LowHzBox.SelectedIndex, 0, HzChoices.Length - 1)],
        HapticHighHz: HzChoices[Math.Clamp(HighHzBox.SelectedIndex, 0, HzChoices.Length - 1)],
        GameAudioHaptics: GameAudioToggle.IsChecked == true, GameAudioGain: (int)GameAudioSlider.Value,
        VirtualPadType: Math.Max(0, VirtualPadBox.SelectedIndex), DsuServer: DsuToggle.IsChecked == true, DsuPort: _dsuPort,
        Theme: ThemeBox.SelectedIndex, Accent: _accent, SyncLight: LightSync.IsChecked == true, ModelView: Model.Visibility == Visibility.Visible,
        Tray: TrayToggle.IsChecked == true, ReduceMotion: ReduceToggle.IsChecked == true, CurvePower: _power,
        MemorySaver: MemoryToggle.IsChecked == true, MultiPad: MultiToggle.IsChecked == true, Studio: CapturePatch(), Language: _language,
        SmartHaptics: SmartSwitch.IsChecked == true, Smart: CaptureSmart(), SmartScreen: SmartScreenToggle.IsChecked == true,
        SmartTelemetry: SmartDataToggle.IsChecked == true, SmartTelemetryPort: _smartPort, SmartDelayMs: (int)SmartDelay.Value,
        ModelQuality: Math.Max(0, ModelQualityBox.SelectedIndex), ModelRate: ModelRateBox.SelectedIndex * 30, SimpleView: ViewSimple.IsChecked == true);
        // The active profile always mirrors the screen; the other three keep what was saved in them.
        var profiles = (ProfileSlot?[])_profiles.Clone();
        profiles[_activeProfile] = ProfileSlot.From(settings);
        return settings with { Profiles = profiles };
    }

    private void PushSettings()
    {
        if (!_uiReady) return;
        _nativeHapticsPassthrough = NativeHapticsToggle.IsChecked == true;
        if (KeyboardToggle.IsChecked != true || EffectiveNative) { _pressed.Clear(); _engine?.SetKeyboard(new()); }
        RefreshSettingLabels();
        var next = CaptureSettings();
        Remember(next);
        _engine?.Configure(next);
        if (_engine == null) return;
        if (LightSync.IsChecked == true) ApplyTheme();
        _saveTimer.Stop(); _saveTimer.Start();
        _lastStatus = null; _lastGyro = null; _shownSmart = null;
    }

    private void RefreshSettingLabels()
    {
        RumbleValue.Text = $"{RumbleSlider.Value:0}%";
        LowRumbleValue.Text = $"{LowRumbleSlider.Value:0}%";
        HighRumbleValue.Text = $"{HighRumbleSlider.Value:0}%";
        WeightValue.Text = $"{WeightSlider.Value:0}%";
        DeadzoneValue.Text = $"{DeadzoneSlider.Value:0}%";
        SensitivityValue.Text = $"{SensitivitySlider.Value:0}%";
        TriggerThresholdValue.Text = $"{TriggerThresholdSlider.Value:0}%";
        HapticLevelValue.Text = $"{HapticLevelSlider.Value:0}%";
        SpeakerLevelValue.Text = $"{SpeakerLevelSlider.Value:0}%";
        HapticLevelControls.IsEnabled = ManageHapticToggle.IsChecked == true;
        HeadphoneVolumeValue.Text = $"{HeadphoneVolumeSlider.Value:0}%";
        CustomTriggerPanel.Visibility = AdaptiveTriggerBox.SelectedIndex is 3 or 4 ? Visibility.Visible : Visibility.Collapsed;
        TriggerModeHint.Text = AdaptiveTriggerBox.SelectedIndex switch
        {
            4 => "R2 از «شروع» سفت می‌شود و در «پایان» با یک تق رها می‌شود، مثل ماشه (شروع ۲۰ تا ۷۰٪، پایان تا ۸۰٪). L2 ناحیهٔ مقاومت خودش را دارد.",
            5 => "تریگرها با لرزش بازی می‌لرزند: L2 با موتور سنگین و R2 با موتور سبک، به اندازهٔ «شدت بازخورد».",
            _ => "",
        };
        TriggerModeHint.Visibility = TriggerModeHint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        GameAudioValue.Text = $"{GameAudioSlider.Value:0}%";
        GameAudioSlider.IsEnabled = GameAudioToggle.IsChecked == true;
        foreach (var (start, end, force, startText, endText, forceText) in new[]
        {
            (L2ResistStartSlider, L2ResistEndSlider, L2ResistForceSlider, L2ResistStartValue, L2ResistEndValue, L2ResistForceValue),
            (R2ResistStartSlider, R2ResistEndSlider, R2ResistForceSlider, R2ResistStartValue, R2ResistEndValue, R2ResistForceValue),
        })
        {
            var plot = start == R2ResistStartSlider ? RightForce : LeftForce;
            var weapon = plot == RightForce && AdaptiveTriggerBox.SelectedIndex == 4;
            var zone = new TriggerZone((int)start.Value, (int)end.Value, (int)force.Value).Normalized(weapon);
            plot.Set(zone, weapon);
            startText.Text = $"{zone.Start * 10}%";
            endText.Text = $"{(zone.End + (weapon ? 0 : 1)) * 10}%";
            forceText.Text = $"{zone.Force} / 8";
        }
        HeadphoneVolumeSlider.IsEnabled = HeadphoneAutoToggle.IsChecked == true;
        GyroSensitivityValue.Text = $"{GyroSensitivitySlider.Value:0}%";
        GyroAntiDeadzoneValue.Text = $"{GyroAntiDeadzoneSlider.Value:0}%";
        GyroControls.IsEnabled = GyroToggle.IsChecked == true;
        PollingBadge.Text = $"{CaptureSettings().PollingHz} Hz هدف";
        ProfileHint.Text = ProfileBox.SelectedIndex switch
        {
            1 => "پاسخ سریع · ددزون دایره‌ای · مناسب نشانه‌گیری",
            2 => "پاسخ تدریجی · کنترل نرم حرکت و فرمان",
            3 => "پاسخ تند · مناسب ورودی‌های سریع",
            _ => "پاسخ خطی · حفظ جهت حرکت استیک",
        };
        RefreshMode();
    }

    private void RefreshMode()
    {
        NativeModeHint.Show(_nativeHapticsPassthrough && !EffectiveNative
            ? "این بازی از حالت سازگاری استفاده می‌کند."
            : _nativeHapticsPassthrough
            ? "کنترل در اختیار بازی است: با USB مستقیم، و با بلوتوث از راه DualSense مجازی (اگر روشن باشد). روی بلوتوث، دکمه‌های پشتی، معکوس‌ها و پروفایل‌ها همچنان اعمال می‌شوند؛ لرزش و تریگر برنامه غیرفعال‌اند."
            : _autoNativeGame.Length > 0
            ? $"{_autoNativeGame} شناسایی شد؛ دسته تا بسته شدن بازی در اختیار خود بازی است (هپتیک و تریگر تطبیقی بومی)."
            : "لرزش بازی‌های XInput به DualSense منتقل می‌شود. بازی‌های دارای پشتیبانی DualSense خودکار دسته را مستقیم می‌گیرند.");
        // Profiles, back buttons and stick options also reach a game in native mode (through the bridge).
        var own = !EffectiveNative && !_effectsPaused;
        // In native mode the bridge turns plain rumble into haptics, and that follows grain, pitch and motor strength too.
        var shaped = own || EffectiveNative && !_effectsPaused && BridgeToggle.IsChecked == true && NativeHdRumbleToggle.IsChecked == true;
        // The haptic test works in both modes; the rest of the page only shapes compatibility mode's haptics.
        foreach (UIElement control in HdControls.Children)
            control.IsEnabled = control == HdTestButton || (control == HapticStyleBox || control == PitchSettings ? shaped : own);
        SweepRow.IsEnabled = own; // the sweep itself needs compatibility mode's output
        foreach (UIElement control in FeedbackControls.Children) control.IsEnabled = control == MotorSettings ? shaped : own;
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (_engine == null) return;
        _engine.PreviewWanted = !_unseen;
        var frame = _engine.Frame;
        _pad = frame.Pad;
        if (_calibrationUntil != default) SampleCalibration(frame);
        while (_engine.TryReadMessage(out var message)) { if (message != null) Log(message); }
        while (_engine.TryReadProfileRequest(out var profile)) SwitchProfile(profile, true);
        while (_engine.TryReadBatteryNotice(out var percent))
            TrayNotice.Show(this, Loc.T("باتری DualSense کم است"), Loc.T($"{percent}٪ مانده؛ دسته را به شارژ بزنید."));
        while (_engine.TryReadNotice(out var notice)) TrayNotice.Show(this, Loc.T(notice.Title), Loc.T(notice.Text));
        if (!ReferenceEquals(_lastStatus, frame.Status))
        {
            _lastStatus = frame.Status;
            UpdateConnectionUi(frame.Status);
        }
        UpdateTools(frame);
        UpdateStudio(frame);
        if (Unseen()) return;
        // A trial request that ends without a verdict (the virtual pad never came up) changes no game entry.
        if (_engine != null && _engine.TrialRequest != _shownTrialRequest) _gamesDirty = true;
        if (_gamesDirty && GamesPanel.IsVisible && !_gameBoxes.Any(b => b.IsDropDownOpen)) { _gamesDirty = false; RefreshGames(); }
        UpdateHaptics(frame.Haptics, frame.Status, frame.Audio, frame.BridgePeaks);
        UpdateHd(frame.Audio, frame.Status, frame.Haptics?.Endpoint?.HasHapticChannels == true);
        var sweep = frame.Audio?.SweepHz ?? 0;
        SweepText.Text = sweep > 0 ? $"{sweep} Hz" : "—";
        UpdateGyro(frame.Gyro);
        UpdateSmart();
        UpdateCharts(frame);
        if (ModelInfo.IsVisible && Environment.TickCount64 - _modelInfoAt >= 1000) ShowModelInfo();
        var preview = DateTime.UtcNow < _previewTestUntil;
        if (_lastDrawn != _pad || preview || _wasPreview)
        {
            // Numbers that change thirty times a second cannot be read; half of that is enough, and the last one always shows.
            var words = !(_wroteNumbers = !_wroteNumbers);
            UpdateVisuals(words); _lastDrawn = words ? _pad : null; _wasPreview = preview;
        }
    }

    // Minimized, in the tray, or behind a game or another window: nothing is drawn then, by anyone.
    private bool Unseen()
    {
        var now = Environment.TickCount64;
        var hidden = WindowState == WindowState.Minimized || !IsVisible;
        if (now - _lookedAt >= 300 || hidden != _hidden)
        {
            (_lookedAt, _hidden) = (now, hidden);
            Model.Paused = Tilt.Paused = _unseen = hidden || Away(this);
            if (_previewWindow is { } large)
            {
                var away = Away(large);
                if (_largeModel != null) _largeModel.Paused = away;
                _unseen &= away;
            }
        }
        return _unseen;
        static bool Away(Window window) => window.WindowState == WindowState.Minimized || !window.IsActive && OnScreen.Covered(new WindowInteropHelper(window).Handle);
    }
    private long _lookedAt;
    private bool _unseen, _hidden;

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.IsRepeat) return;
        if (SearchLayer.IsVisible && e.Key == Key.Escape) { SearchLayer.Visibility = Visibility.Collapsed; e.Handled = true; return; }
        if (Keyboard.Modifiers == ModifierKeys.Control && Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase)
        {
            if (e.Key == Key.F) { Search_Click(this, e); e.Handled = true; return; }
            if (e.Key == Key.Z) { Undo_Click(this, e); e.Handled = true; return; }
            if (e.Key == Key.Y) { Redo_Click(this, e); e.Handled = true; return; }
        }
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && e.Key == Key.R)
        { RumbleChannel(true, true); e.Handled = true; return; }
        if (e.Key == Key.Escape) { StopEffects_Click(sender, e); e.Handled = true; return; }
        if (KeyboardToggle.IsChecked != true || EffectiveNative || Keyboard.Modifiers != ModifierKeys.None) return;
        if (Keyboard.FocusedElement is System.Windows.Controls.Primitives.RangeBase or System.Windows.Controls.Primitives.TextBoxBase or ComboBox) return;
        if (_pressed.Add(e.Key)) SendKeyboard();
    }
    private void Window_KeyUp(object sender, KeyEventArgs e) { if (_pressed.Remove(e.Key)) SendKeyboard(); }
    private void SendKeyboard() => _engine?.SetKeyboard(new()
    {
        LeftX = (_pressed.Contains(Key.D) ? 1 : 0) - (_pressed.Contains(Key.A) ? 1 : 0),
        LeftY = (_pressed.Contains(Key.W) ? 1 : 0) - (_pressed.Contains(Key.S) ? 1 : 0),
        A = _pressed.Contains(Key.J), B = _pressed.Contains(Key.K), X = _pressed.Contains(Key.U), Y = _pressed.Contains(Key.I),
        LeftShoulder = _pressed.Contains(Key.Q), RightShoulder = _pressed.Contains(Key.E),
        LeftTrigger = _pressed.Contains(Key.D1) ? 1 : 0, RightTrigger = _pressed.Contains(Key.D3) ? 1 : 0,
        Back = _pressed.Contains(Key.Back), Start = _pressed.Contains(Key.Enter),
        LeftThumb = _pressed.Contains(Key.Z), RightThumb = _pressed.Contains(Key.C), Guide = _pressed.Contains(Key.G),
        Up = _pressed.Contains(Key.Up), Down = _pressed.Contains(Key.Down), Left = _pressed.Contains(Key.Left), Right = _pressed.Contains(Key.Right)
    });

    private void SwitchProfile(int profile, bool fromController)
    {
        profile = Math.Clamp(profile, 0, ProfileSlot.Count - 1);
        if (!_uiReady || profile == _activeProfile) return;
        var current = CaptureSettings();
        var profiles = current.Profiles!;
        var created = profiles[profile] == null;
        // An empty profile starts as a copy of the one in use, so switching never loses a setup.
        var target = profiles[profile] ?? ProfileSlot.From(current);
        profiles[profile] = target;
        LoadControls(target.ApplyTo(current) with { ActiveProfile = profile, Profiles = profiles });
        PushSettings();
        Notice($"پروفایل {profile + 1} فعال شد{(fromController ? " (از روی دسته)" : "")}{(created ? "؛ تنظیمات فعلی در آن کپی شد" : "")}.");
    }

    private void ActiveProfileBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ActiveProfileBox.SelectedIndex >= 0) SwitchProfile(ActiveProfileBox.SelectedIndex, false);
    }

    private void ExtraGames_Changed(object sender, TextChangedEventArgs e) => PushSettings();
    private void RumbleChannel(bool left, bool right) => _engine?.TestRumble(left, right);
    private Controls.TiltView? _largeModel;
    private void ExpandPreview_Click(object sender, RoutedEventArgs e)
    {
        if (_previewWindow != null) { _previewWindow.Activate(); return; }
        var panel = BuildLargePreview();
        _previewWindow = new Window { Title = Loc.T("DualSense · نمای بزرگ زنده"), FlowDirection = FlowDirection, Owner = this,
            Width = Math.Min(1050, SystemParameters.WorkArea.Width - 24), Height = Math.Min(780, SystemParameters.WorkArea.Height - 24),
            MinWidth = 540, MinHeight = 400, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = panel.Background, Content = panel };
        _previewWindow.Closed += (_, _) => { _previewWindow = null; _largePreview = null; _largeModel = null; };
        _previewWindow.Show();
    }
    private DockPanel BuildLargePreview()
    {
        bool model = Model.Visibility == Visibility.Visible;
        var detail = new TextBlock { Text = model ? Model.ToolTip?.ToString() : Loc.T("روی دکمه‌ها کلیک کنید؛ نمایش زنده ادامه دارد."), FontSize = 15,
            Foreground = Brushes.LightSteelBlue, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(12), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        var panel = new DockPanel { Background = new LinearGradientBrush(Color.FromRgb(16, 26, 48), Color.FromRgb(9, 13, 26), 60) };
        DockPanel.SetDock(detail, Dock.Bottom); panel.Children.Add(detail);
        if (model)
        {
            _largeModel = new Controls.TiltView { FlowDirection = FlowDirection.LeftToRight, Backdrop = true, Animate = Motion };
            _largeModel.Loaded += (view,_) => ((Controls.TiltView)view).Focus();
            _largeModel.Display(_pad);
            _largeModel.SetLight(Model.LightColor);
            _largeModel.SetMuted(_lastStatus?.MicMuted == true);
            panel.Children.Add(_largeModel);
        }
        else
        {
            _largePreview = new Controls.ControllerPreview { Large = true, FlowDirection = FlowDirection.LeftToRight };
            _largePreview.SetState(_pad);
            _largePreview.DetailChanged += text => detail.Text = Loc.T(text);
            panel.Children.Add(new Viewbox { Child = _largePreview, Stretch = Stretch.Uniform, Margin = new Thickness(12) });
        }
        return panel;
    }
    private void TestRumble_Click(object sender, RoutedEventArgs e) => RumbleChannel(true, true);
    private void HdTest_Click(object sender, RoutedEventArgs e)
    {
        if (_engine == null) return;
        if (_effectsPaused) { Notice(ControllerEngine.PausedNote); return; }
        if (!_engine.Frame.Status.Native) { _engine.TestHdHaptics(); return; }
        var problem = _engine.TestNativeHaptics();
        Notice(problem.Length > 0 ? problem : "تست هپتیک بومی: جاروب چپ به راست و دو ضربان، از همان مسیری که بازی‌ها استفاده می‌کنند.");
    }
    private void Sweep_Click(object sender, RoutedEventArgs e) => _engine?.TestSweep();
    private int _dsuPort = DsuServer.DefaultPort;
    private string _language = "";
    private static int NearestHz(int hz) => Array.IndexOf(HzChoices, HzChoices.MinBy(c => Math.Abs(c - hz)));
    private void Language_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_uiReady) return;
        _language = LanguageBox.SelectedIndex switch { 1 => "fa", 2 => "en", _ => "" };
        PushSettings();
        if (!OfferRestart()) return;
        Notice("تغییر زبان پس از اجرای دوبارهٔ برنامه کامل اعمال می‌شود.");
        // Once it has a place: into view, and clear of the edge that fades.
        Dispatcher.BeginInvoke(() => LanguageRestartButton.BringIntoView(new Rect(0, 0, 1, LanguageRestartButton.ActualHeight + 48)), DispatcherPriority.Loaded);
    }
    /// <summary>The button is there only while the chosen language is not the one on the screen.</summary>
    private bool OfferRestart()
    {
        var other = Loc.MeansEnglish(_language) != Loc.English;
        LanguageRestartButton.Visibility = other ? Visibility.Visible : Visibility.Collapsed;
        return other;
    }
    private void LanguageRestart_Click(object sender, RoutedEventArgs e)
    {
        // An update that waits for the app to close starts it again itself, so there is one start and not two.
        if (_updates.ReadyVersion != null) { ApplyUpdate_Click(sender, e); return; }
        App.StartAgain = true;
        // Closing saves the settings and releases the controller as usual.
        Close();
    }
    private void OpenLogs_Click(object sender, RoutedEventArgs e)
    {
        System.IO.Directory.CreateDirectory(AppLog.Folder);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppLog.Folder) { UseShellExecute = true });
    }
    private void GyroCalibrate_Click(object sender, RoutedEventArgs e) => _engine?.CalibrateGyro();
    private void RumbleLeft_Click(object sender, RoutedEventArgs e) => RumbleChannel(true, false);
    private void RumbleRight_Click(object sender, RoutedEventArgs e) => RumbleChannel(false, true);
    private void NativeHapticsToggle_Changed(object sender, RoutedEventArgs e) { _calibrationUntil = default; PushSettings(); }
    private void OptionsToggle_Changed(object sender, RoutedEventArgs e) => PushSettings();
    private void SettingSelection_Changed(object sender, SelectionChangedEventArgs e) => PushSettings();
    private void SettingValue_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => PushSettings();
    private void RumbleSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => PushSettings();
    private void WeightSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => PushSettings();
    private void DeadzoneSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => PushSettings();
    private void SensitivitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => PushSettings();
    private void PollingBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => PushSettings();
    private void ProfileBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_uiReady) return;
        _processor.Deadzone = DeadzoneSlider.Value / 100;
        _uiReady = false;
        SetPower(0);
        _processor.ApplyProfile(ProfileBox.SelectedIndex);
        _uiReady = false;
        SensitivitySlider.Value = _processor.Sensitivity * 100;
        DeadzoneSlider.Value = _processor.Deadzone * 100;
        _uiReady = true; PushSettings();
    }
    private void DeviceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_uiReady && !_refreshingDevices && DeviceBox.SelectedItem is DeviceChoice device) _engine?.SelectDevice(device.Id);
    }
    private void Reconnect_Click(object sender, RoutedEventArgs e) => _engine?.Reconnect();
    private void VirtualToggle_Click(object sender, RoutedEventArgs e) => _engine?.ToggleVirtual();
    private void StopEffects_Click(object sender, RoutedEventArgs e)
    {
        EndRecording();
        _effectsPaused = true;
        ResumeButton.Visibility = Visibility.Visible;
        _engine?.StopEffects();
        RefreshMode();
        Notice("افکت‌های برنامه متوقف شدند. تنظیمات پروفایل حفظ شد.");
    }

    private void Resume_Click(object sender, RoutedEventArgs e)
    {
        _effectsPaused = false;
        ResumeButton.Visibility = Visibility.Collapsed;
        _engine?.ResumeEffects();
        RefreshMode();
        _noticeUntil = default;
        _lastStatus = null;
    }
    private void ResetAccuracy_Click(object sender, RoutedEventArgs e)
    {
        _calibrationUntil = default;
        _uiReady = false;
        SetPower(0);
        ProfileBox.SelectedIndex = 0; DeadzoneSlider.Value = 12; SensitivitySlider.Value = 100;
        TriggerThresholdSlider.Value = 5;
        InvertLeftYToggle.IsChecked = InvertRightYToggle.IsChecked = SwapSticksToggle.IsChecked = SwapTriggersToggle.IsChecked = false;
        _uiReady = true; PushSettings();
        Notice("تنظیمات دقت بازنشانی شد.");
    }
    private void Calibrate_Click(object sender, RoutedEventArgs e)
    {
        if (_engine?.Frame.Status.Connected != true) return;
        _calibrationPeak = 0; _calibrationSamples = 0;
        _calibrationDevice = _engine.Frame.Status.SelectedId;
        _calibrationUntil = DateTime.UtcNow.AddSeconds(3);
        CalibrateButton.IsEnabled = false;
        Notice("استیک‌ها را رها کنید؛ ۳ ثانیه در حال اندازه‌گیری ددزون…");
    }
    private void SampleCalibration(EngineFrame frame)
    {
        if (!frame.Status.Connected || frame.Status.SelectedId != _calibrationDevice || EffectiveNative)
        { _calibrationUntil = default; Notice("اندازه‌گیری لغو شد؛ اتصال دسته تغییر کرد."); return; }
        var p = frame.Raw;
        _calibrationPeak = Math.Max(_calibrationPeak, Math.Max(Math.Sqrt(p.LeftX * p.LeftX + p.LeftY * p.LeftY), Math.Sqrt(p.RightX * p.RightX + p.RightY * p.RightY)));
        _calibrationSamples++;
        if (DateTime.UtcNow < _calibrationUntil) return;
        _calibrationUntil = default;
        if (_calibrationPeak > .25 || _calibrationSamples < 30) Notice("حرکت زیاد یا نمونه ناکافی؛ استیک‌ها را رها و دوباره امتحان کنید.");
        else
        {
            DeadzoneSlider.Value = Math.Clamp(Math.Ceiling((_calibrationPeak + .02) * 100), 2, 30);
            Notice($"ددزون بر اساس حرکت ناخواستهٔ استیک روی {DeadzoneSlider.Value:0}٪ تنظیم شد.");
        }
        _lastStatus = null;
    }
    private void Notice(string message) { StatusText.Show(message); _noticeUntil = DateTime.UtcNow.AddSeconds(6); Log(message); }
    private void Log(string message)
    {
        LogList.Items.Add($"[{DateTime.Now:HH:mm:ss}] {Loc.T(message)}");
        while (LogList.Items.Count > 120) LogList.Items.RemoveAt(0);
        if (LogList.IsVisible) LogList.ScrollIntoView(LogList.Items[^1]);
    }
    private void SaveSettings() { if (!_settings.Save(CaptureSettings())) Log("ذخیره تنظیمات انجام نشد؛ دسترسی پوشه را بررسی کنید."); }
    private void ClearLog_Click(object sender, RoutedEventArgs e) => LogList.Items.Clear();
    private void PreviewTest_Click(object sender, RoutedEventArgs e) => _previewTestUntil = DateTime.UtcNow.AddSeconds(2.5);
    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _uiReady = false; _frameTimer.Stop(); _saveTimer.Stop();
        _overlay?.Close();
        SaveSettings(); _engine?.Dispose();
        TrayNotice.Pin(this,false);
        TrayNotice.Hide(this);
        _updates.ApplyOnExit();
    }
    private void ToggleMaximize() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
}
