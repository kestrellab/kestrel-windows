using System.Threading;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// A DSU ("cemuhook") client: motion from a phone app acting as a DSU server, or from DS4Windows, BetterJoy and the
/// like. Runs only while a Wii game has DSU motion on; it asks the server for its pads' data once a second (servers
/// stop sending after five seconds without a request) and feeds the first connected pad's motion to WiiMotion.
public static class DsuClient
{
    /// From Settings (AppSettings.DsuHost and DsuPort).
    public static volatile string Host = "127.0.0.1";
    public static volatile int Port = 26760;

    private static Thread? _thread;
    private static volatile bool _running;
    private static readonly uint ClientId = (uint)Random.Shared.Next();

    /// Whether a server answered within the last two seconds, for the pause card.
    public static bool Receiving => DateTime.UtcNow - _lastPacket < TimeSpan.FromSeconds(2);
    private static DateTime _lastPacket = DateTime.MinValue;

    /// Starts again with the address in Settings.
    public static void Restart()
    {
        if (!_running) return;
        Run(false);
        Run(true);
    }

    public static void Run(bool on)
    {
        if (on == _running) return;
        _running = on;
        if (!on) return;
        _thread?.Join(1000);
        _thread = new Thread(Loop) { IsBackground = true, Name = "DSU client" };
        _thread.Start();
    }

    private static void Loop()
    {
        var host = Host;
        var port = Port;
        Log.Write($"DSU: listening to {host}:{port}");
        ulong lastStamp = 0;
        try
        {
            var address = IPAddress.TryParse(host, out var ip) ? ip
                : Dns.GetHostAddresses(host).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? IPAddress.Loopback;
            using var socket = new UdpClient(address.AddressFamily);
            socket.Client.ReceiveTimeout = 250;
            var server = new IPEndPoint(address, port);
            var request = PadDataRequest();
            var lastRequest = DateTime.MinValue;
            var buffer = new IPEndPoint(IPAddress.Any, 0);
            while (_running)
            {
                if (DateTime.UtcNow - lastRequest > TimeSpan.FromSeconds(1))
                {
                    try { socket.Send(request, request.Length, server); } catch (SocketException) { }
                    lastRequest = DateTime.UtcNow;
                }
                byte[] packet;
                try { packet = socket.Receive(ref buffer); }
                catch (SocketException) { continue; } // timeout, or the port isn't open yet (ICMP refused)
                if (!TryParsePadData(packet, out var stamp, out var a, out var g)) continue;
                _lastPacket = DateTime.UtcNow;
                if (stamp == lastStamp) continue;
                var dt = lastStamp == 0 || stamp < lastStamp ? 0 : (stamp - lastStamp) / 1e6;
                lastStamp = stamp;
                // DSU: acceleration in g and rotation in degrees per second (pitch, yaw, roll), a DualShock 4 held
                // flat (Dolphin's DualShockUDPClient). In the remote's frame: X = ax, Y = -az, Z = -ay; X = -pitch,
                // Y = roll, Z = yaw.
                const float radians = MathF.PI / 180;
                WiiMotion.Feed(a.x, -a.z, -a.y, -g.pitch * radians, g.roll * radians, g.yaw * radians, dt);
            }
        }
        catch (Exception error) { Log.Write("DSU: " + error.Message); }
        Log.Write("DSU: stopped");
    }

    /// "DSUC", protocol 1001, then message 0x100002 (pad data) for every slot.
    private static byte[] PadDataRequest()
    {
        var packet = new byte[28];
        Encoding.ASCII.GetBytes("DSUC").CopyTo(packet, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4), 1001);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(6), (ushort)(packet.Length - 16));
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(12), ClientId);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(16), 0x100002);
        // flags 0: all pads; slot and MAC unused.
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8), Crc32(packet));
        return packet;
    }

    /// A pad-data answer from a connected pad: motion timestamp (µs), accelerometer (g), gyro (deg/s).
    public static bool TryParsePadData(byte[] p, out ulong stamp, out (float x, float y, float z) accel, out (float pitch, float yaw, float roll) gyro)
    {
        stamp = 0; accel = default; gyro = default;
        if (p.Length < 100 || p[0] != 'D' || p[1] != 'S' || p[2] != 'U' || p[3] != 'S') return false;
        if (BinaryPrimitives.ReadUInt32LittleEndian(p.AsSpan(16)) != 0x100002) return false;
        var crc = BinaryPrimitives.ReadUInt32LittleEndian(p.AsSpan(8));
        var length = 16 + BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(6));
        if (length > p.Length) return false;
        var copy = p.AsSpan(0, length).ToArray();
        copy[8] = copy[9] = copy[10] = copy[11] = 0;
        if (Crc32(copy) != crc) return false;
        if (p[21] != 2 || p[31] == 0) return false; // pad state "connected", and its "is connected" flag
        stamp = BinaryPrimitives.ReadUInt64LittleEndian(p.AsSpan(68));
        accel = (F(p, 76), F(p, 80), F(p, 84));
        gyro = (F(p, 88), F(p, 92), F(p, 96));
        return true;
    }

    private static float F(byte[] p, int at) => BinaryPrimitives.ReadSingleLittleEndian(p.AsSpan(at));

    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    public static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data) crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return ~crc;
    }
}
