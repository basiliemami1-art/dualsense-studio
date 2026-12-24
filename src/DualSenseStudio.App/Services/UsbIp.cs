using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace DualSenseStudio.App.Services;

/// <summary>One transfer request from the USB/IP client (usbip-win2's virtual host controller).</summary>
public sealed class UsbIpUrb
{
    public uint Seq, DevId, Direction, Endpoint, TransferFlags;
    public int Length, StartFrame, Packets = -1, Interval;
    public byte[] Setup = new byte[8];
    public byte[] Data = [];               // OUT: what the host sent; IN: what the device answers
    public UsbIpIsoPacket[] Iso = [];
    public bool In => Direction == 1;
    public bool Isochronous => Packets >= 0;
}

public struct UsbIpIsoPacket { public int Offset, Length, ActualLength, Status; }

public sealed record UsbIpDeviceInfo(string BusId, ushort VendorId, ushort ProductId, ushort BcdDevice, int Speed,
    byte ConfigurationValue, (byte Class, byte SubClass, byte Protocol)[] Interfaces, string Name = "DualSense مجازی",
    (byte Class, byte SubClass, byte Protocol) DeviceClass = default);

/// <summary>A device served over USB/IP. Every submitted URB must be completed exactly once.</summary>
public interface IUsbIpDevice
{
    UsbIpDeviceInfo Info { get; }
    void Submit(UsbIpUrb urb, UsbIpConnection connection);
    void Disconnected();
}

/// <summary>
/// Minimal USB/IP 1.1.1 server (the protocol of Linux usbip and usbip-win2) on the loopback interface,
/// exporting one device. Linux tools/usb/usbip documents the wire format: big-endian, a 48-byte
/// header per URB, isochronous IN data packed without gaps, followed by the packet descriptors.
/// </summary>
public sealed class UsbIpServer : IDisposable
{
    public const int DefaultPort = 3240;
    private const ushort Version = 0x0111, ReqDevList = 0x8005, RepDevList = 0x0005, ReqImport = 0x8003, RepImport = 0x0003;
    private readonly IUsbIpDevice _device;
    private readonly TcpListener _listener;
    private readonly Thread _accept;
    private volatile bool _stop;
    private UsbIpConnection? _active;

    public event Action<string>? Log;
    public bool Imported => Volatile.Read(ref _active) != null;
    /// <summary>The port in use; asked for port 0, Windows gives a free one.</summary>
    internal int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public UsbIpServer(IUsbIpDevice device, int port = DefaultPort)
    {
        _device = device;
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        _accept = new Thread(AcceptLoop) { IsBackground = true, Name = "USB/IP server" };
        _accept.Start();
    }

    private void AcceptLoop()
    {
        while (!_stop)
        {
            TcpClient client;
            try { client = _listener.AcceptTcpClient(); }
            catch when (_stop) { return; }
            catch (SocketException) { continue; }
            client.NoDelay = true;
            new Thread(() => Serve(client)) { IsBackground = true, Name = "USB/IP connection" }.Start();
        }
    }

    private void Serve(TcpClient client)
    {
        using var _ = client;
        var stream = client.GetStream();
        try
        {
            var op = new byte[8];
            stream.ReadExactly(op);
            var code = BinaryPrimitives.ReadUInt16BigEndian(op.AsSpan(2));
            if (code == ReqDevList)
            {
                using var reply = new MemoryStream();
                WriteOp(reply, RepDevList, 0);
                WriteBe32(reply, 1);
                WriteDevice(reply, _device.Info);
                foreach (var (cls, sub, proto) in _device.Info.Interfaces) reply.Write([cls, sub, proto, 0]);
                stream.Write(reply.ToArray());
                return;
            }
            if (code != ReqImport) { Log?.Invoke($"USB/IP: درخواست ناشناخته 0x{code:X4}"); return; }

            var busId = new byte[32];
            stream.ReadExactly(busId);
            var requested = Encoding.ASCII.GetString(busId).TrimEnd('\0');
            var connection = new UsbIpConnection(stream);
            var busy = requested != _device.Info.BusId || Interlocked.CompareExchange(ref _active, connection, null) != null;
            if (busy)
            {
                WriteOp(stream, RepImport, 1);
                Log?.Invoke($"USB/IP: اتصال دوم یا busid نادرست ({requested}) رد شد.");
                return;
            }

            try
            {
                using var reply = new MemoryStream();
                WriteOp(reply, RepImport, 0);
                WriteDevice(reply, _device.Info);
                stream.Write(reply.ToArray());
                Log?.Invoke($"USB/IP: ویندوز {_device.Info.Name} را وصل کرد.");
                connection.Run(_device, () => _stop);
            }
            finally
            {
                // Keep the slot reserved until the previous device's streams have actually stopped.
                connection.Close();
                try { _device.Disconnected(); }
                finally { Interlocked.CompareExchange(ref _active, null, connection); }
                Log?.Invoke($"USB/IP: {_device.Info.Name} از ویندوز جدا شد.");
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or EndOfStreamException or ObjectDisposedException)
        {
            if (!_stop) Log?.Invoke($"USB/IP: اتصال بسته شد ({ex.GetBaseException().Message}).");
        }
    }

    private static void WriteOp(Stream s, ushort code, uint status)
    {
        WriteBe16(s, Version); WriteBe16(s, code); WriteBe32(s, status);
    }

    // struct usbip_usb_device: path[256], busid[32], busnum, devnum, speed, VID, PID, bcdDevice, class x3, config, nconfigs, ninterfaces
    private static void WriteDevice(Stream s, UsbIpDeviceInfo info)
    {
        var path = new byte[256]; Encoding.ASCII.GetBytes("/sys/devices/genericpad/usb1/" + info.BusId).CopyTo(path, 0);
        var bus = new byte[32]; Encoding.ASCII.GetBytes(info.BusId).CopyTo(bus, 0);
        s.Write(path); s.Write(bus);
        WriteBe32(s, 1); WriteBe32(s, 1); WriteBe32(s, (uint)info.Speed);
        WriteBe16(s, info.VendorId); WriteBe16(s, info.ProductId); WriteBe16(s, info.BcdDevice);
        s.Write([info.DeviceClass.Class, info.DeviceClass.SubClass, info.DeviceClass.Protocol, info.ConfigurationValue, 1, (byte)info.Interfaces.Length]);
    }

    internal static void WriteBe16(Stream s, ushort v) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, v); s.Write(b); }
    internal static void WriteBe32(Stream s, uint v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); s.Write(b); }

    public void Dispose()
    {
        _stop = true;
        try { _listener.Stop(); } catch { }
        Volatile.Read(ref _active)?.Close();
        _accept.Join(1000);
    }
}

/// <summary>An imported device's URB stream. Completion may come from any thread; writes are serialized.</summary>
public sealed class UsbIpConnection
{
    private const uint CmdSubmit = 1, CmdUnlink = 2, RetSubmit = 3, RetUnlink = 4;
    public const int StatusOk = 0, StatusStall = -32, StatusUnlinked = -104;
    private readonly Stream _stream;
    private readonly object _write = new();
    private readonly HashSet<uint> _pending = [];
    private volatile bool _closed;

    internal UsbIpConnection(Stream stream) => _stream = stream;

    internal void Run(IUsbIpDevice device, Func<bool> stop)
    {
        var header = new byte[48];
        while (!stop() && !_closed)
        {
            _stream.ReadExactly(header);
            var command = BinaryPrimitives.ReadUInt32BigEndian(header);
            var seq = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4));
            if (command == CmdUnlink)
            {
                var target = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(20));
                bool removed;
                lock (_pending) removed = _pending.Remove(target);
                var reply = new byte[48];
                BinaryPrimitives.WriteUInt32BigEndian(reply, RetUnlink);
                BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(4), seq);
                header.AsSpan(8, 12).CopyTo(reply.AsSpan(8));
                BinaryPrimitives.WriteInt32BigEndian(reply.AsSpan(20), removed ? StatusUnlinked : StatusOk);
                Send(reply);
                continue;
            }
            if (command != CmdSubmit) throw new IOException($"USB/IP command {command} is not supported");

            var urb = new UsbIpUrb
            {
                Seq = seq,
                DevId = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(8)),
                Direction = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(12)),
                Endpoint = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(16)),
                TransferFlags = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(20)),
                Length = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(24)),
                StartFrame = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(28)),
                Packets = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(32)),
                Interval = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(36)),
                Setup = header.AsSpan(40, 8).ToArray(),
            };
            if (urb.Length < 0 || urb.Length > 1 << 20) throw new IOException($"URB length {urb.Length} is out of range");
            if (!urb.In && urb.Length > 0) { urb.Data = new byte[urb.Length]; _stream.ReadExactly(urb.Data); }
            if (urb.Packets > 0)
            {
                if (urb.Packets > 1024) throw new IOException($"{urb.Packets} isochronous packets is out of range");
                var iso = new byte[urb.Packets * 16];
                _stream.ReadExactly(iso);
                urb.Iso = new UsbIpIsoPacket[urb.Packets];
                for (var i = 0; i < urb.Packets; i++)
                    urb.Iso[i] = new()
                    {
                        Offset = BinaryPrimitives.ReadInt32BigEndian(iso.AsSpan(i * 16)),
                        Length = BinaryPrimitives.ReadInt32BigEndian(iso.AsSpan(i * 16 + 4)),
                    };
            }
            lock (_pending) _pending.Add(seq);
            device.Submit(urb, this);
        }
    }

    /// <summary>Completes a URB unless it was unlinked meanwhile. IN data: urb.Data (packed per iso packet).</summary>
    public void Complete(UsbIpUrb urb, int status, int actualLength)
    {
        lock (_pending) if (!_pending.Remove(urb.Seq)) return;
        var data = urb.In && status == StatusOk ? urb.Data.AsSpan(0, Math.Min(actualLength, urb.Data.Length)) : [];
        var isoCount = urb.Isochronous ? urb.Iso.Length : 0;
        var reply = new byte[48 + data.Length + isoCount * 16];
        BinaryPrimitives.WriteUInt32BigEndian(reply, RetSubmit);
        BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(4), urb.Seq);
        BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(8), urb.DevId);
        BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(12), urb.Direction);
        BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(16), urb.Endpoint);
        BinaryPrimitives.WriteInt32BigEndian(reply.AsSpan(20), status);
        BinaryPrimitives.WriteInt32BigEndian(reply.AsSpan(24), status == StatusOk ? actualLength : 0);
        BinaryPrimitives.WriteInt32BigEndian(reply.AsSpan(28), urb.StartFrame);
        BinaryPrimitives.WriteInt32BigEndian(reply.AsSpan(32), urb.Isochronous ? urb.Iso.Length : -1);
        data.CopyTo(reply.AsSpan(48));
        for (var i = 0; i < isoCount; i++)
        {
            var at = 48 + data.Length + i * 16;
            BinaryPrimitives.WriteInt32BigEndian(reply.AsSpan(at), urb.Iso[i].Offset);
            BinaryPrimitives.WriteInt32BigEndian(reply.AsSpan(at + 4), urb.Iso[i].Length);
            BinaryPrimitives.WriteInt32BigEndian(reply.AsSpan(at + 8), urb.Iso[i].ActualLength);
            BinaryPrimitives.WriteInt32BigEndian(reply.AsSpan(at + 12), urb.Iso[i].Status);
        }
        Send(reply);
    }

    public bool IsPending(uint seq) { lock (_pending) return _pending.Contains(seq); }

    private void Send(byte[] reply)
    {
        if (_closed) return;
        try { lock (_write) _stream.Write(reply); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { Close(); }
    }

    internal void Close()
    {
        _closed = true;
        try { _stream.Close(); } catch { }
    }
}
