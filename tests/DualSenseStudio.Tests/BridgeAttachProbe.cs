using System.Diagnostics;
using System.Runtime.InteropServices;
using DualSenseStudio.App.Services;

/// <summary>
/// End to end through Windows: usbip-win2 attaches the virtual DualSense, Windows builds its HID and
/// 4-channel audio devices, and this probe then behaves like a game with native DualSense support.
/// </summary>
internal static class BridgeAttachProbe
{
    public static async Task Run()
    {
        var usbip = DualSenseBridge.FindUsbIp() ?? throw new Exception("usbip-win2 is not installed");
        Console.WriteLine($"usbip: {usbip}");
        var pad = HidNative.FindBluetoothDualSense(null) ?? throw new Exception("No Bluetooth DualSense");
        var defaults = AudioDefaults.Capture();
        var watch = Stopwatch.StartNew();
        using var session = BridgeSession.Start(pad, m => Console.WriteLine($"BRIDGE {m}"));
        Console.WriteLine($"HARDWARE PASS usbip-win2 imported the virtual DualSense ({watch.ElapsedMilliseconds} ms)");

        // Windows has to enumerate the composite device and install hidusb and usbaudio for it.
        string? hid = null;
        AudioEndpointInfo? endpoint = null;
        using (var audio = new HapticAudio())
        {
            for (var i = 0; i < 60 && (hid == null || endpoint is not { HasHapticChannels: true }); i++)
            {
                await Task.Delay(500);
                hid ??= HidNative.FindWiredDualSense();
                endpoint = audio.Probe();
            }
        }
        Console.WriteLine($"Windows HID: {hid ?? "(none)"}");
        Console.WriteLine($"Windows audio: {endpoint?.ToString() ?? "(none)"}");
        if (hid == null) throw new Exception("Windows did not create the virtual pad's HID interface");
        if (endpoint is not { HasHapticChannels: true }) throw new Exception("Windows did not create a 4-channel DualSense audio endpoint");
        Console.WriteLine($"HARDWARE PASS Windows sees a wired DualSense with HID and '{endpoint.Name}' ({endpoint.Channels} channels) after {watch.Elapsed.TotalSeconds:0.0} s");

        // Like a game: input, calibration, a trigger effect.
        using (var input = HidInput.Open(hid, out var error) ?? throw new Exception(error))
        {
            var report = new byte[128];
            var count = 0;
            var until = Environment.TickCount64 + 1000;
            byte[]? last = null;
            while (Environment.TickCount64 < until) { var n = input.Read(report, 200); if (n > 0) { count++; last = report[..n]; } }
            Console.WriteLine($"Game input: {count} reports/s, first bytes {Convert.ToHexString(last ?? [])[..Math.Min(24, (last?.Length ?? 0) * 2)]}");
            if (count < 50 || last?[0] != 0x01) throw new Exception("The game does not receive the pad's input reports");
            var calibration = input.GetFeature(0x05);
            var real = session.GetFeature(0x05)!;
            Console.WriteLine($"Game calibration read: {(calibration == null ? "failed" : $"{calibration.Length} B, matches pad: {calibration.AsSpan(0, 35).SequenceEqual(real.AsSpan(0, 35))}")}");
            if (calibration == null || !calibration.AsSpan(0, 35).SequenceEqual(real.AsSpan(0, 35))) throw new Exception("Calibration did not come through");
        }
        var outputsBefore = session.Device.OutputReports;
        WriteOutput(hid, trigger: 0x01, force: 160);
        Console.WriteLine("Game output: right trigger resistance on for 1.5 s (press R2 to feel it)");
        await Task.Delay(1500);
        WriteOutput(hid, trigger: 0x05, force: 0);
        await Task.Delay(200);
        if (session.Device.OutputReports - outputsBefore < 2) throw new Exception("The game's output reports did not reach the bridge");
        Console.WriteLine("HARDWARE PASS input, calibration and trigger effect pass through Windows");

        // Like a game: haptics on channels 3-4 of the controller's own audio device, then a speaker chime on 1-2.
        var before = session.Snapshot();
        using (var stream = new UsbControllerStream(endpoint.Id))
        {
            var frame = 0;
            var speakerFrom = 48000 * 3 / 2;
            var end = 48000 * 2;
            var speaker = new float[1440 * 2]; var left = new float[1440]; var right = new float[1440];
            var sawSpeaker = false;
            while (frame < end)
            {
                var wanted = Math.Min(stream.Wanted(), Math.Min(1440, end - frame));
                if (wanted <= 0) { await Task.Delay(2); continue; }
                for (var i = 0; i < wanted; i++, frame++)
                {
                    var t = frame / 48000d;
                    var haptic = frame < speakerFrom ? (float)(Math.Sin(2 * Math.PI * 120 * t) * .35) : 0f;
                    left[i] = right[i] = haptic;
                    var chime = frame >= speakerFrom ? (float)(Math.Sin(2 * Math.PI * 880 * t) * .12 * Math.Exp(-(t - 1.5) * 6)) : 0f;
                    speaker[i * 2] = speaker[i * 2 + 1] = chime;
                }
                stream.Write(speaker.AsSpan(0, wanted * 2), left.AsSpan(0, wanted), right.AsSpan(0, wanted));
                sawSpeaker |= session.Snapshot().Speaker;
            }
            await Task.Delay(600);
            sawSpeaker |= session.Snapshot().Speaker;
            var after = session.Snapshot();
            var gameMs = after.GameAudioPackets - before.GameAudioPackets;
            var sent = after.HapticPackets - before.HapticPackets;
            Console.WriteLine($"Game audio: {gameMs} ms reached the virtual pad, {sent} Bluetooth packets sent (ideal ~94 for 2 s), speaker seen: {sawSpeaker}, underruns {after.Underruns}");
            if (gameMs < 1500) throw new Exception("Windows did not stream the game's audio to the virtual pad");
            if (sent < 60) throw new Exception("The game's haptics did not reach the Bluetooth pad");
        }
        Console.WriteLine("HARDWARE PASS game haptics and speaker sound go through Windows audio to the Bluetooth pad");

        var nowDefaults = AudioDefaults.Capture();
        Console.WriteLine($"Default playback unchanged: {nowDefaults.SequenceEqual(defaults)}");
        if (!nowDefaults.SequenceEqual(defaults)) throw new Exception("Windows' default playback device changed");
        Console.WriteLine("HARDWARE PASS default playback device left alone");
    }

    private static void WriteOutput(string path, byte trigger, byte force)
    {
        using var handle = HidNative.Open(path, HidNative.GenericWrite, overlapped: false);
        if (handle.IsInvalid || !HidNative.Caps(handle, out var caps)) throw new Exception($"Cannot open the virtual pad for output ({Marshal.GetLastWin32Error()})");
        var report = new byte[caps.OutputReportByteLength];
        report[0] = 0x02; report[1] = 0x04; report[11] = trigger; report[13] = force;
        var buffer = Marshal.AllocHGlobal(report.Length);
        var written = Marshal.AllocHGlobal(4);
        try
        {
            Marshal.Copy(report, 0, buffer, report.Length);
            if (!HidNative.WriteFile(handle, buffer, report.Length, written, 0)) throw new Exception($"Output report rejected ({Marshal.GetLastWin32Error()})");
        }
        finally { Marshal.FreeHGlobal(buffer); Marshal.FreeHGlobal(written); }
    }
}
