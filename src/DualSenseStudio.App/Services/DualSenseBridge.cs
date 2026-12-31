using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using DualSenseStudio.App.Models;
using Microsoft.Win32;

namespace DualSenseStudio.App.Services;

public enum BridgeState { Off, NeedsUsbIp, WaitingForPad, Starting, Running, Failed }

/// <summary>
/// %AppData%\DualSenseStudio\bridge-log.txt: what a game actually sent through the virtual pad, so a
/// "does not feel like a PS5" report can be traced to rumble fallback, trigger effects or audio levels.
/// Callers sit on the audio, USB/IP and input threads, so a line is only time-stamped and queued; one
/// background thread writes it. The queue is bounded: past 2000 waiting lines new ones are counted and
/// dropped, never waited for.
/// </summary>
public static class BridgeLog
{
    private const int MaxPending = 2000;
    private static readonly ConcurrentQueue<string> Pending = new();
    private static readonly AutoResetEvent Signal = new(false);
    private static readonly ManualResetEventSlim Idle = new(true);
    private static readonly object Start = new();
    private static Thread? _writer;
    private static int _pending, _dropped;
    public static string Path { get; internal set; } = System.IO.Path.Combine(AppPaths.DataDir, "bridge-log.txt");

    public static void Write(string line)
    {
        if (Interlocked.Increment(ref _pending) > MaxPending) { Interlocked.Decrement(ref _pending); Interlocked.Increment(ref _dropped); return; }
        Pending.Enqueue($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {line}");
        Idle.Reset();
        EnsureWriter();
        Signal.Set();
    }

    /// <summary>Waits until every queued line is on disk (shutdown, tests); false after the timeout.</summary>
    public static bool Flush(int timeoutMs = 2000)
    {
        if (Volatile.Read(ref _pending) == 0) return true;
        Signal.Set();
        return Idle.Wait(timeoutMs);
    }

    private static void EnsureWriter()
    {
        if (Volatile.Read(ref _writer) != null) return;
        lock (Start)
        {
            if (_writer != null) return;
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush();
            var thread = new Thread(Drain) { IsBackground = true, Name = "Bridge log writer", Priority = ThreadPriority.BelowNormal };
            thread.Start();
            Volatile.Write(ref _writer, thread);
        }
    }

    private static void Drain()
    {
        var batch = new System.Text.StringBuilder();
        while (true)
        {
            Signal.WaitOne(500);
            batch.Clear();
            var lost = Interlocked.Exchange(ref _dropped, 0);
            if (lost > 0) batch.Append($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} ({lost} log lines dropped, the log could not keep up)").AppendLine();
            var taken = 0;
            while (Pending.TryDequeue(out var line)) { batch.AppendLine(line); taken++; }
            if (batch.Length > 0)
            {
                try
                {
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                    if (File.Exists(Path) && new FileInfo(Path).Length > 4 << 20) File.Move(Path, Path + ".old", true);
                    File.AppendAllText(Path, batch.ToString());
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (Interlocked.Add(ref _pending, -taken) == 0) Idle.Set();
        }
    }
}
public sealed record BridgeStatus(BridgeState State = BridgeState.Off, string Detail = "", long InputReports = 0,
    long OutputReports = 0, long GameAudioPackets = 0, long HapticPackets = 0, bool Speaker = false, long Underruns = 0,
    HidHideState HidHide = HidHideState.Unknown, GameDrive? Drive = null,
    // The real pad as the bridge reads it: battery (-1 = not read yet) and when a player last touched it.
    int Battery = -1, bool Charging = false, long LastActivity = 0, string PadPath = "",
    // What the pad is feeling right now, and how fresh it is when it leaves for the pad.
    FeedbackSource Source = FeedbackSource.Waiting, QueueDelay? NativeQueueDelay = null, long Dropped = 0,
    (float Left, float Right) Peaks = default)
{
    public QueueDelay? DisplayQueueDelay => Source == FeedbackSource.GameHaptics ? NativeQueueDelay : null;
}

/// <summary>Rounded milliseconds in the software queue for non-silent native haptic packets sent successfully.</summary>
public sealed record QueueDelay(int MedianMs, int P95Ms);

/// <summary>Where the pad's vibration comes from at this moment.</summary>
public enum FeedbackSource { Waiting, GameHaptics, ConvertedRumble, PlainRumble, OwnTest }

/// <summary>
/// Running totals of what games drove through the virtual pad, every command counted (the log samples).
/// Readers take differences between snapshots; a new bridge session starts again from zero.
/// </summary>
public sealed record GameDrive(long Session = 0, long FeatureReads = 0, long Commands = 0, long RumbleCommands = 0,
    long TriggerEffects = 0, long LightCommands = 0, long HapticMs = 0, long SpeakerMs = 0, long SynthRumbleMs = 0);

/// <summary>
/// The player's own settings for native mode, the ones a PS5 keeps in its system menu. Vibration and
/// Trigger: 0 strong, 1 medium, 2 weak, 3 off. Haptics and triggers the game made are never reshaped: medium
/// and weak use the pad's own power reduction, off drops the commands. Only plain rumble, which the app turns
/// into haptics itself, follows the player's Feel and Studio patch.
/// </summary>
public sealed record BridgeOptions(bool HdRumble = true, NativeMapping? Mapping = null, int Vibration = 0, int Trigger = 0,
    bool Microphone = true, bool MicMuted = false, bool MuteLed = true, bool HeadphoneAuto = true, int HeadphoneVolume = 70,
    DualSenseStudio.App.Models.StudioPatch? Studio = null, RumbleFeel? Feel = null)
{
    /// <summary>reduce_motor_power: low nibble vibration, high nibble triggers, 12.5 % less per step.</summary>
    public byte MotorPower => (byte)(Steps(Vibration) | Steps(Trigger) << 4);
    /// <summary>The pad's headphone volume, 0-0x7F.</summary>
    public byte HeadphoneLevel => (byte)(Math.Clamp(HeadphoneVolume, 0, 100) * 0x7F / 100);
    private static int Steps(int level) => level switch { 1 => 2, 2 => 4, _ => 0 };

    /// <summary>Each nibble the stronger reduction of the game's own value and the player's.</summary>
    public static byte MaxPower(byte game, byte player) =>
        (byte)(Math.Max(game & 0x0F, player & 0x0F) | Math.Max(game & 0xF0, player & 0xF0));
}

/// <summary>Thread-safe counters behind <see cref="GameDrive"/>.</summary>
internal sealed class GameDriveCounter
{
    private static long _sessions;
    private readonly long _session = Interlocked.Increment(ref _sessions);
    private long _features, _commands, _rumble, _triggers, _lights, _haptic, _speaker, _synth;

    public void Feature() => Interlocked.Increment(ref _features);
    /// <summary>48 kHz frames of non-silent game haptics, game speaker sound, or rumble played as haptics.</summary>
    public void Haptic(long frames) => Interlocked.Add(ref _haptic, frames);
    public void Speaker(long frames) => Interlocked.Add(ref _speaker, frames);
    public void Synth(long frames) => Interlocked.Add(ref _synth, frames);

    /// <summary>One USB output report 0x02. Effect mode 0x05 with zero parameters is "off", like 0x00.</summary>
    public void Command(ReadOnlySpan<byte> r)
    {
        Interlocked.Increment(ref _commands);
        if (r.Length < 48) return;
        if (HasRumble(r) && (r[3] | r[4]) != 0) Interlocked.Increment(ref _rumble);
        if ((r[1] & 0x04) != 0 && IsEffect(r[11], r.Slice(12, 10))) Interlocked.Increment(ref _triggers);
        if ((r[1] & 0x08) != 0 && IsEffect(r[22], r.Slice(23, 10))) Interlocked.Increment(ref _triggers);
        if ((r[2] & 0x04) != 0) Interlocked.Increment(ref _lights);
    }

    /// <summary>Rumble emulation (flag0 bits 0-1) or the improved rumble of firmware 2.24+ (byte 39 bit 2).</summary>
    public static bool HasRumble(ReadOnlySpan<byte> r) => (r[1] & 0x03) != 0 || (r.Length > 39 && (r[39] & 0x04) != 0);

    public static bool IsEffect(byte mode, ReadOnlySpan<byte> parameters) => mode is not (0x00 or 0x05) && parameters.ContainsAnyExcept((byte)0);

    public GameDrive Snapshot() => new(_session, Interlocked.Read(ref _features), Interlocked.Read(ref _commands),
        Interlocked.Read(ref _rumble), Interlocked.Read(ref _triggers), Interlocked.Read(ref _lights),
        Interlocked.Read(ref _haptic) / 48, Interlocked.Read(ref _speaker) / 48, Interlocked.Read(ref _synth) / 48);
}

/// <summary>
/// Native DualSense support for a Bluetooth pad: a virtual wired DualSense (USB/IP, attached by
/// usbip-win2) that games drive exactly as they would a cable, and a bridge that hands everything the
/// game authored to the real pad over Bluetooth: input reports to the game; trigger effects, lights and
/// the audio route to the pad; the game's haptic channels and speaker sound as 0x39 audio packets.
/// Nothing is generated here, only carried.
/// </summary>
public sealed class DualSenseBridge : IDisposable
{
    /// <summary>usbip.exe where the usbip-win2 installer put it (any drive), or null when it is not installed.</summary>
    public static string? FindUsbIp()
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var uninstall = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            foreach (var name in uninstall?.GetSubKeyNames() ?? [])
            {
                using var app = uninstall!.OpenSubKey(name);
                if (app?.GetValue("DisplayName") is string display && display.StartsWith("USBip", StringComparison.OrdinalIgnoreCase)
                    && app.GetValue("InstallLocation") is string location && File.Exists(Path.Combine(location, "usbip.exe")))
                    return Path.Combine(location, "usbip.exe");
            }
        }
        var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "USBip", "usbip.exe");
        return File.Exists(fallback) ? fallback : null;
    }
    private readonly ConcurrentQueue<string> _messages = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly ManualResetEventSlim _idle = new(true);
    private readonly Thread _thread;
    private volatile bool _enabled, _stop, _fixHidHide;
    private BridgeOptions _options = new();
    private readonly ConcurrentQueue<int> _profileRequests = new();
    private int _muteTaps;
    private BridgeStatus _status = new();
    private BridgeSession? _session;
    private readonly BridgeHost _host;
    // The start that is under way: turning the bridge off, or closing the app, does not wait for it.
    private CancellationTokenSource? _starting;
    private static string _virtualPath = "";

    public BridgeStatus Status => Volatile.Read(ref _status);
    /// <summary>The real pad's current input while the bridge carries it to a game.</summary>
    public bool CopyInput(PadState pad) => Volatile.Read(ref _session)?.CopyInput(pad) == true;
    /// <summary>The app is about to play its own test on the virtual pad.</summary>
    public void ExpectTest(int ms) => Volatile.Read(ref _session)?.ExpectTest(ms);
    /// <summary>The game is closed: what it left in the pad (trigger effects, motors) is taken back.</summary>
    public void LetGo() => Volatile.Read(ref _session)?.LetGo();
    public bool TryReadMessage(out string? message) => _messages.TryDequeue(out message);
    /// <summary>
    /// HID path of the virtual pad this bridge last plugged in. This app itself must never open it as
    /// its controller: everything it wrote there would be forwarded back to the real pad.
    /// </summary>
    public static string VirtualPath => Volatile.Read(ref _virtualPath);
    internal static void SetVirtualPath(string path) => Volatile.Write(ref _virtualPath, path);

    public DualSenseBridge() : this(new BridgeHost()) { }
    internal DualSenseBridge(BridgeHost host)
    {
        _host = host;
        _thread = new Thread(Run) { IsBackground = true, Name = "DualSense USB bridge" };
        _thread.Start();
    }

    /// <summary>Asks HidHide (one UAC prompt) to allow this app and hide the connected Bluetooth pad.</summary>
    public void FixHidHide() { _fixHidHide = true; _wake.Set(); }
    /// <summary>What came of <see cref="FixHidHide"/>, also when the player declined the prompt.</summary>
    public Action<string>? HidHideAnswered { get; set; }

    /// <summary>The player's native-mode settings; they apply to the running session at once.</summary>
    public void Configure(BridgeOptions options)
    {
        Volatile.Write(ref _options, options);
        if (Volatile.Read(ref _session) is { } session) session.Options = options;
    }

    /// <summary>Fn or mute + D-pad pressed on the pad while a game has it: profile 0-3.</summary>
    public bool TryReadProfileRequest(out int profile) => _profileRequests.TryDequeue(out profile);
    /// <summary>The mute button was tapped on the pad while a game has it.</summary>
    public bool TryReadMuteTap()
    {
        if (Volatile.Read(ref _muteTaps) == 0) return false;
        Interlocked.Decrement(ref _muteTaps);
        return true;
    }

    public void SetEnabled(bool enabled)
    {
        if (_enabled == enabled) return;
        _enabled = enabled;
        if (enabled) _idle.Reset(); else Volatile.Read(ref _starting)?.Cancel();
        _wake.Set();
    }

    /// <summary>Turns the bridge off and waits until the virtual pad is unplugged and gone from Windows.</summary>
    public void StopAndWait(int timeoutMs)
    {
        SetEnabled(false);
        var until = Environment.TickCount64 + timeoutMs;
        _idle.Wait(timeoutMs);
        var path = VirtualPath;
        while (path.Length > 0 && Environment.TickCount64 < until
            && _host.WiredDualSenses().Contains(path, StringComparer.OrdinalIgnoreCase)) Thread.Sleep(50);
    }

    private void Run()
    {
        var last = "";
        var hidHide = HidHideState.Unknown;
        long nextHidHide = 0;
        void Publish(BridgeStatus status)
        {
            status = status with { HidHide = hidHide };
            Volatile.Write(ref _status, status);
            if (status.Detail != last && status.State is not BridgeState.Running) { last = status.Detail; if (status.Detail.Length > 0) _messages.Enqueue(status.Detail); }
        }
        while (!_stop)
        {
            // The registry, HidHide and Windows' device list are asked on every round, and any of them may fail. That must
            // cost one round, not the whole program.
            try { Once(); }
            catch (Exception ex)
            {
                AppLog.Error("Native mode", ex);
                BridgeLog.Write($"bridge: {ex.Message}");
                if (_enabled) Publish(new(BridgeState.Failed, $"DualSense مجازی ساخته نشد: {ex.Message}"));
                if (!_stop) _wake.WaitOne(_host.RetryMs);
            }
        }

        void Once()
        {
            // Also with the bridge off: in compatibility mode the app needs to see the pad just as much.
            if (_fixHidHide)
            {
                _fixHidHide = false;
                string message;
                try { message = _host.FixHidHide(_host.Pad()); }
                catch (Exception ex) { AppLog.Error("HidHide", ex); message = $"HidHide تغییر نکرد: {ex.Message}"; }
                HidHideAnswered?.Invoke(message);
                BridgeLog.Write($"HidHide fix: {message}");
                nextHidHide = 0;
            }
            if (!_enabled) { Publish(new()); last = ""; _idle.Set(); _wake.WaitOne(500); return; }
            if (_host.UsbIp() == null)
            {
                Publish(new(BridgeState.NeedsUsbIp, "برای هپتیک بومی روی بلوتوث، usbip-win2 را نصب کنید؛ تا آن موقع بازی دستهٔ بلوتوث را مستقیم می‌بیند."));
                _wake.WaitOne(_host.RetryMs); return;
            }
            var path = _host.Pad();
            if (Environment.TickCount64 >= nextHidHide)
            {
                var state = _host.HidHide(path);
                if (state != hidHide) BridgeLog.Write($"HidHide: {state}");
                hidHide = state;
                nextHidHide = Environment.TickCount64 + 5000;
            }
            if (path == null)
            {
                Publish(new(BridgeState.WaitingForPad, "DualSense بلوتوثی پیدا نشد؛ با USB بازی مستقیم با دسته کار می‌کند. اگر HidHide دسته را پنهان کرده، DualSense Studio را در فهرست Applications آن بگذارید."));
                _wake.WaitOne(_host.RetryMs * 2 / 5); return;
            }
            Publish(new(BridgeState.Starting, "در حال ساخت DualSense مجازی USB…"));
            BridgeSession? session = null;
            var starting = new CancellationTokenSource();
            Volatile.Write(ref _starting, starting);
            if (!_enabled || _stop) starting.Cancel(); // turned off just before there was anything to cancel
            try
            {
                session = BridgeSession.Start(path, message => _messages.Enqueue(message), options: Volatile.Read(ref _options), host: _host, cancel: starting.Token);
                session.ProfileRequested = _profileRequests.Enqueue;
                session.MuteTapped = () => Interlocked.Increment(ref _muteTaps);
                Volatile.Write(ref _session, session);
                session.Options = Volatile.Read(ref _options);
                if (hidHide is HidHideState.PadVisible or HidHideState.CloakOff)
                    _messages.Enqueue("هشدار: دستهٔ بلوتوث هنوز برای بازی‌ها دیده می‌شود و بازی ممکن است آن را به‌جای دستهٔ مجازی بگیرد (فقط لرزش ساده). دکمهٔ «پنهان کردن با HidHide» را بزنید.");
                _messages.Enqueue("DualSense مجازی وصل شد؛ بازی هپتیک، صدای بلندگو و تریگرهای خودش را از راه بلوتوث به دسته می‌فرستد.");
                while (_enabled && !_stop && session.Alive && !_fixHidHide)
                {
                    Publish(session.Snapshot());
                    _wake.WaitOne(250);
                }
                if (!session.Alive && _enabled) _messages.Enqueue("ارتباط بلوتوث دسته قطع شد؛ DualSense مجازی جدا شد و دوباره تلاش می‌شود.");
            }
            catch (OperationCanceledException) { BridgeLog.Write("bridge start cancelled"); }
            catch (Exception ex)
            {
                BridgeLog.Write($"bridge start failed: {ex.Message}");
                Publish(new(BridgeState.Failed, $"DualSense مجازی ساخته نشد: {ex.Message}"));
                if (!_stop) _wake.WaitOne(_host.RetryMs);
            }
            finally { Volatile.Write(ref _starting, null); Volatile.Write(ref _session, null); session?.Dispose(); }
        }
    }

    public void Dispose()
    {
        if (_stop) return;
        _stop = true;
        Volatile.Read(ref _starting)?.Cancel();
        _wake.Set();
        // Its handles stay open for a thread that is still busy: closing them under it would end the whole program.
        if (_thread.Join(3000)) { _wake.Dispose(); _idle.Dispose(); }
        else AppLog.Warn("The bridge did not stop in time.");
    }
}
