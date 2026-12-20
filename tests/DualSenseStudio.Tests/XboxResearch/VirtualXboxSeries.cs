using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Text;
using DualSenseStudio.App.Models;

namespace DualSenseStudio.App.Services;

/// <summary>
/// GIP (Gaming Input Protocol) framing, as Microsoft published it for USB (MS-GIPUSB) and as GP2040-CE
/// implements it (MIT): [command, flags, sequence, length LEB128 (, chunk offset LEB128)] + payload.
/// </summary>
public static class Gip
{
    public const byte Ack = 0x01, Announce = 0x02, KeepAlive = 0x03, Metadata = 0x04, Power = 0x05, Auth = 0x06,
        GuideKey = 0x07, Rumble = 0x09, Led = 0x0A, Input = 0x20;
    public const byte NeedsAck = 0x10, Internal = 0x20, ChunkStart = 0x40, Chunked = 0x80;
    /// <summary>A 64-byte USB packet minus the six-byte header of a chunk.</summary>
    public const int MaxChunk = 0x3A;

    public readonly record struct Packet(byte Command, byte Flags, byte Sequence, byte[] Payload, int ChunkOffset)
    {
        public bool WantsAck => (Flags & NeedsAck) != 0;
    }

    public static byte[] Build(byte command, byte flags, byte sequence, ReadOnlySpan<byte> payload)
    {
        var length = Leb128(payload.Length);
        return [command, flags, sequence, .. length, .. payload];
    }

    public static bool TryParse(ReadOnlySpan<byte> data, out Packet packet)
    {
        packet = default;
        if (data.Length < 4) return false;
        var at = 3;
        if (!ReadLeb128(data, ref at, out var length)) return false;
        var offset = 0;
        if ((data[1] & Chunked) != 0 && !ReadLeb128(data, ref at, out offset)) return false;
        if (length > data.Length - at) return false;
        packet = new(data[0], data[1], data[2], data.Slice(at, length).ToArray(), offset);
        return true;
    }

    /// <summary>Acknowledges a host packet: how much of its payload arrived and how much is left.</summary>
    public static byte[] AckFor(Packet packet, int received, int remaining) =>
        [Ack, Internal, packet.Sequence, 0x09, 0x00, packet.Command, Internal,
            (byte)received, (byte)(received >> 8), 0x00, 0x00, (byte)remaining, (byte)(remaining >> 8)];

    /// <summary>
    /// A long internal message (the metadata) split the way the host expects: the first chunk carries the
    /// total size, the others their offset; the first, every fifth and the last data chunk ask for an ACK,
    /// and an empty chunk at the total size ends it.
    /// </summary>
    public static List<(byte[] Packet, bool WantsAck)> Chunks(byte command, byte sequence, byte[] data)
    {
        var chunks = new List<(byte[], bool)>();
        var sent = 0;
        while (true)
        {
            var size = Math.Min(MaxChunk, data.Length - sent);
            var first = chunks.Count == 0;
            var ack = size > 0 && (first || (chunks.Count + 1) % 5 == 0 || data.Length - sent <= MaxChunk);
            var flags = (byte)(Internal | Chunked | (first ? ChunkStart : 0) | (ack ? NeedsAck : 0));
            var offset = first ? data.Length : sent;
            // Always a six-byte header: a short length or offset is padded to two LEB128 bytes.
            byte[] header = size != 0 && offset < 0x80
                ? [command, flags, sequence, (byte)(size | 0x80), 0x00, (byte)offset]
                : [command, flags, sequence, (byte)size, (byte)(offset & 0x7F | 0x80), (byte)(offset >> 7)];
            chunks.Add(([.. header, .. data.AsSpan(sent, size)], ack));
            if (size == 0) return chunks;
            sent += size;
        }
    }

    /// <summary>The 14-byte gamepad core of input message 0x20; the guide button travels separately (0x07).</summary>
    public static byte[] InputPayload(PadState p)
    {
        var d = new byte[14];
        d[0] = (byte)((p.Start ? 0x04 : 0) | (p.Back ? 0x08 : 0) | (p.A ? 0x10 : 0) | (p.B ? 0x20 : 0) | (p.X ? 0x40 : 0) | (p.Y ? 0x80 : 0));
        d[1] = (byte)((p.Up ? 0x01 : 0) | (p.Down ? 0x02 : 0) | (p.Left ? 0x04 : 0) | (p.Right ? 0x08 : 0)
            | (p.LeftShoulder ? 0x10 : 0) | (p.RightShoulder ? 0x20 : 0) | (p.LeftThumb ? 0x40 : 0) | (p.RightThumb ? 0x80 : 0));
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(2), Trigger(p.LeftTrigger));
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(4), Trigger(p.RightTrigger));
        BinaryPrimitives.WriteInt16LittleEndian(d.AsSpan(6), Axis(p.LeftX));
        BinaryPrimitives.WriteInt16LittleEndian(d.AsSpan(8), Axis(p.LeftY));
        BinaryPrimitives.WriteInt16LittleEndian(d.AsSpan(10), Axis(p.RightX));
        BinaryPrimitives.WriteInt16LittleEndian(d.AsSpan(12), Axis(p.RightY));
        return d;
    }

    /// <summary>Rumble 0x09 body: [0, motor mask, left trigger, right trigger, strong, weak, on, off, repeat], 0-100.</summary>
    public readonly record struct RumbleCommand(byte Mask, byte LeftTrigger, byte RightTrigger, byte Strong, byte Weak, byte On, byte Off, byte Repeat);

    public static bool TryParseRumble(ReadOnlySpan<byte> payload, out RumbleCommand command)
    {
        command = default;
        if (payload.Length < 9 || payload[0] != 0x00) return false;
        command = new(payload[1], payload[2], payload[3], payload[4], payload[5], payload[6], payload[7], payload[8]);
        return true;
    }

    private static ushort Trigger(double v) => (ushort)Math.Round(Math.Clamp(v, 0, 1) * 1023);
    private static short Axis(double v) => v >= 0 ? (short)Math.Round(Math.Clamp(v, 0, 1) * short.MaxValue) : (short)Math.Round(Math.Clamp(v, -1, 0) * -short.MinValue);

    private static byte[] Leb128(int value)
    {
        var bytes = new List<byte>();
        do { var b = (byte)(value & 0x7F); value >>= 7; bytes.Add(value != 0 ? (byte)(b | 0x80) : b); } while (value != 0);
        return [.. bytes];
    }

    private static bool ReadLeb128(ReadOnlySpan<byte> data, ref int at, out int value)
    {
        value = 0;
        for (var shift = 0; shift < 28 && at < data.Length; shift += 7)
        {
            var b = data[at++];
            value |= (b & 0x7F) << shift;
            if ((b & 0x80) == 0) return true;
        }
        return false;
    }
}

/// <summary>
/// A wired Xbox Series X|S controller (045E:0B12) served over USB/IP. Speaks GIP: announce, metadata on
/// request, input 0x20, guide 0x07, keep-alive 0x03; takes rumble 0x09, power 0x05, LED 0x0A.
/// RESEARCH ONLY, not in the app. Tested on Windows 11 (10.0.26300, November 2026): Windows binds its Xbox
/// driver (dc1-controller + xboxgip), completes the handshake and powers the pad on, then starts Xbox
/// security authentication (command 0x06) and retries it four times. A pad that cannot answer is put in
/// power mode 0x07 and never reaches XInput or Windows.Gaming.Input; the same with the security command
/// left out of the metadata and with the third-party identity 0E6F:02A4. Only a licensed controller's
/// security chip can answer, so this would need one passed through.
/// </summary>
public sealed class VirtualXboxSeries : IUsbIpDevice, IDisposable
{
    public const ushort VendorId = 0x045E, ProductId = 0x0B12;
    public const int Port = 3241;
    public const string BusId = "1-2";
    private const int KeepAliveMs = 15000, AckWaitMs = 300, AnnounceDelayMs = 500;
    private readonly object _lock = new();
    private readonly Queue<(UsbIpUrb Urb, UsbIpConnection Connection)> _inUrbs = new();
    private readonly Queue<byte[]> _outgoing = new();
    private readonly Thread _worker;
    private readonly AutoResetEvent _wake = new(false);
    private readonly byte[] _deviceId;
    private byte[] _input = Gip.InputPayload(new());
    private bool _guide, _inputDirty, _guideDirty;
    private List<(byte[] Packet, bool WantsAck)>? _chunks;
    private int _chunk;
    private long _ackDeadline, _configuredAt = -1, _announcedAt, _lastHost, _nextKeepAlive;
    private int _announces;
    private byte _inputSeq, _guideSeq, _keepAliveSeq;
    private volatile bool _stop, _ready, _metadataSent;
    private long _rumbleUntil = long.MaxValue;

    private readonly ushort _vendorId, _productId;
    public UsbIpDeviceInfo Info { get; }
    /// <summary>The GIP metadata this pad answers with.</summary>
    public byte[] Metadata { get; }
    /// <summary>USB device descriptor: vendor class FF/47/D0, 64-byte control endpoint.</summary>
    public byte[] Device { get; }
    /// <summary>Windows' Xbox driver finished the handshake and powered the controller on.</summary>
    public bool Ready => _ready;
    /// <summary>Windows asked for Xbox security authentication, which this pad cannot answer.</summary>
    public bool AuthRequested { get; private set; }
    public long InputReports { get; private set; }
    public long RumbleCommands { get; private set; }
    /// <summary>Main motors as the game set them (large/strong, small/weak), 0-255.</summary>
    public event Action<byte, byte>? RumbleFeedback;
    /// <summary>Impulse-trigger motors (left, right), 0-255.</summary>
    public event Action<byte, byte>? TriggerFeedback;
    public event Action<string>? Trace;

    /// <param name="security">List the security command 0x06 in the metadata (a real controller does; Windows then authenticates).</param>
    public VirtualXboxSeries(ushort vendorId = VendorId, ushort productId = ProductId, bool security = false)
    {
        _vendorId = vendorId; _productId = productId;
        Metadata = BuildMetadata(security);
        Device = [0x12, 0x01, 0x00, 0x02, 0xFF, 0x47, 0xD0, 0x40, (byte)vendorId, (byte)(vendorId >> 8), (byte)productId, (byte)(productId >> 8), 0x01, 0x01, 0x01, 0x02, 0x03, 0x01];
        Info = new(BusId, vendorId, productId, 0x0101, 2, 1, [(0xFF, 0x47, 0xD0)], "Xbox Series مجازی", (0xFF, 0x47, 0xD0));
        // A stable, locally administered device id per machine, so Windows keeps its player slot.
        var hash = BitConverter.GetBytes(StringComparer.OrdinalIgnoreCase.GetHashCode(Environment.MachineName + "GenericPad"));
        _deviceId = [0x7E, 0xED, hash[0], hash[1], hash[2], (byte)(hash[3] | 0x02)];
        _worker = new Thread(Work) { IsBackground = true, Name = "Virtual Xbox Series GIP" };
        _worker.Start();
    }

    /// <summary>The pad as the game should see it; sent once something changes.</summary>
    public void Update(PadState pad)
    {
        var payload = Gip.InputPayload(pad);
        lock (_lock)
        {
            if (!_input.AsSpan().SequenceEqual(payload)) { _input = payload; _inputDirty = true; }
            if (pad.Guide != _guide) { _guide = pad.Guide; _guideDirty = true; }
        }
        _wake.Set();
    }

    public void Submit(UsbIpUrb urb, UsbIpConnection connection)
    {
        switch (urb.Endpoint)
        {
            case 0: Control(urb, connection); break;
            case 1 when urb.In:
                lock (_lock) _inUrbs.Enqueue((urb, connection));
                _wake.Set();
                break;
            case 1 when !urb.In:
                Receive(urb.Data);
                connection.Complete(urb, UsbIpConnection.StatusOk, urb.Data.Length);
                break;
            default: connection.Complete(urb, UsbIpConnection.StatusStall, 0); break;
        }
    }

    // ---------------------------------------------------------------- host to controller
    private void Receive(byte[] data)
    {
        if (!Gip.TryParse(data, out var packet)) { Trace?.Invoke($"xbox: unreadable host packet {Convert.ToHexString(data)}"); return; }
        Volatile.Write(ref _lastHost, Environment.TickCount64);
        if (packet.WantsAck) Send(Gip.AckFor(packet, packet.Payload.Length, 0));
        switch (packet.Command)
        {
            case Gip.Ack:
                if (packet.Payload.Length >= 2 && packet.Payload[1] == Gip.Metadata) lock (_lock) _ackDeadline = 0;
                break;
            case Gip.Metadata:
                Trace?.Invoke("xbox: Windows asked for the controller metadata");
                lock (_lock) { _chunks = Gip.Chunks(Gip.Metadata, packet.Sequence, Metadata); _chunk = 0; _ackDeadline = 0; }
                break;
            case Gip.Power:
                var mode = packet.Payload.Length > 0 ? packet.Payload[0] : (byte)0;
                _ready = mode == 0x00;
                Trace?.Invoke($"xbox: power mode 0x{mode:X2}{(mode == 0 ? " (on, ready for games)" : "")}");
                if (_ready) lock (_lock) _inputDirty = true;
                break;
            case Gip.Led:
                Trace?.Invoke($"xbox: guide LED {Convert.ToHexString(packet.Payload)}");
                break;
            case Gip.Rumble when Gip.TryParseRumble(packet.Payload, out var rumble):
                RumbleCommands++;
                ApplyRumble(rumble);
                break;
            case Gip.Auth:
                AuthRequested = true;
                Trace?.Invoke($"xbox: host started authentication ({packet.Payload.Length} B), not supported");
                break;
            default:
                Trace?.Invoke($"xbox: host command 0x{packet.Command:X2} flags 0x{packet.Flags:X2} {Convert.ToHexString(packet.Payload)}");
                break;
        }
        _wake.Set();
    }

    private byte _strong, _weak, _leftTrigger, _rightTrigger;
    private void ApplyRumble(Gip.RumbleCommand c)
    {
        static byte Scale(byte v) => (byte)(Math.Min(v, (byte)100) * 255 / 100);
        // Motor mask: bit 0 weak (right), bit 1 strong (left), bit 2 right trigger, bit 3 left trigger.
        if ((c.Mask & 0x01) != 0) _weak = Scale(c.Weak);
        if ((c.Mask & 0x02) != 0) _strong = Scale(c.Strong);
        if ((c.Mask & 0x04) != 0) _rightTrigger = Scale(c.RightTrigger);
        if ((c.Mask & 0x08) != 0) _leftTrigger = Scale(c.LeftTrigger);
        // 0xFF "on" means until the next command; otherwise the pattern ends after (on + off) x (repeat + 1).
        Volatile.Write(ref _rumbleUntil, c.On == 0xFF ? long.MaxValue : Environment.TickCount64 + (c.On + c.Off) * 10L * (c.Repeat + 1));
        RumbleFeedback?.Invoke(_strong, _weak);
        TriggerFeedback?.Invoke(_leftTrigger, _rightTrigger);
    }

    // ---------------------------------------------------------------- controller to host
    private void Send(byte[] packet)
    {
        lock (_lock) _outgoing.Enqueue(packet);
        _wake.Set();
    }

    private void Work()
    {
        while (!_stop)
        {
            _wake.WaitOne(4);
            var now = Environment.TickCount64;
            lock (_lock)
            {
                if (_configuredAt >= 0)
                {
                    // Announce half a second after the endpoints open; again if Windows never answers.
                    var silent = now - Volatile.Read(ref _lastHost) > 2000 && !_metadataSent;
                    if ((_announces == 0 && now - _configuredAt >= AnnounceDelayMs) || (_announces is > 0 and < 6 && silent && now - _announcedAt > 2000))
                    {
                        // Device id (8), VID/PID, firmware 1.2.0.0, hardware 1, RF/security/GIP versions.
                        _outgoing.Enqueue(Gip.Build(Gip.Announce, Gip.Internal, 1,
                            [.. _deviceId, 0x00, 0x00, (byte)_vendorId, (byte)(_vendorId >> 8), (byte)_productId, (byte)(_productId >> 8), 0x01, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x01, 0x00, 0x01, 0x00]));
                        _announces++; _announcedAt = now;
                        Trace?.Invoke($"xbox: announce #{_announces}");
                    }
                    // Metadata chunks, pausing where the host must acknowledge.
                    if (_chunks != null && _outgoing.Count == 0 && (_ackDeadline == 0 || now >= _ackDeadline))
                    {
                        var (packet, wantsAck) = _chunks[_chunk++];
                        _outgoing.Enqueue(packet);
                        _ackDeadline = wantsAck ? now + AckWaitMs : 0;
                        if (_chunk == _chunks.Count)
                        {
                            _chunks = null; _ackDeadline = 0; _metadataSent = true; _inputDirty = true;
                            _nextKeepAlive = now + KeepAliveMs;
                            Trace?.Invoke("xbox: metadata sent");
                        }
                    }
                    if (_metadataSent && now >= _nextKeepAlive)
                    {
                        _keepAliveSeq = Next(_keepAliveSeq);
                        _outgoing.Enqueue(Gip.Build(Gip.KeepAlive, Gip.Internal, _keepAliveSeq, [0x80, 0x00, 0x00, 0x00]));
                        _nextKeepAlive = now + KeepAliveMs;
                    }
                    if (_metadataSent && _guideDirty)
                    {
                        _guideDirty = false;
                        _guideSeq = Next(_guideSeq);
                        _outgoing.Enqueue(Gip.Build(Gip.GuideKey, Gip.Internal, _guideSeq, [(byte)(_guide ? 1 : 0), 0x5B]));
                    }
                }
            }
            if (Volatile.Read(ref _rumbleUntil) <= now)
            {
                Volatile.Write(ref _rumbleUntil, long.MaxValue);
                _strong = _weak = _leftTrigger = _rightTrigger = 0;
                RumbleFeedback?.Invoke(0, 0);
                TriggerFeedback?.Invoke(0, 0);
            }
            Deliver();
        }
    }

    // Pending IN transfers take queued packets first, then the latest pad state.
    private void Deliver()
    {
        while (true)
        {
            (UsbIpUrb Urb, UsbIpConnection Connection) target;
            byte[] packet;
            lock (_lock)
            {
                if (_inUrbs.Count == 0) return;
                if (_outgoing.Count > 0) packet = _outgoing.Dequeue();
                else if (_inputDirty && _metadataSent)
                {
                    _inputDirty = false;
                    _inputSeq = Next(_inputSeq);
                    packet = Gip.Build(Gip.Input, 0x00, _inputSeq, _input);
                    InputReports++;
                }
                else return;
                target = _inUrbs.Dequeue();
            }
            if (!target.Connection.IsPending(target.Urb.Seq)) { lock (_lock) _outgoing.Enqueue(packet); continue; }
            var length = Math.Min(packet.Length, target.Urb.Length);
            target.Urb.Data = packet.AsSpan(0, length).ToArray();
            target.Connection.Complete(target.Urb, UsbIpConnection.StatusOk, length);
        }
    }

    private static byte Next(byte seq) => (byte)(seq == 0xFF ? 1 : seq + 1);

    // ---------------------------------------------------------------- USB control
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
            case (0x80, 6): reply = Descriptor(value); ok = reply != null; break;
            case (0x80, 0): reply = [0, 0]; break;                                         // GET_STATUS: bus powered
            case (0x81, 0) or (0x82, 0): reply = [0, 0]; break;
            case (0x80, 8): reply = [1]; break;                                            // GET_CONFIGURATION
            case (0x81, 10): reply = [0]; break;                                           // GET_INTERFACE
            case (0x00, 9):                                                                // SET_CONFIGURATION
                lock (_lock) { ResetLink(); _configuredAt = value != 0 ? Environment.TickCount64 : -1; }
                Trace?.Invoke($"xbox: configuration {value}");
                break;
            case (0x01, 11) or (0x02, 1) or (0x00, 3) or (0x02, 3) or (0x00, 1): break;    // SET_INTERFACE, CLEAR/SET_FEATURE
            case (0xC0, 0x20) when index == 4: reply = CompatibleId; break;               // MS OS 1.0: compatible id XGIP10
            default: ok = false; break;
        }
        if (!ok)
        {
            Trace?.Invoke($"xbox: stalled control request type 0x{type:X2} request 0x{request:X2} value 0x{value:X4} index 0x{index:X4}");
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

    private void ResetLink()
    {
        _outgoing.Clear(); _chunks = null; _ackDeadline = 0; _announces = 0;
        _metadataSent = false; _ready = false; _inputDirty = true; _nextKeepAlive = 0;
    }

    public void Disconnected()
    {
        lock (_lock) { _inUrbs.Clear(); ResetLink(); _configuredAt = -1; }
        _strong = _weak = _leftTrigger = _rightTrigger = 0;
        RumbleFeedback?.Invoke(0, 0);
        TriggerFeedback?.Invoke(0, 0);
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _worker.Join(1000);
        _wake.Dispose();
    }

    // ---------------------------------------------------------------- descriptors
    /// <summary>One vendor interface (class FF, GIP subclass 47, protocol D0), interrupt IN 0x81 and OUT 0x01.</summary>
    public static readonly byte[] Configuration =
    [
        0x09, 0x02, 0x20, 0x00, 0x01, 0x01, 0x00, 0xA0, 0xFA,
        0x09, 0x04, 0x00, 0x00, 0x02, 0xFF, 0x47, 0xD0, 0x00,
        0x07, 0x05, 0x81, 0x03, 0x40, 0x00, 0x01,
        0x07, 0x05, 0x01, 0x03, 0x40, 0x00, 0x01,
    ];

    private static readonly byte[] CompatibleId =
    [
        0x28, 0x00, 0x00, 0x00, 0x00, 0x01, 0x04, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0x00, 0x01, (byte)'X', (byte)'G', (byte)'I', (byte)'P', (byte)'1', (byte)'0', 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
    ];

    private byte[]? Descriptor(int value) => (value >> 8) switch
    {
        1 => Device,
        2 => Configuration,
        3 => (value & 0xFF) switch
        {
            0 => [4, 3, 0x09, 0x04],
            1 => StringDescriptor("Microsoft"),
            2 => StringDescriptor("Controller"),
            3 => StringDescriptor(Convert.ToHexString(_deviceId)),
            0xEE => [0x12, 0x03, (byte)'M', 0, (byte)'S', 0, (byte)'F', 0, (byte)'T', 0, (byte)'1', 0, (byte)'0', 0, (byte)'0', 0, 0x20, 0x00],
            _ => null,
        },
        _ => null,
    };

    private static byte[] StringDescriptor(string text)
    {
        var body = Encoding.Unicode.GetBytes(text);
        return [(byte)(body.Length + 2), 3, .. body];
    }

    /// <summary>
    /// What the controller is, as GIP metadata: a Windows.Xbox.Input.Gamepad with the controller, gamepad
    /// and navigation interfaces, input 0x20 (14 bytes) and vibration 0x09. Layout from GP2040-CE (MIT);
    /// security = true lists the security command 0x06 as GP2040 does (byte for byte its blob).
    /// </summary>
    public static byte[] BuildMetadata(bool security)
    {
        byte[] firmware = [0x01, 0x01, 0x00, 0x02, 0x00];          // one supported firmware: 1.2
        byte[] hardware = [0x00];                                   // no hardware filter
        byte[] upstream = security ? [0x01, 0x02, 0x03, 0x04, 0x06, 0x07] : [0x01, 0x02, 0x03, 0x04, 0x07];
        byte[] downstream = security ? [0x01, 0x04, 0x05, 0x06, 0x0A] : [0x01, 0x04, 0x05, 0x0A];
        byte[] classes = [0x01, 0x1A, 0x00, .. "Windows.Xbox.Input.Gamepad"u8];
        byte[] interfaces =
        [
            0x03,
            0x56, 0xFF, 0x76, 0x97, 0xFD, 0x9B, 0x81, 0x45, 0xAD, 0x45, 0xB6, 0x45, 0xBB, 0xA5, 0x26, 0xD6,
            0x2C, 0x40, 0x2E, 0x08, 0xDF, 0x07, 0xE1, 0x45, 0xA5, 0xAB, 0xA3, 0x12, 0x7A, 0xF1, 0x97, 0xB5,
            0xE7, 0x1F, 0xF3, 0xB8, 0x86, 0x73, 0xE9, 0x40, 0xA9, 0xF8, 0x2F, 0x21, 0x26, 0x3A, 0xCF, 0xB7,
        ];
        byte[] messages =
        [
            0x02,
            0x17, 0x00, 0x20, 0x0E, 0x00, 0x01, 0x00, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x17, 0x00, 0x09, 0x3C, 0x00, 0x01, 0x00, 0x08, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        ];
        // Device block: eleven 16-bit offsets from its own start, then the sections they point to.
        const int header = 22;
        var fw = header; var hw = fw + firmware.Length; var up = hw + hardware.Length; var down = up + 1 + upstream.Length;
        var cls = down + 1 + downstream.Length; var itf = cls + classes.Length; var end = itf + interfaces.Length;
        var total = 16 + end + messages.Length;
        var blob = new List<byte> { 0x10, 0x00, 0x01, 0x00, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, (byte)total, (byte)(total >> 8) };
        foreach (var offset in new[] { end, fw, hw, up, down, cls, itf, 0, 0, 0, 0 }) { blob.Add((byte)offset); blob.Add((byte)(offset >> 8)); }
        blob.AddRange(firmware); blob.AddRange(hardware);
        blob.Add((byte)upstream.Length); blob.AddRange(upstream);
        blob.Add((byte)downstream.Length); blob.AddRange(downstream);
        blob.AddRange(classes); blob.AddRange(interfaces); blob.AddRange(messages);
        return [.. blob];
    }

    /// <summary>GP2040-CE's metadata, security command included.</summary>
    public static readonly byte[] MetadataBlob = BuildMetadata(security: true);
}

/// <summary>
/// The virtual Xbox Series pad with its USB/IP server and usbip-win2 attachment, started off the input
/// thread. Ready once Windows' Xbox driver powered it on; Failed when any step did not happen in time.
/// </summary>
internal sealed class XboxSeriesPad : IDisposable
{
    private readonly UsbIpServer? _server;
    private volatile bool _stop, _attached;
    public VirtualXboxSeries Device { get; }
    public bool Ready => !Failed && Device.Ready && (_server?.Imported ?? false);
    public bool Failed { get; private set; }
    public string Error { get; private set; } = "";

    public XboxSeriesPad(Action<string> log, ushort vendorId = VirtualXboxSeries.VendorId, ushort productId = VirtualXboxSeries.ProductId, bool security = false)
    {
        Device = new(vendorId, productId, security);
        Device.Trace += BridgeLog.Write;
        try { _server = new UsbIpServer(Device, VirtualXboxSeries.Port); }
        catch (System.Net.Sockets.SocketException ex) { Fail($"پورت USB/IP ({VirtualXboxSeries.Port}) در دسترس نیست: {ex.Message}"); return; }
        _server.Log += BridgeLog.Write;
        new Thread(() => Attach(log)) { IsBackground = true, Name = "Virtual Xbox Series attach" }.Start();
    }

    private void Attach(Action<string> log)
    {
        var watch = Stopwatch.StartNew();
        BridgeLog.Write("---- virtual Xbox Series: attaching");
        if (!WaitFor(() => _server!.Imported, 1000))
        {
            _attached = true;
            var (ok, message) = UsbIpTool.Attach(VirtualXboxSeries.Port, VirtualXboxSeries.BusId, "Xbox Series مجازی");
            if (!WaitFor(() => _server!.Imported, ok ? 6000 : 500)) { Fail(message.Length > 0 ? message : "ویندوز دستگاه Xbox مجازی را وصل نکرد."); return; }
        }
        // First time on a PC Windows installs its Xbox driver for the new device; that can take a while.
        if (!WaitFor(() => Device.Ready, 15000)) { Fail("درایور Xbox ویندوز دستهٔ Xbox Series مجازی را راه نینداخت."); return; }
        BridgeLog.Write($"virtual Xbox Series ready in {watch.ElapsedMilliseconds} ms");
        log("virtual Xbox Series powered on by Windows (authentication still pending)");
    }

    private bool WaitFor(Func<bool> condition, int ms)
    {
        var until = Environment.TickCount64 + ms;
        while (!_stop && !condition() && Environment.TickCount64 < until) Thread.Sleep(50);
        return !_stop && condition();
    }

    private void Fail(string error)
    {
        if (_stop) return;
        Error = error; Failed = true;
        BridgeLog.Write($"virtual Xbox Series failed: {error}");
    }

    public void Dispose()
    {
        _stop = true;
        _server?.Dispose();
        if (_attached) UsbIpTool.StopAttempts(VirtualXboxSeries.Port, VirtualXboxSeries.BusId);
        Device.Dispose();
    }
}
