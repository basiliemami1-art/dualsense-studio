using System.Runtime.InteropServices;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;

internal static class HardwareProbe
{
    public static async Task Run()
    {
        var config = new AppSettings(RumblePercent: 35, PollingHz: 120);
        using var engine = new ControllerEngine(config);
        async Task Wait(Func<EngineStatus, bool> condition, string name)
        {
            var until = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < until)
            {
                if (condition(engine.Frame.Status)) { Console.WriteLine($"HARDWARE PASS {name}"); return; }
                await Task.Delay(100);
            }
            throw new Exception($"Hardware timeout: {name}: {engine.Frame.Status}");
        }
        await Wait(s => s.Connected && s.VirtualConnected && s.PlayerIndex >= 0 && s.PollHz >= 60, "DualSense identified and virtual output ready");
        var s = engine.Frame.Status;
        Console.WriteLine($"Device={s.Device}; transport={s.Transport}; battery={s.Battery}; rumble={s.Rumble}; LED={s.Led}; rate={s.PollHz:0.0}");
        var index = (uint)s.PlayerIndex;
        try
        {
            var feedbackStart = s.FeedbackCount;
            if (XInputSetState(index, new() { Left = 18000, Right = 12000 }) != 0) throw new Exception("XInputSetState failed");
            await Wait(v => v.FeedbackCount > feedbackStart && !v.Feedback.Contains("ناموفق") && v.Feedback.Contains("بازی"), "Real XInput feedback callback reaches SDL rumble");
            if (XInputSetState(index, new()) != 0) throw new Exception("XInput stop failed");
            await Wait(v => v.Feedback.Contains("بم 0٪") && v.Feedback.Contains("ریز 0٪"), "Zero feedback stops physical rumble");
            engine.Configure(config with { AdaptiveTriggerMode = 1 });
            await Task.Delay(450);
            engine.Configure(config);
            await Task.Delay(600);
            while (engine.TryReadMessage(out var message))
            {
                Console.WriteLine($"HARDWARE LOG {message}");
                if (message?.Contains("ارسال نشد") == true) throw new Exception(message);
            }
            Console.WriteLine("HARDWARE PASS short mild trigger preset and release accepted by SDL");
            engine.Configure(config with { NativeHapticsPassthrough = true });
            await Wait(v => v.Native && !v.VirtualConnected && !v.Connected, "Native mode releases both SDL and virtual controller");
            engine.Reconnect();
            await Task.Delay(700);
            if (engine.Frame.Status.VirtualConnected) throw new Exception("Reconnect escaped native mode");
            Console.WriteLine("HARDWARE PASS reconnect cannot recreate Xbox in native mode");
            engine.Configure(config);
            await Wait(v => v.Connected && v.VirtualConnected && !v.Native, "Compatibility mode reconnects DualSense");
            engine.ToggleVirtual();
            await Wait(v => v.Connected && v.ManualOff && !v.VirtualConnected, "Manual disconnect keeps physical preview alive");
            engine.ToggleVirtual();
            await Wait(v => v.VirtualConnected && !v.ManualOff, "Virtual output reconnects after manual disconnect");
        }
        finally { XInputSetState(index, new()); engine.StopEffects(); }
    }
    /// <summary>
    /// About one second of mild 150 Hz haptics over Bluetooth report 0x39, then silence.
    /// Proves the pad accepts the packets at the 21.33 ms pace.
    /// </summary>
    public static async Task BluetoothHaptics()
    {
        using var hid = HidOutput.OpenBluetoothDualSense(null, out var why) ?? throw new Exception($"No Bluetooth DualSense: {why}");
        Console.WriteLine($"BT HID: {hid.Path}");
        var decimator = new HapticDecimator();
        var left = new float[1024]; var right = new float[1024];
        var haptic = new byte[Ds5Bluetooth.HapticBytes];
        var packet = new byte[Ds5Bluetooth.AudioLength];
        var seq = 0;
        if (!hid.Write(Ds5Bluetooth.AudioSetup(seq++, false), 50, out var setupError)) throw new Exception($"Setup report rejected: {setupError}");
        var timings = new List<double>();
        var failures = 0;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        for (var n = 0; n < 60; n++)
        {
            for (var i = 0; i < 1024; i++)
            {
                var frame = n * 1024 + i;
                var on = n < 45;
                left[i] = right[i] = on ? (float)(.35 * Math.Sin(2 * Math.PI * 150 * frame / 48000)) : 0;
            }
            decimator.Process(left, right, haptic);
            Ds5Bluetooth.AudioPacket(packet, seq++, n * 2, haptic, []);
            var before = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!hid.Write(packet, 50, out _)) failures++;
            timings.Add(System.Diagnostics.Stopwatch.GetElapsedTime(before).TotalMilliseconds);
            var due = started + (long)((n + 1) * 1024d / 48000 * System.Diagnostics.Stopwatch.Frequency);
            while (System.Diagnostics.Stopwatch.GetTimestamp() < due) await Task.Delay(1);
        }
        var seconds = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds;
        Console.WriteLine($"BT 0x39: {timings.Count - failures}/{timings.Count} accepted, {timings.Count / seconds:0.0} packets/s, write avg {timings.Average():0.00} ms, max {timings.Max():0.00} ms");
        if (failures > 0) throw new Exception($"{failures} Bluetooth audio packets were rejected");
        Console.WriteLine("HARDWARE PASS Bluetooth haptic packets accepted at the 21.33 ms pace (feel: ~1 s of 150 Hz)");
        hid.Dispose(); // Release before the engine opens its own handle. The using scope disposes again.
        try
        {
            hid.Write(packet, 50, out _);
            throw new Exception("Closed output accepted a write");
        }
        catch (ObjectDisposedException) { Console.WriteLine("HARDWARE PASS disposed HID output rejects writes"); }

        // The real engine thread: opens the lane itself, plays the built-in haptic test, closes it again.
        using var audio = new ControllerAudio();
        audio.Configure(new(HdHaptics: true));
        audio.SetTarget(new(true));
        var until = DateTime.UtcNow.AddSeconds(5);
        while (!audio.Ready && DateTime.UtcNow < until) await Task.Delay(20);
        if (!audio.Ready) throw new Exception($"Engine did not open the Bluetooth lane: {audio.Status.Error}");
        audio.PlayTest(1);
        await Task.Delay(900);
        var status = audio.Status;
        Console.WriteLine($"Engine: transport={status.Transport} streaming={status.Streaming} rate={status.PacketsPerSecond:0.0}/s errors={status.WriteErrors} peak={status.PeakLeft:0.00}/{status.PeakRight:0.00}");
        if (!status.Streaming || status.PacketsPerSecond < 35 || status.WriteErrors > 0) throw new Exception("Engine lane did not stream cleanly");
        audio.SetRumble(30000, 12000, 300);
        await Task.Delay(500);
        if (audio.Status.Streaming != true) throw new Exception("Rumble did not reach the haptic lane");
        await Task.Delay(1200);
        if (audio.Status.Streaming) throw new Exception("Expired rumble kept the lane open");
        await Task.Delay(1500);
        if (audio.Status.Streaming || audio.Status.PacketsPerSecond > 0) throw new Exception("The lane sent packets with no game vibration");
        Console.WriteLine("HARDWARE PASS no game vibration = nothing sent to the controller");
        while (audio.TryReadMessage(out var message)) Console.WriteLine($"HARDWARE LOG {message}");
        Console.WriteLine("HARDWARE PASS engine streams test pattern and game rumble, then closes the lane on silence");
    }

    /// <summary>Two seconds of real gyro/accelerometer data through SDL; the controller should lie still.</summary>
    public static async Task Gyro()
    {
        using var sdl = new SdlGamepadService();
        sdl.Initialize();
        sdl.SetMotionEnabled(true);
        var state = new PadState();
        var until = DateTime.UtcNow.AddSeconds(3);
        while (!sdl.CopyStateTo(state) && DateTime.UtcNow < until) await Task.Delay(20);
        if (!sdl.IsConnected) throw new Exception("No DualSense for the gyro probe");
        Console.WriteLine($"Gyro probe: {sdl.DeviceName}, gyro={sdl.HasGyro}, accel={sdl.HasAccel}, {(sdl.IsBluetooth ? "Bluetooth" : "USB")}");
        float[] gyro = new float[3], accel = new float[3];
        var aim = new GyroAim();
        var samples = new List<(float Gx, float Gy, float Gz, float A)>();
        var maxOut = 0d;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var last = 0d;
        while (clock.Elapsed.TotalSeconds < 2)
        {
            sdl.CopyStateTo(state);
            if (sdl.ReadMotion(gyro, accel, out var hasAccel))
            {
                var now = clock.Elapsed.TotalSeconds;
                var (x, y) = aim.Update(gyro, hasAccel ? accel : [], now - last, true);
                last = now;
                maxOut = Math.Max(maxOut, Math.Sqrt(x * x + y * y));
                samples.Add((gyro[0], gyro[1], gyro[2], MathF.Sqrt(accel[0] * accel[0] + accel[1] * accel[1] + accel[2] * accel[2])));
            }
            await Task.Delay(4);
        }
        if (samples.Count < 100) throw new Exception($"Only {samples.Count} gyro samples in 2 s");
        const double toDeg = 180 / Math.PI;
        var distinct = samples.Select(s => (s.Gx, s.Gy, s.Gz)).Distinct().Count();
        Console.WriteLine($"Gyro mean °/s: pitch {samples.Average(s => s.Gx) * toDeg:0.00}, yaw {samples.Average(s => s.Gy) * toDeg:0.00}, roll {samples.Average(s => s.Gz) * toDeg:0.00}; "
            + $"accel |g| {samples.Average(s => s.A):0.00} m/s²; last accel ({accel[0]:0.0}, {accel[1]:0.0}, {accel[2]:0.0}); {distinct} distinct readings; max stick output {maxOut:0.000}");
        if (distinct < 10) throw new Exception("Gyro readings do not change; sensor data is not live");
        if (Math.Abs(samples.Average(s => s.A) - 9.8) > 1.5) throw new Exception("Accelerometer does not report gravity");
        Console.WriteLine("HARDWARE PASS gyro and accelerometer stream through SDL");
    }

    /// <summary>Edge buttons are exposed and the player lights take the profile pattern (cycles 1-4, ends on 1).</summary>
    public static async Task Edge()
    {
        using var sdl = new SdlGamepadService();
        sdl.Initialize();
        var state = new PadState();
        var until = DateTime.UtcNow.AddSeconds(3);
        while (!sdl.CopyStateTo(state) && DateTime.UtcNow < until) await Task.Delay(20);
        if (!sdl.IsConnected) throw new Exception("No DualSense for the Edge probe");
        Console.WriteLine($"Edge probe: {sdl.DeviceName}, back/Fn buttons={sdl.HasEdgeButtons}, pressed now: back L/R {state.LeftBack}/{state.RightBack}, Fn L/R {state.LeftFn}/{state.RightFn}, mic {state.Mic}");
        foreach (var profile in new[] { 0, 1, 2, 3, 0 })
        {
            if (!sdl.SetPlayerLights(profile)) throw new Exception($"Player lights for profile {profile + 1} rejected: {sdl.LastError}");
            await Task.Delay(400);
        }
        Console.WriteLine("HARDWARE PASS profile player lights accepted (1 → 4 → 1)");
    }

    /// <summary>
    /// The Bluetooth half of the USB bridge on the real pad, without usbip: feature reports, live input,
    /// a game-style trigger effect (released again), and one second of game-style haptic audio.
    /// </summary>
    public static async Task Bridge()
    {
        var path = HidNative.FindBluetoothDualSense(null) ?? throw new Exception("No Bluetooth DualSense for the bridge probe");
        using var session = BridgeSession.Start(path, Console.WriteLine, attach: false);
        var calibration = session.GetFeature(0x05)!;
        var pairing = session.GetFeature(0x09)!;
        Console.WriteLine($"Bridge features: calibration {calibration.Length} B (id {calibration[0]:X2}), pairing {pairing.Length} B, firmware {session.GetFeature(0x20)!.Length} B");
        var before = session.Device.InputReports;
        await Task.Delay(1000);
        var rate = session.Device.InputReports - before;
        Console.WriteLine($"Bridge input: {rate} pad reports/s forwarded");
        if (rate < 50) throw new Exception("The pad's Bluetooth reports do not reach the virtual pad");

        var trigger = new byte[48]; trigger[0] = 2; trigger[1] = 0x04; trigger[11] = 0x01; trigger[13] = 160; // right trigger: firm resistance
        session.Output(trigger);
        Console.WriteLine("Bridge output: right trigger resistance on for 1.5 s (press R2 to feel it)");
        await Task.Delay(1500);
        trigger[11] = 0x05; trigger[13] = 0;
        session.Output(trigger);

        var pcm = new byte[48 * 8];
        var sentBefore = session.Snapshot().HapticPackets;
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        for (var ms = 0; ms < 1000; ms++)
        {
            for (var f = 0; f < 48; f++)
            {
                var t = (ms * 48 + f) / 48000d;
                var v = (short)(Math.Sin(2 * Math.PI * 120 * t) * 9000);
                BitConverter.TryWriteBytes(pcm.AsSpan(f * 8 + 4), v);
                BitConverter.TryWriteBytes(pcm.AsSpan(f * 8 + 6), v);
            }
            session.Audio(pcm);
            while (System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds < ms + 1) await Task.Yield();
        }
        await Task.Delay(800);
        var sent = session.Snapshot().HapticPackets - sentBefore;
        Console.WriteLine($"Bridge audio: {sent} Bluetooth haptic packets for 1 s of game haptics (ideal 46-47)");
        if (sent < 40) throw new Exception("Game haptic audio did not reach the pad at the 21.33 ms pace");
        Console.WriteLine("HARDWARE PASS Bluetooth half of the USB bridge: features, input, trigger effect and game haptics");
    }

    /// <summary>
    /// The pad's own microphone over Bluetooth, without usbip: switches it on the way a recording game
    /// would, listens for six seconds and prints what arrives. Speak or tap near the pad to see the level move.
    /// </summary>
    public static async Task Microphone()
    {
        var path = HidNative.FindBluetoothDualSense(null) ?? throw new Exception("No Bluetooth DualSense for the microphone probe");
        using var session = BridgeSession.Start(path, Console.WriteLine, attach: false);
        await Task.Delay(500);
        var inputBefore = session.Device.InputReports;
        session.MicrophoneOpened(true);
        Console.WriteLine($"Microphone: stream requested (on = {session.MicrophoneOn}); listening for 6 s");
        var heard = new byte[48 * 4 * 500];
        long lastFrames = 0;
        var levels = new List<double>();
        for (var half = 0; half < 12; half++)
        {
            await Task.Delay(500);
            session.ReadMicrophone(heard);
            var peak = 0; double energy = 0; var samples = 0;
            for (var i = 0; i < heard.Length; i += 4)
            {
                int s = BitConverter.ToInt16(heard, i);
                peak = Math.Max(peak, Math.Abs(s)); energy += (double)s * s; samples++;
            }
            var rms = Math.Sqrt(energy / samples);
            var db = rms <= 0 ? -99 : 20 * Math.Log10(rms / 32768);
            levels.Add(db);
            var mic = session.Microphone;
            Console.WriteLine($"  {half * .5 + .5:0.0}s: {mic.Frames - lastFrames} frames · failed {mic.Failed} · TOC 0x{mic.LastToc:X2} · peak {peak} · level {db:0.0} dBFS");
            lastFrames = mic.Frames;
        }
        var input = session.Device.InputReports - inputBefore;
        session.MicrophoneOpened(false);
        await Task.Delay(300);
        var total = session.Microphone.Frames;
        Console.WriteLine($"Microphone: {total} frames in 6 s ({total / 6.0:0} per second, 100 expected) · pad input meanwhile {input / 6.5:0} reports/s · level range {levels.Min():0.0} to {levels.Max():0.0} dBFS");
        if (total < 200) throw new Exception("The pad did not send microphone frames");
        if (session.Microphone.Failed > total / 10) throw new Exception("Microphone frames did not decode as Opus");
        Console.WriteLine("HARDWARE PASS pad microphone frames arrive over Bluetooth and decode (whether it hears a voice needs someone speaking)");
    }

    [StructLayout(LayoutKind.Sequential)] private struct Vibration { public ushort Left, Right; }
    [DllImport("xinput1_4.dll")] private static extern uint XInputSetState(uint index, in Vibration vibration);
}
