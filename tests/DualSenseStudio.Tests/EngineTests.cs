using System.Net;
using System.Net.Sockets;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;
using Xunit;

/// <summary>
/// The whole input loop, from a simulated DualSense in SDL to the pad games see and back: no controller,
/// driver or user data involved. Bluetooth-only parts (HD haptics, bridge, power-off command) still need hardware.
/// </summary>
public sealed class EngineTests : IDisposable
{
    private sealed class FakePad : IVirtualPad
    {
        private readonly object _lock = new();
        private PadState _last = new();
        private VirtualPadKind _kind;
        public int Connects, Unplugs;
        public volatile bool FailNextUpdate;
        public PadState Last { get { lock (_lock) return _last with { }; } }
        public VirtualPadKind Kind { get => _kind; set { if (_kind == value) return; _kind = value; Dispose(); } }
        public bool IsConnected { get; private set; }
        public string LastError => "";
        public int PlayerIndex => IsConnected ? 0 : -1;
        public long ReportsSent { get; private set; }
        public event Action<byte, byte>? RumbleFeedback;
        public void Rumble(byte low, byte high) => RumbleFeedback?.Invoke(low, high);
        public void TryConnect() { IsConnected = true; Connects++; }
        public void Update(PadState pad)
        {
            if (FailNextUpdate) { FailNextUpdate = false; throw new InvalidOperationException("simulated driver failure"); }
            lock (_lock) _last.CopyFrom(pad);
            ReportsSent++;
        }
        public void RefreshPlayerIndex() { }
        public void Dispose() { if (IsConnected) Unplugs++; IsConnected = false; }
    }

    // Nothing here may reach the machine: no bridge, no Windows levels or microphone, no HD audio lane.
    private static readonly AppSettings Safe = new(Deadzone: 0, TriggerThreshold: 0, RumblePercent: 100, PollingHz: 250,
        HdHaptics: false, BluetoothBridge: false, MuteButtonMic: false, ManageHapticLevels: false, LearnGames: false,
        AutoNativeForGames: false, LowBatteryWarning: false);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dss-engine-" + Guid.NewGuid().ToString("N"));
    private readonly SimulatedDualSense _pad = new();
    private readonly FakePad _output = new();
    private readonly List<string> _log = [];
    private ControllerEngine? _engine;
    private readonly string _logFolder = AppLog.Folder;

    public EngineTests() => AppLog.Folder = _folder;

    private ControllerEngine Start(AppSettings settings)
    {
        _engine = new ControllerEngine(settings, _output, new GameLibrary(Path.Combine(_folder, "games.json")), padHidden: () => false);
        Until(() => _engine.Frame.Status is { Connected: true, VirtualConnected: true }, "controller and output ready");
        return _engine;
    }

    private void Until(Func<bool> done, string what, int seconds = 10)
    {
        var end = Environment.TickCount64 + seconds * 1000;
        while (!done())
        {
            if (Environment.TickCount64 > end) Assert.Fail($"Timed out: {what}. {_engine?.Frame.Status}\n{string.Join("\n", Log())}");
            Thread.Sleep(5);
        }
    }

    private List<string> Log()
    {
        while (_engine!.TryReadMessage(out var line)) _log.Add(line!);
        return _log;
    }

    public void Dispose()
    {
        _engine?.Dispose();
        _pad.Forget(); // the engine's SDL_Quit took it along
        _pad.Dispose();
        AppLog.Folder = _logFolder;
        try { Directory.Delete(_folder, true); } catch (DirectoryNotFoundException) { }
    }

    [Fact]
    public void ButtonsSticksAndTriggersReachTheGame()
    {
        var engine = Start(Safe);
        Assert.Equal("Simulated DualSense", engine.Frame.Status.Device);
        _pad.Button(0, true); _pad.Button(11, true); _pad.Axis(0, 1); _pad.Axis(1, -1); _pad.Trigger(5, 1);
        Until(() => _output.Last is { A: true, Up: true, LeftX: > .6, LeftY: > .6, RightTrigger: > .99, B: false, LeftTrigger: 0 }, "input at the output");
        _pad.Button(0, false); _pad.Button(11, false); _pad.Axis(0, 0); _pad.Axis(1, 0); _pad.Trigger(5, 0);
        Until(() => _output.Last.IsNeutral, "release at the output");
        engine.Configure(Safe with { SwapSticks = true, TouchpadAsBack = true });
        _pad.Axis(0, 1); _pad.Button(20, true);
        Until(() => _output.Last is { RightX: > .9, LeftX: 0, Back: true }, "changed settings apply while running");
    }

    [Fact]
    public void GameRumbleReachesTheControllerAndStops()
    {
        var engine = Start(Safe);
        _output.Rumble(200, 80);
        Until(() => _pad.Rumble.Any(r => r is { Low: > 0, High: > 0 }), "rumble at the controller");
        _output.Rumble(0, 0);
        Until(() => _pad.Rumble.Last() == (0, 0), "rumble stops");
        engine.StopEffects();
        engine.Configure(Safe with { LightbarColor = 2 }); // seen once the pause has been handled
        Until(() => _pad.Light.Contains(((byte)83, (byte)230, (byte)182)), "light colour");
        _pad.Rumble.Clear();
        _output.Rumble(255, 255);
        Thread.Sleep(200);
        Assert.DoesNotContain(_pad.Rumble, r => r.Low > 0 || r.High > 0);
        engine.ResumeEffects();
        Until(() => { _output.Rumble(255, 255); return _pad.Rumble.Any(r => r.Low > 0); }, "rumble after resuming");
    }

    [Fact]
    public void TriggerEffectsFollowTheSettings()
    {
        var engine = Start(Safe);
        engine.Configure(Safe with { AdaptiveTriggerMode = 2 });
        var strong = DualSenseEffects.TriggerPreset(2);
        Until(() => _pad.Effects.Any(e => e.AsSpan().SequenceEqual(strong)), "strong resistance");
        engine.Configure(Safe with { AdaptiveTriggerMode = 5 });
        Until(() => { _output.Rumble(255, 0); return _pad.Effects.Any(e => e.AsSpan().SequenceEqual(DualSenseEffects.TriggerVibration(8, 0))); }, "L2 buzzes with the heavy motor");
    }

    /// <summary>Whether this is what the triggers were last told; lights travel in packets of their own.</summary>
    private bool Triggers(byte[] effect) => _pad.Effects.LastOrDefault(e => (e[0] & 0x0C) != 0)?.AsSpan().SequenceEqual(effect) == true;

    [Fact]
    public void SmartHapticsTakesTheTriggersWhileOnAndGivesThemBack()
    {
        var own = Safe with { AdaptiveTriggerMode = 2 };
        var engine = Start(own);
        var strong = DualSenseEffects.TriggerPreset(2);
        var bow = DualSenseEffects.Feel(new(TriggerFeel.Bow, 6, false, 0, 0));
        Until(() => Triggers(strong), "the player's own triggers");
        Assert.Equal(SmartState.Off, engine.Smart.State);
        engine.Configure(own with { SmartHaptics = true, Smart = SmartProfile.Adventure with { TriggerForce = 6 } });
        Until(() => Triggers(bow), "bowstring");
        // The test never opens an HD lane: the page must say what is missing, and so must a try button.
        Until(() => engine.Smart.State == SmartState.NoHd, "waiting for HD haptics");
        Assert.Equal(ControllerEngine.SmartNeedsHd, engine.TrySmart(SmartEffect.Shot, SmartProfile.Shooter));
        engine.StopEffects();
        Until(() => engine.Smart.State == SmartState.Paused, "paused with everything else");
        engine.ResumeEffects();
        Until(() => engine.Smart.State == SmartState.NoHd && Triggers(bow), "bowstring after the pause");
        engine.Configure(own);
        Until(() => engine.Smart.State == SmartState.Off && Triggers(strong), "the player's own triggers again");
    }

    [Fact]
    public void WithTheGunTriggerTheGameSeesThePullFromTheClickOn()
    {
        var engine = Start(Safe with { SmartHaptics = true, Smart = SmartProfile.Shooter, RightBackButton = 8 });
        var gun = DualSenseEffects.Feel(new(TriggerFeel.Gun, SmartProfile.Shooter.TriggerForce, false, 0, 0));
        Until(() => Triggers(gun), "gun trigger");
        void Pull(double to, Func<double, bool> seen, string what) { _pad.Trigger(5, to); Until(() => Math.Abs(engine.Frame.Raw.RightTrigger - to) < .02 && seen(_output.Last.RightTrigger), what); }
        // Until it was heard to fire, R2 may just as well be an accelerator.
        Pull(.5, t => t is > .45 and < .55, "a plain trigger at first");
        Pull(0, t => t == 0, "let go");
        // No game makes a sound here, so the two shots are told to the clock itself.
        for (var shot = 0; shot < 2; shot++)
        {
            long at = System.Diagnostics.Stopwatch.GetTimestamp(), ms = System.Diagnostics.Stopwatch.Frequency / 1000;
            engine.Shots.Hold(true, at);
            Assert.Equal(Round.Now, engine.Shots.Heard(at + 60 * ms, Tone.Own, 0, out _));
            engine.Shots.Hold(false, at + 150 * ms);
        }
        Thread.Sleep(50); // the rule changes only while the trigger is seen at rest
        Pull(.5, t => t == 0, "nothing before the click");
        Pull(1, t => t > .95, "shot at the click");
        Pull(.45, t => t >= .4, "still held");
        Pull(.2, t => t == 0, "let go");
        // A back button that stands for R2 has no click to wait for.
        _pad.Button(16, true); _pad.Button(17, true); _pad.Button(18, true); _pad.Button(19, true);
        Until(() => _output.Last.RightTrigger == 1, "back button fires");
        _pad.Button(16, false); _pad.Button(17, false); _pad.Button(18, false); _pad.Button(19, false);
        Until(() => _output.Last.RightTrigger == 0, "back button released");
        engine.Configure(Safe with { SmartHaptics = true, Smart = SmartProfile.Shooter with { Click = false } });
        Pull(.5, t => t is > .45 and < .55, "the plain trigger without the option");
    }

    [Fact]
    public void SmartGunTriggerSurvivesReconnectingTheController()
    {
        var engine = Start(Safe with { SmartHaptics = true, Smart = SmartProfile.Shooter });
        var gun = DualSenseEffects.Feel(new(TriggerFeel.Gun, SmartProfile.Shooter.TriggerForce, false, 0, 0));
        Until(() => Triggers(gun), "gun trigger");
        _pad.Unplug();
        Until(() => engine.Smart.State == SmartState.NoPad, "no controller");
        _pad.Effects.Clear();
        _pad.Plug();
        Until(() => Triggers(gun), "gun trigger on the controller that came back");
    }

    [Fact]
    public void UnpluggingReleasesTheGameAndPluggingInRestoresIt()
    {
        Start(Safe);
        _pad.Button(1, true);
        Until(() => _output.Last.B, "B held");
        _pad.Unplug();
        Until(() => !_engine!.Frame.Status.Connected && _output is { IsConnected: false, Last.IsNeutral: true }, "nothing stays pressed");
        _pad.Plug();
        Until(() => _engine!.Frame.Status is { Connected: true, VirtualConnected: true }, "controller back");
        Assert.True(_output.Connects >= 2);
    }

    [Fact]
    public void AControllerThatComesStraightBackDoesNotKeepTheGameWaiting()
    {
        // A short drop of the radio, right after the game got its pad. The driver works, so nothing needs a pause.
        Start(Safe);
        _pad.Unplug();
        Until(() => !_engine!.Frame.Status.Connected && !_output.IsConnected, "gone");
        _pad.Plug();
        Until(() => _engine!.Frame.Status.Connected, "the controller is seen again");
        var since = Environment.TickCount64;
        Until(() => _output.IsConnected, "the game has its pad again");
        Assert.InRange(Environment.TickCount64 - since, 0, 700);
    }

    [Fact]
    public void AClosedEngineIsHeldByNothingItWasGiven()
    {
        // The games' library and the pad live on. Whatever they still know of the engine keeps its threads and handles, too.
        var library = new GameLibrary(Path.Combine(_folder, "games.json"));
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        WeakReference OpenAndClose()
        {
            var engine = new ControllerEngine(Safe, _output, library, padHidden: () => false);
            _engine = engine;
            Until(() => engine.Frame.Status is { Connected: true, VirtualConnected: true }, "controller and output ready");
            _engine = null; engine.Dispose();
            return new(engine);
        }
        var closed = OpenAndClose();
        for (var i = 0; closed.IsAlive && i < 50; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); Thread.Sleep(20); }
        Assert.False(closed.IsAlive);
        GC.KeepAlive(library);
    }

    [Fact]
    public void AFailingDriverRestartsTheLoopInsteadOfEndingIt()
    {
        Start(Safe);
        _output.FailNextUpdate = true;
        Until(() => Log().Any(l => l.Contains("simulated driver failure")), "failure reported");
        // It says so first and lets go of SDL after that. A controller opened by another thread while SDL shuts down stays in
        // SDL's list as invalid, and the next SDL_Quit never returns; so wait until the loop looks for controllers again.
        Until(() => _engine!.Frame.Status is { Connected: false, Error: "" }, "loop looking again");
        _pad.Forget();
        _pad.Plug();
        Until(() => _engine!.Frame.Status is { Connected: true, VirtualConnected: true }, "loop running again");
        _pad.Button(3, true);
        Until(() => _output.Last.Y, "input after the restart");
    }

    [Fact]
    public void NativeModeHandsTheControllerOverAndTakesItBack()
    {
        var engine = Start(Safe);
        engine.Configure(Safe with { NativeHapticsPassthrough = true });
        Until(() => engine.Frame.Status is { Native: true, Connected: false, VirtualConnected: false }, "controller released to the game");
        Assert.False(_output.IsConnected);
        _pad.Forget();
        engine.Configure(Safe);
        Until(() => !engine.Frame.Status.Native, "back in compatibility mode");
        _pad.Plug();
        Until(() => engine.Frame.Status is { Connected: true, VirtualConnected: true }, "controller taken back");
    }

    /// <summary>A pad a game is using: hands out reports, and counts who opened and closed it.</summary>
    private sealed class WatchedPad : IPadReports
    {
        public static int Opened, Closed;
        public static volatile byte[] Report = [];
        public static volatile bool Gone;
        public WatchedPad() => Interlocked.Increment(ref Opened);
        public bool Bluetooth => false;
        public int Read(byte[] report, int timeoutMs)
        {
            Thread.Sleep(2);
            if (Gone) return -1;
            var now = Report;
            now.CopyTo(report, 0);
            return now.Length;
        }
        public void Dispose() => Interlocked.Increment(ref Closed);
    }

    private static byte[] Wired(byte leftX = 128, byte leftY = 128, byte r2 = 0, byte face = 0x08, byte shoulders = 0, byte system = 0)
    {
        var report = new byte[64];
        report[0] = 1; report[1] = leftX; report[2] = leftY; report[3] = report[4] = 128; report[6] = r2;
        report[8] = face; report[9] = shoulders; report[10] = system;
        return report;
    }

    [Fact]
    public void TheLivePreviewKeepsMovingInNativeModeWithoutFeedingAnything()
    {
        WatchedPad.Opened = WatchedPad.Closed = 0; WatchedPad.Gone = false;
        WatchedPad.Report = Wired(leftX: 255, leftY: 0, r2: 255, face: 0x20, system: 0x40);
        _engine = new ControllerEngine(Safe, _output, new GameLibrary(Path.Combine(_folder, "games.json")), () => new WatchedPad());
        var engine = _engine;
        Until(() => engine.Frame.Status is { Connected: true, VirtualConnected: true }, "controller and output ready");
        engine.PreviewWanted = true;
        Thread.Sleep(100);
        Assert.Equal(0, WatchedPad.Opened); // compatibility mode has its own input
        engine.Configure(Safe with { NativeHapticsPassthrough = true });
        Until(() => engine.Frame.Pad is { A: true, Up: true, LeftBack: true, LeftX: 1, LeftY: 1, RightTrigger: 1 }, "native input in the preview");
        Until(() => engine.Frame.Status is { Native: true, Connected: false, VirtualConnected: false }, "still handed over to the game");
        Assert.False(_output.IsConnected);
        var sent = _output.ReportsSent;

        WatchedPad.Report = Wired(leftX: 130, leftY: 126);
        Until(() => engine.Frame.Pad.IsNeutral && engine.Frame.Pad.LeftX == 0 && engine.Frame.Raw.LeftX > 0, "release, resting noise only in the raw values");
        // Fn + D-pad: the pad's own shortcut must not switch profiles from here.
        WatchedPad.Report = Wired(face: 0x00, system: 0x10);
        Until(() => engine.Frame.Pad is { LeftFn: true, Up: true }, "Fn shown");
        Assert.False(engine.TryReadProfileRequest(out _));

        engine.PreviewWanted = false; // window minimised
        Until(() => WatchedPad.Closed == WatchedPad.Opened && engine.Frame.Pad.IsNeutral, "handle closed when no one looks");
        engine.PreviewWanted = true;
        Until(() => engine.Frame.Pad.LeftFn, "back when the window is");
        WatchedPad.Gone = true;
        Until(() => engine.Frame.Pad.IsNeutral, "nothing stays pressed when the pad leaves");
        WatchedPad.Gone = false;
        Until(() => engine.Frame.Pad.LeftFn, "found again");

        _pad.Forget();
        engine.Configure(Safe);
        Until(() => !engine.Frame.Status.Native && WatchedPad.Closed == WatchedPad.Opened, "handle closed in compatibility mode");
        Assert.Equal(sent, _output.ReportsSent);
    }

    [Fact]
    public void AControllerHiddenByHidHideIsReported()
    {
        const string cable = @"\\?\HID#VID_054C&PID_0CE6&MI_03#1", bluetooth = @"\\?\HID#{00001124}_VID&0002054c_PID&0df2#2", mouse = @"\\?\HID#VID_046D&PID_C077#3";
        int Refused(string path) => path == cable ? 0 : 5;
        Assert.True(HidNative.DualSenseHidden([mouse, bluetooth], "", Refused));
        Assert.True(HidNative.DualSenseHidden([cable, bluetooth], cable, Refused)); // only the bridge's own pad is open
        Assert.False(HidNative.DualSenseHidden([cable, bluetooth], "", Refused));
        Assert.False(HidNative.DualSenseHidden([mouse], "", Refused));
        Assert.False(HidNative.DualSenseHidden([bluetooth], "", _ => 32)); // in use by another program

        var hidden = true;
        _pad.Unplug();
        _engine = new ControllerEngine(Safe, _output, new GameLibrary(Path.Combine(_folder, "games.json")), padHidden: () => Volatile.Read(ref hidden));
        Until(() => _engine.Frame.Status.PadHidden, "hidden controller reported");
        Volatile.Write(ref hidden, false);
        Until(() => !_engine.Frame.Status.PadHidden, "visible again");
        Until(() => Log().Any(l => l.Contains("جست‌وجوی مجدد")), "looked for it again");
        _pad.Forget();
        _pad.Plug();
        Until(() => _engine.Frame.Status is { Connected: true, PadHidden: false }, "connected");
    }

    [Fact]
    public void TheHapticTestNamesTheRealReasonItCannotBeFelt()
    {
        string Why(BridgeStatus bridge, bool hidden = false) => NativeHapticTest.Problem(null, false, bridge, hidden);
        Assert.Equal(NativeHapticTest.HiddenNote, Why(new(BridgeState.WaitingForPad), hidden: true));
        Assert.Equal("no usbip", Why(new(BridgeState.NeedsUsbIp, "no usbip")));
        Assert.Equal("broken", Why(new(BridgeState.Failed, "broken")));
        var reasons = new[] { Why(new()), Why(new(BridgeState.Starting)), Why(new(BridgeState.WaitingForPad)), NativeHapticTest.HiddenNote };
        Assert.Equal(4, reasons.Distinct().Count());
        Assert.DoesNotContain("", reasons);

        // Played in Windows is not yet sent to the pad.
        Assert.False(NativeHapticTest.Reached(() => 7, 7, waitMs: 120));
        var sent = 7L;
        Assert.True(NativeHapticTest.Reached(() => sent++, 7));
    }

    private sealed class PlayedStream : IHapticStream
    {
        public readonly List<float> Left = [], Right = [];
        public float Speaker;
        public volatile bool Closed, Fail;
        public int Wanted() => Fail ? throw new InvalidOperationException("device in use") : 960;
        public void Write(ReadOnlySpan<float> speaker, ReadOnlySpan<float> left, ReadOnlySpan<float> right)
        {
            foreach (var v in speaker) Speaker = Math.Max(Speaker, Math.Abs(v));
            lock (Left) { Left.AddRange(left); Right.AddRange(right); }
        }
        public void Dispose() => Closed = true;
    }

    [Fact]
    public void TheHapticTestPlaysOnTheGamesOutputInNativeMode()
    {
        var streams = new List<PlayedStream>(); var fail = false; var opened = "";
        _engine = new ControllerEngine(Safe with { NativeHapticsPassthrough = true }, _output, new GameLibrary(Path.Combine(_folder, "games.json")), () => null,
            id => { opened = id; var s = new PlayedStream { Fail = fail }; lock (streams) streams.Add(s); return s; });
        var engine = _engine;
        Until(() => engine.Frame.Status.Native, "native mode");
        var pad = new AudioEndpointInfo("pad", "DualSense", HapticAudio.StateActive, 4, false, 1, 1, 1, 0x33, false);
        foreach (var broken in new[] { null, pad with { State = HapticAudio.StateDisabled }, pad with { State = HapticAudio.StateNotPresent }, pad with { Channels = 2 }, pad with { Muted = true } })
            Assert.NotEqual("", engine.TestNativeHaptics(broken));
        Assert.Empty(streams);

        Assert.Equal("", engine.TestNativeHaptics(pad));
        Until(() => streams is [{ Closed: true }], "test played and closed");
        var played = streams[0];
        Assert.Equal("pad", opened);
        Assert.Equal(0, played.Speaker); // felt, not heard
        Assert.True(played.Left.Count >= HapticPatterns.HapticTestFrames);
        for (var i = 0; i < HapticPatterns.HapticTestFrames; i += 97)
            Assert.Equal(HapticPatterns.Haptic(i), (played.Left[i], played.Right[i]));
        Assert.All(played.Left.Skip(HapticPatterns.HapticTestFrames), v => Assert.Equal(0, v));

        Assert.Equal("", engine.TestNativeHaptics(pad));
        Until(() => streams.Count == 2, "second test started");
        engine.StopEffects();
        Until(() => streams[1].Closed, "Stop effects ends it");
        Assert.True(streams[1].Left.Count < HapticPatterns.HapticTestFrames);
        Assert.Equal(ControllerEngine.PausedNote, engine.TestNativeHaptics(pad));
        Thread.Sleep(100);
        Assert.Equal(2, streams.Count); // paused
        engine.ResumeEffects();
        fail = true;
        Assert.Equal("", engine.TestNativeHaptics(pad));
        (string Title, string Text) notice = default;
        Until(() => engine.TryReadNotice(out notice), "failure reported");
        Assert.Contains("device in use", notice.Text);
        _pad.Forget();
    }

    [Fact]
    public void EveryReportLayoutShowsTheSameButtons()
    {
        var wired = Wired(leftX: 0, leftY: 255, r2: 51, face: 0x95, shoulders: 0xA1, system: 0x27);
        var expected = new PadState();
        Assert.True(InputView.Read(wired, false, expected));
        Assert.True(expected is { LeftX: -1, LeftY: -1, RightX: 0, RightTrigger: .2, X: true, Y: true, A: false, B: false,
            Down: true, Left: true, Up: false, Right: false, LeftShoulder: true, RightShoulder: false, Start: true, Back: false,
            RightThumb: true, LeftThumb: false, Guide: true, Touchpad: true, Mic: true, RightFn: true, LeftFn: false, LeftBack: false, RightBack: false });

        var full = new byte[78];
        full[0] = 0x31; full[1] = 0x01;
        wired.AsSpan(1, 63).CopyTo(full.AsSpan(2));
        var pad = new PadState();
        Assert.True(InputView.Read(full, true, pad));
        Assert.Equal(expected, pad);
        full[1] = 0x02; // microphone audio
        Assert.False(InputView.Read(full, true, pad));

        // Short Bluetooth report: buttons before triggers, a packet counter above PS and touchpad.
        var small = new byte[78];
        small[0] = 1; small[1] = 0; small[2] = 255; small[3] = small[4] = 128; small[5] = 0x95; small[6] = 0xA1; small[7] = 0xFF; small[9] = 51;
        Assert.True(InputView.Read(small, true, pad));
        Assert.Equal(expected with { Mic = false, RightFn = false }, pad);
        Assert.False(InputView.Read([], false, pad));
        Assert.False(InputView.Read(new byte[] { 0x01, 0, 0 }, false, pad));
    }

    [Fact]
    public void OutputCanBeSwitchedOffAndChangedToDualShock4()
    {
        var engine = Start(Safe);
        engine.ToggleVirtual();
        Until(() => engine.Frame.Status is { ManualOff: true, VirtualConnected: false }, "output off");
        engine.ToggleVirtual();
        Until(() => engine.Frame.Status is { ManualOff: false, VirtualConnected: true }, "output on");
        engine.Configure(Safe with { VirtualPadType = 1 });
        Until(() => engine.Frame.Status is { OutputKind: VirtualPadKind.DualShock4, VirtualConnected: true }, "DualShock 4 output");
        Assert.True(_output.Unplugs >= 2);
    }

    [Fact]
    public void ProfileShortcutOnTheControllerIsReported()
    {
        var engine = Start(Safe);
        _pad.Button(15, true); // the mute button stands in for Fn
        Thread.Sleep(50);
        _pad.Button(14, true);
        var profile = -1;
        Until(() => engine.TryReadProfileRequest(out profile), "profile request");
        Assert.InRange(profile, 0, 3);
    }

    [Fact]
    public void GyroAimsAndMotionReachesEmulators()
    {
        int port;
        using (var probe = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) port = ((IPEndPoint)probe.Client.LocalEndPoint!).Port;
        var engine = Start(Safe with { GyroAim = true, GyroActivation = 1, DsuServer = true, DsuPort = port });
        Until(() => _pad.SensorsOn, "sensors on");
        Until(() => { _pad.Motion(0, 2, 0); return Math.Abs(_output.Last.RightX) > .05; }, "turning the controller moves the right stick");
        Until(() => engine.Frame.Gyro == GyroState.Active, "gyro shown as active");
        engine.Configure(Safe);
        Until(() => !_pad.SensorsOn, "sensors off again");
    }

    [Fact]
    public void AnUnexpectedErrorWhilePoweringOffIsReportedNotThrown()
    {
        var engine = Start(Safe);
        engine.FinishPowerOff(() => throw new InvalidOperationException("adapter vanished"), "");
        Assert.Contains(Log(), l => l.Contains("adapter vanished"));
        engine.FinishPowerOff(() => (false, "refused"), "");
        engine.FinishPowerOff(() => (true, ""), "done");
        Assert.Contains(Log(), l => l.Contains("refused"));
        Assert.Contains(_log, l => l == "done");
    }
}
