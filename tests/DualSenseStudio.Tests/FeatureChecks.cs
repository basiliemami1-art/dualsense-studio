using System.Buffers.Binary;
using System.Diagnostics;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;
using Nefarius.ViGEm.Client.Targets.DualShock4;

/// <summary>Checks for the 1.7 and 1.8 features: timed rumble, rich synth, trigger effects, DSU, localization, settings backup.</summary>
internal static class FeatureChecks
{
    public static void Run(Action<bool, string> check)
    {
        StudioChecks.Run(check);
        Timeline(check);
        BridgeTiming(check);
        AudioWorker(check);
        check(new EngineStatus(OutputKind: VirtualPadKind.DualShock4).OutputName == "DualShock 4"
            && new EngineStatus().OutputName == "Xbox 360"
            && new EngineStatus(Native: true, Bridge: new(BridgeState.Running)) is { BluetoothNative: true, OutputName: "DualSense" },
            "Output status follows the selected emulation and native Bluetooth bridge");
        Synth(check);
        Triggers(check);
        check(new TriggerZone(9, 0, 15).Normalized(true) == new TriggerZone(7, 8, 8)
            && new TriggerZone(8, 3, 0).Normalized(false) == new TriggerZone(8, 8, 1),
            "Trigger preview and HID share force, weapon and resistance limits");
        Dsu(check);
        Localization(check);
        Settings(check);
        Catalog(check);
        Misc(check);
    }

    private static void BridgeTiming(Action<bool, string> check)
    {
        var rumble = new BridgeRumble();
        var output = new byte[Ds5Bluetooth.HapticBytes];
        var now = Stopwatch.GetTimestamp();
        var ms = Stopwatch.Frequency / 1000;
        rumble.Push(255, 0, now - 15 * ms);
        rumble.Push(0, 0, now - 10 * ms);
        check(rumble.Render(now, false, null, output) && output.Take(24).All(b => b == 0) && output.Skip(60).Any(b => b != 0),
            "Bluetooth bridge preserves a 5 ms pulse and its leading silence");
        rumble.Push(0, 255, now);
        check(!rumble.Render(now + 21 * ms, true, null, output) && !rumble.Render(now + 42 * ms, false, null, output),
            "Native takeover clears synthesized pulses and filter history");

        // A Studio patch shapes the bridge's converted rumble too, and its release outlives the motor stop.
        var studio = new BridgeRumble();
        var patch = new DualSenseStudio.App.Models.StudioPatch(true, Release: 300);
        studio.Push(255, 255, now - 15 * ms);
        studio.Push(0, 0, now - 5 * ms);
        check(studio.Render(now, false, patch, output) && studio.Render(now + 21 * ms, false, patch, output) && output.Any(b => b != 0),
            "Bluetooth bridge plays the Studio patch, including its release tail");
    }

    private sealed class FakeCapture : IGameCapture
    {
        private readonly AutoResetEvent _signal = new(true);
        public WaitHandle Available => _signal;
        public void Pull(BassBuffer buffer) => buffer.Write([.5f]);
        public void Dispose() => _signal.Dispose();
    }

    private static void AudioWorker(Action<bool, string> check)
    {
        var buffer = new BassBuffer();
        buffer.Write(Enumerable.Range(0, 2500).Select(i => (float)i).ToArray());
        var samples = new float[2400];
        buffer.Read(samples);
        check(samples[0] == 100 && samples[^1] == 2499, "Audio buffer retains only the most recent 50 ms");
        buffer.Write([1, 2]);
        buffer.Read(samples);
        check(samples[^2] == 1 && samples[^1] == 2 && samples[..^2].All(v => v == 0), "Audio underrun pads with silence");

        using var started = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        using var worker = new GameAudioWorker(_ => { }, pid =>
        {
            if (pid == 1) { started.Set(); resume.Wait(3000); }
            return new FakeCapture();
        });
        worker.Select(1);
        var opening = started.Wait(2000);
        var switched = worker.Select(2);
        resume.Set();
        check(opening && switched == null && SpinWait.SpinUntil(() => worker.Select(2) != null, 2000),
            "A slow activation leaves the render thread free and switching games discards the stale result");
        check(SpinWait.SpinUntil(() =>
        {
            var active = worker.Select(2);
            if (active == null) return false;
            active.Read(samples);
            return samples[^1] == .5f;
        }, 2000), "Capture events deliver the selected process to the render buffer");
        check(worker.Select(0) == null, "Disabling game audio detaches the buffer immediately");
    }

    private static float Peak(ReadOnlySpan<float> samples)
    {
        var peak = 0f;
        foreach (var s in samples) peak = Math.Max(peak, Math.Abs(s));
        return peak;
    }

    private static void Timeline(Action<bool, string> check)
    {
        var ticksPerFrame = Stopwatch.Frequency / 48000.0;
        var now = Stopwatch.GetTimestamp();
        const int frames = 480; // 10 ms
        var timeline = new RumbleTimeline();
        // A command that came in the middle of the block lands in the middle, not at its start.
        timeline.Push(1, 1, now + Stopwatch.Frequency, now - (long)(frames / 2 * ticksPerFrame));
        var left = new float[frames]; var right = new float[frames];
        timeline.Render(new RumbleSynth(), left, right, now, ticksPerFrame);
        check(Peak(left.AsSpan(0, frames / 2 - 2)) == 0 && Peak(left.AsSpan(frames - 120)) > 0,
            "Timed rumble: a command starts at its own sample offset inside the block");
        check(timeline.Pending == 0 && timeline.Level == 1, "Timed rumble: the command is consumed and its level reported");

        // A 4 ms pulse between two blocks is not lost (the old per-packet read dropped it).
        timeline = new RumbleTimeline();
        var synth = new RumbleSynth();
        var start = Stopwatch.GetTimestamp();
        var pulseAt = start + (long)(100 * ticksPerFrame);
        timeline.Push(1, 0, pulseAt + (long)(192 * ticksPerFrame), pulseAt);
        timeline.Push(0, 0, 0, pulseAt + (long)(192 * ticksPerFrame));
        left = new float[frames]; right = new float[frames];
        timeline.Render(synth, left, right, start + (long)(frames * ticksPerFrame), ticksPerFrame);
        check(Peak(left) > 0.05f && timeline.Level == 0, "Timed rumble: a pulse shorter than a packet is played and ends on time");

        timeline.Push(1, 1, long.MaxValue, 0);
        timeline.Clear();
        check(timeline.Pending == 0, "Timed rumble: Clear drops queued commands");
    }

    private static void Synth(Action<bool, string> check)
    {
        float EarlyPeak(HapticStyle style)
        {
            var synth = new RumbleSynth { Style = style };
            var l = new float[144]; var r = new float[144]; // first 3 ms after a hit
            synth.Render(1, 1, l, r);
            return Math.Max(Peak(l), Peak(r));
        }
        check(EarlyPeak(HapticStyle.Rich) > EarlyPeak(HapticStyle.Classic) * 1.5f, "Rich haptics: a sudden hit starts with an attack click");

        var quiet = new RumbleSynth { Style = HapticStyle.Rich };
        var ql = new float[4800]; var qr = new float[4800];
        quiet.Render(0, 0, ql, qr);
        check(Peak(ql) == 0 && Peak(qr) == 0 && !quiet.Active, "Rich haptics: silence stays exactly silent");

        var tuned = new RumbleSynth { LowHz = 30 };
        var tl = new float[48000]; var tr = new float[48000];
        tuned.Render(1, 0, tl, tr);
        var crossings = 0;
        for (var i = 24001; i < 48000; i++) if (tl[i - 1] < 0 && tl[i] >= 0) crossings++;
        check(crossings is >= 14 and <= 16, "Haptic frequency setting changes the heavy lane's pitch (30 Hz → 15 cycles per 0.5 s)");

        check(HapticPatterns.SweepSteps.First() == 30 && HapticPatterns.SweepSteps.Last() == 400
            && HapticPatterns.SweepFrequency(0) == 30 && HapticPatterns.SweepFrequency(HapticPatterns.SweepFrames - 1) == 400,
            "Frequency sweep runs from 30 to 400 Hz");
    }

    private static void Triggers(Action<bool, string> check)
    {
        var weapon = DualSenseEffects.TriggerPreset(4, new TriggerZone(3, 6, 5), new TriggerZone(2, 6, 8));
        var zones = (ushort)((1 << 2) | (1 << 6));
        check(weapon[0] == 0x0c && weapon[10] == 0x25 && weapon[11] == (byte)zones && weapon[12] == (byte)(zones >> 8) && weapon[13] == 7,
            "Weapon trigger (0x25): start/end bits and force on R2");
        check(weapon[21] != 0x25, "Weapon preset keeps L2 as a resistance zone");

        var effect = new byte[11];
        DualSenseEffects.Weapon(effect, new TriggerZone(0, 99, 0));
        check(effect[1] == unchecked((byte)((1 << 2) | (1 << 8))) && effect[2] == (byte)(((1 << 2) | (1 << 8)) >> 8) && effect[3] == 0,
            "Weapon trigger values are clamped into range");

        DualSenseEffects.Vibration(effect, 2, 8, 70);
        var active = BinaryPrimitives.ReadUInt16LittleEndian(effect.AsSpan(1));
        var amplitudes = BinaryPrimitives.ReadUInt32LittleEndian(effect.AsSpan(3));
        check(effect[0] == 0x26 && active == 0b1111111100 && ((amplitudes >> 6) & 7) == 7 && (amplitudes & 0x3F) == 0 && effect[9] == 70,
            "Vibration trigger (0x26): positions, amplitude and frequency");
        DualSenseEffects.Vibration(effect, 2, 0, 70);
        check(effect[0] == 0x05, "Vibration with no amplitude releases the trigger");

        var vibe = DualSenseEffects.TriggerVibration(4, 0);
        check(vibe[10] == 0x05 && vibe[21] == 0x26 && vibe[30] == 35, "Trigger rumble: L2 buzzes with the heavy motor, R2 released when the light one is still");
        check(DualSenseEffects.TriggerPreset(5)[10] == 0x05, "Trigger rumble mode starts with both triggers released");
    }

    private static void Dsu(Action<bool, string> check)
    {
        bool Sealed(byte[] packet)
        {
            var crc = BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(8));
            var copy = (byte[])packet.Clone();
            copy.AsSpan(8, 4).Clear();
            return DsuServer.Crc32(copy) == crc;
        }
        check(DsuServer.Crc32("123456789"u8) == 0xCBF43926, "DSU CRC-32 matches the standard check value");

        var version = DsuServer.BuildVersion(7);
        check(version.Length == 22 && version.AsSpan(0, 4).SequenceEqual("DSUS"u8) && BinaryPrimitives.ReadUInt16LittleEndian(version.AsSpan(4)) == 1001
            && BinaryPrimitives.ReadUInt16LittleEndian(version.AsSpan(6)) == 6 && BinaryPrimitives.ReadUInt32LittleEndian(version.AsSpan(16)) == 0x100000 && Sealed(version),
            "DSU version reply: header, length, type and CRC");

        var frame = new DsuFrame(new PadState { A = true, Up = true, LeftX = 1, RightTrigger = 1 }, 0, 1, 0, 10, -20, 30, true, 50, false);
        var info0 = DsuServer.BuildInfo(7, frame, 0, true);
        var info1 = DsuServer.BuildInfo(7, frame, 1, true);
        var gone = DsuServer.BuildInfo(7, frame, 0, false);
        check(info0.Length == 32 && info0[21] == 2 && info0[23] == 2 && info0[30] == 0x03 && info1[20] == 1 && info1[21] == 0 && Sealed(info0) && Sealed(info1),
            "DSU info: slot 0 connected over Bluetooth with its battery, other slots empty");
        check(gone[20] == 0 && gone[21] == 0 && gone[30] == 0 && Sealed(gone), "DSU info: slot 0 is empty without a controller");

        var data = new byte[100];
        DsuServer.BuildData(data, frame, 7, 42, 123456);
        var m = data.AsSpan(20);
        check(Sealed(data) && m[11] == 1 && BinaryPrimitives.ReadUInt32LittleEndian(m[12..]) == 42 && (m[16] & 0x10) != 0 && (m[17] & 0x40) != 0
            && m[20] == 255 && m[34] == 255 && BinaryPrimitives.ReadUInt64LittleEndian(m[48..]) == 123456
            && BinaryPrimitives.ReadSingleLittleEndian(m[60..]) == 1 && BinaryPrimitives.ReadSingleLittleEndian(m[72..]) == -20,
            "DSU data packet: buttons, sticks, timestamp, accelerometer and gyro in place");
        check(DsuServer.Battery(100, true) == 0xEF && DsuServer.Battery(50, true) == 0xEE && DsuServer.Battery(5, false) == 0x01 && DsuServer.Battery(-1, false) == 0,
            "DSU battery levels");

        // Loopback round trip: a client asks for data and gets a 100-byte frame back.
        using var server = new DsuServer(0);
        using var client = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        client.Client.ReceiveTimeout = 2000;
        var request = new byte[28];
        "DSUC"u8.CopyTo(request);
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(4), 1001);
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(6), (ushort)(request.Length - 16));
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(16), 0x100002);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(8), DsuServer.Crc32(request));
        client.Send(request, request.Length, new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, server.Port));
        var until = DateTime.UtcNow.AddSeconds(2);
        while (server.Clients == 0 && DateTime.UtcNow < until) Thread.Sleep(10);
        server.Publish(frame);
        System.Net.IPEndPoint? from = null;
        byte[] reply = [];
        try { reply = client.Receive(ref from); } catch (System.Net.Sockets.SocketException) { }
        check(reply.Length == 100 && BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(16)) == 0x100002, "DSU server answers a data request on loopback");
    }

    private static void Localization(Action<bool, string> check)
    {
        using var stream = typeof(Loc).Assembly.GetManifestResourceStream("DualSenseStudio.App.Localization.en.json");
        var json = stream == null ? "{}" : new StreamReader(stream).ReadToEnd();
        var table = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];
        check(table.Count > 500 && table.Values.All(v => !Loc.HasPersian(v) || v == "فارسی"), "English table ships embedded and contains no Persian text");
        var holes = new System.Text.RegularExpressions.Regex(@"\{\d+\}");
        check(table.All(kv => holes.Matches(kv.Key).Select(x => x.Value).Order().SequenceEqual(holes.Matches(kv.Value).Select(x => x.Value).Order())),
            "Every English string keeps its placeholders");

        Loc.Load(json);
        Loc.Set(true);
        try
        {
            check(Loc.T("وضعیت") == "Status", "Exact UI text is translated");
            check(Loc.T("نسخهٔ 1.7.0 دانلود شده و با اجرای دوباره نصب می‌شود.") == "Version 1.7.0 is downloaded and installs on the next start.",
                "Text with a value is translated through its pattern");
            check(Loc.T("لرزش: بازی · بم 40٪ · ریز 10٪") == "Rumble: game · heavy 40% · light 10%", "Values inside a pattern are kept");
            check(Loc.T("بازی در حال لرزاندن دسته است · 47 بسته در ثانیه · لرزش بازی ← هپتیک · 3 ارسال ناموفق")
                == "The game is vibrating the controller · 47 packets per second · game rumble → haptics · 3 failed sends", "A sentence with a dot of its own survives in a joined list");
            check(Loc.T("لرزش بازی ← هپتیک · بازی در حال لرزاندن دسته است · 47 بسته در ثانیه")
                == "game rumble → haptics · The game is vibrating the controller · 47 packets per second", "… wherever it stands in the list");
            check(Loc.T("Hello") == "Hello" && Loc.T("") == "", "Text without Persian is left alone");
            check(Loc.T("وضعیت\nبازی‌ها").Split('\n').SequenceEqual(["Status", "Games"]), "Multi-line text is translated line by line");
            Loc.Set(false);
            check(Loc.T("وضعیت") == "وضعیت", "Persian mode shows the original text");
        }
        finally { Loc.Set(false); }
    }

    private static void Settings(Action<bool, string> check)
    {
        var folder = Path.Combine(Path.GetTempPath(), "gp-settings-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(folder, "settings.json");
            var store = new SettingsStore(path);
            check(store.Save(new AppSettings(RumblePercent: 40)) && store.Save(new AppSettings(RumblePercent: 55)) && File.Exists(store.BackupPath),
                "Settings save keeps a backup of the previous good file");
            File.WriteAllText(path, "{ broken");
            var loaded = store.Load();
            check(loaded.RumblePercent == 40 && store.LoadNote.Length > 0 && Directory.GetFiles(folder, "settings.corrupt-*.json").Length == 1,
                "A damaged settings file is kept aside and the backup is loaded");
            // Held by another program: waited for, and never taken for damaged or lost.
            store.Save(new AppSettings(RumblePercent: 10)); store.Save(new AppSettings(RumblePercent: 90));
            var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            var free = Task.Run(async () => { await Task.Delay(300); held.Dispose(); });
            check(store.Load().RumblePercent == 90 && store.LoadNote.Length == 0, "A settings file that is held for a moment is waited for");
            free.Wait();
            AppSettings older;
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                older = store.Load();
                check(older.RumblePercent == 10 && store.LoadNote.Length > 0 && !store.Save(older with { RumblePercent = 20 }), "A settings file that stays held gives way to the backup and is not replaced");
            }
            check(store.Save(older) && new SettingsStore(path).Load().RumblePercent == 90, "Without a change the newer file stays in place");
            check(store.Save(older with { RumblePercent = 20 }) && new SettingsStore(path).Load().RumblePercent == 20
                && Directory.GetFiles(folder, "settings.unread-*.json") is [var unread] && new SettingsStore(unread).Load().RumblePercent == 90
                && Directory.GetFiles(folder, "settings.corrupt-*.json").Length == 1, "After a change the newer file is kept beside the new one");
            File.Delete(store.BackupPath);
            File.WriteAllText(path, "nonsense");
            check(store.Load().RumblePercent == new AppSettings().RumblePercent, "Damaged settings without a backup fall back to defaults");
        }
        finally { try { Directory.Delete(folder, true); } catch { } }
    }

    private static void Catalog(Action<bool, string> check)
    {
        var defaults = GameCatalog.Current;
        check(defaults.NativeGames.Length > 10 && defaults.NotGames.Length > 0 && defaults.Tools.Length > 0, "Built-in game list loads from the embedded file");
        var merged = GameCatalog.Merge(GameCatalog.Parse("""{"nativeGames":["a.exe","B.exe"],"notGames":[],"tools":[]}"""),
            GameCatalog.Parse("""{ "nativeGames": ["b.exe", "c.exe"], /* comment */ }"""));
        check(merged.NativeGames.Length == 3 && merged.NativeGames.Contains("c.exe"), "User game list adds to the defaults without duplicates");
    }

    private static void Misc(Action<bool, string> check)
    {
        check(VirtualPadService.DPad(true, false, true, false) == DualShock4DPadDirection.Northwest
            && VirtualPadService.DPad(false, true, false, false) == DualShock4DPadDirection.South
            && VirtualPadService.DPad(true, true, false, false) == DualShock4DPadDirection.None,
            "DualShock 4 D-pad: diagonals, single directions and opposite presses");
        check(VirtualPadService.ByteAxis(-1) == 0 && VirtualPadService.ByteAxis(1) == 255 && VirtualPadService.ByteAxis(0) == 128, "DualShock 4 stick range");
        check(ControllerEngine.RestartDelayMs(1) == 500 && ControllerEngine.RestartDelayMs(2) == 1000 && ControllerEngine.RestartDelayMs(50) == 10_000,
            "Engine restart backs off from 0.5 s to at most 10 s");

        var mixer = new RumbleMixer();
        mixer.Receive(255, 0);
        mixer.Receive(0, 0);
        mixer.Receive(0, 128);
        var timed = new List<(ushort Low, ushort High, long At)>();
        var sends = 0;
        mixer.Tick(Environment.TickCount64, new AppSettings(RumblePercent: 100), true, (_, _, _) => { sends++; return true; }, (l, h, _, at) => timed.Add((l, h, at)));
        check(timed.Count == 3 && timed[0].Low > 0 && timed[1].Low == 0 && timed[2].High > 0 && timed[0].At <= timed[2].At && sends == 0,
            "Mixer hands every rumble command to the HD lane in order with its time");
    }
}
