using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace DualSenseStudio.App.Services;

/// <summary>What the virtual pad needs from the real one, and where the game's output goes.</summary>
public interface IDualSenseLink
{
    /// <summary>A USB-sized feature report (report id first), or null to stall the request.</summary>
    byte[]? GetFeature(byte id);
    /// <summary>The game's output report 0x02: triggers, lightbar, player LEDs, audio route.</summary>
    void Output(ReadOnlySpan<byte> report);
    /// <summary>The game's audio stream as it plays: 48 kHz, 4 channels, signed 16-bit little endian.</summary>
    void Audio(ReadOnlySpan<byte> pcm);
    /// <summary>The audio stream stopped (interface set to its zero-bandwidth setting).</summary>
    void AudioStopped();
    // Reset plain rumble only on disconnect. Closing the speaker does not stop motor commands.
    void LinkClosed() => AudioStopped();
    /// <summary>The game (or Windows) started or stopped recording from the pad's microphone.</summary>
    void MicrophoneOpened(bool open);
    /// <summary>Fills the next microphone audio: 48 kHz stereo s16le; silence when there is none.</summary>
    void ReadMicrophone(Span<byte> pcm);
}

/// <summary>
/// When each transfer of a stream is done. Windows sends the next one only after that, on the connection that also
/// carries the game's commands, so one can come late. A real bus would not wait: time lost that way is caught up, a
/// third faster than real time so that Windows can follow. Otherwise every late transfer takes a little from the packets
/// waiting for the radio, until the haptics have a gap. A stream that paused starts again from now.
/// </summary>
internal struct IsoClock
{
    internal static readonly long MaxLate = Stopwatch.Frequency / 10;
    private long _nominal, _due;

    public long Next(long now, long length)
    {
        if (now - _nominal > MaxLate) _nominal = _due = now;
        _nominal += length;
        return _due = Math.Max(_nominal, Math.Max(_due, now) + length * 3 / 4);
    }
}

/// <summary>
/// A wired DualSense as Windows and games expect it (VID 054C, PID 0CE6, High-Speed composite):
/// UAC1 audio with a 4-channel speaker (1-2 speaker, 3-4 haptic actuators) and a 2-channel microphone,
/// and the HID interface with the standard report map. Games find the audio endpoint through the
/// same USB container as the HID device, exactly as with a cable. Isochronous transfers are completed
/// at the pace their packets would take on a real bus, so the Windows audio clock runs in real time.
/// </summary>
public sealed class VirtualDualSense : IUsbIpDevice, IDisposable
{
    public const ushort VendorId = 0x054C, ProductId = 0x0CE6;
    private const int SpeakerFrameBytes = 4 * 2, MicPacketBytes = 48 * 2 * 2;
    private readonly IDualSenseLink _link;
    private readonly object _lock = new();
    private readonly Queue<(UsbIpUrb Urb, UsbIpConnection Connection)> _inputUrbs = new();
    private readonly PriorityQueue<(UsbIpUrb Urb, UsbIpConnection Connection), long> _iso = new();
    private readonly AutoResetEvent _isoWake = new(false);
    private readonly Thread _isoThread;
    private readonly byte[] _input = new byte[64];
    private bool _inputFresh;
    private IsoClock _speakerClock, _micClock;
    private int _speakerAlt, _micAlt;
    private volatile bool _stop;

    public UsbIpDeviceInfo Info { get; } = new("1-1", VendorId, ProductId, 0x0100, 3, 1,
        [(1, 1, 0), (1, 2, 0), (1, 2, 0), (3, 0, 0)]);
    public long InputReports { get; private set; }
    public long OutputReports { get; private set; }
    public long AudioPackets { get; private set; }
    /// <summary>Diagnostics: requests the game made that tell how it treats the pad.</summary>
    public event Action<string>? Trace;

    public VirtualDualSense(IDualSenseLink link)
    {
        _link = link;
        _input[0] = 0x01;
        _input[1] = _input[2] = _input[3] = _input[4] = 0x80; // centred sticks until the pad reports
        _input[8] = 0x08;                                       // hat released
        _isoThread = new Thread(IsoLoop) { IsBackground = true, Name = "Virtual DualSense isochronous clock" };
        _isoThread.Start();
    }

    /// <summary>A new input report from the real pad (USB layout, report id 0x01).</summary>
    public void PushInput(ReadOnlySpan<byte> report)
    {
        (UsbIpUrb Urb, UsbIpConnection Connection) waiting;
        lock (_lock)
        {
            report[..Math.Min(report.Length, 64)].CopyTo(_input);
            InputReports++;
            if (!_inputUrbs.TryDequeue(out waiting)) { _inputFresh = true; return; }
            _inputFresh = false;
        }
        CompleteInput(waiting.Urb, waiting.Connection);
    }

    public void Submit(UsbIpUrb urb, UsbIpConnection connection)
    {
        switch (urb.Endpoint)
        {
            case 0: Control(urb, connection); break;
            case 4 when urb.In:
                lock (_lock)
                {
                    if (!_inputFresh) { _inputUrbs.Enqueue((urb, connection)); return; }
                    _inputFresh = false;
                }
                CompleteInput(urb, connection);
                break;
            case 3 when !urb.In:
                if (urb.Data.Length > 0 && urb.Data[0] == 0x02) { _link.Output(urb.Data); OutputReports++; }
                connection.Complete(urb, UsbIpConnection.StatusOk, urb.Data.Length);
                break;
            case 1 when !urb.In && urb.Isochronous: Schedule(urb, connection, ref _speakerClock); break;
            case 2 when urb.In && urb.Isochronous: Schedule(urb, connection, ref _micClock); break;
            default: connection.Complete(urb, UsbIpConnection.StatusStall, 0); break;
        }
    }

    private void CompleteInput(UsbIpUrb urb, UsbIpConnection connection)
    {
        var length = Math.Min(64, urb.Length);
        urb.Data = new byte[length];
        lock (_lock) _input.AsSpan(0, length).CopyTo(urb.Data);
        connection.Complete(urb, UsbIpConnection.StatusOk, length);
    }

    // One packet per millisecond (High-Speed bInterval 4).
    private void Schedule(UsbIpUrb urb, UsbIpConnection connection, ref IsoClock clock)
    {
        lock (_iso) _iso.Enqueue((urb, connection), clock.Next(Stopwatch.GetTimestamp(), urb.Iso.Length * Stopwatch.Frequency / 1000));
        _isoWake.Set();
    }

    private void IsoLoop()
    {
        var mmcss = InputClock.Prioritize("Pro Audio");
        using var clock = new InputClock();
        while (!_stop)
        {
            (UsbIpUrb Urb, UsbIpConnection Connection) next;
            double wait;
            int length = 0;
            lock (_iso)
            {
                // Peek, remove and feed audio together so a disconnect cannot flush halfway through.
                wait = _iso.TryPeek(out next, out var due)
                    ? (due - Stopwatch.GetTimestamp()) * 1000d / Stopwatch.Frequency
                    : double.PositiveInfinity;
                if (wait <= 0)
                {
                    _iso.Dequeue();
                    if (!next.Connection.IsPending(next.Urb.Seq)) continue;
                    length = ProcessIso(next.Urb);
                }
            }
            if (double.IsPositiveInfinity(wait)) _isoWake.WaitOne(50);
            else if (wait > 0) clock.Wait(Math.Min(wait, 5));
            else next.Connection.Complete(next.Urb, UsbIpConnection.StatusOk, length);
        }
        InputClock.Restore(mmcss);
    }

    private int ProcessIso(UsbIpUrb urb)
    {
        var total = 0;
        if (urb.In)
        {
            // Microphone: one millisecond per packet, packed without gaps as USB/IP requires.
            for (var i = 0; i < urb.Iso.Length; i++)
            {
                urb.Iso[i].ActualLength = Math.Min(urb.Iso[i].Length, MicPacketBytes);
                urb.Iso[i].Status = 0;
                total += urb.Iso[i].ActualLength;
            }
            urb.Data = new byte[total];
            _link.ReadMicrophone(urb.Data);
        }
        else
        {
            for (var i = 0; i < urb.Iso.Length; i++)
            {
                ref var p = ref urb.Iso[i];
                var length = Math.Max(0, Math.Min(p.Length, urb.Data.Length - p.Offset)) / SpeakerFrameBytes * SpeakerFrameBytes;
                if (length > 0) _link.Audio(urb.Data.AsSpan(p.Offset, length));
                p.ActualLength = p.Length; p.Status = 0;
                total += p.Length;
            }
            AudioPackets += urb.Iso.Length;
        }
        return total;
    }

    private void Control(UsbIpUrb urb, UsbIpConnection connection)
    {
        var setup = urb.Setup;
        int type = setup[0], request = setup[1];
        int value = BinaryPrimitives.ReadUInt16LittleEndian(setup.AsSpan(2));
        int index = BinaryPrimitives.ReadUInt16LittleEndian(setup.AsSpan(4));
        int length = BinaryPrimitives.ReadUInt16LittleEndian(setup.AsSpan(6));
        byte[]? reply = null;
        var ok = true;
        switch ((type, request))
        {
            case (0x80, 6): reply = DeviceDescriptor(value); ok = reply != null; break;                 // GET_DESCRIPTOR
            case (0x81, 6): reply = (value >> 8) switch { 0x22 => HidReportDescriptor, 0x21 => HidDescriptor, _ => null }; ok = reply != null; break;
            case (0x80, 0): reply = [1, 0]; break;                                                        // GET_STATUS: self powered
            case (0x81, 0) or (0x82, 0): reply = [0, 0]; break;
            case (0x80, 8): reply = [1]; break;                                                           // GET_CONFIGURATION
            case (0x81, 10): reply = [(byte)(index == 1 ? _speakerAlt : index == 2 ? _micAlt : 0)]; break;
            case (0x00, 9) or (0x02, 1) or (0x00, 3) or (0x02, 3): break;                                 // SET_CONFIGURATION, CLEAR/SET_FEATURE
            case (0x01, 11): SetInterface(index, value); break;
            case (0x21, 0x0A) or (0x21, 0x0B): break;                                                     // HID SET_IDLE, SET_PROTOCOL
            case (0xA1, 0x02): reply = [0]; break;                                                        // HID GET_IDLE
            case (0xA1, 0x03): reply = [1]; break;                                                        // HID GET_PROTOCOL: report
            case (0xA1, 0x01):                                                                             // HID GET_REPORT
                if (value >> 8 == 1) lock (_lock) reply = _input.ToArray();
                else if (value >> 8 == 3) { reply = _link.GetFeature((byte)value); ok = reply != null; Trace?.Invoke($"game read feature 0x{value & 0xFF:X2} ({(ok ? $"{reply!.Length} B" : "stalled")})"); }
                else ok = false;
                break;
            case (0x21, 0x09):                                                                             // HID SET_REPORT
                if (value >> 8 == 2 && urb.Data.Length > 0) { _link.Output(urb.Data); OutputReports++; }
                break;
            case (0x22, 0x01): break;                                                                      // UAC SET_CUR (sampling rate)
            case (0xA2, 0x81): reply = [0x80, 0xBB, 0x00]; break;                                          // UAC GET_CUR: 48 kHz
            default: ok = false; break;
        }
        if (!ok)
        {
            Trace?.Invoke($"stalled control request type 0x{type:X2} request 0x{request:X2} value 0x{value:X4} index 0x{index:X4} length {length}");
            connection.Complete(urb, UsbIpConnection.StatusStall, 0);
            return;
        }
        if (urb.In)
        {
            var n = Math.Min(length, reply?.Length ?? 0);
            urb.Data = (reply ?? []).AsSpan(0, n).ToArray();
            connection.Complete(urb, UsbIpConnection.StatusOk, n);
        }
        else connection.Complete(urb, UsbIpConnection.StatusOk, urb.Data.Length);
    }

    private void SetInterface(int iface, int alt)
    {
        Trace?.Invoke(iface switch { 1 => alt == 0 ? "game closed the speaker/haptics stream" : "game opened the speaker/haptics stream (4 ch, 48 kHz)",
            2 => alt == 0 ? "game closed the microphone" : "game opened the microphone", _ => $"interface {iface} alternate {alt}" });
        if (iface == 1)
        {
            if (_speakerAlt != 0 && alt == 0) lock (_iso) { _speakerClock = default; _link.AudioStopped(); }
            _speakerAlt = alt;
        }
        else if (iface == 2)
        {
            if (alt == 0) lock (_iso) _micClock = default;
            if (_micAlt != 0 != (alt != 0)) _link.MicrophoneOpened(alt != 0);
            _micAlt = alt;
        }
    }

    public void Disconnected()
    {
        lock (_lock) { _inputUrbs.Clear(); _inputFresh = true; }
        lock (_iso)
        {
            _iso.Clear();
            _speakerClock = _micClock = default;
            if (_micAlt != 0) _link.MicrophoneOpened(false);
            _speakerAlt = _micAlt = 0;
            _link.LinkClosed();
        }
    }

    public void Dispose()
    {
        _stop = true;
        _isoWake.Set();
        _isoThread.Join(1000);
        _isoWake.Dispose();
    }

    // ---------------------------------------------------------------- descriptors
    public static readonly byte[] Device =
        [0x12, 0x01, 0x00, 0x02, 0x00, 0x00, 0x00, 0x40, 0x4C, 0x05, 0xE6, 0x0C, 0x00, 0x01, 0x01, 0x02, 0x00, 0x01];

    /// <summary>The DualSense HID report map: input 0x01 (63 bytes), output 0x02 (47), and its feature reports.</summary>
    public static readonly byte[] HidReportDescriptor = BuildHidReportDescriptor();

    public static readonly byte[] HidDescriptor =
        [0x09, 0x21, 0x11, 0x01, 0x00, 0x01, 0x22, (byte)HidReportDescriptor.Length, (byte)(HidReportDescriptor.Length >> 8)];

    public static readonly byte[] Configuration = BuildConfiguration();

    private static byte[]? DeviceDescriptor(int value) => (value >> 8) switch
    {
        1 => Device,
        2 => Configuration,
        3 => (value & 0xFF) switch
        {
            0 => [4, 3, 0x09, 0x04],
            1 => StringDescriptor("Sony Interactive Entertainment"),
            2 => StringDescriptor("DualSense Wireless Controller"),
            _ => null,
        },
        _ => null, // device qualifier, BOS, other speed: stall like a single-speed device
    };

    private static byte[] StringDescriptor(string text)
    {
        var body = Encoding.Unicode.GetBytes(text);
        return [(byte)(body.Length + 2), 3, .. body];
    }

    private static byte[] BuildConfiguration()
    {
        byte[] body =
        [
            // Interface 0: audio control. Speaker path IT 1 -> OT 2, microphone path IT 3 -> OT 4.
            0x09, 0x04, 0x00, 0x00, 0x00, 0x01, 0x01, 0x00, 0x00,
            0x0A, 0x24, 0x01, 0x00, 0x01, 0x34, 0x00, 0x02, 0x01, 0x02,
            0x0C, 0x24, 0x02, 0x01, 0x01, 0x01, 0x00, 0x04, 0x33, 0x00, 0x00, 0x00, // USB streaming, 4 ch, FL FR BL BR
            0x09, 0x24, 0x03, 0x02, 0x01, 0x03, 0x00, 0x01, 0x00,                   // speaker
            0x0C, 0x24, 0x02, 0x03, 0x01, 0x02, 0x00, 0x02, 0x03, 0x00, 0x00, 0x00, // microphone, 2 ch
            0x09, 0x24, 0x03, 0x04, 0x01, 0x01, 0x00, 0x03, 0x00,                   // USB streaming
            // Interface 1: speaker + haptics stream, 48 kHz 16-bit 4 channels, 1 ms isochronous OUT.
            0x09, 0x04, 0x01, 0x00, 0x00, 0x01, 0x02, 0x00, 0x00,
            0x09, 0x04, 0x01, 0x01, 0x01, 0x01, 0x02, 0x00, 0x00,
            0x07, 0x24, 0x01, 0x01, 0x01, 0x01, 0x00,
            0x0B, 0x24, 0x02, 0x01, 0x04, 0x02, 0x10, 0x01, 0x80, 0xBB, 0x00,
            0x09, 0x05, 0x01, 0x09, 0x88, 0x01, 0x04, 0x00, 0x00,
            0x07, 0x25, 0x01, 0x00, 0x00, 0x00, 0x00,
            // Interface 2: microphone stream, 48 kHz 16-bit stereo, 1 ms isochronous IN.
            0x09, 0x04, 0x02, 0x00, 0x00, 0x01, 0x02, 0x00, 0x00,
            0x09, 0x04, 0x02, 0x01, 0x01, 0x01, 0x02, 0x00, 0x00,
            0x07, 0x24, 0x01, 0x04, 0x01, 0x01, 0x00,
            0x0B, 0x24, 0x02, 0x01, 0x02, 0x02, 0x10, 0x01, 0x80, 0xBB, 0x00,
            0x09, 0x05, 0x82, 0x05, 0xC4, 0x00, 0x04, 0x00, 0x00,
            0x07, 0x25, 0x01, 0x00, 0x00, 0x00, 0x00,
            // Interface 3: HID, interrupt IN 0x84 and OUT 0x03, 64 bytes, 1 ms.
            0x09, 0x04, 0x03, 0x00, 0x02, 0x03, 0x00, 0x00, 0x00,
            .. HidDescriptor,
            0x07, 0x05, 0x84, 0x03, 0x40, 0x00, 0x04,
            0x07, 0x05, 0x03, 0x03, 0x40, 0x00, 0x04,
        ];
        var total = 9 + body.Length;
        return [0x09, 0x02, (byte)total, (byte)(total >> 8), 0x04, 0x01, 0x00, 0xC0, 0xFA, .. body];
    }

    private static byte[] BuildHidReportDescriptor()
    {
        var d = new List<byte>
        {
            0x05, 0x01, 0x09, 0x05, 0xA1, 0x01,                         // Generic Desktop, Game Pad, Application
            0x85, 0x01,                                                 // input report 0x01
            0x09, 0x30, 0x09, 0x31, 0x09, 0x32, 0x09, 0x35, 0x09, 0x33, 0x09, 0x34,
            0x15, 0x00, 0x26, 0xFF, 0x00, 0x75, 0x08, 0x95, 0x06, 0x81, 0x02, // sticks and triggers
            0x06, 0x00, 0xFF, 0x09, 0x20, 0x95, 0x01, 0x81, 0x02,       // sequence counter
            0x05, 0x01, 0x09, 0x39, 0x15, 0x00, 0x25, 0x07, 0x35, 0x00, 0x46, 0x3B, 0x01, 0x65, 0x14,
            0x75, 0x04, 0x95, 0x01, 0x81, 0x42, 0x65, 0x00,             // hat
            0x05, 0x09, 0x19, 0x01, 0x29, 0x0F, 0x15, 0x00, 0x25, 0x01, 0x75, 0x01, 0x95, 0x0F, 0x81, 0x02, // 15 buttons
            0x06, 0x00, 0xFF, 0x09, 0x21, 0x95, 0x0D, 0x81, 0x02,       // vendor bits
            0x06, 0x00, 0xFF, 0x09, 0x22, 0x15, 0x00, 0x26, 0xFF, 0x00, 0x75, 0x08, 0x95, 0x34, 0x81, 0x02, // motion, touch, status
            0x85, 0x02, 0x09, 0x23, 0x95, 0x2F, 0x91, 0x02,             // output report 0x02
        };
        (byte Id, byte Usage)[] features =
        [
            (0x05, 0x33), (0x08, 0x34), (0x09, 0x24), (0x0A, 0x25), (0x20, 0x26), (0x21, 0x27), (0x22, 0x40), (0x80, 0x28),
            (0x81, 0x29), (0x82, 0x2A), (0x83, 0x2B), (0x84, 0x2C), (0x85, 0x2D), (0xA0, 0x2E), (0xE0, 0x2F), (0xF0, 0x30),
            (0xF1, 0x31), (0xF2, 0x32), (0xF4, 0x35), (0xF5, 0x36),
        ];
        foreach (var (id, usage) in features)
            d.AddRange([0x85, id, 0x09, usage, 0x95, (byte)(FeatureSize(id) - 1), 0xB1, 0x02]);
        d.Add(0xC0);
        return [.. d];
    }

    /// <summary>USB size of a feature report, report id included, as the report map declares it.</summary>
    public static int FeatureSize(byte id) => id switch
    {
        0x05 => 41, 0x08 => 48, 0x09 => 20, 0x0A => 27, 0x21 => 5, 0x82 => 10, 0x85 => 3, 0xA0 => 2, 0xF2 => 16, 0xF5 => 4, _ => 64,
    };
}
