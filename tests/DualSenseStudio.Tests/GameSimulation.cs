using System.Runtime.InteropServices;
using DualSenseStudio.App.Services;

/// <summary>
/// Plays a game against an already running DualSense Studio bridge (another process): reads input, sends a
/// trigger effect and plays haptics and a speaker chime into the virtual pad's own audio device.
/// </summary>
internal static class GameSimulation
{
    public static async Task Run()
    {
        string? hid = null;
        AudioEndpointInfo? endpoint = null;
        using (var audio = new HapticAudio())
        {
            for (var i = 0; i < 60 && (hid == null || endpoint is not { HasHapticChannels: true }); i++)
            {
                hid ??= HidNative.FindWiredDualSense();
                endpoint = audio.Probe();
                if (hid == null || endpoint is not { HasHapticChannels: true }) await Task.Delay(500);
            }
        }
        if (hid == null || endpoint is not { HasHapticChannels: true }) throw new Exception("No virtual DualSense: start DualSense Studio in native mode first");
        Console.WriteLine($"Game sees: {hid}");
        using (var input = HidInput.Open(hid, out var error) ?? throw new Exception(error))
        {
            var report = new byte[128];
            var count = 0;
            var until = Environment.TickCount64 + 1000;
            while (Environment.TickCount64 < until) if (input.Read(report, 200) > 0) count++;
            Console.WriteLine($"Game input: {count} reports/s");
            Console.WriteLine($"Game calibration: {(input.GetFeature(0x05) is { } c ? $"{c.Length} B" : "failed")}");
        }
        Write(hid, 0x01, 160);
        await Task.Delay(1500);
        Write(hid, 0x05, 0);
        using (var stream = new UsbControllerStream(endpoint.Id))
        {
            var frame = 0;
            var speaker = new float[1440 * 2]; var left = new float[1440]; var right = new float[1440];
            while (frame < 48000 * 2)
            {
                var wanted = Math.Min(stream.Wanted(), Math.Min(1440, 48000 * 2 - frame));
                if (wanted <= 0) { await Task.Delay(2); continue; }
                for (var i = 0; i < wanted; i++, frame++)
                {
                    var t = frame / 48000d;
                    left[i] = right[i] = t < 1.5 ? (float)(Math.Sin(2 * Math.PI * 120 * t) * .35) : 0f;
                    speaker[i * 2] = speaker[i * 2 + 1] = t >= 1.5 ? (float)(Math.Sin(2 * Math.PI * 880 * t) * .12 * Math.Exp(-(t - 1.5) * 6)) : 0f;
                }
                stream.Write(speaker.AsSpan(0, wanted * 2), left.AsSpan(0, wanted), right.AsSpan(0, wanted));
            }
            await Task.Delay(500);
        }
        Console.WriteLine("Game simulation finished: trigger effect, 1.5 s haptics, speaker chime");
        RecordMicrophone(5);
    }

    /// <summary>Records from the virtual pad's microphone the way a game would, and prints what the pad's own microphone delivered.</summary>
    private static void RecordMicrophone(int seconds)
    {
        var enumerator = (HapticAudio.IMMDeviceEnumerator)new HapticAudio.MMDeviceEnumeratorComObject();
        HapticAudio.Check(enumerator.EnumAudioEndpoints(1, 1, out var collection)); // capture, active
        HapticAudio.Check(collection.GetCount(out var count));
        string? id = null, name = null;
        for (uint i = 0; i < count && id == null; i++)
        {
            if (collection.Item(i, out var device) != 0) continue;
            if (device.OpenPropertyStore(0, out var store) == 0)
            {
                var friendly = HapticAudio.ReadString(store, HapticAudio.DeviceFriendlyName);
                if (friendly.Contains("Wireless Controller", StringComparison.OrdinalIgnoreCase) || friendly.Contains("DualSense", StringComparison.OrdinalIgnoreCase))
                { device.GetId(out id); name = friendly; }
                HapticAudio.Release(store);
            }
            HapticAudio.Release(device);
        }
        HapticAudio.Release(collection); HapticAudio.Release(enumerator);
        if (id == null) { Console.WriteLine("Game microphone: the virtual pad has no active recording device in Windows"); return; }
        var client = Wasapi.Activate(id);
        try
        {
            var format = Wasapi.Float(2, 0x3);
            HapticAudio.Check(client.Initialize(Wasapi.Shared, Wasapi.AutoConvert, 2_000_000, 0, ref format, 0));
            var capture = Wasapi.Service<IAudioCaptureClient>(client);
            HapticAudio.Check(client.Start());
            Console.WriteLine($"Game microphone: recording {seconds} s from \"{name}\" (speak or tap near the pad)");
            var until = Environment.TickCount64 + seconds * 1000;
            var chunk = new float[48000 * 2];
            long frames = 0, nonZero = 0; var slice = 0; float slicePeak = 0; double sliceEnergy = 0; long sliceFrames = 0;
            var nextSlice = Environment.TickCount64 + 500;
            while (Environment.TickCount64 < until)
            {
                Thread.Sleep(10);
                while (capture.GetNextPacketSize(out var packet) == 0 && packet > 0)
                {
                    HapticAudio.Check(capture.GetBuffer(out var data, out var got, out var flags, out _, out _));
                    var n = (int)Math.Min(got, (uint)chunk.Length / 2);
                    if ((flags & 2) == 0) Marshal.Copy(data, chunk, 0, n * 2); else Array.Clear(chunk, 0, n * 2); // 2 = silent
                    capture.ReleaseBuffer(got);
                    for (var i = 0; i < n; i++)
                    {
                        var v = chunk[i * 2];
                        if (v != 0) nonZero++;
                        slicePeak = Math.Max(slicePeak, Math.Abs(v)); sliceEnergy += v * v;
                    }
                    frames += n; sliceFrames += n;
                }
                if (Environment.TickCount64 < nextSlice) continue;
                var rms = sliceFrames > 0 ? Math.Sqrt(sliceEnergy / sliceFrames) : 0;
                Console.WriteLine($"  {++slice * .5:0.0}s: {sliceFrames} frames · peak {slicePeak:0.0000} · level {(rms <= 0 ? -99 : 20 * Math.Log10(rms)):0.0} dBFS");
                slicePeak = 0; sliceEnergy = 0; sliceFrames = 0; nextSlice += 500;
            }
            client.Stop();
            HapticAudio.Release(capture);
            Console.WriteLine($"Game microphone: {frames} frames recorded ({frames / (double)seconds:0}/s, 48000 expected), {(frames > 0 ? nonZero * 100 / frames : 0)}% non-silent");
        }
        finally { HapticAudio.Release(client); }
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out nint data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }

    private static void Write(string path, byte trigger, byte force)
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
