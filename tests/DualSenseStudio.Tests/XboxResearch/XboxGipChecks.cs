using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;

/// <summary>Plays Windows' Xbox driver against the virtual Xbox Series pad over a real USB/IP socket.</summary>
internal static class XboxGipChecks
{
    public static void Run(Action<bool, string> check)
    {
        // Framing on its own: the metadata splits and reassembles exactly, ACKs where the host expects them.
        var chunks = Gip.Chunks(Gip.Metadata, 7, VirtualXboxSeries.MetadataBlob);
        var rebuilt = new List<byte>();
        var allParse = true;
        foreach (var (packet, _) in chunks)
        {
            allParse &= Gip.TryParse(packet, out var parsed) && packet.Length <= 64;
            rebuilt.AddRange(parsed.Payload ?? []);
        }
        check(allParse, "Every metadata chunk parses and fits a 64-byte packet");
        var plain = VirtualXboxSeries.BuildMetadata(security: false);
        // GP2040-CE's header, device block offsets, firmware, command lists and class count, as published.
        const string gp2040 = "10000100" + "00000000000000000000" + "B600" + "770016001B001C0023002900" + "4600" + "0000000000000000"
            + "0101000200" + "00" + "06010203040607" + "05010405060A" + "011A00";
        check(Convert.ToHexString(VirtualXboxSeries.MetadataBlob).StartsWith(gp2040) && Encoding.ASCII.GetString(VirtualXboxSeries.MetadataBlob, 60, 26) == "Windows.Xbox.Input.Gamepad",
            "Metadata builder reproduces GP2040-CE's blob (security listed)");
        check(plain.Length == 180 && plain[14] == 180 && plain[16] == 0x75 && plain[44] == 5 && !plain.AsSpan(45, 5).Contains((byte)0x06) && plain[50] == 4
            && !plain.AsSpan(51, 4).Contains((byte)0x06) && plain.AsSpan(55, 3).SequenceEqual(new byte[] { 0x01, 0x1A, 0x00 }), "Metadata without the security command keeps every offset consistent");
        check(VirtualXboxSeries.MetadataBlob.Length == 182 && rebuilt.SequenceEqual(VirtualXboxSeries.MetadataBlob)
            && chunks[0].Packet[1] == 0xF0 && chunks[0].Packet[4] == 0xB6 && chunks[0].Packet[5] == 0x01 && chunks[0].WantsAck
            && !chunks[1].WantsAck && chunks[^2].WantsAck && chunks[^1].Packet.Length == 6 && chunks[^1].Packet[3] == 0,
            "Metadata: 182 bytes in four chunks plus an empty end chunk; ACK on the first and the last");
        var input = Gip.InputPayload(new PadState { A = true, Start = true, Up = true, RightThumb = true, LeftTrigger = 1, LeftX = -1, RightY = 1 });
        check(input[0] == 0x14 && input[1] == 0x81 && BinaryPrimitives.ReadUInt16LittleEndian(input.AsSpan(2)) == 1023
            && BinaryPrimitives.ReadInt16LittleEndian(input.AsSpan(6)) == short.MinValue && BinaryPrimitives.ReadInt16LittleEndian(input.AsSpan(12)) == short.MaxValue,
            "GIP input core: menu + A, D-pad up + R3, 10-bit trigger, signed axes with Y up");

        using var device = new VirtualXboxSeries();
        using var server = new UsbIpServer(device, 0); // any free port: test runs side by side must not meet
        (byte Strong, byte Weak) rumble = default;
        (byte Left, byte Right) triggers = default;
        device.RumbleFeedback += (s, w) => rumble = (s, w);
        device.TriggerFeedback += (l, r) => triggers = (l, r);

        using var tcp = new TcpClient("127.0.0.1", server.Port);
        var stream = tcp.GetStream();
        stream.Write([0x01, 0x11, 0x80, 0x03, 0, 0, 0, 0, .. Encoding.ASCII.GetBytes(VirtualXboxSeries.BusId), .. new byte[29]]);
        var import = new byte[8 + 312];
        stream.ReadExactly(import);
        var info = import.AsSpan(8);
        check(BinaryPrimitives.ReadUInt32BigEndian(import.AsSpan(4)) == 0 && BinaryPrimitives.ReadUInt32BigEndian(info[(256 + 32 + 8)..]) == 2
            && BinaryPrimitives.ReadUInt16BigEndian(info[300..]) == 0x045E && BinaryPrimitives.ReadUInt16BigEndian(info[302..]) == 0x0B12
            && info[306] == 0xFF && info[307] == 0x47 && info[308] == 0xD0,
            "USB/IP import: Xbox Series 045E:0B12, Full-Speed, vendor class FF/47/D0 that Windows' Xbox driver binds");

        var client = new UsbIpChecks.Client(stream);
        client.Send(1, 0, UsbIpChecks.Setup(0x80, 6, 0x0100, 0, 18), length: 18);
        check(client.Receive(true, 18).Data.SequenceEqual(device.Device), "Xbox device descriptor");
        client.Send(1, 0, UsbIpChecks.Setup(0x80, 6, 0x0200, 0, 255), length: 255);
        var config = client.Receive(true, 255).Data;
        check(config.Length == 32 && config[14] == 0xFF && config[15] == 0x47 && config[16] == 0xD0 && config[20] == 0x81 && config[27] == 0x01,
            "Configuration: one GIP interface with interrupt IN 0x81 and OUT 0x01");
        client.Send(1, 0, UsbIpChecks.Setup(0x80, 6, 0x03EE, 0, 255), length: 255);
        var os = client.Receive(true, 255).Data;
        client.Send(1, 0, UsbIpChecks.Setup(0xC0, 0x20, 0, 4, 40), length: 40);
        var compat = client.Receive(true, 40).Data;
        check(Encoding.Unicode.GetString(os, 2, 14) == "MSFT100" && os[16] == 0x20 && Encoding.ASCII.GetString(compat, 18, 6) == "XGIP10",
            "Microsoft OS descriptor names compatible id XGIP10");

        client.Send(0, 0, UsbIpChecks.Setup(0x00, 9, 1, 0, 0));
        client.Receive(false, 0);
        var started = Environment.TickCount64;
        client.Send(1, 1, length: 64);
        var announce = client.Receive(true, 64).Data;
        var waited = Environment.TickCount64 - started;
        check(announce.Length == 32 && announce[0] == 0x02 && announce[1] == 0x20 && announce[3] == 0x1C
            && BinaryPrimitives.ReadUInt16LittleEndian(announce.AsSpan(12)) == 0x045E && BinaryPrimitives.ReadUInt16LittleEndian(announce.AsSpan(14)) == 0x0B12 && waited >= 400,
            $"Announce arrives half a second after configuration ({waited} ms), with VID/PID");

        // Windows asks for the metadata; the pad answers in chunks and waits for each requested ACK.
        client.Send(0, 1, data: [0x04, 0x20, 0x01, 0x00]);
        client.Receive(false, 0);
        var metadata = new List<byte>();
        var chunkCount = 0;
        while (chunkCount < 10)
        {
            client.Send(1, 1, length: 64);
            var chunk = client.Receive(true, 64).Data;
            if (!Gip.TryParse(chunk, out var packet) || packet.Command != Gip.Metadata) break;
            chunkCount++;
            metadata.AddRange(packet.Payload);
            if (packet.WantsAck)
            {
                client.Send(0, 1, data: [0x01, 0x20, packet.Sequence, 0x09, 0x00, 0x04, 0x20, (byte)metadata.Count, (byte)(metadata.Count >> 8), 0, 0,
                    (byte)(device.Metadata.Length - metadata.Count), (byte)((device.Metadata.Length - metadata.Count) >> 8)]);
                client.Receive(false, 0);
            }
            if (packet.Payload.Length == 0) break;
        }
        check(chunkCount == 5 && metadata.SequenceEqual(device.Metadata), $"Metadata delivered whole over GIP ({chunkCount} chunks)");

        // A host packet that asks for an ACK gets one first; power on makes the pad ready.
        client.Send(0, 1, data: [0x05, 0x30, 0x02, 0x01, 0x00]);
        client.Receive(false, 0);
        client.Send(1, 1, length: 64);
        var ack = client.Receive(true, 64).Data;
        check(ack.SequenceEqual(new byte[] { 0x01, 0x20, 0x02, 0x09, 0x00, 0x05, 0x20, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00 }) && device.Ready,
            "Power-on is acknowledged and makes the controller ready for games");
        client.Send(1, 1, length: 64);
        var neutral = client.Receive(true, 64).Data;
        device.Update(new PadState { B = true, RightTrigger = .5 });
        client.Send(1, 1, length: 64);
        var pressed = client.Receive(true, 64).Data;
        check(neutral[0] == 0x20 && neutral.Length == 18 && pressed[0] == 0x20 && pressed[2] == neutral[2] + 1 && pressed[4] == 0x20
            && BinaryPrimitives.ReadUInt16LittleEndian(pressed.AsSpan(8)) == 512, "Input 0x20 follows the pad, with a rising sequence number");
        device.Update(new PadState { B = true, RightTrigger = .5, Guide = true });
        client.Send(1, 1, length: 64);
        var guide = client.Receive(true, 64).Data;
        check(guide.Length == 6 && guide[0] == 0x07 && guide[1] == 0x20 && guide[4] == 0x01 && guide[5] == 0x5B, "Guide button goes as virtual key 0x5B");

        client.Send(0, 1, data: [0x09, 0x00, 0x03, 0x09, 0x00, 0x0F, 50, 100, 100, 20, 0xFF, 0x00, 0xEB]);
        client.Receive(false, 0);
        check(rumble == (255, 51) && triggers == (127, 255) && device.RumbleCommands == 1,
            "Rumble 0x09: main motors and impulse triggers reach GenericPad (0-100 to 0-255)");
        client.Send(0, 1, data: [0x09, 0x00, 0x04, 0x09, 0x00, 0x08, 0, 0, 0, 0, 0xFF, 0x00, 0xEB]);
        client.Receive(false, 0);
        check(rumble == (255, 51) && triggers == (0, 255), "The motor mask changes only the motors it names");
    }
}
