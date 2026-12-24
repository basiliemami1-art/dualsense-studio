using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using DualSenseStudio.App.Models;

namespace DualSenseStudio.App.Services;

/// <summary>Motion and buttons for one DSU frame. Gyro in degrees per second, acceleration in g.</summary>
public readonly record struct DsuFrame(PadState Pad, float AccelX, float AccelY, float AccelZ,
    float GyroPitch, float GyroYaw, float GyroRoll, bool Bluetooth, int BatteryPercent, bool Charging);

/// <summary>
/// The "cemuhook" DSU protocol (version 1001) that emulators such as Cemu, Dolphin and the Switch
/// emulators read motion from. Loopback only (127.0.0.1), one controller in slot 0. Clients ask for
/// data and must ask again within 5 s; each input frame is then sent to every live client as one
/// 100-byte packet.
///
/// Packet: "DSUS", version 1001 (LE16), payload length (LE16), CRC-32 of the whole packet with the CRC
/// field zeroed (LE32), server id (LE32), message type (LE32), then the message.
/// </summary>
public sealed class DsuServer : IDisposable
{
    public const int DefaultPort = 26760;
    internal const ushort Protocol = 1001;
    internal const uint MsgVersion = 0x100000, MsgInfo = 0x100001, MsgData = 0x100002;
    private const long ClientTimeoutMs = 5000;
    private readonly UdpClient _udp;
    private readonly Thread _thread;
    private readonly uint _serverId = (uint)Random.Shared.Next();
    private readonly ConcurrentDictionary<IPEndPoint, long> _clients = new();
    private readonly byte[] _data = new byte[100];
    private volatile bool _stop;
    private uint _packet;
    private DsuFrame _last;
    private readonly long _started = Stopwatch.GetTimestamp();

    public int Port { get; }
    public int Clients => _clients.Count;
    /// <summary>Whether there is a controller behind slot 0 right now.</summary>
    public bool Connected { get => _connected; set => _connected = value; }
    private volatile bool _connected;

    public DsuServer(int port = DefaultPort)
    {
        _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
        Port = ((IPEndPoint)_udp.Client.LocalEndPoint!).Port; // the real one when 0 asked for any free port
        _thread = new Thread(Receive) { IsBackground = true, Name = "DSU server" };
        _thread.Start();
    }

    /// <summary>Sends one frame to every client that asked for data in the last 5 s.</summary>
    public void Publish(DsuFrame frame)
    {
        _last = frame;
        if (_clients.IsEmpty) return;
        var now = Environment.TickCount64;
        BuildData(_data, frame, _serverId, ++_packet, (ulong)(Stopwatch.GetElapsedTime(_started).Ticks / 10));
        foreach (var (client, seen) in _clients)
        {
            if (now - seen > ClientTimeoutMs) { _clients.TryRemove(client, out _); continue; }
            try { _udp.Send(_data, _data.Length, client); }
            catch (SocketException) { _clients.TryRemove(client, out _); }
        }
    }

    private void Receive()
    {
        var any = new IPEndPoint(IPAddress.Any, 0);
        while (!_stop)
        {
            byte[] request;
            try { request = _udp.Receive(ref any); }
            catch (SocketException) { if (_stop) return; continue; }
            catch (ObjectDisposedException) { return; }
            if (request.Length < 20 || request[0] != 'D' || request[1] != 'S' || request[2] != 'U' || request[3] != 'C') continue;
            var type = BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(16));
            var client = new IPEndPoint(any.Address, any.Port);
            var replies = new List<byte[]>();
            if (type == MsgVersion) replies.Add(BuildVersion(_serverId));
            else if (type == MsgInfo && request.Length >= 24)
            {
                // One answer per slot asked about (clients usually ask for 0-3).
                var count = Math.Clamp(BinaryPrimitives.ReadInt32LittleEndian(request.AsSpan(20)), 0, 4);
                for (var i = 0; i < count && 24 + i < request.Length; i++) replies.Add(BuildInfo(_serverId, _last, request[24 + i], _connected));
            }
            else if (type == MsgData) _clients[client] = Environment.TickCount64;
            foreach (var reply in replies)
                try { _udp.Send(reply, reply.Length, client); } catch (SocketException) { }
        }
    }

    internal static byte[] BuildVersion(uint serverId)
    {
        var packet = new byte[22];
        Header(packet, serverId, MsgVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(20), Protocol);
        return Seal(packet);
    }

    /// <summary>Slot 0 is our controller, if there is one; any other slot is reported as not connected.</summary>
    internal static byte[] BuildInfo(uint serverId, DsuFrame frame, byte slot, bool connected)
    {
        var packet = new byte[32];
        Header(packet, serverId, MsgInfo);
        Shared(packet.AsSpan(20), slot, connected && slot == 0, frame);
        return Seal(packet);
    }

    internal static void BuildData(byte[] packet, DsuFrame frame, uint serverId, uint number, ulong timestampUs)
    {
        Array.Clear(packet);
        Header(packet, serverId, MsgData);
        var p = frame.Pad;
        var m = packet.AsSpan(20);
        Shared(m, 0, true, frame);
        m[11] = 1; // connected
        BinaryPrimitives.WriteUInt32LittleEndian(m[12..], number);
        // Buttons 1 (MSB first): D-pad left, down, right, up, options, R3, L3, share.
        m[16] = (byte)((p.Left ? 0x80 : 0) | (p.Down ? 0x40 : 0) | (p.Right ? 0x20 : 0) | (p.Up ? 0x10 : 0)
            | (p.Start ? 0x08 : 0) | (p.RightThumb ? 0x04 : 0) | (p.LeftThumb ? 0x02 : 0) | (p.Back ? 0x01 : 0));
        // Buttons 2: Square (Y), Cross (B), Circle (A), Triangle (X), R1, L1, R2, L2 — Nintendo letters by position.
        m[17] = (byte)((p.X ? 0x80 : 0) | (p.A ? 0x40 : 0) | (p.B ? 0x20 : 0) | (p.Y ? 0x10 : 0)
            | (p.RightShoulder ? 0x08 : 0) | (p.LeftShoulder ? 0x04 : 0) | (p.RightTrigger > .5 ? 0x02 : 0) | (p.LeftTrigger > .5 ? 0x01 : 0));
        m[18] = (byte)(p.Guide ? 1 : 0);
        m[19] = (byte)(p.Touchpad ? 1 : 0);
        m[20] = Axis(p.LeftX); m[21] = Axis(p.LeftY); m[22] = Axis(p.RightX); m[23] = Axis(p.RightY);
        m[24] = Full(p.Left); m[25] = Full(p.Down); m[26] = Full(p.Right); m[27] = Full(p.Up);
        m[28] = Full(p.X); m[29] = Full(p.A); m[30] = Full(p.B); m[31] = Full(p.Y);
        m[32] = Full(p.RightShoulder); m[33] = Full(p.LeftShoulder);
        m[34] = Analog(p.RightTrigger); m[35] = Analog(p.LeftTrigger);
        // 36-47: two touch points, left inactive.
        BinaryPrimitives.WriteUInt64LittleEndian(m[48..], timestampUs);
        BinaryPrimitives.WriteSingleLittleEndian(m[56..], frame.AccelX);
        BinaryPrimitives.WriteSingleLittleEndian(m[60..], frame.AccelY);
        BinaryPrimitives.WriteSingleLittleEndian(m[64..], frame.AccelZ);
        BinaryPrimitives.WriteSingleLittleEndian(m[68..], frame.GyroPitch);
        BinaryPrimitives.WriteSingleLittleEndian(m[72..], frame.GyroYaw);
        BinaryPrimitives.WriteSingleLittleEndian(m[76..], frame.GyroRoll);
        Seal(packet);
    }

    // Slot, state (2 connected), model (2 full gyro), connection (1 USB, 2 Bluetooth), MAC (6), battery.
    private static void Shared(Span<byte> m, byte slot, bool connected, DsuFrame frame)
    {
        m[0] = slot;
        if (!connected) return;
        m[1] = 2; m[2] = 2; m[3] = frame.Bluetooth ? (byte)2 : (byte)1;
        m[4] = 0x00; m[5] = 0x47; m[6] = 0x50; m[7] = 0x44; m[8] = 0x53; m[9] = (byte)(slot + 1); // fixed made-up MAC
        m[10] = Battery(frame.BatteryPercent, frame.Charging);
    }

    internal static byte Battery(int percent, bool charging) => (byte)(charging ? (percent >= 100 ? 0xEF : 0xEE) : percent switch
    {
        < 0 => 0x00, <= 10 => 0x01, <= 25 => 0x02, <= 60 => 0x03, <= 95 => 0x04, _ => 0x05,
    });

    private static byte Axis(double v) => (byte)Math.Round((Math.Clamp(v, -1, 1) + 1) * 127.5); // up = 255, as PadState's +Y
    private static byte Analog(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
    private static byte Full(bool pressed) => pressed ? (byte)255 : (byte)0;

    private static void Header(byte[] packet, uint serverId, uint type)
    {
        packet[0] = (byte)'D'; packet[1] = (byte)'S'; packet[2] = (byte)'U'; packet[3] = (byte)'S';
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4), Protocol);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(6), (ushort)(packet.Length - 16));
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(12), serverId);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(16), type);
    }

    private static byte[] Seal(byte[] packet)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8), Crc32(packet));
        return packet;
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    internal static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return ~crc;
    }

    public void Dispose()
    {
        _stop = true;
        _udp.Dispose();
        _thread.Join(500);
    }
}
