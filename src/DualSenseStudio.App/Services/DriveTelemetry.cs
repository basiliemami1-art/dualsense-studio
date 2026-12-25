using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace DualSenseStudio.App.Services;

/// <summary>
/// What a driving game itself says about the car. Speed in m/s, Throttle, Brake, Rough and Puddle 0-1, Slip above 1 =
/// the tyres have lost their grip, Impact in m/s², Smash = the speed lost to something that broke. Gear 0 = unknown.
/// </summary>
internal readonly record struct DriveFrame(float Rpm, int Cylinders, int Gear, float Speed, float Throttle, float Brake,
    float Rough, bool Kerb, float Puddle, float Slip, float Impact, float Smash);

/// <summary>
/// The "Data Out" packets that Forza Motorsport and Forza Horizon send to an address the player enters in the game.
/// Little-endian, without a header: the length tells the versions apart. The first 232 bytes are the same in all of
/// them; the Horizon games put 12 more bytes before the dashboard part.
/// </summary>
internal static class ForzaPacket
{
    /// <summary>Where the dashboard part begins; 0 = the packet has none, -1 = not a packet of these games.</summary>
    private static int Dash(int length) => length switch { 232 => 0, 311 or 331 => 232, 324 => 244, _ => -1 };

    /// <summary>
    /// The first number, IsRaceOn: 1 while someone drives, 0 in a menu, on pause and while the game loads. The engine's
    /// numbers stay as they were in a menu, so they say nothing about it.
    /// </summary>
    public static bool Parked(ReadOnlySpan<byte> p) => Dash(p.Length) >= 0 && BinaryPrimitives.ReadInt32LittleEndian(p) == 0;

    /// <summary>Reads what the car is doing. False for a menu, too: see <see cref="Parked"/>.</summary>
    public static bool TryRead(ReadOnlySpan<byte> p, out DriveFrame frame)
    {
        frame = default;
        var dash = Dash(p.Length);
        if (dash < 0 || BinaryPrimitives.ReadInt32LittleEndian(p) != 1) return false;
        float maxRpm = Float(p, 8), rpm = Float(p, 16);
        if (!(maxRpm is > 0 and < 60000) || !(rpm is >= 0 and < 60000)) return false;
        float Mean(ReadOnlySpan<byte> packet, int at) =>
            Finite((Float(packet, at) + Float(packet, at + 4) + Float(packet, at + 8) + Float(packet, at + 12)) / 4);
        var kerb = false;
        for (var wheel = 0; wheel < 4; wheel++) kerb |= BinaryPrimitives.ReadInt32LittleEndian(p[(116 + 4 * wheel)..]) == 1;
        var slip = 0f;
        for (var wheel = 0; wheel < 4; wheel++) slip = Math.Max(slip, Math.Abs(Finite(Float(p, 180 + 4 * wheel))));
        float x = Finite(Float(p, 20)), z = Finite(Float(p, 28));
        frame = new(rpm, Math.Clamp(BinaryPrimitives.ReadInt32LittleEndian(p[228..]), 0, 16),
            // 0 is reverse and 11 neutral; neither is a gear the car changes up or down to.
            dash == 0 || p[dash + 75] is 0 or > 10 ? 0 : p[dash + 75],
            dash == 0 ? 0 : Math.Abs(Finite(Float(p, dash + 12))),
            dash == 0 ? .5f : p[dash + 71] / 255f, dash == 0 ? 0 : p[dash + 72] / 255f,
            Math.Clamp(Math.Abs(Mean(p, 148)), 0, 1), kerb, Math.Clamp(Mean(p, 132), 0, 1), slip,
            MathF.Sqrt(x * x + z * z), p.Length == 324 ? Math.Abs(Finite(Float(p, 236))) : 0);
        return true;
    }

    private static float Float(ReadOnlySpan<byte> p, int at) => BinaryPrimitives.ReadSingleLittleEndian(p[at..]);
    private static float Finite(float v) => float.IsFinite(v) ? v : 0;
}

/// <summary>
/// Receives a driving game's own data on this PC only (127.0.0.1); nothing is ever sent. A null frame means that the
/// game says nobody is driving right now; anything that cannot be read is dropped.
/// </summary>
internal sealed class DriveTelemetry : IDisposable
{
    private readonly UdpClient _udp;
    private readonly Thread _thread;
    private volatile bool _stop;
    public int Port { get; }

    public DriveTelemetry(int port, Action<DriveFrame?> received)
    {
        _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
        Port = ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;
        _thread = new Thread(() =>
        {
            var from = new IPEndPoint(IPAddress.Any, 0);
            while (!_stop)
            {
                try
                {
                    var packet = _udp.Receive(ref from);
                    if (ForzaPacket.TryRead(packet, out var frame)) received(frame);
                    else if (ForzaPacket.Parked(packet)) received(null);
                }
                catch (SocketException) { if (_stop) return; }
                catch (ObjectDisposedException) { return; }
            }
        }) { IsBackground = true, Name = "Driving data" };
        _thread.Start();
    }

    public void Dispose()
    {
        _stop = true;
        _udp.Dispose();
        _thread.Join(1000);
    }
}
