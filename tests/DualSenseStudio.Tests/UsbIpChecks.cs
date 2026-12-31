using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using DualSenseStudio.App.Services;

/// <summary>Talks to the virtual DualSense the way usbip-win2's driver does, over a real TCP socket.</summary>
internal static class UsbIpChecks
{
    private sealed class FakePad : IDualSenseLink
    {
        public readonly List<byte[]> Outputs = [];
        public int AudioBytes;
        public int Stops, Disconnects;
        public byte[]? GetFeature(byte id) => id == 0x05 ? [0x05, .. Enumerable.Range(1, 40).Select(i => (byte)i)] : null;
        public void Output(ReadOnlySpan<byte> report) { lock (Outputs) Outputs.Add(report.ToArray()); }
        public void Audio(ReadOnlySpan<byte> pcm) => Interlocked.Add(ref AudioBytes, pcm.Length);
        public void AudioStopped() => Interlocked.Increment(ref Stops);
        public void LinkClosed() { Interlocked.Increment(ref Disconnects); AudioStopped(); }
        public int MicOpens, MicCloses;
        public void MicrophoneOpened(bool open) { if (open) Interlocked.Increment(ref MicOpens); else Interlocked.Increment(ref MicCloses); }
        public void ReadMicrophone(Span<byte> pcm) => pcm.Fill(0x11);
    }

    internal sealed class Client(NetworkStream stream)
    {
        private uint _seq;
        public uint Send(uint dir, uint ep, byte[]? setup = null, byte[]? data = null, int length = 0, int[]? iso = null)
        {
            var seq = ++_seq;
            var header = new byte[48];
            BinaryPrimitives.WriteUInt32BigEndian(header, 1);
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), seq);
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(8), 0x10001);
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(12), dir);
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(16), ep);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(24), data?.Length ?? length);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(32), iso?.Length ?? -1);
            setup?.CopyTo(header, 40);
            stream.Write(header);
            if (dir == 0 && data != null) stream.Write(data);
            if (iso != null)
            {
                var offset = 0;
                foreach (var size in iso)
                {
                    var d = new byte[16];
                    BinaryPrimitives.WriteInt32BigEndian(d, offset);
                    BinaryPrimitives.WriteInt32BigEndian(d.AsSpan(4), size);
                    stream.Write(d);
                    offset += size;
                }
            }
            return seq;
        }

        public uint Unlink(uint target)
        {
            var header = new byte[48];
            BinaryPrimitives.WriteUInt32BigEndian(header, 2);
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), ++_seq);
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(20), target);
            stream.Write(header);
            return _seq;
        }

        public (uint Command, uint Seq, int Status, byte[] Data, int[] IsoActual) Receive(bool dirIn, int maxData)
        {
            var header = new byte[48];
            stream.ReadExactly(header);
            var command = BinaryPrimitives.ReadUInt32BigEndian(header);
            var seq = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4));
            var status = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(20));
            if (command == 4) return (command, seq, status, [], []);
            var actual = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(24));
            var packets = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(32));
            var data = new byte[dirIn ? actual : 0];
            stream.ReadExactly(data);
            var isoActual = new int[Math.Max(0, packets)];
            for (var i = 0; i < isoActual.Length; i++)
            {
                var d = new byte[16];
                stream.ReadExactly(d);
                isoActual[i] = BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(8));
            }
            return (command, seq, status, data, isoActual);
        }
    }

    internal static byte[] Setup(byte type, byte request, int value, int index, int length) =>
        [type, request, (byte)value, (byte)(value >> 8), (byte)index, (byte)(index >> 8), (byte)length, (byte)(length >> 8)];

    public static void Run(Action<bool, string> check)
    {
        var pad = new FakePad();
        using var device = new VirtualDualSense(pad);
        using var server = new UsbIpServer(device, 0); // any free port: test runs side by side must not meet
        var port = server.Port;

        // Device list, as `usbip list -r` asks for it.
        using (var list = new TcpClient("127.0.0.1", port))
        {
            var s = list.GetStream();
            s.Write([0x01, 0x11, 0x80, 0x05, 0, 0, 0, 0]);
            var reply = new byte[8 + 4 + 312 + 16];
            s.ReadExactly(reply);
            check(BinaryPrimitives.ReadUInt16BigEndian(reply.AsSpan(2)) == 0x0005 && BinaryPrimitives.ReadUInt32BigEndian(reply.AsSpan(8)) == 1
                && Encoding.ASCII.GetString(reply, 12 + 256, 3) == "1-1" && BinaryPrimitives.ReadUInt16BigEndian(reply.AsSpan(12 + 300)) == 0x054C
                && BinaryPrimitives.ReadUInt16BigEndian(reply.AsSpan(12 + 302)) == 0x0CE6 && reply[12 + 311] == 4 && reply[12 + 312] == 1 && reply[12 + 312 + 12] == 3,
                "USB/IP device list: one DualSense 054C:0CE6 with audio and HID interfaces");
        }

        using var tcp = new TcpClient("127.0.0.1", port);
        var stream = tcp.GetStream();
        stream.Write([0x01, 0x11, 0x80, 0x03, 0, 0, 0, 0, .. Encoding.ASCII.GetBytes("1-1"), .. new byte[29]]);
        var import = new byte[8 + 312];
        stream.ReadExactly(import);
        check(BinaryPrimitives.ReadUInt32BigEndian(import.AsSpan(4)) == 0 && BinaryPrimitives.ReadUInt32BigEndian(import.AsSpan(8 + 288 + 8)) == 3 && server.Imported,
            "USB/IP import accepted at High-Speed");
        using (var second = new TcpClient("127.0.0.1", port))
        {
            var s = second.GetStream();
            s.Write([0x01, 0x11, 0x80, 0x03, 0, 0, 0, 0, .. Encoding.ASCII.GetBytes("1-1"), .. new byte[29]]);
            var reply = new byte[8];
            s.ReadExactly(reply);
            check(BinaryPrimitives.ReadUInt32BigEndian(reply.AsSpan(4)) != 0, "A second import of the same pad is refused");
        }

        var client = new Client(stream);
        client.Send(1, 0, Setup(0x80, 6, 0x0100, 0, 18), length: 18);
        var dev = client.Receive(true, 18);
        check(dev.Status == 0 && dev.Data.SequenceEqual(VirtualDualSense.Device), "Device descriptor");
        client.Send(1, 0, Setup(0x80, 6, 0x0200, 0, 0xFFFF), length: 0xFFFF);
        var config = client.Receive(true, 0xFFFF).Data;
        check(ValidConfiguration(config), "Configuration descriptor: lengths, 4 interfaces, UAC1 4-channel speaker, mic, HID endpoints");
        client.Send(1, 0, Setup(0x80, 6, 0x0302, 0x0409, 255), length: 255);
        var name = client.Receive(true, 255).Data;
        check(Encoding.Unicode.GetString(name, 2, name.Length - 2) == "DualSense Wireless Controller", "Product string names the audio endpoint like a real pad");
        client.Send(1, 0, Setup(0x80, 6, 0x0600, 0, 10), length: 10);
        check(client.Receive(true, 10).Status == -32, "Device qualifier stalls like a single-speed device");
        client.Send(1, 0, Setup(0x81, 6, 0x2200, 3, 0x200), length: 0x200);
        var map = client.Receive(true, 0x200).Data;
        check(map.SequenceEqual(VirtualDualSense.HidReportDescriptor) && ReportSizes(map) is var sizes
            && sizes[(1, 0)] == 64 && sizes[(2, 1)] == 48 && sizes[(5, 2)] == 41 && sizes[(9, 2)] == 20 && sizes[(0x20, 2)] == 64,
            "HID report map: input 0x01 = 64 bytes, output 0x02 = 48, calibration 41, pairing 20, firmware 64");
        client.Send(0, 0, Setup(0x00, 9, 1, 0, 0));
        client.Send(0, 0, Setup(0x01, 11, 1, 1, 0));
        check(client.Receive(false, 0).Status == 0 && client.Receive(false, 0).Status == 0, "SET_CONFIGURATION and SET_INTERFACE accepted");
        client.Send(1, 0, Setup(0xA1, 1, 0x0305, 3, 41), length: 41);
        var calibration = client.Receive(true, 41);
        check(calibration.Status == 0 && calibration.Data.Length == 41 && calibration.Data[0] == 5 && calibration.Data[40] == 40, "Feature report 0x05 comes from the real pad");
        client.Send(1, 0, Setup(0xA1, 1, 0x0381, 3, 64), length: 64);
        check(client.Receive(true, 64).Status == -32, "A feature the pad does not answer stalls");

        // Input: the interrupt IN transfer waits for the pad's next report.
        var waiting = client.Send(1, 4, length: 64);
        Thread.Sleep(30);
        check(stream.DataAvailable == false, "Interrupt IN waits for a real input report");
        var report = new byte[64]; report[0] = 1; report[1] = 0x11; report[9] = 0x20;
        device.PushInput(report);
        var input = client.Receive(true, 64);
        check(input.Seq == waiting && input.Data.SequenceEqual(report), "The pad's report reaches the game unchanged");
        var unlinked = client.Send(1, 4, length: 64);
        var unlink = client.Unlink(unlinked);
        var unlinkReply = client.Receive(true, 0);
        device.PushInput(report);
        Thread.Sleep(30);
        check(unlinkReply.Command == 4 && unlinkReply.Seq == unlink && unlinkReply.Status == -104 && !stream.DataAvailable,
            "Unlinked transfer is answered once and never completed afterwards");

        // Output: what the game writes reaches the pad.
        var output = new byte[48]; output[0] = 2; output[1] = 0x0C; output[11] = 0x26;
        client.Send(0, 3, data: output);
        check(client.Receive(false, 0).Status == 0 && pad.Outputs.Count == 1 && pad.Outputs[0].SequenceEqual(output), "Game output report (trigger effect) is forwarded");

        // Audio: ten 1 ms packets of 4-channel 48 kHz complete in about 10 ms, not instantly.
        var watch = Stopwatch.StartNew();
        var audio = client.Send(0, 1, data: new byte[3840], iso: Enumerable.Repeat(384, 10).ToArray());
        var played = client.Receive(false, 0);
        var elapsed = watch.Elapsed.TotalMilliseconds;
        check(played.Seq == audio && played.Status == 0 && played.IsoActual.All(a => a == 384) && pad.AudioBytes == 3840 && elapsed >= 8 && elapsed < 60,
            $"Speaker/haptic stream is consumed in real time ({elapsed:0.0} ms for 10 ms)");
        watch.Restart();
        client.Send(0, 1, data: new byte[3840], iso: Enumerable.Repeat(384, 10).ToArray());
        client.Send(0, 1, data: new byte[3840], iso: Enumerable.Repeat(384, 10).ToArray());
        client.Receive(false, 0); client.Receive(false, 0);
        // The transfer before may have come late, and then these two make up for it, a quarter each at the most.
        check(watch.Elapsed.TotalMilliseconds >= 15, $"Queued audio keeps the 1 ms per packet clock ({watch.Elapsed.TotalMilliseconds:0.0} ms for 20 ms)");
        client.Send(1, 2, length: 5 * 196, iso: Enumerable.Repeat(196, 5).ToArray());
        var mic = client.Receive(true, 5 * 196);
        check(mic.Status == 0 && mic.Data.Length == 5 * 192 && mic.IsoActual.All(a => a == 192) && mic.Data.All(b => b == 0x11),
            "Microphone returns the pad's audio packed, 48 frames per packet");
        client.Send(0, 0, Setup(0x01, 11, 1, 2, 0));
        client.Receive(false, 0);
        client.Send(0, 0, Setup(0x01, 11, 0, 2, 0));
        client.Receive(false, 0);
        check(pad.MicOpens == 1 && pad.MicCloses == 1, "Opening and closing the microphone stream is passed on once each");
        client.Send(0, 0, Setup(0x01, 11, 0, 1, 0));
        client.Receive(false, 0);
        check(pad.Stops == 1 && pad.Disconnects == 0, "Closing the speaker stream flushes the Bluetooth audio lane");
        // Disconnect while both endpoint clocks still have work queued.
        for (var i = 0; i < 8; i++)
            client.Send(0, 1, data: new byte[3840], iso: Enumerable.Repeat(384, 10).ToArray());
        tcp.Close();
        check(SpinWait.SpinUntil(() => !server.Imported, 2500) && pad.Stops >= 2 && pad.Disconnects == 1,
            "Disconnect flushes pending isochronous transfers before the device is available again");
        using var next = new TcpClient("127.0.0.1", port);
        var reopened = next.GetStream();
        reopened.ReadTimeout = 2500;
        reopened.Write([0x01, 0x11, 0x80, 0x03, 0, 0, 0, 0, .. Encoding.ASCII.GetBytes("1-1"), .. new byte[29]]);
        reopened.ReadExactly(import);
        var resumed = new Client(reopened);
        resumed.Send(0, 1, data: new byte[3840], iso: Enumerable.Repeat(384, 10).ToArray());
        check(resumed.Receive(false, 3840).Status == 0, "Audio resumes after re-import with pending packets discarded");
        if (Environment.GetEnvironmentVariable("STUDIO_STRESS")=="1")
        {
            next.Close();
            for(int turn=0;turn<1000;turn++)
            {
                if(!SpinWait.SpinUntil(()=>!server.Imported,2500)) throw new TimeoutException($"Disconnect {turn}");
                using var peer = new TcpClient("127.0.0.1",port){NoDelay=true};
                var channel = peer.GetStream();
                channel.ReadTimeout=2500;
                channel.Write([0x01,0x11,0x80,0x03,0,0,0,0,.. Encoding.ASCII.GetBytes("1-1"),.. new byte[29]]);
                channel.ReadExactly(import);
                if(BinaryPrimitives.ReadUInt32BigEndian(import.AsSpan(4))!=0) throw new IOException($"Import {turn}");
                var round = new Client(channel);
                round.Send(0,1,data:new byte[384],iso:[384]);
                if(round.Receive(false,384).Status!=0) throw new IOException($"Audio {turn}");
            }
            check(SpinWait.SpinUntil(()=>!server.Imported,2500) && pad.Disconnects==1002,"1000 simulated USB/IP reconnects with audio");
        }
    }

    private static bool ValidConfiguration(byte[] c)
    {
        if (c.Length < 9 || c[1] != 2 || (c[2] | c[3] << 8) != c.Length || c[4] != 4) return false;
        var interfaces = new HashSet<int>();
        var endpoints = new List<(byte Address, byte Attributes, int Size)>();
        var acTotal = 0;
        for (var at = 0; at < c.Length; at += c[at])
        {
            if (c[at] == 0 || at + c[at] > c.Length) return false;
            if (c[at + 1] == 4) interfaces.Add(c[at + 2]);
            if (c[at + 1] == 5) endpoints.Add((c[at + 2], c[at + 3], c[at + 4] | c[at + 5] << 8));
            if (c[at + 1] == 0x24 && c[at + 2] == 1 && c[at] == 10) acTotal = c[at + 5] | c[at + 6] << 8;
        }
        var acLength = 0;
        for (var at = 18; at < c.Length && c[at + 1] == 0x24; at += c[at]) acLength += c[at];
        return interfaces.SetEquals([0, 1, 2, 3]) && acTotal == acLength
            && endpoints.Contains((0x01, 0x09, 392)) && endpoints.Contains((0x82, 0x05, 196))
            && endpoints.Contains((0x84, 0x03, 64)) && endpoints.Contains((0x03, 0x03, 64))
            && c.AsSpan().IndexOf(new byte[] { 0x0C, 0x24, 0x02, 0x01, 0x01, 0x01, 0x00, 0x04, 0x33, 0x00 }) > 0;
    }

    // Walks HID short items and adds up report sizes per (report id, kind): 0 input, 1 output, 2 feature.
    private static Dictionary<(int Id, int Kind), int> ReportSizes(byte[] d)
    {
        var bits = new Dictionary<(int, int), int>();
        int id = 0, size = 0, count = 0;
        for (var at = 0; at < d.Length;)
        {
            var prefix = d[at];
            var length = (prefix & 3) == 3 ? 4 : prefix & 3;
            var value = 0;
            for (var i = 0; i < length; i++) value |= d[at + 1 + i] << (8 * i);
            switch (prefix & 0xFC)
            {
                case 0x84: id = value; break;
                case 0x74: size = value; break;
                case 0x94: count = value; break;
                case 0x80: case 0x90: case 0xB0:
                    var kind = (prefix & 0xFC) switch { 0x80 => 0, 0x90 => 1, _ => 2 };
                    bits[(id, kind)] = bits.GetValueOrDefault((id, kind)) + size * count;
                    break;
            }
            at += 1 + length;
        }
        return bits.ToDictionary(p => p.Key, p => p.Value / 8 + 1);
    }
}
