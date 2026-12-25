using System.Diagnostics;
using System.Globalization;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;
using Xunit;

/// <summary>
/// The same evening over and over: connect, play, pull the plug, stop, start, another game, let go. A few rounds in every
/// test run; STUDIO_SOAK=1000 makes it a thousand, and STUDIO_SOAK_CSV names a file for what each round left behind.
/// The controller, the games and the pad they see are simulated. Hours of real play are something else and not claimed here.
/// </summary>
public sealed class SoakTests : IDisposable
{
    private sealed class Output : IVirtualPad
    {
        private readonly object _lock = new();
        private readonly PadState _last = new();
        private VirtualPadKind _kind;
        public int Connects, Unplugs;
        /// <summary>When the last press of A arrived, to the tick: a test that looks now and then sees it up to 16 ms later.</summary>
        public long PressedAt;
        public PadState Last { get { lock (_lock) return _last with { }; } }
        public VirtualPadKind Kind { get => _kind; set { if (_kind == value) return; _kind = value; Dispose(); } }
        public bool IsConnected { get; private set; }
        public string LastError => "";
        public int PlayerIndex => IsConnected ? 0 : -1;
        public long ReportsSent { get; private set; }
        public event Action<byte, byte>? RumbleFeedback;
        public void Rumble(byte low, byte high) => RumbleFeedback?.Invoke(low, high);
        public void TryConnect() { if (!IsConnected) Connects++; IsConnected = true; }
        public void Update(PadState pad) { lock (_lock) { if (pad.A && !_last.A) Volatile.Write(ref PressedAt, Stopwatch.GetTimestamp()); _last.CopyFrom(pad); } ReportsSent++; }
        public void RefreshPlayerIndex() { }
        public void Dispose() { if (IsConnected) Unplugs++; IsConnected = false; }
    }

    // As in EngineTests: nothing here may reach the machine.
    private static readonly AppSettings Safe = new(Deadzone: 0, TriggerThreshold: 0, RumblePercent: 100, PollingHz: 500, AdaptiveTriggerMode: 2,
        HdHaptics: false, BluetoothBridge: false, MuteButtonMic: false, ManageHapticLevels: false, LearnGames: false, AutoNativeForGames: false, LowBatteryWarning: false);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dss-soak-" + Guid.NewGuid().ToString("N")), _logs = AppLog.Folder;
    private readonly SimulatedDualSense _pad = new();
    private ControllerEngine? _engine;
    private int _round;

    public SoakTests() => AppLog.Folder = _folder;
    public void Dispose()
    {
        _engine?.Dispose(); _pad.Forget(); _pad.Dispose(); AppLog.Folder = _logs;
        try { Directory.Delete(_folder, true); } catch (DirectoryNotFoundException) { }
    }

    private void Until(Func<bool> done, string what)
    {
        var end = Environment.TickCount64 + 10000;
        while (!done())
        {
            if (Environment.TickCount64 > end) { while (_engine!.TryReadMessage(out var line)) what += "\n" + line; Assert.Fail($"Round {_round}, timed out: {what}\n{_engine.Frame.Status}"); }
            Thread.Sleep(1);
        }
    }

    [Fact]
    public void A_controller_that_comes_and_goes_a_thousand_times_leaves_nothing_behind()
    {
        var rounds = int.TryParse(Environment.GetEnvironmentVariable("STUDIO_SOAK"), out var asked) ? Math.Clamp(asked, 10, 100_000) : 10;
        var strong = DualSenseEffects.TriggerPreset(2); var none = DualSenseEffects.TriggerPreset(0);
        bool Triggers(byte[] effect) => _pad.Effects.LastOrDefault(e => (e[0] & 0x0C) != 0)?.AsSpan().SequenceEqual(effect) == true;
        var output = new Output(); var front = new GameTracker.Tracked("Alpha", 41, true);
        // Beta is the game its player set to native mode.
        using var library = new GameLibrary(Path.Combine(_folder, "games.json"));
        library.Update("Beta", g => g with { Mode = 1 });
        ControllerEngine Start() => new(Safe, output, library, padHidden: () => false, game: () => Volatile.Read(ref front));
        void Ready(string what) => Until(() => _engine!.Frame.Status is { Connected: true, VirtualConnected: true }, what);

        using var process = Process.GetCurrentProcess();
        var samples = new List<(int Round, double Seconds, long Managed, long Private, long Resident, int Threads, int Handles)>();
        var latency = new List<double>(rounds * 2); var clock = Stopwatch.StartNew(); int starts = 1, plugs = 0, games = 0;
        // SDL 3.4.20 leaves an event behind each time it is shut down. That is measured here, without the app, and taken off below.
        _pad.Unplug(); SimulatedDualSense.RestartSdl(); process.Refresh(); var handles = process.HandleCount;
        for (var i = 0; i < 40; i++) SimulatedDualSense.RestartSdl();
        process.Refresh(); var perRestart = Math.Clamp(Math.Round((process.HandleCount - handles) / 40d), 0, 1);
        _pad.Forget(); _pad.Plug();
        _engine = Start();
        for (_round = 1; _round <= rounds; _round++)
        {
            Ready("controller and output");
            Until(() => Triggers(strong), "the player's triggers");
            // Play.
            var at = Stopwatch.GetTimestamp();
            _pad.Button(0, true); _pad.Trigger(5, 1);
            Until(() => output.Last is { A: true, RightTrigger: > .99 }, "input at the game");
            latency.Add(Stopwatch.GetElapsedTime(at, Volatile.Read(ref output.PressedAt)).TotalMilliseconds);
            output.Rumble(200, 80);
            Until(() => _pad.Rumble.Any(r => r is { Low: > 0, High: > 0 }), "rumble at the controller");
            // Stop and go on.
            _engine!.StopEffects();
            Until(() => Triggers(none) && _pad.Rumble.Last() == (0, 0), "triggers and motors let go");
            _engine.ResumeEffects();
            Until(() => Triggers(strong), "the triggers come back");
            // The plug, with a button held and the motors on.
            output.Rumble(255, 255);
            _pad.Unplug(); plugs++;
            Until(() => !_engine.Frame.Status.Connected && output is { IsConnected: false, Last.IsNeutral: true }, "nothing stays pressed");
            _pad.Rumble.Clear(); _pad.Effects.Clear(); _pad.Light.Clear();
            _pad.Plug();
            Ready("controller back");
            Until(() => output.Last.IsNeutral, "and nothing pressed");
            if (_round % 5 == 0)
            {
                // Another game, one that wants the controller to itself, and back.
                Volatile.Write(ref front, new("Beta", 42, true)); games++;
                Until(() => _engine.Frame.Status is { Native: true, Connected: false, VirtualConnected: false }, "handed over to the game");
                Assert.False(output.IsConnected);
                _pad.Forget(); _pad.Effects.Clear();
                Volatile.Write(ref front, new("Alpha", 41, true));
                Until(() => !_engine.Frame.Status.Native, "back in compatibility mode");
                _pad.Plug(); Ready("controller taken back");
            }
            if (_round % 10 == 0)
            {
                // The app itself.
                Until(() => Triggers(strong), "triggers before the end");
                _engine.Dispose(); starts++;
                Assert.False(output.IsConnected); Assert.True(output.Last.IsNeutral);
                Assert.Equal(output.Connects, output.Unplugs); // no pad stays behind in Windows
                Assert.True(Triggers(none), $"Round {_round}: the triggers stayed tight after the app closed");
                _pad.Forget(); _pad.Rumble.Clear(); _pad.Effects.Clear(); _pad.Light.Clear();
                // Always the same moment, so that only what stays behind can add up.
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); process.Refresh();
                samples.Add((_round, clock.Elapsed.TotalSeconds, GC.GetTotalMemory(false), process.PrivateMemorySize64, process.WorkingSet64, process.Threads.Count, process.HandleCount));
                _pad.Plug(); _engine = Start();
            }
        }
        if (Environment.GetEnvironmentVariable("STUDIO_SOAK_CSV") is { Length: > 0 } file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
            File.WriteAllLines(file, samples.Select(s => string.Create(CultureInfo.InvariantCulture, $"{s.Round},{s.Seconds:0.0},{s.Managed},{s.Private},{s.Resident},{s.Threads},{s.Handles}")).Prepend("round,seconds,managed_bytes,private_bytes,resident_bytes,threads,handles"));
            latency.Sort(); double At(double p) => latency[(int)Math.Min(latency.Count - 1, p * latency.Count)];
            File.WriteAllText(Path.ChangeExtension(file, ".txt"), string.Create(CultureInfo.InvariantCulture,
                $"rounds {rounds}, plug pulled {plugs}, handed to a game and back {games}, app started {starts}, seconds {clock.Elapsed.TotalSeconds:0.0}\nhandles SDL alone leaves each time it is shut down: {perRestart:0}\nsimulated press to simulated game at 500 Hz, {latency.Count} samples, ms: P50 {At(.5):0.00}, P95 {At(.95):0.00}, P99 {At(.99):0.00}\n"));
        }
        if (samples.Count < 20) return;
        // After the first quarter, in which caches fill: the middle of the next against the middle of the last.
        double Middle(int from, Func<(int Round, double Seconds, long Managed, long Private, long Resident, int Threads, int Handles), double> of) { var part = samples.Skip(from).Take(samples.Count / 4).Select(of).Order().ToList(); return part[part.Count / 2]; }
        int early = samples.Count / 4, late = samples.Count - samples.Count / 4;
        Assert.InRange(Middle(late, s => s.Threads) - Middle(early, s => s.Threads), -100, 2);
        // SDL is shut down for every game that wants the controller to itself (each fifth round) and with the app (each tenth).
        double Own((int Round, double Seconds, long Managed, long Private, long Resident, int Threads, int Handles) s) => s.Handles - perRestart * (s.Round / 5 + s.Round / 10);
        Assert.InRange(Middle(late, Own) - Middle(early, Own), -10000, 15);
        Assert.InRange((Middle(late, s => s.Managed) - Middle(early, s => s.Managed)) / 1e6, -100, 2);
        Assert.InRange((Middle(late, s => s.Private) - Middle(early, s => s.Private)) / 1e6, -500, 12);
    }
}
