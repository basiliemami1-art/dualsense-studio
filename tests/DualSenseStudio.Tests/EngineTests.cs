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
        _engine = new ControllerEngine(settings, _output, new GameLibrary(Path.Combine(_folder, "games.json")));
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
    public void AFailingDriverRestartsTheLoopInsteadOfEndingIt()
    {
        Start(Safe);
        _output.FailNextUpdate = true;
        Until(() => Log().Any(l => l.Contains("simulated driver failure")), "failure reported");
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
