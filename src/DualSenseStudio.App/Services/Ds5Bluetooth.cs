namespace DualSenseStudio.App.Services;

/// <summary>
/// DualSense Bluetooth output reports for the audio lane: haptics (int8 stereo, 3 kHz) and speaker
/// (Opus) travel in report 0x39, which is how the PS5 drives the actuators without USB. Layout from
/// public reverse engineering (SAxense by Sdore, ds5bridge's PROTOCOL.md); Sony documents none of it.
/// Every Bluetooth output report ends with a little-endian CRC-32 over 0xA2 followed by the report.
/// </summary>
public static class Ds5Bluetooth
{
    public const int StateLength = 78, AudioLength = 547;
    public const int HapticFrames = 64;            // stereo frames per 0x39 packet = 21.33 ms at 3 kHz
    public const int HapticBytes = HapticFrames * 2;
    public const int OpusFrameBytes = 200;         // 10 ms, 48 kHz stereo, CBR 160 kbit/s
    public const int SpeakerBytes = OpusFrameBytes * 2;
    public const int BufferLength = 100;           // pad-side audio buffer; 48 was choppy in ds5bridge's tests
    public const byte SpeakerVolume = 0x64;        // what Wine sends; the pad accepts roughly 61-100
    private const byte OutputSeed = 0xA2;
    private static readonly uint[] Table = BuildTable();

    public static uint Crc32(byte seed, ReadOnlySpan<byte> data)
    {
        var crc = Table[(0xFFFFFFFFu ^ seed) & 0xFF] ^ (0xFFFFFFFFu >> 8);
        foreach (var b in data) crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return ~crc;
    }

    /// <summary>Writes the CRC of everything before the last four bytes into them.</summary>
    public static void Seal(Span<byte> report)
    {
        var crc = Crc32(OutputSeed, report[..^4]);
        for (var i = 0; i < 4; i++) report[report.Length - 4 + i] = (byte)(crc >> (8 * i));
    }

    /// <summary>
    /// State report 0x31 sent when the audio lane opens: full actuator power (motor power reduction 0,
    /// otherwise the pad plays haptics at a fraction of the level), nothing muted or power-saved, and
    /// optionally the speaker route. Rumble bits stay clear: they would switch the actuators off audio.
    /// </summary>
    public static byte[] AudioSetup(int seq, bool speaker, byte motorPower = 0)
    {
        var report = new byte[StateLength];
        report[0] = 0x31; report[1] = (byte)((seq & 0xF) << 4); report[2] = 0x10;
        var common = report.AsSpan(3, 47);
        common[1] = 0x40 | 0x02;            // valid_flag1: motor power level + audio mute/power save
        common[36] = motorPower;            // the player's vibration and trigger intensity (0 = full)
        if (speaker)
        {
            common[0] = 0x80 | 0x20;        // valid_flag0: audio control + speaker volume
            common[5] = SpeakerVolume;
            common[7] = 0x3C;               // output path 3 (speaker), echo and noise cancel as Wine sets them
        }
        Seal(report);
        return report;
    }

    /// <summary>
    /// Audio report 0x39: [0x39, seq, 0x91 6 (flags, buffer x4, counter), 0xD2 64 + two 64-byte haptic
    /// blocks, optional 0xD3 200 + two Opus frames, crc]. An empty speaker span sends haptics only.
    /// </summary>
    public static void AudioPacket(Span<byte> packet, int seq, int counter, ReadOnlySpan<byte> haptics, ReadOnlySpan<byte> speaker, bool headphone = false, bool microphone = false)
    {
        if (packet.Length != AudioLength || haptics.Length != HapticBytes || speaker.Length is not (0 or SpeakerBytes))
            throw new ArgumentException("DualSense audio packet sizes are fixed.");
        packet.Clear();
        packet[0] = 0x39; packet[1] = (byte)((seq & 0xF) << 4);
        packet[2] = 0x91; packet[3] = 6; packet[4] = microphone ? (byte)0x7F : (byte)0x7E;   // bit 0: pad microphone stream
        packet.Slice(5, 4).Fill(BufferLength);
        packet[9] = (byte)counter;
        packet[10] = 0xD2; packet[11] = HapticBytes / 2;
        haptics.CopyTo(packet[12..]);
        if (speaker.Length > 0)
        {
            packet[140] = headphone ? (byte)0xD6 : (byte)0xD3; packet[141] = OpusFrameBytes;
            speaker.CopyTo(packet[142..]);
        }
        Seal(packet);
    }

    /// <summary>USB output report 0x02 (what a game writes to a wired pad) as Bluetooth report 0x31.</summary>
    public static byte[] StateFromUsb(int seq, ReadOnlySpan<byte> usb)
    {
        var report = new byte[StateLength];
        report[0] = 0x31; report[1] = (byte)((seq & 0xF) << 4); report[2] = 0x10;
        usb.Slice(1, Math.Min(47, usb.Length - 1)).CopyTo(report.AsSpan(3));
        Seal(report);
        return report;
    }

    public const int MicControlLength = 142;

    /// <summary>Report 0x32 that switches the pad's microphone stream on or off (flags 0b11 / 0b10).</summary>
    public static byte[] MicControl(int seq, bool on)
    {
        var report = new byte[MicControlLength];
        report[0] = 0x32; report[1] = (byte)((seq & 0xF) << 4);
        report[2] = 0x91; report[3] = 1; report[4] = on ? (byte)0x03 : (byte)0x02;
        Seal(report);
        return report;
    }

    /// <summary>The 71-byte Opus frame of a microphone input report 0x31 (byte 1 bit 1), which starts at byte 3.</summary>
    public static bool MicFrame(ReadOnlySpan<byte> bluetooth, out ReadOnlySpan<byte> opus)
    {
        opus = default;
        if (bluetooth.Length < 3 + PadMicrophone.FrameBytes || bluetooth[0] != 0x31 || (bluetooth[1] & 0x02) == 0) return false;
        opus = bluetooth.Slice(3, PadMicrophone.FrameBytes);
        return true;
    }

    /// <summary>USB status byte 54: bit 0 headphones in the pad's jack, bit 1 a headset microphone, bit 3 USB data.</summary>
    public const int UsbStatusByte = 54, UsbDataConnected = 0x08, HeadphonesConnected = 0x01;

    /// <summary>
    /// Bluetooth input report 0x31 (pad state) as the USB input report 0x01 a wired pad sends. A cabled pad
    /// sets "USB data connected" in its status byte; games whose DualSense haptics are wired-only read it,
    /// so the virtual wired pad sets it too. Everything else, battery included, is the real pad's.
    /// </summary>
    public static bool InputToUsb(ReadOnlySpan<byte> bluetooth, Span<byte> usb64)
    {
        // Byte 1 bit 1 marks microphone audio instead of pad state.
        if (bluetooth.Length < 65 || bluetooth[0] != 0x31 || (bluetooth[1] & 0x02) != 0) return false;
        usb64.Clear();
        usb64[0] = 0x01;
        bluetooth.Slice(2, 63).CopyTo(usb64[1..]);
        usb64[UsbStatusByte] |= UsbDataConnected;
        return true;
    }

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        return table;
    }
}
