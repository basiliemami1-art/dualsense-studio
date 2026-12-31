using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using DualSenseStudio.App.Models;
using Microsoft.Win32;

namespace DualSenseStudio.App.Services;

/// <summary>What the bridge asks of this PC: the pad, usbip-win2, HidHide and Windows' sound devices. Tests pass one that has none of them.</summary>
internal class BridgeHost
{
    public virtual int Port => UsbIpServer.DefaultPort;
    /// <summary>How long Windows gets to plug the virtual pad in by itself; four times that after it was asked.</summary>
    public virtual int ImportMs => 1500;
    public virtual int WatchMs => 500;
    /// <summary>The pause after a failed start, and between looks for a missing driver or pad.</summary>
    public virtual int RetryMs => 5000;
    public virtual string? UsbIp() => DualSenseBridge.FindUsbIp();
    public virtual string? Pad() => HidNative.FindBluetoothDualSense(null);
    public virtual (IPadInput Input, IPadOutput Output) Open(string path)
    {
        var input = HidInput.Open(path, out var error) ?? throw new InvalidOperationException(error);
        if (HidOutput.OpenBluetoothDualSense(path, out error) is { } output) return (input, output);
        input.Dispose();
        throw new InvalidOperationException(error);
    }
    public virtual (bool Ok, string Message) Attach(CancellationToken cancel) => UsbIpTool.Attach(cancel: cancel);
    public virtual void StopAttempts() => UsbIpTool.StopAttempts();
    public virtual List<string> WiredDualSenses() => HidNative.WiredDualSenses();
    /// <summary>Remembers the default sound devices; the result puts them back and says which had been taken.</summary>
    public virtual Func<List<string>> KeepDefaults() { var before = AudioDefaults.Capture(); return () => AudioDefaults.RestoreIfTakenByController(before); }
    public virtual HidHideState HidHide(string? pad) => HidHideGuard.Check(pad);
    public virtual string FixHidHide(string? pad) => HidHideGuard.Fix(pad).Message;
}

/// <summary>One running bridge: the real pad's handles, the virtual device, its server and the audio lane.</summary>
internal sealed class BridgeSession : IDualSenseLink, IDisposable
{
    private readonly IPadInput _input;
    private readonly IPadOutput _output;
    private readonly BridgeHost _host;
    private readonly VirtualDualSense _device;
    private readonly UsbIpServer _server;
    private readonly BridgeAudio _audio;
    private readonly Thread _reader;
    private readonly Dictionary<byte, byte[]> _features = [];
    private readonly byte[] _route = new byte[48];
    private readonly NativeInputMapper _mapper = new();
    private readonly PadMicrophone _mic = new();
    private readonly Lock _micSwitch = new();
    private volatile bool _alive = true, _micOpen, _micOn, _headphones;
    private BridgeOptions _options;
    private bool _attached;
    private int _disposed;
    private readonly ManualResetEvent _ended = new(false);
    private int _seq, _routeVersion;
    private byte _routeFlags;
    private long _lastCommand;

    public bool Alive => _alive;
    internal Action<int>? ProfileRequested;
    internal Action? MuteTapped;
    /// <summary>The player's settings. A change of intensity or mute state goes to the pad at once.</summary>
    internal BridgeOptions Options
    {
        get => Volatile.Read(ref _options);
        set
        {
            var old = Volatile.Read(ref _options);
            Volatile.Write(ref _options, value);
            if (!value.HdRumble || value.Vibration == 3) _audio.SetRumble(0, 0);
            if (value.HdRumble || value.Vibration == 3) StopMotors();
            // Off takes back what the game has set so far, and on again brings it back: many games set it only once.
            if (old.Trigger == 3 != (value.Trigger == 3)) WriteTriggers();
            if (old.MotorPower != value.MotorPower || old.MicMuted != value.MicMuted || old.MuteLed != value.MuteLed) WriteOwnState();
            if (old.HeadphoneAuto != value.HeadphoneAuto || old.HeadphoneVolume != value.HeadphoneVolume) Interlocked.Increment(ref _routeVersion);
            UpdateMicrophone();
        }
    }
    /// <summary>When the game last wrote an output report (Environment.TickCount64).</summary>
    internal long LastCommand => Volatile.Read(ref _lastCommand);
    internal GameDriveCounter Drive { get; } = new();
    private long _testUntil;
    /// <summary>The app's own haptic test is on its way through the virtual pad: it is not something a game did.</summary>
    internal bool OwnTest => Environment.TickCount64 < Volatile.Read(ref _testUntil);
    internal void ExpectTest(int ms) => Volatile.Write(ref _testUntil, Environment.TickCount64 + ms);
    /// <summary>The pad's microphone is streaming (a game records and the player has not muted it).</summary>
    internal bool MicrophoneOn => _micOn;
    internal PadMicrophone Microphone => _mic;
    /// <summary>Changes when the speaker route has to be sent again (headphones plugged or unplugged, volume).</summary>
    internal int RouteVersion => Volatile.Read(ref _routeVersion);
    /// <summary>Headphones are in the pad's jack and get the sound instead of the speaker.</summary>
    internal bool UseHeadphones => _headphones && Options.HeadphoneAuto;

    private BridgeSession(IPadInput input, IPadOutput output, Action<string> log, BridgeOptions options, BridgeHost host)
    {
        _input = input; _output = output; _options = options; _host = host;
        _audio = new BridgeAudio(this);
        _device = new VirtualDualSense(this);
        try { _server = new UsbIpServer(_device, host.Port); }
        catch (System.Net.Sockets.SocketException ex)
        {
            _device.Dispose(); _audio.Dispose();
            throw new InvalidOperationException($"پورت USB/IP ({host.Port}) در دسترس نیست: {ex.Message}");
        }
        _server.Log += log;
        _server.Log += BridgeLog.Write;
        _device.Trace += BridgeLog.Write;
        _reader = new Thread(ReadLoop) { IsBackground = true, Name = "DualSense Bluetooth input" };
        _reader.Start();
    }

    /// <summary>
    /// Opens the pad and serves the virtual one; attach = false leaves Windows out of it (hardware tests).
    /// hdRumble: plain rumble from a game is played on the voice coils instead of the pad's rumble emulation.
    /// cancel: ends the start itself, which otherwise waits several seconds for Windows.
    /// </summary>
    public static BridgeSession Start(string path, Action<string> log, bool attach = true, bool hdRumble = true, BridgeOptions? options = null,
        BridgeHost? host = null, CancellationToken cancel = default)
    {
        options ??= new(HdRumble: hdRumble);
        host ??= new();
        var (input, output) = host.Open(path);
        BridgeSession session;
        // Without a session nobody would close them, and a busy port is tried again every five seconds.
        try { session = new BridgeSession(input, output, log, options, host); }
        catch { input.Dispose(); output.Dispose(); throw; }
        BridgeLog.Write($"---- bridge started for {path}{(options.HdRumble ? " · plain rumble plays as HD haptics" : "")} · vibration {options.Vibration} · triggers {options.Trigger}");
        try
        {
            // Calibration first: reading it also switches the pad to full Bluetooth reports.
            foreach (var id in new byte[] { 0x05, 0x09, 0x20 })
                lock (session._features) session._features[id] = session.ReadFeature(id) ?? throw new InvalidOperationException($"دسته به گزارش 0x{id:X2} پاسخ نداد.");
            session.WriteOwnState();
            if (!attach) return session;
            cancel.ThrowIfCancellationRequested();
            session._attached = true;
            var restore = host.KeepDefaults();
            var wired = host.WiredDualSenses();
            // usbip-win2 may already reattach on its own; otherwise ask it to.
            if (!WaitImported(session._server, host.ImportMs, cancel))
            {
                var (ok, message) = host.Attach(cancel);
                if (!WaitImported(session._server, ok ? host.ImportMs * 4 : host.ImportMs, cancel)) throw new InvalidOperationException(message.Length > 0 ? message : "ویندوز دستگاه مجازی را وصل نکرد.");
            }
            // Windows may promote the new controller to default playback or recording device while it installs
            // the audio function, sometimes several seconds later; keep watching for a minute.
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var found = false;
                for (var i = 0; i < 120 && session.Alive; i++)
                {
                    if (session._ended.WaitOne(host.WatchMs)) return;
                    // The wired DualSense that was not there before attaching is ours.
                    if (!found && host.WiredDualSenses().Except(wired, StringComparer.OrdinalIgnoreCase).FirstOrDefault() is { } added)
                    {
                        found = true;
                        DualSenseBridge.SetVirtualPath(added);
                        BridgeLog.Write($"virtual pad HID path {added}");
                    }
                    try
                    {
                        var restored = restore();
                        if (restored.Count == 0) continue;
                        BridgeLog.Write($"Windows made the virtual pad the default {string.Join(" and ", restored)} device; previous default restored");
                        log($"ویندوز DualSense مجازی را دستگاه پیش‌فرض {string.Join(" و ", restored.Select(k => k == "playback" ? "پخش" : "ضبط"))} کرده بود؛ دستگاه قبلی برگردانده شد.");
                    }
                    catch (Exception ex) when (ex is COMException or InvalidCastException) { return; }
                }
            });
            return session;
        }
        catch { session.Dispose(); throw; }
    }

    private static bool WaitImported(UsbIpServer server, int ms, CancellationToken cancel)
    {
        var until = Environment.TickCount64 + ms;
        while (!server.Imported && Environment.TickCount64 < until) if (cancel.WaitHandle.WaitOne(50)) break;
        cancel.ThrowIfCancellationRequested();
        return server.Imported;
    }

    internal VirtualDualSense Device => _device;
    internal int Port => _server.Port;

    public BridgeStatus Snapshot() => new(BridgeState.Running,
        _server.Imported ? "DualSense مجازی USB فعال است؛ بازی مستقیم با دسته کار می‌کند." : "در انتظار اتصال دوبارهٔ ویندوز به DualSense مجازی…",
        _device.InputReports, _device.OutputReports, _device.AudioPackets, _audio.Sent, _audio.SpeakerActive, _audio.Underruns,
        Drive: Drive.Snapshot(), Battery: Volatile.Read(ref _battery), Charging: Volatile.Read(ref _charging),
        LastActivity: Volatile.Read(ref _lastActivity), PadPath: _input.Path,
        Source: OwnTest ? FeedbackSource.OwnTest : _audio.GameHapticsActive ? FeedbackSource.GameHaptics : _audio.SynthActive ? FeedbackSource.ConvertedRumble
            : _plainRumble && Environment.TickCount64 - LastCommand < 15000 ? FeedbackSource.PlainRumble : FeedbackSource.Waiting,
        NativeQueueDelay: _audio.NativeQueueDelay, Dropped: _audio.Dropped, Peaks: _audio.Peaks);

    private int _battery = -1;
    private bool _charging;
    private long _lastActivity = Environment.TickCount64;
    private readonly byte[] _activityRef = new byte[64];
    private readonly byte[] _seen = new byte[11];
    private bool _seenAny;

    /// <summary>What the player is pressing now, before the profile's mapping; false until the first report.</summary>
    public bool CopyInput(PadState pad)
    {
        lock (_seen) return _seenAny && InputView.Read(_seen, bluetooth: false, pad);
    }

    private void ReadLoop()
    {
        var report = new byte[128];
        var usb = new byte[64];
        var lastFull = Environment.TickCount64;
        var lastStatus = -1;
        while (_alive)
        {
            // Left behind by a game that ended or crashed, like the rumble that plays as haptics.
            if (_plainRumble && Environment.TickCount64 - LastCommand > BridgeAudio.AbandonedRumbleMs) StopMotors();
            var n = _input.Read(report, 500);
            if (n < 0) { _alive = false; BridgeLog.Write("Bluetooth pad stopped answering (link lost or controller off)"); return; }
            if (n > 0 && Ds5Bluetooth.MicFrame(report.AsSpan(0, n), out var opus))
            {
                // Microphone frames arrive in place of pad state; they never reach the game as input.
                if (_micOn) _mic.Push(opus);
                lastFull = Environment.TickCount64;
            }
            else if (n > 0 && Ds5Bluetooth.InputToUsb(report.AsSpan(0, n), usb))
            {
                lastFull = Environment.TickCount64;
                lock (_seen) { usb.AsSpan(0, _seen.Length).CopyTo(_seen); _seenAny = true; }
                if (PadActivity.Moved(_activityRef, usb)) { usb.CopyTo(_activityRef, 0); Volatile.Write(ref _lastActivity, lastFull); }
                var headphones = (usb[Ds5Bluetooth.UsbStatusByte] & Ds5Bluetooth.HeadphonesConnected) != 0;
                if (headphones != _headphones)
                {
                    _headphones = headphones;
                    Interlocked.Increment(ref _routeVersion);
                    BridgeLog.Write(headphones ? "headphones plugged into the pad" : "headphones unplugged from the pad");
                }
                // The profile's back buttons and options, and the buttons that belong to the app, before the game sees it.
                var options = Options;
                var (profile, muteTapped) = _mapper.Apply(usb, options.Mapping ?? DefaultMapping, lastFull);
                if (profile >= 0) ProfileRequested?.Invoke(profile);
                if (muteTapped && options.MuteLed) MuteTapped?.Invoke();
                _device.PushInput(usb);
                var (percent, charging) = PadActivity.Battery(usb[53]);
                Volatile.Write(ref _battery, percent); Volatile.Write(ref _charging, charging);
                // Battery and jack/USB flags, as the game sees them.
                var status = usb[53] << 8 | usb[Ds5Bluetooth.UsbStatusByte];
                if (status != lastStatus)
                {
                    lastStatus = status;
                    BridgeLog.Write($"pad status: battery level {usb[53] & 0x0F}/10 state {usb[53] >> 4} · flags 0x{usb[Ds5Bluetooth.UsbStatusByte]:X2}");
                }
            }
            else if (Environment.TickCount64 - lastFull > 1500)
            {
                // Back in the short report after a reconnect: the calibration read switches it again.
                _input.GetFeature(0x05);
                lastFull = Environment.TickCount64;
            }
        }
    }

    private static readonly NativeMapping DefaultMapping = new();

    /// <summary>
    /// What the player, not the game, decides: vibration and trigger intensity (the pad's own power
    /// reduction) and the mute light. USB layout: byte 2 flags, 9 mute LED, 37 reduce_motor_power.
    /// </summary>
    private void WriteOwnState()
    {
        var options = Options;
        var usb = new byte[48];
        usb[0] = 0x02;
        usb[2] = 0x40;
        usb[37] = options.MotorPower;
        if (options.MuteLed) { usb[2] |= 0x01; usb[9] = options.MicMuted ? (byte)1 : (byte)0; }
        Write(Ds5Bluetooth.StateFromUsb(NextSeq(), usb));
    }

    /// <summary>The pad streams its microphone only while something records and the player has not muted it.</summary>
    private void UpdateMicrophone()
    {
        // The game opens it and the player mutes it on two threads: the last word to the pad has to be the right one.
        bool want;
        lock (_micSwitch)
        {
            var options = Options;
            want = _micOpen && options.Microphone && !options.MicMuted;
            if (want == _micOn) return;
            _micOn = want;
            _mic.Reset();
            Write(Ds5Bluetooth.MicControl(NextSeq(), want));
        }
        BridgeLog.Write(want ? "pad microphone on" : $"pad microphone off · {_mic.Frames} frames decoded, {_mic.Failed} failed");
    }

    public void MicrophoneOpened(bool open) { _micOpen = open; UpdateMicrophone(); }

    public void ReadMicrophone(Span<byte> pcm)
    {
        if (_micOn) _mic.Read(pcm); else pcm.Clear();
    }

    /// <summary>
    /// The player's settings applied to a game command (USB report 0x02), in place. Intensity "off" removes
    /// trigger effects; the pad's power reduction never drops below the player's; the mute light and, with
    /// headphones in the pad, the output path are the system's, as on a PS5.
    /// </summary>
    internal static void ApplyPlayerSettings(Span<byte> r, BridgeOptions options, bool headphones)
    {
        if (r.Length < 48) return;
        if (options.Trigger == 3)
        {
            if ((r[1] & 0x04) != 0) { r[11] = 0x05; r.Slice(12, 10).Clear(); }
            if ((r[1] & 0x08) != 0) { r[22] = 0x05; r.Slice(23, 10).Clear(); }
        }
        if ((r[2] & 0x40) != 0) r[37] = BridgeOptions.MaxPower(r[37], options.MotorPower);
        if (options.MuteLed && (r[2] & 0x01) != 0) r[9] = options.MicMuted ? (byte)1 : (byte)0;
        if (headphones && options.HeadphoneAuto)
        {
            if ((r[1] & 0x80) != 0) r[8] &= 0xCF;                    // output path 0: both channels to the headphones
            if ((r[1] & 0x10) != 0) r[5] = options.HeadphoneLevel;
        }
    }

    private byte[]? ReadFeature(byte id)
    {
        var bluetooth = _input.GetFeature(id);
        if (bluetooth == null) return null;
        var usb = new byte[VirtualDualSense.FeatureSize(id)];
        bluetooth.AsSpan(0, Math.Min(bluetooth.Length, usb.Length)).CopyTo(usb);
        // Pairing info carries the pad's address; flip its locally administered bit so the virtual pad
        // never looks like the same controller to software that tracks pads by address.
        if (id == 0x09 && usb.Length > 6) usb[6] ^= 0x02;
        return usb;
    }

    // ---------------------------------------------------------------- IDualSenseLink
    public byte[]? GetFeature(byte id)
    {
        Drive.Feature();
        lock (_features) if (_features.TryGetValue(id, out var cached)) return cached;
        return ReadFeature(id);
    }

    public void Output(ReadOnlySpan<byte> report)
    {
        if (report.Length < 9 || report[0] != 0x02) return;
        lock (_state) { if (!_over) Forward(report); }
    }

    private void Forward(ReadOnlySpan<byte> report)
    {
        TraceOutput(report);
        Drive.Command(report);
        Volatile.Write(ref _lastCommand, Environment.TickCount64);
        // Remember where the game itself routes its audio (before the player's settings change the command),
        // to replay it when the speaker starts after silence or the headphones are unplugged.
        lock (_route)
        {
            var flags = report[1];
            if ((flags & 0x10) != 0) _route[5] = report[5];
            if ((flags & 0x20) != 0) _route[6] = report[6];
            if ((flags & 0x40) != 0) _route[7] = report[7];
            if ((flags & 0x80) != 0) _route[8] = report[8];
            _routeFlags |= (byte)(flags & 0xF0);
        }
        if (report.Length >= 48)
        {
            if ((report[1] & 0x04) != 0) { _triggers[1] |= 0x04; report.Slice(11, 11).CopyTo(_triggers.AsSpan(11)); }
            if ((report[1] & 0x08) != 0) { _triggers[1] |= 0x08; report.Slice(22, 11).CopyTo(_triggers.AsSpan(22)); }
        }
        var options = Options;
        var own = report.ToArray();
        ApplyPlayerSettings(own, options, _headphones);
        report = own;
        if (report.Length >= 48 && GameDriveCounter.HasRumble(report))
        {
            // Vibration switched off by the player: the rumble goes nowhere, the rest of the command does.
            if (options.Vibration == 3)
            {
                _audio.SetRumble(0, 0);
                StopMotors();
                if (WithoutRumble(report) is not { } silent) return;
                report = silent;
            }
            // A game that only knows plain rumble: its own motor levels, played on the voice coils as
            // HD haptics instead of the pad's coarse rumble emulation. A game that also streams haptics
            // authored both, so it gets exactly what it sent.
            else if (options.HdRumble && !_audio.GameHapticsActive)
            {
                // The pad's own motors may still run from when this went to them: nothing else would stop them.
                StopMotors();
                _audio.SetRumble(report[4], report[3]);
                if (WithoutRumble(report) is not { } rest) return; // the report carried nothing else
                report = rest;
            }
            else
            {
                _audio.SetRumble(0, 0);
                // Played by the pad's own rumble emulation (HD conversion off, or alongside the game's haptics).
                // The motors keep their level until the next command, as on the pad itself.
                _motorFlags = ((byte)(report[1] & 0x03), (byte)(report[39] & 0x04));
                _plainRumble = (report[3] | report[4]) != 0;
            }
        }
        Send(report);
    }

    private volatile bool _plainRumble;
    // How the game drove the pad's own motors: they are stopped in the same way.
    private (byte First, byte Third) _motorFlags;
    // The trigger effects as the game last set them, in its own report. They and the motors stay in the pad until
    // something takes them back, so pausing, unplugging and closing have to.
    private readonly byte[] _triggers = new byte[48];
    // The game commands on one thread, the player's settings change on another, and the end comes on a third: one at a
    // time, or a command under way could switch on again what the end had just taken back.
    private readonly object _state = new();
    private bool _over;
    private bool TriggersSet => GameDriveCounter.IsEffect(_triggers[11], _triggers.AsSpan(12, 10)) || GameDriveCounter.IsEffect(_triggers[22], _triggers.AsSpan(23, 10));

    /// <summary>A command for the pad's state. One that the radio missed is said again: games send most of them only once.</summary>
    private void Send(ReadOnlySpan<byte> usb)
    {
        var report = Ds5Bluetooth.StateFromUsb(NextSeq(), usb);
        if (!Write(report)) Write(report);
    }

    private void WriteTriggers()
    {
        lock (_state)
        {
            if (_over || !TriggersSet) return;
            var usb = _triggers.ToArray();
            usb[0] = 0x02;
            ApplyPlayerSettings(usb, Options, false);
            Send(usb);
        }
    }

    private void StopMotors()
    {
        lock (_state)
        {
            if (_over || !_plainRumble) return;
            _plainRumble = false;
            var usb = Command0x02(_motorFlags.First);
            usb[39] = _motorFlags.Third;
            Send(usb);
        }
    }

    /// <summary>Takes back every trigger effect and motor level a game left in the pad.</summary>
    internal void LetGo()
    {
        lock (_state)
        {
            StopMotors();
            if (_over || !TriggersSet) return;
            _triggers.AsSpan(11, 22).Clear();
            var usb = Command0x02(0x0C);
            usb[11] = usb[22] = 0x05;
            Send(usb);
        }
    }

    private static byte[] Command0x02(byte flags) { var usb = new byte[48]; usb[0] = 0x02; usb[1] = flags; return usb; }

    /// <summary>
    /// A game command minus its plain rumble: no emulation bits (so the pad keeps audio haptics on), no
    /// improved-rumble bit, motors zero. Null when nothing else was in it.
    /// </summary>
    internal static byte[]? WithoutRumble(ReadOnlySpan<byte> report)
    {
        var rest = report.ToArray();
        rest[1] &= 0xFC;
        rest[39] &= 0xFB;
        rest[3] = rest[4] = 0;
        return rest[1] == 0 && rest[2] == 0 && rest[39] == 0 ? null : rest;
    }

    // One line per distinct game command: rumble emulation bits and motors mean the game fell back to
    // plain rumble; trigger modes and the audio route show what it drives natively.
    private string _lastOutput = "";
    private long _outputWindow, _outputLines, _outputSkipped;
    private void TraceOutput(ReadOnlySpan<byte> r)
    {
        var f0 = r[1]; var f1 = r[2];
        var parts = new List<string> { $"flags 0x{f0:X2}/0x{f1:X2}" };
        if ((f0 & 0x03) != 0) parts.Add($"RUMBLE {((f0 & 0x02) != 0 ? "instead of haptics" : "emulation")} L={r[4]} R={r[3]}");
        if (r.Length > 39 && (r[39] & 0x04) != 0) parts.Add($"improved rumble L={r[4]} R={r[3]}");
        if ((f0 & 0x04) != 0 && r.Length > 21) parts.Add($"R2 effect 0x{r[11]:X2} [{Convert.ToHexString(r.Slice(12, 10))}]");
        if ((f0 & 0x08) != 0 && r.Length > 32) parts.Add($"L2 effect 0x{r[22]:X2} [{Convert.ToHexString(r.Slice(23, 10))}]");
        if ((f0 & 0x80) != 0) parts.Add($"audio route 0x{r[8]:X2} (path {(r[8] >> 4) & 3})");
        if ((f0 & 0x20) != 0) parts.Add($"speaker volume {r[6]}");
        if ((f0 & 0x10) != 0) parts.Add($"headphone volume {r[5]}");
        if ((f1 & 0x04) != 0 && r.Length > 47) parts.Add($"lightbar {r[45]},{r[46]},{r[47]}");
        if ((f1 & 0x10) != 0 && r.Length > 44) parts.Add($"player lights 0x{r[44]:X2}");
        if ((f1 & 0x40) != 0 && r.Length > 37) parts.Add($"motor power 0x{r[37]:X2}");
        var line = string.Join(" · ", parts);
        if (line == _lastOutput) return;
        _lastOutput = line;
        var now = Environment.TickCount64;
        if (now - _outputWindow > 1000) { if (_outputSkipped > 0) BridgeLog.Write($"(+{_outputSkipped} more game commands)"); _outputWindow = now; _outputLines = _outputSkipped = 0; }
        if (++_outputLines > 15) { _outputSkipped++; return; }
        BridgeLog.Write("game: " + line);
    }

    public void Audio(ReadOnlySpan<byte> pcm) => _audio.Feed(pcm);
    public void LinkClosed() { _audio.Flush(true); LetGo(); }
    public void AudioStopped() { _audio.Flush(false); BridgeLog.Write("game audio stream stopped"); }

    // ---------------------------------------------------------------- shared with the audio lane
    internal int NextSeq() => Interlocked.Increment(ref _seq) & 0xF;
    internal bool Write(ReadOnlySpan<byte> report) => _output.Write(report, 30, out _);

    /// <summary>The game's own speaker route, or the default speaker route when it never set one.</summary>
    internal (byte[] Report, bool Headphone) SpeakerRoute()
    {
        var options = Options;
        lock (_route)
        {
            var usb = new byte[48];
            usb[0] = 0x02;
            if (UseHeadphones)
            {
                // Headphones in the pad: both channels to the jack at the player's volume, power level kept.
                usb[1] = 0x80 | 0x10; usb[2] = 0x40 | 0x02;
                usb[5] = options.HeadphoneLevel;
                usb[8] = (byte)(((_routeFlags & 0x80) != 0 ? _route[8] : 0x0C) & 0xCF);
                usb[37] = options.MotorPower;
                return (Ds5Bluetooth.StateFromUsb(NextSeq(), usb), true);
            }
            if ((_routeFlags & 0x80) == 0) return (Ds5Bluetooth.AudioSetup(NextSeq(), true, options.MotorPower), false);
            usb[1] = _routeFlags;
            _route.AsSpan(5, 4).CopyTo(usb.AsSpan(5));
            // Output path bits 4-5: 3 is the speaker, the others use the headphone jack.
            return (Ds5Bluetooth.StateFromUsb(NextSeq(), usb), (_route[8] >> 4 & 3) != 3);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _alive = false;
        _ended.Set();
        BridgeLog.Write($"---- bridge stopped · input {_device?.InputReports} · game commands {_device?.OutputReports} · game audio {_device?.AudioPackets} ms · Bluetooth audio packets {_audio.Sent}");
        _server?.Dispose();
        // Closing the server unplugs the pad; without this usbip-win2 would keep trying to plug it back in.
        if (_attached) _host.StopAttempts();
        _reader?.Join(1500);
        _device?.Dispose();
        _audio.Dispose();
        lock (_state) { LetGo(); _over = true; }
        _input.Dispose();
        _output.Dispose();
    }
}
