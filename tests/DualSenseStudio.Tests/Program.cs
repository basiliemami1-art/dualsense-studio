using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;

public static class Program
{
    /// <summary>When set (by the xUnit suite), receives every check instead of stopping at the first failure.</summary>
    public static Action<bool, string>? Observer;

    public static async Task Main(string[] args)
    {

        if (args.Contains("--audio-sessions")) { AudioSessionProbe.Run(); return; }
        // --ci: skip checks that need this machine's audio devices (GitHub runners have none).
        var ci = args.Contains("--ci");
        var passed = 0;
        void Check(bool ok, string name)
        {
            // Under xUnit every check is recorded and the run goes on, so one failure does not hide the rest.
            if (Observer is { } observe) { observe(ok, name); if (ok) passed++; Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}"); return; }
            if (!ok) throw new Exception(name); passed++; Console.WriteLine($"PASS {name}");
        }
        bool Near(double a, double b) => Math.Abs(a - b) < 1e-7;

        var processor = new InputProcessor { Deadzone = .12 };
        var pad = new PadState { LeftX = .05, LeftY = .05 };
        processor.Process(pad);
        Check(pad.LeftX == 0 && pad.LeftY == 0, "Stick drift inside radial deadzone is neutral");
        pad = new() { LeftX = .10, LeftY = .10 };
        processor.Process(pad);
        Check(pad.LeftX > 0 && Near(pad.LeftX, pad.LeftY), "Diagonal outside circle is preserved instead of axis-clipped");
        pad = new() { LeftX = .8, LeftY = .4 };
        processor.Process(pad);
        Check(Near(pad.LeftX / pad.LeftY, 2), "Direction preserved across response curve");
        pad = new() { LeftX = 1, LeftY = 1, LeftTrigger = 1 };
        processor.Process(pad);
        Check(Near(Math.Sqrt(pad.LeftX * pad.LeftX + pad.LeftY * pad.LeftY), 1) && pad.LeftTrigger == 1, "Diagonal output normalized and trigger endpoint retained");
        processor.SwapSticks = true; processor.InvertRightY = true; processor.SwapTriggers = true;
        pad = new() { LeftY = 1, LeftTrigger = 1 };
        processor.Process(pad);
        Check(pad.RightY == -1 && pad.LeftY == 0 && pad.RightTrigger == 1, "Stick swap, inversion and trigger swap compose correctly");
        processor = new() { Deadzone = 1, TriggerThreshold = 1 };
        pad = new() { LeftX = double.NaN, RightY = double.PositiveInfinity, RightTrigger = double.NaN };
        processor.Process(pad);
        Check(pad.IsNeutral, "Invalid input and extreme settings do not emit NaN");
        var report = PadReport.From(new() { LeftX = .5001 });
        Check(report != PadReport.From(new() { LeftX = .5005 }), "Sub-percent stick movement reaches XInput");
        Check(PadReport.From(new() { LeftX = -1 }).LX == short.MinValue && PadReport.From(new() { LeftX = 1 }).LX == short.MaxValue, "Full signed 16-bit endpoints");
        Check(PadReport.From(new() { LeftX = 0.000001 }) == PadReport.From(new()), "Identical quantized reports compare equal");
        Check(PadReport.From(new() { A = true }) != PadReport.From(new()), "Button release is never discarded");

        var sent = new List<(ushort Low, ushort High, uint Duration)>();
        bool Send(ushort l, ushort h, uint d) { sent.Add((l,h,d)); return true; }
        var mixer = new RumbleMixer();
        var settings = new AppSettings(RumblePercent: 100);
        // Emulate a ViGEm callback on a foreign thread; no Dispatcher or UI objects exist here.
        await Task.Run(() => mixer.Receive(180, 60));
        mixer.Tick(0, settings, true, Send);
        mixer.Tick(50, settings, true, Send);
        Check(sent.Count == 1, "Identical rumble commands coalesced");
        mixer.Tick(100, settings, true, Send);
        mixer.Tick(600, settings, true, Send);
        Check(sent.Count == 3 && sent[^1].Low > 0 && sent[^1].Duration == 300, "Sustained game rumble survives 150 ms and renews finite packets");
        mixer.Receive(0, 0); mixer.Tick(601, settings, true, Send);
        Check(sent[^1] == (0, 0, 0u), "Game stop command stops immediately");
        mixer.Receive(255, 255); mixer.Tick(602, settings, true, Send);
        mixer.Tick(603, settings with { MuteGameRumble = true }, true, Send);
        Check(sent[^1] == (0, 0, 0u), "Mute stops an already running effect");
        mixer.Tick(700, settings, true, Send);
        Check(sent[^1] == (0, 0, 0u), "Unmute does not replay stale game vibration");
        mixer.Receive(255, 255); mixer.Tick(701, settings, true, Send);
        mixer.Tick(702, settings, false, Send);
        Check(sent[^1] == (0, 0, 0u), "Disconnect clears vibration");
        mixer.Receive(120, 0); mixer.Tick(800, settings, true, Send);
        mixer.Test(false, true, 801); mixer.Tick(801, settings, true, Send);
        Check(sent[^1].Low == 0 && sent[^1].High > 0, "Right-channel test is isolated");
        mixer.Tick(1452, settings, true, Send);
        Check(sent[^1].Low > 0 && sent[^1].High == 0, "Test expiration restores latest game effect");
        mixer.Tick(1453, settings with { NativeHapticsPassthrough = true }, true, Send);
        Check(sent[^1] == (0, 0, 0u), "Native mode releases standard vibration");
        Check(RumbleMixer.Scale(255, 100, 150, 2) == 65535, "Boost is capped at hardware maximum");
        Check(RumbleMixer.Scale(0, 100, 150, 2) == 0 && RumbleMixer.Scale(200, 0, 150, 2) == 0, "Zero intensity never gains a rumble floor");
        for (var mode = 0; mode <= 2; mode++)
        {
            var effect = DualSenseEffects.TriggerPreset(mode);
            Check(effect.Length == 47 && effect[0] == 12 && effect.Skip(1).Take(9).All(b => b == 0) && effect.Skip(32).All(b => b == 0), $"Trigger mode {mode} does not touch audio, microphone or LEDs");
        }
        Check(DualSenseEffects.TriggerPreset(0)[10] == 5 && DualSenseEffects.TriggerPreset(0)[21] == 5, "Off mode explicitly releases both triggers");
        var legacy = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("""{"RumblePercent":40,"NativeHapticsPassthrough":false}""")!;
        Check(legacy.AutoNativeForGames && !legacy.ManageHapticLevels && legacy.HapticLevel == 100 && legacy.RumblePercent == 40, "Older settings files gain safe haptic defaults");
        var games = HapticMonitor.Games("C:\\Games\\Returnal\\MyGame.EXE\n \"Other.exe\" ; third,  ");
        Check(games.Contains("mygame") && games.Contains("Other") && games.Contains("third") && games.Contains("RiftApart") && !games.Contains(""), "Extra game list accepts paths, quotes, .exe and separators");
        Check(HapticAudio.Rank("Speakers (DualSense Wireless Controller)", HapticAudio.StateActive, 4) == 5, "Active 4-channel DualSense audio is the haptic endpoint");
        Check(HapticAudio.Rank("Speakers (Wireless Controller)", HapticAudio.StateActive, 2) == 0, "DualShock 4 two-channel audio is never mistaken for haptics");
        Check(HapticAudio.Rank("Speakers (DualSense Edge Wireless Controller)", HapticAudio.StateDisabled, 0) == 3
            && HapticAudio.Rank("Speakers (Realtek(R) Audio)", HapticAudio.StateActive, 8) == 0, "Disabled DualSense is reported; other devices are ignored");
        Check(new AudioEndpointInfo("", "", 1, 4, false, 1, 1, 1, 0x3, false).StereoSpeakerSetup
            && !new AudioEndpointInfo("", "", 1, 4, false, 1, 1, 1, 0x33, false).StereoSpeakerSetup
            && !new AudioEndpointInfo("", "", 1, 4, false, 1, 1, 1, 0, false).StereoSpeakerSetup, "Stereo speaker setup on the controller is detected");
        if (!ci) using (var audio = new HapticAudio())
        {
            var endpoint = audio.Probe();
            Console.WriteLine($"Core Audio probe: {(endpoint == null ? "no DualSense audio endpoint (Bluetooth or unplugged)" : endpoint.ToString())}");
            Check(endpoint == null || endpoint.Name.Length > 0, "Read-only Core Audio probe completes on this machine");
        }
        if (!ci) using (var monitor = new HapticMonitor())
        {
            var until = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < until && monitor.Current.Conflicts == null) await Task.Delay(50);
            var hapticReport = monitor.Current;
            Console.WriteLine($"Haptic monitor: game='{hapticReport.Game}' mono={hapticReport.MonoAudio} conflicts=[{string.Join(",", hapticReport.Conflicts ?? [])}] steam={hapticReport.Steam}");
            Check(hapticReport.Conflicts != null && hapticReport.Error.Length == 0, "Haptic monitor probes without errors");
        }
        // Bluetooth audio lane: CRC, report layout, DSP and Opus framing.
        uint SaxenseCrc(ReadOnlySpan<byte> data)
        {
            var crc = ~0xEADA2D49u; // SAxense: the CRC state after the 0xA2 seed byte
            foreach (var b in data) { crc ^= b; for (var k = 0; k < 8; k++) crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1)); }
            return ~crc;
        }
        var crcInput = Enumerable.Range(0, 138).Select(i => (byte)(i * 7 + 3)).ToArray();
        Check(Ds5Bluetooth.Crc32(0xA2, crcInput) == SaxenseCrc(crcInput), "Seeded CRC matches the independent SAxense formulation");
        var setup = Ds5Bluetooth.AudioSetup(5, true);
        Check(setup.Length == 78 && setup[0] == 0x31 && setup[1] == 0x50 && setup[2] == 0x10 && setup[3] == 0xA0 && setup[4] == 0x42
            && setup[8] == 0x64 && setup[10] == 0x3C && (setup[3] & 0x03) == 0
            && BitConverter.ToUInt32(setup, 74) == Ds5Bluetooth.Crc32(0xA2, setup.AsSpan(0, 74)), "Audio setup: full actuator power, speaker route, no rumble bits, sealed");
        Check(Ds5Bluetooth.AudioSetup(0, false)[3] == 0 && Ds5Bluetooth.AudioSetup(0, false)[10] == 0, "Haptics-only setup leaves the audio route alone");
        var hapticBlock = Enumerable.Range(0, 128).Select(i => (byte)i).ToArray();
        var opusBlock = Enumerable.Range(0, 400).Select(i => (byte)(255 - i % 256)).ToArray();
        var audioPacket = new byte[Ds5Bluetooth.AudioLength];
        Ds5Bluetooth.AudioPacket(audioPacket, 3, 42, hapticBlock, opusBlock);
        Check(audioPacket[0] == 0x39 && audioPacket[1] == 0x30 && audioPacket[2] == 0x91 && audioPacket[3] == 6 && audioPacket[4] == 0x7E
            && audioPacket.Skip(5).Take(4).All(b => b == Ds5Bluetooth.BufferLength) && audioPacket[9] == 42 && audioPacket[10] == 0xD2 && audioPacket[11] == 64
            && audioPacket.Skip(12).Take(128).SequenceEqual(hapticBlock) && audioPacket[140] == 0xD3 && audioPacket[141] == 200
            && audioPacket.Skip(142).Take(400).SequenceEqual(opusBlock) && audioPacket[542] == 0
            && BitConverter.ToUInt32(audioPacket, 543) == Ds5Bluetooth.Crc32(0xA2, audioPacket.AsSpan(0, 543)), "0x39 packet layout: header, haptics, speaker, CRC");
        Ds5Bluetooth.AudioPacket(audioPacket, 0, 0, hapticBlock, []);
        Check(audioPacket.Skip(140).Take(403).All(b => b == 0), "Haptics-only packet carries no speaker block");

        // 1.6: the pad microphone, the player's intensity settings, the mute button and the native-mode input mapper.
        Ds5Bluetooth.AudioPacket(audioPacket, 0, 0, hapticBlock, [], microphone: true);
        var micOn = Ds5Bluetooth.MicControl(7, true);
        Check(audioPacket[4] == 0x7F && micOn.Length == 142 && micOn[0] == 0x32 && micOn[1] == 0x70 && micOn[2] == 0x91 && micOn[3] == 1 && micOn[4] == 3
            && Ds5Bluetooth.MicControl(0, false)[4] == 2 && BitConverter.ToUInt32(micOn, 138) == Ds5Bluetooth.Crc32(0xA2, micOn.AsSpan(0, 138)),
            "Microphone: report 0x32 switches the stream on (3) and off (2), and audio packets carry the mic bit");
        var micReport = new byte[78]; micReport[0] = 0x31; micReport[1] = 0x02; for (var i = 0; i < 71; i++) micReport[3 + i] = (byte)(i + 1);
        var stateReport = new byte[78]; stateReport[0] = 0x31; stateReport[1] = 0x01;
        Check(Ds5Bluetooth.MicFrame(micReport, out var micOpus) && micOpus.Length == 71 && micOpus[0] == 1 && micOpus[70] == 71
            && !Ds5Bluetooth.MicFrame(stateReport, out _) && !Ds5Bluetooth.InputToUsb(micReport, new byte[64]),
            "A microphone input report yields its 71-byte Opus frame and never reaches the game as pad state");
        {
            Concentus.OpusCodecFactory.AttemptToUseNativeLibrary = false;
            var micEncoder = Concentus.OpusCodecFactory.CreateEncoder(48000, 1, Concentus.Enums.OpusApplication.OPUS_APPLICATION_VOIP);
            micEncoder.Bitrate = 56800; micEncoder.UseVBR = false;
            var padMic = new PadMicrophone();
            var encoded = new byte[400];
            var decodedOk = 0; var encodedBytes = 0;
            for (var f = 0; f < 12; f++)
            {
                var voice = Enumerable.Range(0, 480).Select(i => (short)(12000 * Math.Sin(2 * Math.PI * 440 * (f * 480 + i) / 48000))).ToArray();
                encodedBytes = micEncoder.Encode(voice, 480, encoded, encoded.Length);
                if (padMic.Push(encoded.AsSpan(0, encodedBytes))) decodedOk++;
            }
            var heard = new byte[48 * 4 * 40];
            padMic.Read(heard);
            var loudest = Enumerable.Range(0, heard.Length / 4).Max(i => Math.Abs((int)BitConverter.ToInt16(heard, i * 4)));
            var sameBothSides = Enumerable.Range(0, heard.Length / 4).All(i => BitConverter.ToInt16(heard, i * 4) == BitConverter.ToInt16(heard, i * 4 + 2));
            var drained = new byte[48 * 4 * 200];
            padMic.Read(drained); padMic.Read(drained);
            var afterDrain = new byte[192]; padMic.Read(afterDrain);
            Check(encodedBytes == 71 && decodedOk == 12 && padMic.Frames == 12 && loudest > 6000 && sameBothSides && afterDrain.All(b => b == 0),
                $"Pad microphone: 71-byte 10 ms Opus frames decode to 48 kHz on both channels (peak {loudest}); an empty buffer gives silence");
        }
        var playerWeak = new BridgeOptions(Vibration: 2, Trigger: 1);
        Check(new BridgeOptions().MotorPower == 0 && playerWeak.MotorPower == 0x24 && new BridgeOptions(Vibration: 3, Trigger: 3).MotorPower == 0
            && BridgeOptions.MaxPower(0x13, 0x24) == 0x24 && BridgeOptions.MaxPower(0x50, 0x24) == 0x54 && new BridgeOptions(HeadphoneVolume: 100).HeadphoneLevel == 0x7F,
            "Intensity: medium and weak are 2 and 4 steps of the pad's own power reduction (vibration low nibble, triggers high)");
        Check(Ds5Bluetooth.AudioSetup(0, false, 0x24)[3 + 36] == 0x24 && Ds5Bluetooth.AudioSetup(0, false)[3 + 36] == 0, "Opening the haptics lane keeps the player's intensity");
        var gameCommand = new byte[48]; gameCommand[0] = 2; gameCommand[1] = 0x04 | 0x08 | 0x80 | 0x10; gameCommand[2] = 0x40 | 0x01;
        gameCommand[5] = 0; gameCommand[8] = 0x3C; gameCommand[9] = 0; gameCommand[11] = 0x25; gameCommand[12] = 9; gameCommand[22] = 0x21; gameCommand[23] = 7; gameCommand[37] = 0x01;
        var playerCommand = gameCommand.ToArray();
        BridgeSession.ApplyPlayerSettings(playerCommand, playerWeak with { MicMuted = true }, headphones: false);
        Check(playerCommand[37] == 0x24 && playerCommand[9] == 1 && playerCommand[11] == 0x25 && playerCommand[8] == 0x3C && playerCommand[5] == 0,
            "A game command keeps its trigger effect and route; the pad's power level and the mute light follow the player");
        playerCommand = gameCommand.ToArray();
        BridgeSession.ApplyPlayerSettings(playerCommand, new BridgeOptions(Trigger: 3, HeadphoneVolume: 50, MuteLed: false), headphones: true);
        Check(playerCommand[11] == 0x05 && playerCommand[12] == 0 && playerCommand[22] == 0x05 && playerCommand[23] == 0 && playerCommand[8] == 0x0C
            && playerCommand[5] == 63 && playerCommand[9] == 0 && playerCommand[37] == 0x01,
            "Trigger intensity off releases both triggers; with headphones in the pad the sound goes to the jack at the player's volume");
        playerCommand = gameCommand.ToArray();
        BridgeSession.ApplyPlayerSettings(playerCommand, new BridgeOptions(MuteLed: false, HeadphoneAuto: false), headphones: true);
        Check(playerCommand.SequenceEqual(gameCommand), "With every player setting at its default nothing in a game command changes");

        byte[] PadInput(byte hat = 8, byte face = 0, byte b9 = 0, byte b10 = 0, byte l2 = 0, byte r2 = 0, byte lx = 128, byte ly = 128)
        {
            var r = new byte[64]; r[0] = 1; r[1] = lx; r[2] = ly; r[3] = r[4] = 128; r[5] = l2; r[6] = r2; r[8] = (byte)(hat | face); r[9] = b9; r[10] = b10;
            return r;
        }
        var mapper = new NativeInputMapper();
        var paddles = new NativeMapping(LeftBack: 2, RightBack: 1);
        var mapped = PadInput(b10: 0x40 | 0x80 | 0x02);
        var mapResult = mapper.Apply(mapped, paddles, 0);
        Check(mapped[8] == (0x40 | 0x20 | 8) && mapped[10] == 0x02 && mapResult == (-1, false), "Native mode: the Edge's back buttons press circle and cross, and its own bits never reach the game");
        mapped = PadInput(b10: 0x40 | 0x80);
        mapper.Apply(mapped, new NativeMapping(LeftBack: 7, RightBack: 11), 0);
        Check(mapped[5] == 255 && (mapped[9] & 0x04) != 0 && (mapped[8] & 0x0F) == 0, "A back button can be a fully pressed L2 or a D-pad direction");
        mapped = PadInput(hat: 2, face: 0x20, b10: 0x10);
        var fnRight = mapper.Apply(mapped, paddles, 100);
        var fnHeld = mapper.Apply(PadInput(hat: 2, b10: 0x10), paddles, 120);
        Check(fnRight.Profile == 1 && fnHeld.Profile == -1 && mapped[8] == 8, "Fn + D-pad right asks for profile 2 once, and the combo is hidden from the game");
        mapper.Apply(PadInput(), paddles, 200);
        mapper.Apply(PadInput(b10: 0x04), paddles, 1000);
        var muteReport = PadInput(b10: 0x04);
        mapper.Apply(muteReport, paddles, 1100);
        var muteRelease = mapper.Apply(PadInput(), paddles, 1200);
        mapper.Apply(PadInput(b10: 0x04), paddles, 2000);
        mapper.Apply(PadInput(hat: 0, b10: 0x04), paddles, 2100);
        var muteCombo = mapper.Apply(PadInput(), paddles, 2200);
        mapper.Apply(PadInput(b10: 0x04), paddles, 3000);
        var muteLong = mapper.Apply(PadInput(), paddles, 4500);
        var muteVisible = PadInput(b10: 0x04);
        new NativeInputMapper().Apply(muteVisible, paddles with { HideMute = false }, 0);
        Check(muteRelease.MuteTapped && !muteCombo.MuteTapped && !muteLong.MuteTapped && muteReport[10] == 0 && muteVisible[10] == 0x04,
            "A short press of mute on its own is a tap; with a D-pad direction or held long it is not; the game sees the button only when the app leaves it alone");
        mapped = PadInput(l2: 200, r2: 10, b9: 0x04, lx: 140, ly: 40);
        new NativeInputMapper().Apply(mapped, new NativeMapping(InvertLeftY: true, SwapTriggers: true), 0);
        var untouched = PadInput(lx: 133, ly: 120, l2: 3);
        new NativeInputMapper().Apply(untouched, new NativeMapping(), 0);
        var shaped = PadInput(lx: 133, ly: 128, l2: 5, b9: 0x04);
        new NativeInputMapper().Apply(shaped, new NativeMapping(Shape: true, Deadzone: .12, TriggerThreshold: .05), 0);
        Check(mapped[2] == 216 && mapped[1] == 140 && mapped[5] == 10 && mapped[6] == 200 && (mapped[9] & 0x0C) == 0x08
            && untouched.SequenceEqual(PadInput(lx: 133, ly: 120, l2: 3)) && shaped[1] == 128 && shaped[5] == 0 && (shaped[9] & 0x04) == 0,
            "Inversion and trigger swap apply in native mode; sticks stay raw unless the profile's deadzone is asked for");
        var useStart = new GameDrive(Session: 3);
        Check(GamePolicy.Use(useStart, useStart) == 0 && GamePolicy.Use(useStart, useStart with { Commands = 5, RumbleCommands = 5, LightCommands = 1 }) == 1
            && GamePolicy.Use(useStart, useStart with { Commands = 5, TriggerEffects = 1 }) == 2 && GamePolicy.Use(useStart, useStart with { HapticMs = 40 }) == 2
            && GamePolicy.Use(useStart, new GameDrive(Session: 4, Commands: 9)) == 0,
            "After 30 s in native mode a game is told apart: ignored the pad, only plain rumble, or its DualSense features");
        Check(!GameTracker.StartedBy(Environment.ProcessId, "no-such-launcher") && !GameTracker.StartedBy(-1, "steam"), "The launcher check walks the parent processes without failing");
        var micMuteState = HapticAudio.SetDefaultMicrophoneMute(null);
        Check(micMuteState == null || HapticAudio.SetDefaultMicrophoneMute(micMuteState) == micMuteState, $"Windows' default microphone mute state is read without changing it ({(micMuteState == null ? "no microphone" : micMuteState == true ? "muted" : "on")})");
        Check(DualSenseEffects.MuteLight(true)[1] == 0x01 && DualSenseEffects.MuteLight(true)[8] == 1 && DualSenseEffects.MuteLight(false)[8] == 0, "Mute light report touches only the mute LED");

        float[] Tone(double hz, int frames, double amplitude) => Enumerable.Range(0, frames).Select(i => (float)(amplitude * Math.Sin(2 * Math.PI * hz * i / 48000))).ToArray();
        int PeakOut(double hz)
        {
            var decimator = new HapticDecimator();
            var tone = Tone(hz, 48000, .9);
            var output = new byte[48000 / 16 * 2];
            var frames = decimator.Process(tone, tone, output);
            return output.Skip(frames).Select(b => Math.Abs((int)(sbyte)b)).Max(); // after the filter has settled
        }
        // Amplitude from RMS: at 750 Hz the 3 kHz output has four samples per period, which need not land on the crest.
        double AmplitudeOut(double hz)
        {
            var decimator = new HapticDecimator();
            var tone = Tone(hz, 48000, .9);
            var output = new byte[48000 / 16 * 2];
            var frames = decimator.Process(tone, tone, output);
            return Math.Sqrt(2 * output.Skip(frames).Average(b => (double)(sbyte)b * (sbyte)b));
        }
        Check(Math.Abs(AmplitudeOut(160) - 114.3) <= 2 && Math.Abs(AmplitudeOut(750) - 114.3) <= 2, $"Haptic decimator keeps the 0-1 kHz band at full level ({AmplitudeOut(160):0.0} and {AmplitudeOut(750):0.0} of 114.3)");
        Check(PeakOut(2500) <= 1 && PeakOut(4000) <= 1, "Haptic decimator rejects what would alias into a buzz");
        var dc = new byte[64 * 2];
        Check(new HapticDecimator().Process(Enumerable.Repeat(.5f, 1024).ToArray(), Enumerable.Repeat(-.5f, 1024).ToArray(), dc) == 64
            && Math.Abs((sbyte)dc[^2] - 64) <= 1 && Math.Abs((sbyte)dc[^1] + 64) <= 1, "1024 samples at 48 kHz make one 64-frame packet; left/right interleaved");

        // 1.6.3: haptic quality. Quiet textures, exact silence, the soft knee and the low-delay filter.
        sbyte[] Decimate(float[] signal, out float peak)
        {
            var decimator = new HapticDecimator();
            var output = new byte[signal.Length / 16 * 2];
            decimator.Process(signal, signal, output);
            peak = decimator.LastPeak;
            return output.Select(b => (sbyte)b).ToArray();
        }
        var quiet = Decimate(Tone(150, 48000, .002), out var quietPeak); // a quarter of one 8-bit step
        Check(quiet.Any(v => v != 0) && quiet.All(v => Math.Abs(v) <= 1) && quietPeak >= HapticDecimator.FeltThreshold,
            "A texture a quarter step below 8-bit resolution still reaches the pad (it used to round to silence), and counts as felt");
        var quietSlow = Decimate(Enumerable.Repeat(.3f / 127, 48000).ToArray(), out _).Where((_, i) => i % 2 == 0).Skip(300).ToArray();
        Check(Math.Abs(quietSlow.Average(v => (double)v) - .3) < .02, $"Carried rounding error keeps a level below one step on average ({quietSlow.Average(v => (double)v):0.000} for 0.300)");
        var silenceOut = Decimate(new float[48000], out var silencePeak);
        Check(silenceOut.All(v => v == 0) && silencePeak == 0, "Exact silence stays exact silence: no idle buzz from the noise shaping");
        var loud = Decimate(Tone(160, 48000, 1.6), out _);
        Check(loud.Max() == 127 && loud.Min() == -127 && HapticDecimator.Saturate(.5f) == .5f && HapticDecimator.Saturate(HapticDecimator.Knee) == HapticDecimator.Knee
            && Math.Abs(HapticDecimator.Saturate(.9001f) - .9001f) < 1e-4 && HapticDecimator.Saturate(40) <= 1 && HapticDecimator.Saturate(-40) >= -1,
            "Peaks above 0.9 bend smoothly into full scale instead of clipping flat; below the knee the game's signal is untouched");
        var stepOut = Decimate(Enumerable.Repeat(.8f, 4800).ToArray(), out _).Where((_, i) => i % 2 == 0).ToArray();
        var halfway = Array.FindIndex(stepOut, v => v >= 51);
        Check(HapticDecimator.DelaySamples < 72 && halfway is >= 0 and <= 4,
            $"Haptic filter delay under 1.5 ms ({HapticDecimator.DelaySamples / 48:0.00} ms; a step reaches half level by output frame {halfway}), down from 4 ms");
        double Response(IReadOnlyList<double> kernel, double hz)
        {
            double re = 0, im = 0;
            for (var i = 0; i < kernel.Count; i++) { re += kernel[i] * Math.Cos(2 * Math.PI * hz * i / 48000); im -= kernel[i] * Math.Sin(2 * Math.PI * hz * i / 48000); }
            return 20 * Math.Log10(Math.Max(Math.Sqrt(re * re + im * im), 1e-12));
        }
        var linearKernel = HapticDecimator.LinearPhaseKernel(); var linearSum = linearKernel.Sum();
        var linearNormal = linearKernel.Select(k => k / linearSum).ToArray();
        var minimumKernel = HapticDecimator.Coefficients.Select(k => (double)k).ToArray();
        var passbandDiff = new[] { 60.0, 170, 400, 800, 1000 }.Max(hz => Math.Abs(Response(linearNormal, hz) - Response(minimumKernel, hz)));
        var stopband = new[] { 1600.0, 2000, 3000, 6000, 12000 }.Max(hz => Response(minimumKernel, hz));
        Check(passbandDiff < .1 && stopband < -50, $"The low-delay filter has the original magnitude response (passband within {passbandDiff:0.000} dB, stopband {stopband:0} dB)");
        var resampler = new FrameResampler(1);
        var resampledOut = new float[1];
        var passthrough = new List<float>();
        for (var i = 0; i < 200; i++) if (resampler.Next([i], 1, resampledOut)) passthrough.Add(resampledOut[0]);
        Check(passthrough.Count == 199 && passthrough.Select((v, i) => v == i).All(same => same), "At 1:1 the stream passes bit for bit, one frame late");
        var faster = 0;
        for (var i = 200; i < 10200; i++) if (resampler.Next([i], 1.01, resampledOut)) faster++;
        var fasterLast = resampledOut[0];
        var back = new List<float>();
        for (var i = 10200; i < 10300; i++) if (resampler.Next([i], 1, resampledOut)) back.Add(resampledOut[0]);
        Check(Math.Abs(faster - 10000 / 1.01) <= 2 && back.Count == 100 && back.Select((v, i) => v == 10199 + i).All(same => same) && fasterLast >= 10197,
            $"Running 1 % faster drops one frame in a hundred by interpolation ({faster} out of 10000), then returns to exact whole frames");

        var synthL = new float[4800]; var synthR = new float[4800];
        var synth = new RumbleSynth();
        synth.Render(0, 0, synthL, synthR);
        Check(synthL.All(v => v == 0) && synthR.All(v => v == 0) && !synth.Active, "Silent rumble synthesizes nothing");
        synth.Render(1, 0, synthL, synthR);
        Check(synthL.Skip(2400).Max() > .7 && synthR.Skip(2400).Max() < .4, "Heavy motor drives the left actuator; the right one only feels the bleed");
        Array.Clear(synthL); Array.Clear(synthR);
        synth.Render(0, 0, synthL, synthR);
        Check(synthL.Skip(4700).Max() < .01, "Rumble release decays within 100 ms");
        synth.Render(0, 0, synthL, synthR); synth.Render(0, 0, synthL, synthR);
        Check(!synth.Active, "Released rumble settles to exact silence");
        Check(ControllerAudio.SoftClip(.6f) == .6f && Math.Abs(ControllerAudio.SoftClip(.6001f) - .6001f) < 1e-3 && ControllerAudio.SoftClip(50) <= 1 && ControllerAudio.SoftClip(-50) >= -1,
            "Haptic saturation is continuous and bounded");

        var audioSettings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("""{"RumblePercent":40,"AudioHaptics":true,"ControllerSpeaker":true}""")!;
        Check(audioSettings.HdHaptics && audioSettings.RumblePercent == 40, "Settings from the audio-haptics build load; the removed sound features are simply ignored");
        var handoverSent = new List<(ushort, ushort, uint)>();
        var handoverMixer = new RumbleMixer();
        handoverMixer.Receive(200, 0); handoverMixer.Tick(0, settings, true, Send);
        handoverMixer.Handover((l, h, d) => { handoverSent.Add((l, h, d)); return true; });
        handoverMixer.Tick(1, settings, true, (l, h, d) => { handoverSent.Add((l, h, d)); return true; });
        Check(handoverSent[0] == (0, 0, 0u) && handoverSent[1].Item1 > 0, "Switching to HD haptics silences SDL rumble and replays the effect");

        // Gyro aiming: rad/s in, right-stick deflection out.
        const float Deg = (float)(Math.PI / 180);
        float[] Flat = [0, 9.81f, 0];
        (double X, double Y) Feed(GyroAim aim, float pitchDps, float yawDps, float rollDps, double seconds, bool active = true, float[]? accel = null)
        {
            (double X, double Y) last = (0, 0);
            for (var t = 0d; t < seconds; t += .004) last = aim.Update([pitchDps * Deg, yawDps * Deg, rollDps * Deg], accel ?? Flat, .004, active);
            return last;
        }
        var aim = new GyroAim { AntiDeadzone = 0 };
        var turnLeft = Feed(aim, 0, 90, 0, .3);
        Check(Math.Abs(turnLeft.X + .5) < .01 && Math.Abs(turnLeft.Y) < .01, "Turning the controller left at 90°/s gives half left stick at 100 %");
        var lookUp = Feed(aim, 45, 0, 0, .3);
        Check(lookUp.Y > .24 && lookUp.Y < .26 && Math.Abs(lookUp.X) < .01, "Raising the nose looks up");
        aim.InvertY = true;
        Check(Feed(aim, 45, 0, 0, .3).Y < -.24, "Inverted vertical gyro looks down");
        aim.InvertY = false; aim.Sensitivity = 2;
        Check(Math.Abs(Feed(aim, 0, 45, 0, .3).X + .5) < .01, "Sensitivity scales the turn speed");
        aim.Sensitivity = 1;
        Check(Feed(aim, 0, 120, 0, .3, active: false) == (0, 0), "Gyro is silent until L2 activates it");
        Check(Feed(aim, .3f, -.4f, .2f, 1) == (0, 0), "Sensor noise below the tightening threshold never moves the stick");
        Check(Feed(aim, 0, 0, 120, .3).X == 0, "Rolling the controller flat does not turn the camera");
        var adz = new GyroAim { AntiDeadzone = .15 };
        var slow = Feed(adz, 0, 4, 0, .5);
        Check(slow.X < -.15 && slow.X > -.2, "Slow aiming jumps past the game's stick deadzone");
        Check(Feed(adz, 0, 0, 0, .3) == (0, 0), "Anti-deadzone never creates movement from a still controller");
        var drift = new GyroAim { AntiDeadzone = 0 };
        Feed(drift, 0, 1.8f, 0, 6);
        Check(Math.Abs(Feed(drift, 0, 1.8f, 0, .1).X) < .001, "A resting controller's drift is absorbed automatically");
        var calibrated = new GyroAim { AntiDeadzone = 0 };
        calibrated.BeginCalibration();
        Feed(calibrated, .2f, 2.6f, -.3f, 1.6);
        Check(calibrated.TakeCalibrationResult() == 1 && Feed(calibrated, .2f, 2.6f, -.3f, .1) == (0, 0), "Calibration removes the measured bias");
        calibrated.BeginCalibration();
        Feed(calibrated, 0, 60, 0, 1.6);
        Check(calibrated.TakeCalibrationResult() == -1, "Moving during calibration is rejected");
        // Controller pitched 90° nose-up: the room's vertical axis is now the pad's -Z axis.
        var pitched = new GyroAim { AntiDeadzone = 0 };
        var upright = new float[] { 0, 0, -9.81f };
        Feed(pitched, 0, 0, 0, .5, accel: upright);
        Check(Math.Abs(Feed(pitched, 0, 0, -90, .3, accel: upright).X + .5) < .02, "Player-space yaw turns with the room even when the pad is tilted");
        Check(GyroAim.Mix(.9, 0, (.5, 0)) == (1, 0) && GyroAim.Mix(.2, .1, (.1, 0)) == (.30000000000000004, .1), "Gyro adds to the stick and stays on the unit circle");
        var gyroSettings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("""{"RumblePercent":40}""")!;
        Check(!gyroSettings.GyroAim && gyroSettings.GyroActivation == 0 && gyroSettings.GyroSensitivity == 100, "Older settings keep gyro aiming off, L2 activation by default");

        // DualSense Edge: back buttons, Fn + D-pad profiles.
        var edge = new EdgeButtons();
        var edgeRaw = new PadState { LeftBack = true, RightBack = true };
        var edgePad = edgeRaw with { };
        Check(edge.DetectProfileSwitch(edgeRaw) == -1, "Back buttons alone never switch profiles");
        edge.Apply(edgePad, leftBack: 2, rightBack: 7);
        Check(edgePad.B && edgePad.LeftTrigger == 1 && !edgePad.A, "Back buttons map to ○ and a full L2 press");
        edgePad = new PadState { LeftBack = true }; edge.Apply(edgePad, 0, 1);
        Check(edgePad.IsNeutral == false && !edgePad.A && !edgePad.B, "An unassigned back button sends nothing to the game");
        edgeRaw = new PadState { LeftFn = true, Right = true, A = true };
        Check(edge.DetectProfileSwitch(edgeRaw) == 1, "Fn + D-pad right asks for profile 2");
        edgePad = edgeRaw with { }; edge.Apply(edgePad, 2, 1);
        Check(!edgePad.Right && !edgePad.A, "Fn combos (D-pad and face buttons) never reach the game");
        Check(edge.DetectProfileSwitch(edgeRaw) == -1, "Holding the combo does not repeat the switch");
        Check(edge.DetectProfileSwitch(new PadState { LeftFn = true }) == -1 && edge.DetectProfileSwitch(new PadState { LeftFn = true, Left = true }) == 3,
            "Fn stays held, a new direction picks profile 4");
        Check(edge.DetectProfileSwitch(new PadState()) == -1 && edge.DetectProfileSwitch(new PadState { Mic = true, Up = true }) == 0,
            "A regular DualSense switches with the mute button + D-pad");
        edge.DetectProfileSwitch(new PadState { Up = true });
        edgePad = new PadState { Up = true }; edge.Apply(edgePad, 0, 0);
        Check(edgePad.Up, "Without Fn the D-pad reaches the game normally");
        var tuned = new AppSettings(Deadzone: .07, GyroAim: true, GyroSensitivity: 220, LeftBackButton: 4, LightbarColor: 3, PollingHz: 500, HdHaptics: false, ExtraNativeGames: "dev");
        var other = ProfileSlot.From(tuned).ApplyTo(new AppSettings(PollingHz: 120, HdHaptics: true, ExtraNativeGames: "x"));
        Check(other.Deadzone == .07 && other.GyroAim && other.GyroSensitivity == 220 && other.LeftBackButton == 4 && other.LightbarColor == 3
            && other.PollingHz == 120 && other.HdHaptics && other.ExtraNativeGames == "x", "Profiles carry the feel of a game, not device or game lists");
        var withProfiles = tuned with { ActiveProfile = 2, Profiles = [null, ProfileSlot.From(tuned) with { Sensitivity = 1.3 }, ProfileSlot.From(tuned), null] };
        var reloaded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(withProfiles))!;
        Check(reloaded.ActiveProfile == 2 && reloaded.Profiles!.Length == 4 && reloaded.Profiles[0] == null && reloaded.Profiles[1]!.Sensitivity == 1.3
            && reloaded.Profiles[2] == ProfileSlot.From(tuned), "Profiles survive a save and reload");
        var legacyProfiles = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("""{"RumblePercent":40}""")!;
        Check(legacyProfiles.Profiles == null && legacyProfiles.ActiveProfile == 0 && legacyProfiles.LeftBackButton == 2 && legacyProfiles.RightBackButton == 1,
            "Older settings start on profile 1 with back buttons on ○ and ×");
        var lights = DualSenseEffects.PlayerLights(3);
        Check(lights.Length == 47 && lights[1] == 0x10 && lights[43] == 0x1B && lights.Where((b, i) => i is not (1 or 43)).All(b => b == 0),
            "Profile lights touch only the player LEDs");
        Check(HapticPatterns.TickFrames(3) == 15840 && HapticPatterns.Tick(48000 * 20 / 1000) != 0 && HapticPatterns.Tick(48000 * 60 / 1000) == 0,
            "Profile ticks: 35 ms pulses, 110 ms apart");


        // Virtual wired DualSense over USB/IP, driven by a client speaking usbip-win2's protocol.
        var bluetoothInput = new byte[78]; bluetoothInput[0] = 0x31; bluetoothInput[1] = 0x01; bluetoothInput[2] = 0x7F; bluetoothInput[10] = 0x28;
        var usbInput = new byte[64];
        bluetoothInput[2 + 52] = 0x01;
        Check(Ds5Bluetooth.InputToUsb(bluetoothInput, usbInput) && usbInput[0] == 1 && usbInput[1] == 0x7F && usbInput[9] == 0x28
            && usbInput[53] == 0x01 && usbInput[54] == 0x08, "Bluetooth input 0x31 becomes USB input 0x01, flagged USB-connected like a cabled pad, real battery kept");
        bluetoothInput[1] = 0x02;
        Check(!Ds5Bluetooth.InputToUsb(bluetoothInput, usbInput), "Microphone frames are never mistaken for pad state");
        var gameOutput = new byte[48]; gameOutput[0] = 2; gameOutput[1] = 0x04; gameOutput[11] = 0x26; gameOutput[47] = 0x99;
        var bluetoothOutput = Ds5Bluetooth.StateFromUsb(7, gameOutput);
        Check(bluetoothOutput.Length == 78 && bluetoothOutput[0] == 0x31 && bluetoothOutput[1] == 0x70 && bluetoothOutput[2] == 0x10 && bluetoothOutput[3] == 0x04
            && bluetoothOutput[13] == 0x26 && bluetoothOutput[49] == 0x99 && BitConverter.ToUInt32(bluetoothOutput, 74) == Ds5Bluetooth.Crc32(0xA2, bluetoothOutput.AsSpan(0, 74)),
            "Game output 0x02 becomes Bluetooth 0x31 with the same 47-byte state");
        var speakerPacket = new byte[Ds5Bluetooth.AudioLength];
        Ds5Bluetooth.AudioPacket(speakerPacket, 0, 0, new byte[128], new byte[400], headphone: true);
        Check(speakerPacket[140] == 0xD6, "Headphone route uses the 0xD6 audio block");
        var opusCheck = new OpusSpeaker();
        var opusBytes = new byte[Ds5Bluetooth.SpeakerBytes];
        Check(opusCheck.Encode(Enumerable.Range(0, 2048).Select(i => (float)(.3 * Math.Sin(i * .05))).ToArray(), opusBytes) && opusCheck.Encode(new float[2048], opusBytes),
            "Opus speaker frames are exactly 200 bytes (CBR)");
        // Native mode over Bluetooth: a game's plain rumble goes to the haptic lane, everything else to the pad.
        var rumbleOnly = new byte[48]; rumbleOnly[0] = 2; rumbleOnly[1] = 0x03; rumbleOnly[3] = 40; rumbleOnly[4] = 200;
        Check(GameDriveCounter.HasRumble(rumbleOnly) && BridgeSession.WithoutRumble(rumbleOnly) == null, "A rumble-only game command is taken over entirely by the haptic lane");
        var mixedCommand = (byte[])rumbleOnly.Clone(); mixedCommand[1] = 0x07; mixedCommand[11] = 0x26; mixedCommand[12] = 5; mixedCommand[2] = 0x04; mixedCommand[45] = 9;
        var restCommand = BridgeSession.WithoutRumble(mixedCommand)!;
        Check(restCommand[1] == 0x04 && restCommand[3] == 0 && restCommand[4] == 0 && restCommand[11] == 0x26 && restCommand[12] == 5 && restCommand[2] == 0x04 && restCommand[45] == 9,
            "Trigger effects and lights still reach the pad untouched when the rumble is taken out");
        var improvedRumble = new byte[48]; improvedRumble[0] = 2; improvedRumble[39] = 0x04; improvedRumble[4] = 90;
        Check(GameDriveCounter.HasRumble(improvedRumble) && BridgeSession.WithoutRumble(improvedRumble) == null, "Firmware 2.24 improved rumble is recognised as plain rumble too");
        var driveCount = new GameDriveCounter();
        var triggerOff = new byte[48]; triggerOff[0] = 2; triggerOff[1] = 0x04; triggerOff[11] = 0x05;
        driveCount.Command(mixedCommand); driveCount.Command(triggerOff); driveCount.Haptic(48000); driveCount.Synth(24000);
        Check(driveCount.Snapshot() is { Commands: 2, RumbleCommands: 1, TriggerEffects: 1, LightCommands: 1, HapticMs: 1000, SynthRumbleMs: 500 },
            "Game drive counts commands, rumble, real trigger effects (not 'off'), lights and haptic time");
        // Per-game mode: the user's choice wins, then known DualSense games, then what was learned, then a trial.
        var unknownGame = new GameEntry("NewGame");
        Check(GamePolicy.Decide(unknownGame with { Mode = 2 }, true, true, true).Mode == 2 && GamePolicy.Decide(unknownGame with { Mode = 1, Learned = 2 }, false, true, false).Mode == 1,
            "A game's own mode choice beats known lists and learned verdicts");
        Check(GamePolicy.Decide(unknownGame, true, false, false).Mode == 1 && GamePolicy.Decide(unknownGame with { Learned = 2 }, false, false, true).Mode == 0,
            "Known DualSense games go native; with learning off a learned verdict is ignored");
        Check(GamePolicy.Decide(unknownGame with { Learned = 1 }, false, true, true) is { Mode: 1, Probe: false } && GamePolicy.Decide(unknownGame with { Learned = 2 }, false, true, true) is { Mode: 2, Probe: false },
            "Learned verdicts are applied without another trial");
        Check(GamePolicy.Decide(unknownGame, false, true, true) is { Mode: 1, Probe: true } && GamePolicy.Decide(unknownGame, false, true, false).Mode == 0,
            "An unknown game gets a native trial only when the Bluetooth bridge can run it");
        // With no game in front the engine holds default(Decision); the window reads its note as text.
        Check(default(GamePolicy.Decision).Note == "" && new GamePolicy.Decision(1, null!).Note == "" && new GamePolicy.Decision(1, "x").Note == "x",
            "A decision's note is never null, not even with no game in front");
        var trialStart = new GameDrive(Session: 7);
        Check(!GamePolicy.Drove(trialStart, trialStart with { FeatureReads = 3 }) && GamePolicy.Drove(trialStart, trialStart with { Commands = 1 })
            && GamePolicy.Drove(trialStart, trialStart with { HapticMs = 20 }) && !GamePolicy.Drove(trialStart, new GameDrive(Session: 8, Commands: 5)),
            "A game drove the pad only by commands or haptics in the same bridge session; reading features is not enough");
        var libraryPath = Path.Combine(Path.GetTempPath(), $"genericpad-games-{Guid.NewGuid():N}.json");
        try
        {
            var library = new GameLibrary(libraryPath);
            var changes = 0;
            library.Changed += () => changes++;
            library.Update("Gears", e => e with { Learned = 1, Evidence = "آزمایش بلوتوث" });
            library.Update("gears", e => e with { Profile = 2 });
            library.Update("Other", e => e with { Mode = 2, LastPlayed = new DateTime(2020, 1, 1) });
            library.Update("Other", e => e);
            var savedGames = new GameLibrary(libraryPath);
            Check(savedGames.Get("GEARS") is { Exe: "Gears", Learned: 1, Profile: 2 } && savedGames.Get("Other") is { Mode: 2 } && changes == 3 && savedGames.All[0].Exe == "Other",
                "Game library is saved, names match case-insensitively, unchanged updates are not written");
            savedGames.Update("Gears", g => g with { CoverPath = "cover.png" });
            Check(new GameLibrary(libraryPath).Get("Gears") is { CoverPath: "cover.png", Profile: 2, Learned: 1 },
                "Choosing a game cover preserves the saved profile and detection");
            savedGames.Forget("Other");
            Check(new GameLibrary(libraryPath).All.Length == 1 && !savedGames.Contains("Other"), "A forgotten game is gone from the saved library");
        }
        finally { File.Delete(libraryPath); File.Delete(Path.ChangeExtension(libraryPath, ".bak.json")); }
        Check(GameTracker.ImagePath(Environment.ProcessId) is { } ownPath && string.Equals(ownPath, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) && File.Exists(ownPath),
            "Game tracker reads a process's executable path without opening it for full access");
        // Battery: the Bluetooth address, the idle clock and the battery byte.
        Check(BluetoothPower.ParseAddress("a0-ab-51-12-34-56") == 0xA0AB51123456 && BluetoothPower.ParseAddress("A0:AB:51:12:34:56") == 0xA0AB51123456
            && BluetoothPower.ParseAddress("a0ab51123456") == 0xA0AB51123456 && BluetoothPower.ParseAddress("12345") == null && BluetoothPower.ParseAddress("") == null,
            "Bluetooth address is read from SDL's and Windows' serial formats");
        Check(BluetoothPower.FromPairingReport(new byte[] { 0x09, 0x56, 0x34, 0x12, 0x51, 0xAB, 0xA0, 0x08, 0x25 }) == 0xA0AB51123456
            && BluetoothPower.FromPairingReport(new byte[] { 0x05, 1, 2, 3, 4, 5, 6 }) == null && BluetoothPower.Format(0xA0AB51123456) == "A0:AB:51:12:34:56",
            "Pairing report 0x09 carries the pad's address least significant byte first");
        var restingPad = new PadState { LeftX = .02, RightY = -.03 };
        Check(!PadActivity.Moved(restingPad, restingPad with { LeftX = .06 }) && PadActivity.Moved(restingPad, restingPad with { LeftX = .3 })
            && PadActivity.Moved(restingPad, restingPad with { Touchpad = true }) && PadActivity.Moved(restingPad, restingPad with { RightTrigger = .5 }),
            "Idle clock ignores stick drift but sees any button, stick or trigger");
        var restingUsb = new byte[64]; restingUsb[1] = restingUsb[2] = restingUsb[3] = restingUsb[4] = 0x80; restingUsb[8] = 0x08;
        var driftUsb = (byte[])restingUsb.Clone(); driftUsb[1] = 0x86; driftUsb[7] = 99;
        var pressUsb = (byte[])restingUsb.Clone(); pressUsb[8] = 0x28;
        Check(!PadActivity.Moved(restingUsb, driftUsb) && PadActivity.Moved(restingUsb, pressUsb) && PadActivity.Battery(0x13) == (35, true) && PadActivity.Battery(0x01) == (15, false)
            && PadActivity.Battery(0x2A) == (100, true), "Bridge input: drift and counters are not activity; battery level and charging come from byte 53");
        // 1.6.1: Bluetooth packet queue, SIMD filter, per-trigger zones, background log, input-loop reuse.
        byte[] Marked(byte v) { var h = new byte[Ds5Bluetooth.HapticBytes]; h[0] = v; return h; }
        var qh = new byte[Ds5Bluetooth.HapticBytes]; var qs = new byte[Ds5Bluetooth.SpeakerBytes];
        var hq = new HapticQueue();
        hq.Push(Marked(1), [], 0);
        var hqWait = hq.TryPop(qh, qs, out _, out _, 10);
        hq.Push(Marked(2), [], 20);
        var hqFirst = hq.TryPop(qh, qs, out var hqSpeaker, out var hqAge, 50);
        var hqFirstMark = qh[0];
        var hqSecond = hq.TryPop(qh, qs, out _, out _, 60);
        var hqSecondMark = qh[0];
        var hqDry = hq.TryPop(qh, qs, out _, out _, 70);
        Check(hqWait == HapticQueue.Pop.Waiting && hqFirst == HapticQueue.Pop.Sent && hqFirstMark == 1 && hqAge == 50 && !hqSpeaker
            && hqSecond == HapticQueue.Pop.Sent && hqSecondMark == 2 && hqDry == HapticQueue.Pop.RanDry,
            "Bluetooth queue: playback waits for the two-packet cushion, then sends in order with each packet's age, and reports running dry");
        // A singleton below the startup cushion must not survive a one-second producer stall.
        var resumed = System.Diagnostics.Stopwatch.Frequency;
        hq = new HapticQueue();
        hq.Push(Marked(1), new byte[Ds5Bluetooth.SpeakerBytes], 0);
        hq.Push(Marked(2), [], resumed);
        Check(hq.TryPop(qh, qs, out _, out _, resumed) == HapticQueue.Pop.Waiting && hq.Expired == 1 && hq.Count == 1,
            "After a producer stall, only fresh packets count towards the startup cushion");
        hq.Push(Marked(3), [], resumed + 1);
        Check(hq.TryPop(qh, qs, out var staleSpeaker, out var freshAge, resumed + 1) == HapticQueue.Pop.Sent
            && qh[0] == 2 && !staleSpeaker && freshAge == 1, "The new burst starts with its first fresh haptic packet");
        Check(hq.TryPop(qh, qs, out _, out _, resumed * 2) == HapticQueue.Pop.RanDry && hq.Expired == 2,
            "A running queue also discards expired packets, including speaker payloads");
        hq = new HapticQueue();
        hq.Push(Marked(4), [], 0);
        hq.Push(Marked(5), [], HapticQueue.MaxAgeTicks);
        Check(hq.TryPop(qh, qs, out _, out var boundaryAge, HapticQueue.MaxAgeTicks) == HapticQueue.Pop.Sent
            && qh[0] == 4 && boundaryAge == HapticQueue.MaxAgeTicks, "A packet exactly at the age limit is still on time");

        // A subtle hit after seconds of silence: every packet of it arrives, first one included, nothing replaced.
        hq = new HapticQueue();
        var onset = new List<byte>();
        for (byte i = 1; i <= 5; i++)
        {
            hq.Push(Marked(i), [], i);
            if (hq.TryPop(qh, qs, out _, out _, i) == HapticQueue.Pop.Sent) onset.Add(qh[0]);
        }
        while (hq.TryPop(qh, qs, out _, out _, 9) == HapticQueue.Pop.Sent) onset.Add(qh[0]);
        Check(onset.SequenceEqual(new byte[] { 1, 2, 3, 4, 5 }) && hq.Trimmed == 0 && hq.Overflows == 0,
            "A hit that starts after silence reaches the pad whole: its first packet is kept and nothing is dropped");
        // Steady producer at the cushion: never trimmed. A queue standing two deeper for a second: one packet trimmed.
        hq = new HapticQueue();
        hq.Push(Marked(0), [], 0);
        for (var i = 0; i < 300; i++) { hq.Push(Marked(1), [], i); hq.TryPop(qh, qs, out _, out _, i); }
        var steadyTrimmed = hq.Trimmed;
        hq = new HapticQueue();
        for (var i = 0; i < 4; i++) hq.Push(Marked(0), [], 0);
        for (var i = 0; i < HapticQueue.TrimWindow; i++) { hq.Push(Marked(1), [], i); hq.TryPop(qh, qs, out _, out _, i); }
        Check(steadyTrimmed == 0 && hq.Trimmed == 1 && hq.Count == 3,
            "A queue kept at its cushion is never trimmed; one that stood deeper for a whole second loses its oldest packet, once");
        // One packet too deep: never trimmed (no 21 ms skip), the producer is asked to run 1 % faster instead.
        hq = new HapticQueue();
        for (var i = 0; i < 2; i++) hq.Push(Marked(0), [], 0);
        for (var i = 0; i < HapticQueue.TrimWindow; i++) { hq.Push(Marked(1), [], i); hq.TryPop(qh, qs, out _, out _, i); }
        var speedupAsked = hq.Speedup;
        hq.TryPop(qh, qs, out _, out _, 100);
        for (var i = 0; i < HapticQueue.TrimWindow; i++) { hq.Push(Marked(1), [], 100 + i); hq.TryPop(qh, qs, out _, out _, 100 + i); }
        Check(speedupAsked && hq.Trimmed == 0 && hq.SpeedupWindows == 1 && !hq.Speedup,
            "A queue standing one packet deep asks for a smooth speed-up instead of dropping a packet, and stops asking once it is back");
        hq = new HapticQueue();
        hq.Push(Marked(1), [], 0, felt: false); hq.Push(Marked(2), [], 0);
        hq.TryPop(qh, qs, out _, out _, 1); var firstFelt = hq.LastFelt;
        hq.TryPop(qh, qs, out _, out _, 2);
        Check(!firstFelt && hq.LastFelt, "Each packet carries whether it is the game's own haptics, decided before 8-bit rounding");
        hq = new HapticQueue();
        for (byte i = 1; i <= HapticQueue.Capacity + 1; i++) hq.Push(Marked(i), i == 3 ? new byte[Ds5Bluetooth.SpeakerBytes] : [], i);
        hq.TryPop(qh, qs, out var overflowSpeaker, out _, 20);
        Check(hq.Overflows == 1 && qh[0] == 2 && !overflowSpeaker && hq.TryPop(qh, qs, out var speakerBack, out _, 21) == HapticQueue.Pop.Sent && qh[0] == 3 && speakerBack,
            "A full queue drops its oldest packet; the speaker block travels with its own packet");
        hq = new HapticQueue();
        hq.Underrun(1000); hq.Underrun(2000); hq.Underrun(3000);
        var raised = hq.Cushion;
        hq.Relax(20_000);
        var stillRaised = hq.Cushion;
        hq.Relax(34_000);
        Check(raised == HapticQueue.MaxCushion && stillRaised == HapticQueue.MaxCushion && hq.Cushion == HapticQueue.MaxCushion - 1,
            "Underruns while the game plays deepen the cushion up to four packets; 30 calm seconds step it back down");
        var ageStats = new AgeStats();
        for (var i = 1; i <= 100; i++) ageStats.Add(i);
        var (ageMedian, ageP95) = ageStats.Take();
        Check(ageMedian == 50 && ageP95 == 95 && ageStats.Count == 0 && ageStats.Take() == (0, 0), "Packet ages: median and 95th percentile per second, then reset");

        Check(ageStats.TakeDisplayDelay() is null, "An empty measurement window has no displayed latency");
        ageStats.Add(10); ageStats.Add(40);
        var beforeDelay = ageStats.TakeDisplayDelay();
        ageStats.Add(20); ageStats.Add(40);
        var afterDelay = ageStats.TakeDisplayDelay();
        var nativeStatus = new BridgeStatus(Source: FeedbackSource.GameHaptics, NativeQueueDelay: afterDelay);
        Check(beforeDelay == new QueueDelay(10, 40) && nativeStatus.DisplayQueueDelay == new QueueDelay(20, 40)
            && beforeDelay != nativeStatus.DisplayQueueDelay, "A median-only change invalidates the displayed queue measurement");
        Check((nativeStatus with { Source = FeedbackSource.ConvertedRumble }).DisplayQueueDelay is null
            && (nativeStatus with { Source = FeedbackSource.PlainRumble }).DisplayQueueDelay is null
            && (nativeStatus with { Source = FeedbackSource.Waiting }).DisplayQueueDelay is null,
            "Converted and direct rumble never present the native audio queue as their latency");

        // SIMD dot product: the same waveform as the plain loop, weak short pulses included.
        var simdRandom = new Random(7);
        var simdWindow = new float[HapticDecimator.Taps];
        int simdChecked = 0, simdSame = 0; var simdMaxDiff = 0f; var simdMaxLsb = 0;
        float[] amplitudes = [.004f, .01f, .05f, .8f];
        foreach (var amplitude in amplitudes)
        for (var trial = 0; trial < 1000; trial++)
        {
            Array.Clear(simdWindow);
            var length = simdRandom.Next(10, 41);
            var at = simdRandom.Next(HapticDecimator.Taps - length + 1);
            for (var i = at; i < at + length; i++) simdWindow[i] = amplitude * (float)Math.Sin(i * .7);
            var simdFast = HapticDecimator.Dot(simdWindow); var simdSlow = HapticDecimator.DotScalar(simdWindow);
            simdMaxDiff = Math.Max(simdMaxDiff, Math.Abs(simdFast - simdSlow));
            var lsb = Math.Abs((sbyte)HapticDecimator.ToInt8(simdFast) - (sbyte)HapticDecimator.ToInt8(simdSlow));
            simdMaxLsb = Math.Max(simdMaxLsb, lsb);
            simdChecked++; if (lsb == 0) simdSame++;
        }
        Array.Clear(simdWindow);
        // A weak impulse at the strongest tap must survive filtering, even below one output quantization step.
        simdWindow[HapticDecimator.PeakTap] = amplitudes[0];
        var weakImpulse = HapticDecimator.DotScalar(simdWindow);
        Check(weakImpulse > 0 && Math.Abs(HapticDecimator.Dot(simdWindow) - weakImpulse) < weakImpulse * .00001f,
            "The weakest impulse survives in floating point before quantization");
        var simdSink = 0f;
        for (var i = 0; i < 200000; i++) simdSink += HapticDecimator.Dot(simdWindow) + HapticDecimator.DotScalar(simdWindow); // warm up past tiered JIT
        var simdWatch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 20000; i++) simdSink += HapticDecimator.Dot(simdWindow);
        var simdFastMs = simdWatch.Elapsed.TotalMilliseconds; simdWatch.Restart();
        for (var i = 0; i < 20000; i++) simdSink += HapticDecimator.DotScalar(simdWindow);
        var simdSlowMs = simdWatch.Elapsed.TotalMilliseconds;
        Console.WriteLine($"     haptic FIR: SIMD {simdFastMs:0.0} ms vs scalar {simdSlowMs:0.0} ms for 20000 outputs (lanes {System.Numerics.Vector<float>.Count}, accelerated {System.Numerics.Vector.IsHardwareAccelerated}){(simdSink == 42 ? "" : "")}");
        Check(simdMaxDiff < 1e-5f && simdMaxLsb <= 1 && simdSame >= simdChecked * 999 / 1000,
            $"Haptic filter with SIMD matches the plain loop (max difference {simdMaxDiff:E1}, {simdChecked - simdSame} of {simdChecked} samples off by one step), weak 10-40 sample pulses included");

        // Per-trigger resistance zones (effect 0x21).
        var zone = new byte[11];
        DualSenseEffects.Zone(zone, new TriggerZone(2, 5, 6));
        uint zoneForces = 0; for (var i = 2; i <= 5; i++) zoneForces |= 5u << (3 * i);
        var zoneFlipped = new byte[11];
        DualSenseEffects.Zone(zoneFlipped, new TriggerZone(7, 3, 20));
        var custom = DualSenseEffects.TriggerPreset(3, new TriggerZone(2, 9, 6), new TriggerZone(1, 9, 2));
        var customLeft = new byte[11]; DualSenseEffects.Zone(customLeft, new TriggerZone(2, 9, 6));
        var customRight = new byte[11]; DualSenseEffects.Zone(customRight, new TriggerZone(1, 9, 2));
        Check(zone[0] == 0x21 && zone[1] == 0x3C && zone[2] == 0 && BitConverter.ToUInt32(zone, 3) == zoneForces && zone[7] == 0
            && zoneFlipped[1] == 0x80 && zoneFlipped[2] == 0 && BitConverter.ToUInt32(zoneFlipped, 3) == 7u << 21
            && custom[0] == 0x0c && custom.AsSpan(10, 11).SequenceEqual(customRight) && custom.AsSpan(21, 11).SequenceEqual(customLeft)
            && DualSenseEffects.TriggerPreset(1)[10] == 0x01 && DualSenseEffects.TriggerPreset(0)[21] == 0x05,
            "Custom triggers: each gets its own zone and force (R2 at byte 10, L2 at 21); an end before the start and too much force are clamped; presets unchanged");
        var zoned = new AppSettings(AdaptiveTriggerMode: 3, L2ResistStart: 4, L2ResistEnd: 8, L2ResistForce: 7, R2ResistStart: 0, R2ResistEnd: 3, R2ResistForce: 1);
        var zonedBack = ProfileSlot.From(zoned).ApplyTo(new AppSettings());
        Check(TriggerZone.From(zonedBack) == (new TriggerZone(4, 8, 7), new TriggerZone(0, 3, 1)) && zonedBack.AdaptiveTriggerMode == 3,
            "Each profile keeps its own L2 and R2 resistance");

        // Input loop reuses its state objects: the copy must carry every field.
        var fullPad = new PadState();
        foreach (var property in typeof(PadState).GetProperties().Where(p => p.CanWrite))
            property.SetValue(fullPad, property.PropertyType == typeof(bool) ? true : (object)0.5);
        var copiedPad = new PadState(); copiedPad.CopyFrom(fullPad);
        Check(copiedPad == fullPad && !ReferenceEquals(copiedPad, fullPad), "PadState.CopyFrom copies every field (the input loop reuses its objects)");

        // Background log: callers never wait on the disk, and every line still lands.
        BridgeLog.Flush();
        var realLog = BridgeLog.Path;
        BridgeLog.Path = Path.Combine(Path.GetTempPath(), $"genericpad-test-log-{Environment.ProcessId}.txt");
        try
        {
            var logWatch = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 500; i++) BridgeLog.Write($"test line {i}");
            var logWriteMs = logWatch.Elapsed.TotalMilliseconds;
            var flushed = BridgeLog.Flush(5000);
            var lines = File.ReadAllLines(BridgeLog.Path);
            Console.WriteLine($"     log: 500 lines queued in {logWriteMs:0.0} ms");
            Check(flushed && lines.Length == 500 && lines[0].EndsWith("test line 0") && lines[^1].EndsWith("test line 499"),
                "Bridge log: lines are queued without touching the disk and written in order by the background thread");
        }
        finally { try { File.Delete(BridgeLog.Path); } catch { } BridgeLog.Path = realLog; }
        if (args.Contains("--bt-power-dry"))
        {
            // Read-only: where the pad is and which address would be disconnected. Nothing is sent.
            var btPath = HidNative.FindBluetoothDualSense(null);
            Console.WriteLine($"BT radios: {BluetoothPower.Radios()} · Bluetooth DualSense: {(btPath ?? "none")}");
            if (btPath != null) Console.WriteLine($"BT address: {(BluetoothPower.AddressOf(btPath, null) is { } address ? BluetoothPower.Format(address) : "unreadable")}");
        }
        UsbIpChecks.Run((ok, name) => Check(ok, name));
        XboxGipChecks.Run((ok, name) => Check(ok, name));
        Check(HidHideGuard.InstanceFromPath(@"\\?\HID#{00001124-0000-1000-8000-00805f9b34fb}_VID&0002054c_PID&0df2#8&1b7a2409&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}")
            == @"HID\{00001124-0000-1000-8000-00805f9b34fb}_VID&0002054c_PID&0df2\8&1b7a2409&0&0000", "HidHide instance id is derived from the HID path");
        var toolWatch = System.Diagnostics.Stopwatch.StartNew();
        var stuckTool = HidHideGuard.Run("cmd.exe", "/c echo started & ping -n 20 127.0.0.1", elevated: false, timeoutMs: 700);
        Check(stuckTool == (-1, "") && toolWatch.ElapsedMilliseconds < 6000, "A command-line tool that never finishes is stopped instead of freezing the bridge");
        Check(HidHideGuard.Run("cmd.exe", "/c echo ready", elevated: false) is (0, var said) && said.Trim() == "ready", "A command-line tool's answer is read in full");
        Check(HidHideGuard.Check(null) is HidHideState.AppNotAllowed or HidHideState.NotInstalled or HidHideState.Unknown, "HidHide state is read without admin rights");
        if (!ci)
        {
            var defaultsNow = AudioDefaults.Capture();
            Check(defaultsNow.Length == 6 && defaultsNow.Take(3).All(id => id != null) && AudioDefaults.RestoreIfTakenByController(defaultsNow).Count == 0,
                "Default playback and recording devices are read; nothing is changed when they are unchanged");
        }

        FeatureChecks.Run((ok, name) => Check(ok, name));
        Console.WriteLine($"{passed} regression checks passed.");
        if (args.Contains("--hardware")) await HardwareProbe.Run();
        if (args.Contains("--bt-haptics")) await HardwareProbe.BluetoothHaptics();
        if (args.Contains("--gyro")) await HardwareProbe.Gyro();
        if (args.Contains("--edge")) await HardwareProbe.Edge();
        if (args.Contains("--bridge")) await HardwareProbe.Bridge();
        if (args.Contains("--mic")) await HardwareProbe.Microphone();
        if (args.Contains("--attach")) await BridgeAttachProbe.Run();
        if (args.Contains("--xbox")) { await XboxLiveProbe.Run(args); return; }
        if (args.Contains("--audio-sessions")) { AudioSessionProbe.Run(); return; }
        if (args.Contains("--game-sim")) { await GameSimulation.Run(); return; }
    }
}
