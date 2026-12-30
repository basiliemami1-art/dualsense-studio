using System.Collections.Concurrent;
using System.Diagnostics;
using DualSenseStudio.App.Models;

namespace DualSenseStudio.App.Services;

public readonly record struct TimingStats(double P50, double P95, double P99)
{
    public static TimingStats Measure(Span<double> values)
    {
        if (values.IsEmpty) return default;
        values.Sort();
        var n = values.Length;
        return new(values[(n*50-1)/100], values[(n*95-1)/100], values[(n*99-1)/100]);
    }
}

public sealed record DeviceChoice(uint Id, string Name)
{
    public override string ToString() => Name;
}
public sealed record EngineStatus(bool Connected = false, bool Native = false, bool VirtualConnected = false,
    bool ManualOff = false, string Device = "DualSense", string Battery = "—", string Transport = "—",
    bool Rumble = false, bool Led = false, long Reports = 0, double PollHz = 0, double ProcessingMs = 0,
    string Error = "", string Feedback = "لرزش: آماده", long FeedbackCount = 0, uint SelectedId = 0,
    DeviceChoice[]? Devices = null, bool Keyboard = false, int PlayerIndex = -1, string Game = "", bool AutoNative = false,
    bool HdRumble = false, BridgeStatus? Bridge = null, string GameNote = "", VirtualPadKind OutputKind = VirtualPadKind.Xbox360, string TuningKey = "", bool Second = false, TimingStats Timing = default, bool MicMuted = false, bool PadHidden = false)
{
    public bool BluetoothNative => Native && Bridge?.State == BridgeState.Running;
    public (float Left, float Right) Levels(HapticReport? monitor, ControllerAudioStatus? audio, (float, float) bridge)
    {
        if (BluetoothNative) return bridge;
        if (!Native && (Transport.StartsWith("Bluetooth", StringComparison.OrdinalIgnoreCase)
            || audio?.Transport.StartsWith("Bluetooth", StringComparison.OrdinalIgnoreCase) == true))
            return (audio?.PeakLeft ?? 0, audio?.PeakRight ?? 0);
        if (monitor?.Endpoint?.HasHapticChannels == true) return (monitor.PeakLeft, monitor.PeakRight);
        return Native ? default : (audio?.PeakLeft ?? 0, audio?.PeakRight ?? 0);
    }
    public string OutputName => Native ? "DualSense" : OutputKind == VirtualPadKind.DualShock4 ? "DualShock 4" : "Xbox 360";
}
public sealed record EngineFrame(PadState Pad, PadState Raw, EngineStatus Status, HapticReport? Haptics = null, ControllerAudioStatus? Audio = null,
    GyroState Gyro = GyroState.Off, System.Numerics.Vector3? Acceleration = null,
    (float Left, float Right) BridgePeaks = default);

public sealed partial class ControllerEngine : IDisposable
{
    private readonly SdlGamepadService _sdl = new();
    private readonly IVirtualPad _virtual;
    private readonly RumbleMixer _rumble = new();
    private readonly InputProcessor _processor = new();
    private readonly HapticMonitor _haptics = new();
    private readonly ControllerAudio _audio;
    private readonly Func<AudioEndpointInfo?> _sound;
    private readonly DualSenseBridge _bridge;
    private readonly GyroAim _gyroAim = new();
    private readonly EdgeButtons _edge = new();
    private readonly NativePadView _view;
    private readonly NativeHapticTest _nativeTest;
    private readonly SmartHaptics _smart;
    private TriggerFeelState? _feel;
    private volatile bool _previewWanted;
    private readonly Func<bool> _padHidden;
    private bool _hidden;
    private long _nextHiddenCheck;
    /// <summary>Whether someone can see the live preview. Only then is the pad watched in native mode.</summary>
    public bool PreviewWanted { set => _previewWanted = value; }
    private readonly ConcurrentQueue<int> _profileRequests = new();
    private readonly float[] _gyro = new float[3], _accel = new float[3];
    private GyroState _gyroState;
    private bool _gyroMissingReported;
    private readonly Func<ushort, ushort, uint, bool> _sdlRumble, _hdRumble;
    private readonly Action<ushort, ushort, uint, long> _hdTimed;
    // Compatibility mode extras (1.7): DSU motion server, and triggers that buzz with the game's rumble.
    private DsuServer? _dsu;
    private int _dsuPort;
    private bool _hasMotion, _hasAccel;
    private (int Left, int Right) _triggerVibe;
    private long _triggerVibeAt;
    private (bool, uint, bool IsBluetooth, string) _audioKey;
    private bool _hdRumbleActive;
    private readonly ConcurrentQueue<Action> _commands = new();
    private readonly ConcurrentQueue<string> _messages = new();
    private readonly Thread _thread;
    private AppSettings _requested = new();
    private AppSettings? _applied;
    private AppSettings? _lastRequested;
    private AppSettings _effective = new();
    // Per-game mode: the library, the foreground game, and what was decided for it.
    private readonly GameLibrary _library;
    private readonly GameTracker? _tracker;
    private readonly Func<GameTracker.Tracked> _tracked;
    private HashSet<string> _knownGames = HapticMonitor.Games("");
    private readonly GameWatch _watch;
    private GamePolicy.Decision _lastDecision;
    private string _lastDecisionGame = "";
    private long _nextPowerTick, _nextGameTick;
    private readonly ConcurrentQueue<(string Title, string Text)> _notices = new();
    /// <summary>Things the player should see while in a game, for the window to show as a Windows notification.</summary>
    public bool TryReadNotice(out (string Title, string Text) notice) => _notices.TryDequeue(out notice);
    // The mute button, as on a PS5: a tap mutes the microphone (the pad's and Windows' default) and lights up.
    private readonly MuteTap _muteTap = new();
    private bool _micMuted, _windowsMicMutedByUs;
    internal ControllerAudio StudioAudio => _audio;
    public GameLibrary Games => _library;
    public string TrialRequest => _watch.TrialRequest;
    /// <summary>The next time <paramref name="exe"/> is in front, it gets the pad as a DualSense for a 30 s trial.</summary>
    public void RequestTrial(string exe)
    {
        _watch.RequestTrial(exe);
        _messages.Enqueue($"آزمایش {exe}: وقتی بازی جلوی صفحه باشد و دسته با بلوتوث وصل است، دسته {GamePolicy.ProbeMs / 1000} ثانیه به‌صورت DualSense به بازی داده می‌شود. بازی‌ای که فقط دستهٔ Xbox را می‌شناسد در این مدت دسته ندارد؛ بعد دستهٔ مجازی برمی‌گردد.");
    }
    // Battery: when a player last touched the pad, and whether this discharge was already warned about.
    private readonly ConcurrentQueue<int> _batteryNotices = new();
    private PadState _activityRef = new(), _lastRaw = new();
    private long _lastActivity = Environment.TickCount64;
    private bool _lowWarned;
    private int _powerBusy;
    /// <summary>Low-battery warnings (percent) for the window to show as a Windows notification.</summary>
    public bool TryReadBatteryNotice(out int percent) => _batteryNotices.TryDequeue(out percent);
    /// <summary>Turns a Bluetooth DualSense off, like holding its PS button.</summary>
    public void PowerOffController() => _commands.Enqueue(() => PowerOff(""));
    private EngineFrame _frame = new(new(), new(), new());
    private volatile bool _stop;
    private bool _manualOff;
    private uint _effectDevice;
    private long _nextConnect;
    private bool _lastConnected;
    private int _acceptFeedback;
    private PadState _keyboard = new();
    private double _keyboardX, _keyboardY;
    public EngineFrame Frame => Volatile.Read(ref _frame);
    public bool TryReadMessage(out string? message) =>
        _messages.TryDequeue(out message) || _haptics.TryReadMessage(out message) || _audio.TryReadMessage(out message)
        || _bridge.TryReadMessage(out message);

    public ControllerEngine(AppSettings settings) : this(settings, new VirtualPadService(), new GameLibrary(background: true)) { }

    /// <summary>Tests pass a virtual pad that needs no driver, a library that is not the user's, a pad to watch and the game in front.</summary>
    internal ControllerEngine(AppSettings settings, IVirtualPad output, GameLibrary library, Func<IPadReports?>? watch = null,
        Func<string, IHapticStream>? play = null, Func<bool>? padHidden = null, Func<uint, SoundTap, IGameCapture>? listen = null,
        Func<GameTracker.Tracked>? game = null, BridgeHost? pc = null, Func<ControllerAudioTarget, ControllerAudio.Way>? way = null,
        Func<AudioEndpointInfo?>? sound = null)
    {
        _bridge = pc == null ? new() : new(pc);
        _audio = way == null ? new() : new(way);
        _sound = sound ?? (() => _haptics.Current.Endpoint);
        _smart = new(_messages.Enqueue, listen)
        {
            Recall = game => library.Get(game)?.Fit,
            Keep = (game, learned) => library.Update(game, g => g with { Fit = learned with { Care = g.Fit?.Care ?? 0 } }),
        };
        _padHidden = padHidden ?? (() => HidNative.DualSenseHidden(DualSenseBridge.VirtualPath));
        _nativeTest = new(play);
        _view = new(watch ?? (() => HidInput.OpenToWatch(DualSenseBridge.VirtualPath)));
        _requested = settings;
        _virtual = output;
        _library = library;
        _watch = new(library, _messages.Enqueue, (title, text) => _notices.Enqueue((title, text)), _profileRequests.Enqueue,
            () => DualSenseBridge.FindUsbIp() != null, pid => GameTracker.StartedBy(pid, "steam"));
        _sdlRumble = _sdl.Rumble;
        _hdRumble = (low, high, duration) => { _audio.SetRumble(low, high, duration); return true; };
        _hdTimed = (low, high, duration, at) => { _smart.Vibration(Math.Max(low, high) / 65535f, at); _audio.PushRumble(low, high, duration, at); };
        _virtual.RumbleFeedback += ReceiveFeedback;
        if (_library.LoadNote.Length > 0) _messages.Enqueue(_library.LoadNote);
        _bridge.HidHideAnswered = text => _notices.Enqueue(("HidHide", text));
        _library.SaveFailed += ReportUnsaved;
        _tracker = game == null ? new GameTracker(exe => Volatile.Read(ref _knownGames).Contains(exe) || _library.Contains(exe)) : null;
        _tracked = game ?? (() => _tracker!.Current);
        _thread = new Thread(Run) { IsBackground = true, Name = "DualSense input and feedback" };
        _thread.Start();
    }

    public void Configure(AppSettings settings) => Volatile.Write(ref _requested, settings);
    /// <summary>Profiles (0-3) asked for from the controller with Fn/mute + D-pad; the window applies them.</summary>
    public bool TryReadProfileRequest(out int profile) => _profileRequests.TryDequeue(out profile);
    public void SetKeyboard(PadState keyboard) => Volatile.Write(ref _keyboard, keyboard);
    private void ReceiveFeedback(byte low, byte high)
    {
        if (Volatile.Read(ref _acceptFeedback) != 0) _rumble.Receive(low, high);
    }
    public void Reconnect() => _commands.Enqueue(() =>
    {
        if (_applied?.NativeHapticsPassthrough == true) return;
        StopFeedback(); _virtual.Dispose(); _sdl.Dispose(); _sdl.Initialize();
        _effectDevice = 0; _manualOff = false; _nextConnect = 0;
        _messages.Enqueue("جست‌وجوی مجدد DualSense انجام شد.");
    });
    public void SelectDevice(uint id) => _commands.Enqueue(() =>
    {
        StopFeedback();
        _virtual.Update(new());
        if (_sdl.SelectDevice(id)) _messages.Enqueue($"دسته انتخاب شد: {_sdl.DeviceName}");
    });
    public void ToggleVirtual() => _commands.Enqueue(() =>
    {
        if (_applied?.NativeHapticsPassthrough == true) return;
        _manualOff = !_manualOff;
        if (_manualOff) { StopFeedback(); _virtual.Dispose(); }
        else _nextConnect = 0;
    });
    public void TestRumble(bool low, bool high) => _commands.Enqueue(() =>
    {
        if (_applied?.NativeHapticsPassthrough == true || !_sdl.IsConnected || !_sdl.SupportsRumble)
        { _messages.Enqueue("تست لرزش در دسترس نیست؛ DualSense را در حالت سازگاری وصل کنید."); return; }
        if (_applied?.MuteGameRumble == true) { _messages.Enqueue("برای تست، توقف لرزش را خاموش کنید."); return; }
        _rumble.Test(low, high, Environment.TickCount64);
        _messages.Enqueue("تست ۶۵۰ میلی‌ثانیه‌ای لرزش شروع شد.");
    });
    /// <summary>
    /// The same pattern in native mode, on the output games play their haptics on. Returns why it cannot be
    /// played, or "" when it was started.
    /// </summary>
    public string TestNativeHaptics() => TestNativeHaptics(_haptics.Current.Endpoint);
    internal const string PausedNote = "افکت‌ها متوقف‌اند؛ برای برگشتن لرزش و تریگرها «ادامهٔ افکت‌ها» را در بالای پنجره بزنید.";
    internal string TestNativeHaptics(AudioEndpointInfo? endpoint, ControllerAudio.Clip? clip = null)
    {
        var bridged = _bridge.Status.State == BridgeState.Running;
        var problem = NativeHapticTest.Problem(endpoint, bridged && Volatile.Read(ref _requested).NativeVibration == 3, _bridge.Status, Frame.Status.PadHidden);
        if (_paused) return PausedNote;
        if (problem.Length > 0) return problem;
        _bridge.ExpectTest(NativeHapticTest.LengthMs + 700 + (clip?.Length ?? 0) / 48);
        var before = _bridge.Status.HapticPackets;
        _nativeTest.Play(endpoint!.Id, why => _notices.Enqueue(("تست هپتیک انجام نشد", why)), () =>
        {
            if (!bridged) return;
            if (NativeHapticTest.Reached(() => _bridge.Status.HapticPackets, before)) _messages.Enqueue("تست هپتیک از راه بلوتوث به دسته فرستاده شد.");
            else _notices.Enqueue(("تست هپتیک به دسته نرسید", "الگوی تست پخش شد، ولی چیزی از راه بلوتوث به دسته فرستاده نشد. دسته را خاموش و دوباره روشن کنید و باز امتحان کنید."));
        }, clip);
        return "";
    }
    /// <summary>What smart haptics hears and plays right now, for the page.</summary>
    public SmartStatus Smart => _smart.Status() is var status && LeftOut(status.Game) ? status with { LeftOut = true } : status;
    private bool LeftOut(string game) => game.Length > 0 && _library.Get(game) is { NoSmart: true };
    internal RecoilClock Shots => _smart.Clock;
    /// <summary>What was learned about a game, and the player's own correction; empty when nothing is known.</summary>
    public SmartCalibration Fit(string game) => game.Length > 0 && _library.Get(game)?.Fit is { } fit ? fit.Safe() : new();
    /// <summary>Smart haptics starts over with this game, as if it had never been played.</summary>
    public void ForgetFit(string game)
    {
        _library.Update(game, g => g with { Fit = null });
        if (_smart.Status().Game == game) _smart.Forget();
    }
    /// <summary>
    /// Plays one effect as the profile has it, in either mode and whether smart haptics is on or not. Returns why
    /// it cannot be played, or "" when it was started.
    /// </summary>
    public string TrySmart(SmartEffect effect, SmartProfile profile)
    {
        var settings = Volatile.Read(ref _requested);
        if (_paused) return PausedNote;
        var native = Frame.Status.Native;
        if (!native && settings.MuteGameRumble) return "لرزش قطع است؛ برای امتحان، «توقف لرزش بازی و آزمایش» را خاموش کنید.";
        if (!native && !_audio.Ready) return Frame.Status.PadHidden ? NativeHapticTest.HiddenNote
            : !Frame.Status.Connected ? "دسته وصل نیست؛ آن را با بلوتوث یا کابل USB وصل کنید."
            : !settings.HdHaptics ? SmartNeedsHd : "هپتیک HD هنوز آماده نشده است؛ چند ثانیه صبر کنید و دوباره امتحان کنید.";
        var clip = SmartVoice.Sample(effect, profile.Safe());
        if (native) return TestNativeHaptics(_haptics.Current.Endpoint, clip);
        _audio.Replay(clip);
        return "";
    }
    internal const string SmartNeedsHd = "هپتیک هوشمند به «هپتیک HD» نیاز دارد؛ آن را در صفحهٔ هپتیک روشن کنید.";
    /// <summary>Plays the built-in haptic pattern straight on the controller's haptic lane.</summary>
    public void TestHdHaptics() => _commands.Enqueue(() =>
    {
        if (_paused || _applied?.MuteGameRumble == true) return;
        if (!_audio.Ready) { _messages.Enqueue("هپتیک HD آماده نیست؛ دسته را در حالت سازگاری وصل و «هپتیک HD» را روشن کنید."); return; }
        _audio.PlayTest(1);
        _messages.Enqueue("تست هپتیک HD: جاروب چپ به راست و دو ضربان.");
    });
    /// <summary>The frequency sweep (30-400 Hz) for finding where this controller's actuators feel strongest.</summary>
    public void TestSweep() => _commands.Enqueue(() =>
    {
        if (_paused || _applied?.MuteGameRumble == true) return;
        if (!_audio.Ready) { _messages.Enqueue("هپتیک HD آماده نیست؛ دسته را در حالت سازگاری وصل و «هپتیک HD» را روشن کنید."); return; }
        _audio.PlayTest(2);
        _messages.Enqueue("جاروب فرکانس: ۱۴ پله از ۳۰ تا ۴۰۰ هرتز، هر پله ۰٫۷ ثانیه. فرکانسی را که قوی‌تر حس می‌شود به خاطر بسپارید.");
    });
    public void CalibrateGyro() => _commands.Enqueue(() =>
    {
        if (_applied?.GyroAim != true || !_sdl.IsConnected || !_sdl.HasGyro)
        { _messages.Enqueue("برای کالیبراسیون، نشانه‌گیری ژیرو را روشن و DualSense را وصل کنید."); return; }
        _gyroAim.BeginCalibration();
        _messages.Enqueue("کالیبراسیون ژیرو: ۱٫۵ ثانیه دسته را ثابت روی میز نگه دارید…");
    });
    public void FixHidHide() => _bridge.FixHidHide();
    private volatile bool _paused;
    private bool _wasPaused;
    public void StopEffects()
    {
        _paused = true;
        _audio.Cancel();
        _nativeTest.Cancel();
        _commands.Enqueue(() =>
        {
            StopFeedback();
            if (_sdl.IsConnected) _sdl.SetAdaptiveTriggers(0);
            _triggerVibe = (0, 0);
            _feel = null;
            _effectDevice = 0;
        });
    }

    public void ResumeEffects() => _paused = false;

    private void StopFeedback()
    {
        Volatile.Write(ref _acceptFeedback, 0);
        _audio.Cancel();
        _rumble.Reset((low, high, duration) => _sdl.Rumble(low, high, duration));
    }

    private void ApplySettings(AppSettings settings)
    {
        var previous = _applied;
        _applied = settings;
        if (previous == null || previous.NativeHapticsPassthrough != settings.NativeHapticsPassthrough)
        {
            StopFeedback(); _virtual.Dispose(); _nativeTest.Cancel();
            _feel = null;
            // The virtual DualSense must be unplugged before SDL starts again, or SDL opens it as our
            // controller and everything sent to it would loop through the bridge back to the real pad.
            if (!settings.NativeHapticsPassthrough) _bridge.StopAndWait(3000);
            _sdl.SetPassthrough(settings.NativeHapticsPassthrough);
            if (!settings.NativeHapticsPassthrough) _sdl.Initialize();
            _effectDevice = 0; _nextConnect = 0;
            _messages.Enqueue(settings.NativeHapticsPassthrough
                ? "حالت بومی: دسته به بازی واگذار شد؛ هپتیک کامل به بازی سازگار و USB یا پل بلوتوث نیاز دارد."
                : "حالت سازگاری: ورودی DualSense و خروجی دستهٔ مجازی برای بازی‌ها.");
        }
        _processor.Deadzone = settings.Deadzone;
        _processor.Sensitivity = settings.Sensitivity;
        _processor.TriggerThreshold = settings.TriggerThreshold;
        _processor.InvertLeftY = settings.InvertLeftY; _processor.InvertRightY = settings.InvertRightY;
        _processor.SwapSticks = settings.SwapSticks; _processor.SwapTriggers = settings.SwapTriggers;
        _processor.ApplyProfile(settings.ProfileIndex, false);
        if (settings.CurvePower is >= .4 and <= 3) _processor.ResponseCurve = settings.CurvePower;
        _gyroAim.Sensitivity = Math.Clamp(settings.GyroSensitivity, 10, 400) / 100d;
        _gyroAim.AntiDeadzone = Math.Clamp(settings.GyroAntiDeadzone, 0, 40) / 100d;
        _gyroAim.InvertY = settings.GyroInvertY;
        UpdateDsu(settings);
        _sdl.SetMotionEnabled((settings.GyroAim || _dsu != null) && !settings.NativeHapticsPassthrough);
        _gyroMissingReported = false;
        var kind = (VirtualPadKind)Math.Clamp(settings.VirtualPadType, 0, 1);
        if (_virtual.Kind != kind)
        {
            StopFeedback();
            _virtual.Kind = kind; // unplugs the old pad; the loop plugs in the new kind
            _nextConnect = 0;
            if (previous != null) _messages.Enqueue(kind == VirtualPadKind.DualShock4 ? "بازی‌ها از این پس DualShock 4 مجازی می‌بینند." : "بازی‌ها از این پس Xbox 360 مجازی می‌بینند.");
        }
        _haptics.Configure(new(settings.ExtraNativeGames, settings.ManageHapticLevels, settings.HapticLevel, settings.ControllerSpeakerLevel));
        if (previous?.ExtraNativeGames != settings.ExtraNativeGames) Volatile.Write(ref _knownGames, HapticMonitor.Games(settings.ExtraNativeGames));
        if (settings.MuteGameRumble && previous?.MuteGameRumble != true) _audio.Cancel();
        _audio.Configure(new(settings.HdHaptics, (HapticStyle)Math.Clamp(settings.HapticStyle, 0, 1), settings.HapticLowHz, settings.HapticHighHz,
            settings.GameAudioHaptics, settings.GameAudioGain / 100f, settings.Studio?.Safe()));
        _smart.Configure(new(settings.SmartHaptics && !_paused, (settings.Smart ?? SmartProfile.Shooter).Safe(), settings.SmartScreen,
            settings.SmartTelemetry ? Math.Clamp(settings.SmartTelemetryPort, 1024, 65535) : 0, Math.Clamp(settings.SmartDelayMs, 0, 300)));
        // Native mode on Bluetooth: the game gets a virtual wired DualSense, the bridge carries its output.
        if (!settings.MuteButtonMic && _micMuted) SetMuted(false, settings, announce: false);
        _bridge.Configure(BridgeOptionsFor(settings));
        _bridge.SetEnabled(settings.NativeHapticsPassthrough && settings.BluetoothBridge);
        if (previous?.MuteButtonMic != settings.MuteButtonMic && _sdl.IsConnected) _sdl.SetMuteLight(_micMuted);
        if ((previous?.AdaptiveTriggerMode != settings.AdaptiveTriggerMode
             || settings.AdaptiveTriggerMode is 3 or 4 && TriggerZone.From(previous!) != TriggerZone.From(settings)) && _sdl.IsConnected && _feel == null)
            ApplyTriggers(settings);
        if (previous?.LightbarColor != settings.LightbarColor && _sdl.IsConnected)
            _sdl.SetLightbar(settings.LightbarColor);
        if (previous != null && previous.ActiveProfile != settings.ActiveProfile && _sdl.IsConnected)
            ShowProfile(settings.ActiveProfile, true);
    }

    // The DSU server runs while the option is on in compatibility mode; a port change restarts it.
    private void UpdateDsu(AppSettings s)
    {
        var want = s.DsuServer && !s.NativeHapticsPassthrough ? Math.Clamp(s.DsuPort, 1024, 65535) : 0;
        if (want == _dsuPort && (want == 0) == (_dsu == null)) return;
        _dsu?.Dispose(); _dsu = null; _dsuPort = 0;
        if (want == 0) return;
        try
        {
            _dsu = new DsuServer(want); _dsuPort = want;
            _messages.Enqueue($"سرور حرکت DSU روی 127.0.0.1:{want} فعال شد؛ در شبیه‌ساز (Cemu، Dolphin و…) همین نشانی را وارد کنید.");
        }
        catch (Exception ex) { AppLog.Error("DSU server", ex); _messages.Enqueue($"سرور DSU شروع نشد (درگاه {want}): {ex.Message}"); }
    }

    // Mode 5: both triggers buzz with the game's rumble, L2 with the heavy motor and R2 with the light one.
    // Sent only when the 0-8 level changes, at most every 40 ms (a stop goes out at once).
    private void UpdateTriggerRumble(AppSettings settings, long now)
    {
        var (low, high) = settings.MuteGameRumble ? ((byte)0, (byte)0) : _rumble.GameMotors;
        var scale = Math.Clamp(settings.RumblePercent, 0, 100) / 100d;
        var level = ((int)Math.Round(low / 255d * 8 * scale), (int)Math.Round(high / 255d * 8 * scale));
        if (level == _triggerVibe || (level != (0, 0) && now - _triggerVibeAt < 40)) return;
        _triggerVibe = level; _triggerVibeAt = now;
        _sdl.SetTriggerEffects(DualSenseEffects.TriggerVibration(level.Item1, level.Item2));
    }

    // Smart haptics works beside the game's own vibration, in compatibility mode only: a game that has the pad
    // as a DualSense makes haptics of its own. Its trigger feel replaces the player's setting while it is on.
    private void UpdateSmart(AppSettings settings, PadState pad, double pull, bool connected, long now)
    {
        var tracked = _tracked();
        var state = SmartStateFor(settings, _paused, connected, _audio.Ready, tracked,
            settings.SmartHaptics && tracked.Foreground && LeftOut(tracked.Exe));
        var playing = state is SmartState.Listening or SmartState.NoGame;
        if (state == SmartState.Listening) _smart.Care = _library.Get(tracked.Exe)?.Fit?.Safe().Care ?? 0;
        _smart.Update(state, playing ? (uint)tracked.Pid : 0, tracked.Exe, pad, now, pull);
        _audio.Smart = playing ? _smart.Voice : null;

        var feel = connected && state is not (SmartState.Off or SmartState.Paused or SmartState.Native or SmartState.Excluded) ? _smart.Triggers(settings.SwapTriggers) : null;
        if (feel == _feel) return;
        if (feel is { } wanted) _sdl.SetTriggerEffects(DualSenseEffects.Feel(wanted));
        else if (connected && !settings.NativeHapticsPassthrough) { ApplyTriggers(settings); _triggerVibe = (0, 0); }
        _feel = feel;
    }

    internal static SmartState SmartStateFor(AppSettings settings, bool paused, bool connected, bool audioReady, GameTracker.Tracked tracked, bool excluded) =>
        !settings.SmartHaptics ? SmartState.Off
        : paused || settings.MuteGameRumble ? SmartState.Paused
        : settings.NativeHapticsPassthrough ? SmartState.Native
        : !connected ? SmartState.NoPad
        // Any full-screen window counts as a game, a film as well: the player can rule one out.
        : excluded ? SmartState.Excluded
        : !settings.HdHaptics || !audioReady ? SmartState.NoHd
        : tracked is { Foreground: true, Pid: not 0 } ? SmartState.Listening : SmartState.NoGame;

    // Motion in DSU units: degrees per second and g. Axes are SDL's (X right, Y up, Z toward the player).
    private DsuFrame DsuFrameFor(PadState pad)
    {
        const float Deg = 180f / MathF.PI, G = 9.80665f;
        var (percent, charging) = _sdl.GetBattery();
        return new(pad with { }, _hasAccel ? _accel[0] / G : 0, _hasAccel ? _accel[1] / G : 0, _hasAccel ? _accel[2] / G : 0,
            _gyro[0] * Deg, _gyro[1] * Deg, _gyro[2] * Deg, _sdl.IsBluetooth, percent, charging);
    }

    // Plain rumble in native mode feels as the player set it for compatibility mode. Its overall strength is native
    // mode's own choice (NativeVibration), so the general strength, 65 % at first, does not weaken it as well.
    internal static RumbleFeel FeelFor(AppSettings s) => new((HapticStyle)Math.Clamp(s.HapticStyle, 0, 1), s.HapticLowHz, s.HapticHighHz,
        s.LowRumblePercent, s.HighRumblePercent, s.RumbleTexture);

    private BridgeOptions BridgeOptionsFor(AppSettings s) => new(s.NativeHdRumble, NativeMapping.From(s),
        Math.Clamp(s.NativeVibration, 0, 3), Math.Clamp(s.NativeTrigger, 0, 3), s.PadMicrophone, _micMuted, s.MuteButtonMic,
        s.HeadphoneAuto, s.HeadphoneVolume, s.Studio?.Safe(), FeelFor(s));

    // Mutes or unmutes, wherever the pad is: its light (SDL in compatibility mode, the bridge in native
    // mode), its own microphone stream, and Windows' default recording device. A microphone Windows
    // already had muted is left alone when unmuting.
    private void SetMuted(bool muted, AppSettings settings, bool announce)
    {
        _micMuted = muted;
        string windows;
        if (muted)
        {
            var was = HapticAudio.SetDefaultMicrophoneMute(true);
            _windowsMicMutedByUs = was == false;
            windows = was == null ? "میکروفون ویندوز پیدا نشد" : "میکروفون ویندوز هم قطع شد";
        }
        else
        {
            if (_windowsMicMutedByUs) HapticAudio.SetDefaultMicrophoneMute(false);
            _windowsMicMutedByUs = false;
            windows = "میکروفون ویندوز هم وصل شد";
        }
        _bridge.Configure(BridgeOptionsFor(settings));
        if (_sdl.IsConnected) _sdl.SetMuteLight(muted);
        if (announce) _messages.Enqueue(muted ? $"میکروفون قطع شد؛ چراغ دکمهٔ میکروفون روشن است ({windows})." : $"میکروفون وصل شد ({windows}).");
    }

    // A game that drives the DualSense itself gets it exclusively: no virtual Xbox twin, and no SDL
    // rumble packets, which switch the actuators off audio haptics, or trigger/lightbar writes.
    private AppSettings EffectiveSettings()
    {
        var requested = Volatile.Read(ref _requested);
        var paused = _paused;
        if (paused == _wasPaused && ReferenceEquals(requested, _lastRequested) && _watch.Decision == _lastDecision && _watch.DecisionGame == _lastDecisionGame) return _effective;
        var decision = _watch.Decision;
        var native = decision.Mode switch { 1 => true, 2 => false, _ => requested.NativeHapticsPassthrough };
        var wasNative = _lastDecision.Mode switch { 1 => true, 2 => false, _ => (_lastRequested ?? requested).NativeHapticsPassthrough };
        // Trials and their verdicts announce themselves; this covers choices, known games and closing.
        if (ReferenceEquals(requested, _lastRequested) && native != wasNative && !decision.Probe && !_lastDecision.Probe)
            _messages.Enqueue(decision.Mode != 0
                ? $"{_watch.DecisionGame}: {decision.Note} · {(native ? "دسته به‌صورت DualSense به بازی واگذار شد." : "دستهٔ مجازی برای این بازی.")}"
                : $"{(_lastDecisionGame.Length > 0 ? $"بازی {_lastDecisionGame} بسته شد؛ " : "")}حالت انتخابی شما برگشت.");
        _lastRequested = requested; _lastDecision = decision; _lastDecisionGame = _watch.DecisionGame;
        _effective = native == requested.NativeHapticsPassthrough ? requested : requested with { NativeHapticsPassthrough = native };
        _wasPaused = paused;
        if (paused) _effective = _effective with { MuteGameRumble = true, AdaptiveTriggerMode = 0,
            HdHaptics = false, NativeHdRumble = false, NativeVibration = 3, NativeTrigger = 3 };
        return _effective;
    }

    // Like the Edge's own profile flashes: the player lights show the number, and on a switch the
    // actuators tick that many times.
    private void ShowProfile(int profile, bool feel)
    {
        _sdl.SetPlayerLights(profile);
        if (feel && !_paused && _applied?.MuteGameRumble != true && _audio.Ready) _audio.PlayTest(10 + profile + 1);
    }

    private void ApplyTriggers(AppSettings settings)
    {
        var (left, right) = TriggerZone.From(settings);
        if (!_sdl.SetAdaptiveTriggers(settings.AdaptiveTriggerMode, left, right)) _messages.Enqueue($"تنظیم مقاومت تریگر ارسال نشد: {_sdl.LastError}");
    }

    // HidHide hides the pad per program, so a new copy of the app may be left without one and look broken.
    private void UpdateHidden(AppSettings settings, bool connected, long now)
    {
        if (connected || _bridge.Status.State is BridgeState.Starting or BridgeState.Running) { _hidden = false; return; }
        if (now < _nextHiddenCheck) return;
        _nextHiddenCheck = now + 2000;
        var hidden = _padHidden();
        // Allowed again: Windows announces no new device, so SDL has to look for itself.
        if (_hidden && !hidden && !settings.NativeHapticsPassthrough) Reconnect();
        _hidden = hidden;
    }

    // Native mode, for the screen only: the bridge already reads a Bluetooth pad; any other is watched
    // read-only. Nothing seen here reaches the virtual pad, the profiles or the controller.
    private void UpdateNativePreview(bool watching, PadState seen, PadState shown)
    {
        seen.Reset(); shown.Reset();
        var carried = _bridge.Status.State is BridgeState.Starting or BridgeState.Running;
        _view.Watch(watching && !carried);
        if (!watching || !(carried ? _bridge.CopyInput(seen) : _view.CopyTo(seen))) return;
        shown.CopyFrom(seen);
        // Resting sticks flicker by a step or two; without this the picture would be redrawn for nothing.
        static double Calm(double v) => Math.Abs(v) < .04 ? 0 : v;
        shown.LeftX = Calm(seen.LeftX); shown.LeftY = Calm(seen.LeftY); shown.RightX = Calm(seen.RightX); shown.RightY = Calm(seen.RightY);
    }

    // The audio lane follows the selected controller: Bluetooth through its HID interface, USB through
    // its four-channel audio endpoint. Native mode hands everything, audio included, to the game.
    private void UpdateAudioTarget(AppSettings settings, bool connected)
    {
        var endpoint = _sound();
        var key = (connected && !settings.NativeHapticsPassthrough && settings.HdHaptics,
            _sdl.SelectedId, _sdl.IsBluetooth, endpoint?.HasHapticChannels == true ? endpoint.Id : "");
        if (key == _audioKey) return;
        _audioKey = key;
        ControllerAudioTarget? target = !key.Item1 ? null
            : key.IsBluetooth ? new(true, _sdl.Path)
            : key.Item4.Length > 0 ? new(false, UsbEndpointId: key.Item4) : null;
        _audio.SetTarget(target);
    }

    // Gyro rotation becomes extra right-stick deflection after the stick's own deadzone and curve, so
    // the game sees one stick. The activation follows L2 as the game sees it (after trigger swap).
    private GyroState ApplyGyro(AppSettings settings, PadState pad, double dt)
    {
        if (!settings.GyroAim) return GyroState.Off;
        var hasAccel = _hasAccel;
        if (!_hasMotion)
        {
            if (!_sdl.HasGyro && !_gyroMissingReported) { _gyroMissingReported = true; _messages.Enqueue("این دسته ژیروسکوپ گزارش نمی‌کند؛ نشانه‌گیری ژیرو غیرفعال ماند."); }
            return _sdl.HasGyro ? GyroState.Waiting : GyroState.NoSensor;
        }
        var aiming = pad.LeftTrigger > .25;
        var active = settings.GyroActivation switch { 1 => true, 2 => !aiming, _ => aiming };
        var (x, y) = _gyroAim.Update(_gyro, hasAccel ? _accel : [], dt, active);
        switch (_gyroAim.TakeCalibrationResult())
        {
            case 1: _messages.Enqueue("کالیبراسیون ژیرو انجام شد؛ انحراف حالت سکون حذف شد."); break;
            case -1: _messages.Enqueue("دسته در حین کالیبراسیون حرکت کرد؛ آن را ثابت روی میز بگذارید و دوباره امتحان کنید."); break;
        }
        if (_gyroAim.Calibrating) return GyroState.Calibrating;
        (pad.RightX, pad.RightY) = GyroAim.Mix(pad.RightX, pad.RightY, (x, y));
        return active ? GyroState.Active : GyroState.Waiting;
    }

    // The loop never ends on an error: whatever failed is released, the devices are opened again and the
    // loop restarts, waiting a little longer after each failure (0.5 s up to 10 s; the count resets after a
    // calm minute). Before, one exception ended the thread and input stayed dead until the app restarted.
    private void Run()
    {
        using var clock = new InputClock();
        var mmcss = InputClock.Prioritize("Games");
        var failures = 0;
        var lastFailure = long.MinValue / 2;
        try
        {
            while (!_stop)
            {
                try { Loop(clock); }
                catch (Exception ex) when (!_stop)
                {
                    AppLog.Error("Input loop", ex);
                    var now = Environment.TickCount64;
                    failures = now - lastFailure > 60_000 ? 1 : failures + 1;
                    lastFailure = now;
                    _messages.Enqueue($"خطای دریافت ورودی: {ex.Message} · راه‌اندازی دوباره ({failures})");
                    Volatile.Write(ref _frame, new(new(), new(), new(Error: ex.Message)));
                    Recover();
                    var wait = Environment.TickCount64 + RestartDelayMs(failures);
                    while (!_stop && Environment.TickCount64 < wait) Thread.Sleep(50);
                }
            }
        }
        finally
        {
            // A microphone this app muted must not stay muted after it closes.
            if (_windowsMicMutedByUs) HapticAudio.SetDefaultMicrophoneMute(false);
            if (_micMuted && _sdl.IsConnected) _sdl.SetMuteLight(false);
            _virtual.Dispose(); StopFeedback(); _audio.Dispose(); _nativeTest.Dispose(); _smart.Dispose(); _bridge.Dispose(); _view.Dispose(); _sdl.Dispose(); _haptics.Dispose();
            _dsu?.Dispose();
            InputClock.Restore(mmcss);
            _tracker?.Dispose();
            _library.Dispose();
            _library.SaveFailed -= ReportUnsaved; // after it has saved for the last time
            _virtual.RumbleFeedback -= ReceiveFeedback;
        }
    }

    private void ReportUnsaved(string error) => _notices.Enqueue(("ذخیرهٔ بازی‌ها ناموفق بود", error));

    internal static int RestartDelayMs(int failures) => Math.Min(10_000, 500 << Math.Clamp(failures - 1, 0, 5));

    // Releases the controller and the virtual pad after a failure; the next loop opens them again and
    // re-applies every setting, as on start-up.
    private void Recover()
    {
        try { StopFeedback(); } catch (Exception ex) { AppLog.Error("Recover: feedback", ex); }
        try { _virtual.Dispose(); } catch (Exception ex) { AppLog.Error("Recover: virtual pad", ex); }
        try { _sdl.Dispose(); } catch (Exception ex) { AppLog.Error("Recover: SDL", ex); }
        _applied = null; _effectDevice = 0; _nextConnect = 0; _lastConnected = false; _audioKey = default; _hdRumbleActive = false;
    }

    private void Loop(InputClock clock)
    {
        var metricsStart = Stopwatch.GetTimestamp();
        var nextPublish = 0L;
        var samples = new double[1024];
        var loops = 0;
        var processingTotal = 0d;
        var status = new EngineStatus();
        var deadline = 0d;
        var previousHz = 0;
        var previousLoop = Stopwatch.GetTimestamp();
        // Reused every cycle; the UI gets its own copies when a frame is published, never these objects.
        PadState raw = new(), pad = new(), seen = new(), shown = new();
        {
            while (!_stop)
            {
                var started = Stopwatch.GetTimestamp();
                var now = Environment.TickCount64;
                if (now >= _nextGameTick)
                {
                    _nextGameTick = now + 250;
                    UpdateGame(Volatile.Read(ref _requested), now);
                }
                if (now >= _nextPowerTick)
                {
                    _nextPowerTick = now + 1000;
                    UpdatePower(Volatile.Read(ref _requested), now);
                }
                var settings = EffectiveSettings();
                if (settings != _applied) ApplySettings(settings);
                while (_commands.TryDequeue(out var command)) command();

                raw.Reset();
                var connected = !settings.NativeHapticsPassthrough && _sdl.CopyStateTo(raw);
                if (connected != _lastConnected)
                {
                    StopFeedback(); _effectDevice = 0;
                    _messages.Enqueue(connected ? $"{_sdl.DeviceName} متصل شد." : "دسته قطع شد؛ ورودی‌ها و لرزش آزاد شدند.");
                    if (connected) _messages.Enqueue(_sdl.HasEdgeButtons
                        ? $"دکمه‌های پشتی و Fn شناسایی شدند؛ پروفایل {settings.ActiveProfile + 1} فعال است (Fn + جهت‌ها برای تعویض)."
                        : $"پروفایل {settings.ActiveProfile + 1} فعال است؛ تعویض با دکمهٔ میکروفون + جهت‌ها.");
                    _lastConnected = connected;
                }
                if (connected) _lastRaw.CopyFrom(raw);
                var keyboard = !connected && settings.KeyboardEnabled && !settings.NativeHapticsPassthrough;
                // It worked until now, so a controller that comes straight back has it at once: the pause is for a driver that fails.
                if (!connected && !keyboard && _virtual.IsConnected) { StopFeedback(); _virtual.Update(new()); _virtual.Dispose(); _nextConnect = 0; }
                if (connected && _effectDevice != _sdl.SelectedId)
                {
                    _effectDevice = _sdl.SelectedId;
                    _feel = null;
                    if (settings.AdaptiveTriggerMode != 0) ApplyTriggers(settings);
                    if (settings.LightbarColor != 0) _sdl.SetLightbar(settings.LightbarColor);
                    ShowProfile(settings.ActiveProfile, false);
                    if (settings.MuteButtonMic) _sdl.SetMuteLight(_micMuted);
                }
                // The pad's own buttons while a game has it (native mode): profile switch and mute.
                while (_bridge.TryReadProfileRequest(out var fromPad)) _profileRequests.Enqueue(fromPad);
                while (_bridge.TryReadMuteTap()) SetMuted(!_micMuted, settings, announce: true);
                if (connected && settings.MuteButtonMic && _muteTap.Update(raw.Mic, raw.Up || raw.Down || raw.Left || raw.Right, now))
                    SetMuted(!_micMuted, settings, announce: true);
                if (keyboard)
                {
                    raw.CopyFrom(Volatile.Read(ref _keyboard));
                    var smooth = .42 - Math.Clamp(settings.ResponseWeight, 0, 100) / 100d * .34;
                    _keyboardX += (raw.LeftX - _keyboardX) * smooth;
                    _keyboardY += (raw.LeftY - _keyboardY) * smooth;
                    if (raw.IsNeutral) _keyboardX = _keyboardY = 0;
                    // The unshaped state is retained separately; deadzone never compounds.
                    raw.LeftX = _keyboardX; raw.LeftY = _keyboardY;
                }
                else _keyboardX = _keyboardY = 0;
                pad.CopyFrom(raw);
                _processor.Process(pad);
                // Before the back buttons: one of them may stand for this trigger, and has no click to wait for.
                var pull = settings.SwapTriggers ? raw.LeftTrigger : raw.RightTrigger;
                if (connected && _feel is { Feel: TriggerFeel.Gun }) pad.RightTrigger = _smart.Click(pull, pad.RightTrigger);
                if (settings.TouchpadAsBack) pad.Back |= pad.Touchpad;
                var requested = _edge.DetectProfileSwitch(raw);
                if (requested >= 0 && connected) _profileRequests.Enqueue(requested);
                _edge.Apply(pad, settings.LeftBackButton, settings.RightBackButton);
                var dt = (started - previousLoop) / (double)Stopwatch.Frequency;
                previousLoop = started;
                _hasMotion = connected && (settings.GyroAim || _dsu != null) && _sdl.ReadMotion(_gyro, _accel, out _hasAccel);
                if (_dsu != null) _dsu.Connected = connected;
                if (_dsu is { Clients: > 0 } && connected) _dsu.Publish(DsuFrameFor(raw));
                _gyroState = connected ? ApplyGyro(settings, pad, dt) : GyroState.Off;
                if ((connected || keyboard) && !settings.NativeHapticsPassthrough && !_manualOff)
                {
                    if (!_virtual.IsConnected && now >= _nextConnect)
                    { _nextConnect = now + 5000; _virtual.TryConnect(); }
                    _virtual.Update(pad);
                }
                _sdl.UpdateSecond(settings, _processor, connected && !_manualOff, now);
                UpdateAudioTarget(settings, connected);
                // HD path: game rumble becomes haptic waveforms, and SDL rumble stays off because its rumble
                // packets switch the actuators out of audio mode. SDL rumble remains the fallback.
                var hd = settings.HdHaptics && connected && _audio.Ready;
                if (hd != _hdRumbleActive)
                {
                    _rumble.Handover(_hdRumbleActive ? _hdRumble : _sdlRumble);
                    _hdRumbleActive = hd;
                    if (connected) _messages.Enqueue(hd ? "لرزش بازی به هپتیک HD تبدیل می‌شود." : "لرزش بازی از لرزش استاندارد دسته پخش می‌شود.");
                }
                if (!_virtual.IsConnected && Volatile.Read(ref _acceptFeedback) != 0) StopFeedback();
                Volatile.Write(ref _acceptFeedback, _virtual.IsConnected && connected && !settings.NativeHapticsPassthrough && !_manualOff ? 1 : 0);
                _rumble.Tick(now, settings, connected, hd ? _hdRumble : _sdlRumble, hd ? _hdTimed : null);
                UpdateSmart(settings, pad, pull, connected, now);
                if (_feel != null) _triggerVibe = (0, 0);
                else if (connected && settings.AdaptiveTriggerMode == 5 && !settings.NativeHapticsPassthrough) UpdateTriggerRumble(settings, now);
                else _triggerVibe = (0, 0);
                var watching = settings.NativeHapticsPassthrough && _previewWanted;
                UpdateNativePreview(watching, seen, shown);
                UpdateHidden(settings, connected, now);
                loops++;
                var cost = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                processingTotal += cost;
                if (loops <= samples.Length) samples[loops - 1] = cost;
                var elapsed = Stopwatch.GetElapsedTime(metricsStart).TotalSeconds;
                if (elapsed >= .5)
                {
                    _virtual.RefreshPlayerIndex();
                    var power = _sdl.GetPowerInfo();
                    // Native over Bluetooth: the bridge reads the real pad's battery.
                    var bridge = _bridge.Status;
                    if (settings.NativeHapticsPassthrough && bridge.State == BridgeState.Running)
                        power = (bridge.Battery < 0 ? "—" : $"{bridge.Battery}٪{(bridge.Charging ? " · شارژ" : "")}", "Bluetooth");
                    status = new(connected, settings.NativeHapticsPassthrough, _virtual.IsConnected, _manualOff,
                        _sdl.DeviceName, power.Battery, power.Connection, _sdl.SupportsRumble, _sdl.SupportsLed,
                        _virtual.ReportsSent, loops / elapsed, processingTotal / Math.Max(1, loops),
                        !string.IsNullOrEmpty(_sdl.LastError) ? _sdl.LastError : _virtual.LastError,
                        _rumble.Status, _rumble.FeedbackCount, _sdl.SelectedId,
                        _sdl.Devices.Select(d => new DeviceChoice(d.Id, d.Name)).ToArray(), keyboard, _virtual.PlayerIndex,
                        _watch.Game,
                        _watch.Decision.Mode == 1 && !Volatile.Read(ref _requested).NativeHapticsPassthrough, _hdRumbleActive,
                        bridge, _watch.Decision.Note, _virtual.Kind,
                        connected && !string.IsNullOrWhiteSpace(_sdl.Serial) ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                            System.Text.Encoding.UTF8.GetBytes(_sdl.Serial)))[..20] : "", _sdl.SecondConnected,
                        TimingStats.Measure(samples.AsSpan(0, Math.Min(loops, samples.Length))), _micMuted, _hidden);
                    metricsStart = Stopwatch.GetTimestamp(); loops = 0; processingTotal = 0;
                }
                if (now >= nextPublish)
                {
                    nextPublish = now + 30;
                    var last = Frame;
                    var peaks = _bridge.Status.Peaks;
                    System.Numerics.Vector3? accel = _hasMotion && _hasAccel ? new(_accel[0], _accel[1], _accel[2]) : null;
                    var haptics = _haptics.Current;
                    var audio = _audio.Status;
                    var (padNow, rawNow) = settings.NativeHapticsPassthrough ? (shown, seen) : (pad, raw);
                    var output = last.Pad == padNow ? last.Pad : padNow with { };
                    var input = last.Raw == rawNow ? last.Raw : rawNow with { };
                    if (!ReferenceEquals(output,last.Pad) || !ReferenceEquals(input,last.Raw) ||
                        !ReferenceEquals(status,last.Status) || !ReferenceEquals(haptics,last.Haptics) ||
                        !ReferenceEquals(audio,last.Audio) || _gyroState != last.Gyro || accel != last.Acceleration || peaks != last.BridgePeaks)
                        Volatile.Write(ref _frame, new(output, input, status, haptics, audio, _gyroState, accel, peaks));
                }
                var hz = connected || keyboard ? Math.Clamp(settings.PollingHz, 60, 500) : watching ? 60 : settings.NativeHapticsPassthrough ? 10 : 30;
                var ticksPerFrame = Stopwatch.Frequency / (double)hz;
                if (previousHz != hz) { deadline = started; previousHz = hz; }
                deadline += ticksPerFrame;
                var finished = Stopwatch.GetTimestamp();
                if (deadline <= finished) deadline = finished + ticksPerFrame;
                clock.Wait((deadline - finished) * 1000d / Stopwatch.Frequency);
            }
        }
    }

    public void Dispose()
    {
        _stop = true;
        if (!_thread.Join(6000)) AppLog.Warn("Input thread shutdown timed out.");
    }
}
