using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Kestrel.Controller;

/// Phones as controllers: while it's on, this PC serves a touch controller page on the home network (any phone's
/// browser) and the Kestrel Lab iPhone app's controller mode, both over the same WebSocket protocol (docs/phone-pad.md).
/// Each connected phone becomes an SDL virtual game controller, so it takes a player seat, drives the menus as Player 1
/// and rumbles like any other pad. Found by Bonjour (`_kestrelpad._tcp`) or the QR code, and let in with the 6-digit
/// code shown on this PC, new each time this is turned on. Only addresses on the home network are answered.
public sealed class PhonePadServer : IDisposable
{
    public const int Port = 47_820;
    public const string ServiceType = "_kestrelpad._tcp";
    public const int MaxPhones = 4;

    public static PhonePadServer? Running { get; private set; }
    /// "Sam's iPhone connected", for the UI to show.
    public static Action<string>? Notice;

    private readonly TcpListener _listener = new(IPAddress.Any, Port);
    private readonly CancellationTokenSource _stop = new();
    private readonly ControllerManager _pads;
    private readonly List<PhonePad> _phones = new();
    private IntPtr _bonjour;

    /// The code phones enter (or carry in the QR code's link).
    public string Code { get; }

    private PhonePadServer(ControllerManager pads)
    {
        _pads = pads;
        Code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
    }

    public static PhonePadServer? Start(ControllerManager pads)
    {
        if (Running != null) return Running;
        var server = new PhonePadServer(pads);
        try { server._listener.Start(); }
        catch (Exception error)
        {
            Models.Log.Write("phone pads: can't listen on port " + Port + ": " + error.Message);
            return null;
        }
        server.Advertise();
        _ = server.AcceptLoop();
        pads.ConnectionChanged += server.SendWelcomes;
        Running = server;
        Models.Log.Write("phone pads: listening on port " + Port);
        return server;
    }

    public static void Stop()
    {
        Running?.Dispose();
        Running = null;
    }

    /// The link a phone opens (and the QR code carries), on this PC's home-network address.
    public string? Link => LanAddress() is { } address ? $"http://{address}:{Port}/?k={Code}" : null;

    public int Connected { get { lock (_phones) return _phones.Count; } }

    public static IPAddress? LanAddress()
    {
        try
        {
            // The address Windows would use to reach the internet: the home network's interface.
            using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            probe.Connect("192.0.2.1", 9);
            if (probe.LocalEndPoint is IPEndPoint end && IsLocal(end.Address)) return end.Address;
        }
        catch (Exception) { }
        return Dns.GetHostAddresses(Dns.GetHostName()).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && IsLocal(a));
    }

    /// Home-network addresses only: 10/8, 172.16/12, 192.168/16, link-local, and this PC.
    private static bool IsLocal(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;
        if (address.AddressFamily == AddressFamily.InterNetworkV6) return address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal;
        var b = address.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    // MARK: Connections

    private async Task AcceptLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
            catch (Exception) { return; }
            if (client.Client.RemoteEndPoint is not IPEndPoint remote || !IsLocal(remote.Address)) { client.Dispose(); continue; }
            _ = Task.Run(() => Serve(client));
        }
    }

    private async Task Serve(TcpClient client)
    {
        using var _ = client;
        client.NoDelay = true;
        var stream = client.GetStream();
        try
        {
            var headers = await ReadHeaders(stream);
            if (headers == null) return;
            var (target, fields) = headers.Value;
            var path = target.Split('?')[0];
            if (path == "/pad" && fields.TryGetValue("Sec-WebSocket-Key", out var key))
            {
                var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key.Trim() + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
                await stream.WriteAsync(Encoding.ASCII.GetBytes(
                    "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n"));
                using var socket = WebSocket.CreateFromStream(stream, isServer: true, subProtocol: null, keepAliveInterval: TimeSpan.FromSeconds(20));
                await RunPhone(socket);
                return;
            }
            var (status, type, body) = path is "/" or "/index.html"
                ? (200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(PhonePadPage.Html))
                : (404, "text/plain", Encoding.UTF8.GetBytes("Not found"));
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                $"HTTP/1.1 {status} {(status == 200 ? "OK" : "Not Found")}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n"));
            await stream.WriteAsync(body);
        }
        catch (Exception error) when (error is IOException or WebSocketException or ObjectDisposedException or OperationCanceledException) { }
        catch (Exception error) { Models.Log.Write("phone pads: " + error.Message); }
    }

    private static async Task<(string target, Dictionary<string, string> fields)?> ReadHeaders(NetworkStream stream)
    {
        var bytes = new List<byte>(1024);
        var one = new byte[1];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (bytes.Count < 16_384)
        {
            if (await stream.ReadAsync(one, timeout.Token) == 0) return null;
            bytes.Add(one[0]);
            var n = bytes.Count;
            if (n >= 4 && bytes[n - 4] == '\r' && bytes[n - 3] == '\n' && bytes[n - 2] == '\r' && bytes[n - 1] == '\n') break;
        }
        var lines = Encoding.ASCII.GetString(bytes.ToArray()).Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length < 2 || first[0] != "GET") return null;
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon > 0) fields[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }
        return (first[1], fields);
    }

    // MARK: One phone

    private async Task RunPhone(WebSocket socket)
    {
        var buffer = new byte[4096];
        // The hello: within 10 seconds, with the code.
        using (var first = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
        {
            var hello = await Receive(socket, buffer, first.Token);
            if (hello is not { } h || h.GetProperty("t").GetString() != "hello") return;
            var code = h.TryGetProperty("k", out var k) ? k.GetString() : null;
            string? why = Running != this ? "off" : !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(code ?? ""), Encoding.ASCII.GetBytes(Code)) ? "code"
                : Connected >= MaxPhones ? "full" : null;
            if (why != null)
            {
                await Send(socket, new { t = "denied", why });
                return;
            }
            var name = h.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } given ? Clean(given) : "Phone";
            var phone = new PhonePad(this, socket, name);
            if (!await phone.Attach()) { await Send(socket, new { t = "denied", why = "off" }); return; }
            lock (_phones) _phones.Add(phone);
            Models.Log.Write("phone pads: " + name + " connected");
            Post(() => Notice?.Invoke(name + " connected as a controller"));
            try { await phone.Run(buffer); }
            finally
            {
                lock (_phones) _phones.Remove(phone);
                phone.Detach();
                Models.Log.Write("phone pads: " + name + " left");
                Post(() => Notice?.Invoke(name + " disconnected"));
            }
        }
    }

    private static string Clean(string name)
    {
        var text = new string(name.Where(c => !char.IsControl(c)).Take(40).ToArray()).Trim();
        return text.Length == 0 ? "Phone" : text;
    }

    internal static async Task<JsonElement?> Receive(WebSocket socket, byte[] buffer, CancellationToken cancel)
    {
        var count = 0;
        while (true)
        {
            var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer, count, buffer.Length - count), cancel);
            if (result.MessageType == WebSocketMessageType.Close) return null;
            count += result.Count;
            if (result.EndOfMessage) break;
            if (count >= buffer.Length) return null;
        }
        try { return JsonDocument.Parse(buffer.AsMemory(0, count)).RootElement.Clone(); }
        catch (JsonException) { return null; }
    }

    internal static Task Send(WebSocket socket, object message)
    {
        if (socket.State != WebSocketState.Open) return Task.CompletedTask;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message);
        return socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
    }

    /// Tells each phone its player number and the console being played (after seats change, or a game starts or ends).
    public void SendWelcomes()
    {
        List<PhonePad> phones;
        lock (_phones) phones = _phones.ToList();
        foreach (var phone in phones) phone.Welcome();
    }

    internal int PlayerOf(string padName)
    {
        var seats = _pads.Seats;
        for (var i = 0; i < seats.Count; i++) if (seats[i].Name == padName) return i + 1;
        return 0;
    }

    internal string? SystemName => _pads.ActiveSystem?.ToString();
    internal ControllerManager Pads => _pads;

    private static void Post(Action action) => Avalonia.Threading.Dispatcher.UIThread.Post(action);

    // MARK: Bonjour (as Wi-Fi sync: Windows' own DNS-SD)

    private void Advertise()
    {
        try
        {
            var instance = $"{Environment.MachineName}.{ServiceType}.local";
            var host = Dns.GetHostName() + ".local";
            _bonjour = DnsServiceConstructInstance(instance, host, IntPtr.Zero, IntPtr.Zero, Port, 0, 0, 1, new[] { "v" }, new[] { "1" });
            if (_bonjour == IntPtr.Zero) return;
            var registration = new DNS_SERVICE_REGISTER_REQUEST { Version = 1, pServiceInstance = _bonjour, pRegisterCompletionCallback = Registered };
            var status = DnsServiceRegister(ref registration, IntPtr.Zero);
            if (status != 9506) Models.Log.Write($"phone pads: Bonjour registration returned {status}");
        }
        catch (Exception error) { Models.Log.Write("phone pads: no Bonjour (" + error.Message + "); phones can still use the QR code"); }
    }

    private static readonly DnsServiceRegisterComplete Registered = (status, _, _) =>
    {
        if (status != 0) Models.Log.Write($"phone pads: Bonjour registration finished with {status}");
    };

    public void Dispose()
    {
        _pads.ConnectionChanged -= SendWelcomes;
        _stop.Cancel();
        try { _listener.Stop(); } catch (Exception) { }
        List<PhonePad> phones;
        lock (_phones) phones = _phones.ToList();
        foreach (var phone in phones) phone.Close();
        if (_bonjour != IntPtr.Zero)
        {
            try
            {
                var registration = new DNS_SERVICE_REGISTER_REQUEST { Version = 1, pServiceInstance = _bonjour, pRegisterCompletionCallback = Registered };
                DnsServiceDeRegister(ref registration, IntPtr.Zero);
                DnsServiceFreeInstance(_bonjour);
            }
            catch (Exception) { }
            _bonjour = IntPtr.Zero;
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void DnsServiceRegisterComplete(uint status, IntPtr queryContext, IntPtr instance);

    [StructLayout(LayoutKind.Sequential)]
    private struct DNS_SERVICE_REGISTER_REQUEST
    {
        public uint Version;
        public uint InterfaceIndex;
        public IntPtr pServiceInstance;
        public DnsServiceRegisterComplete pRegisterCompletionCallback;
        public IntPtr pQueryContext;
        public IntPtr hCredentials;
        [MarshalAs(UnmanagedType.Bool)] public bool unicastEnabled;
    }

    [DllImport("dnsapi.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DnsServiceConstructInstance(string serviceName, string hostName, IntPtr ip4, IntPtr ip6, ushort port,
        ushort priority, ushort weight, uint propertiesCount, string[]? keys, string[]? values);

    [DllImport("dnsapi.dll")]
    private static extern uint DnsServiceRegister(ref DNS_SERVICE_REGISTER_REQUEST request, IntPtr cancel);

    [DllImport("dnsapi.dll")]
    private static extern uint DnsServiceDeRegister(ref DNS_SERVICE_REGISTER_REQUEST request, IntPtr cancel);

    [DllImport("dnsapi.dll")]
    private static extern void DnsServiceFreeInstance(IntPtr instance);
}

/// One connected phone: its SDL virtual controller, fed from its messages; the game's rumble goes back to it.
internal sealed class PhonePad
{
    private static int _serial;
    private readonly PhonePadServer _server;
    private readonly WebSocket _socket;
    private readonly string _label;
    private readonly string _padName;
    private IntPtr _joystick;
    private IntPtr _nameMemory;
    private GCHandle _self;
    private int _lastPlayer = -1;
    private string? _lastSystem = "?";
    private long _lastRumble = -1;
    private int _buttons;
    private double _lastMotion;

    public PhonePad(PhonePadServer server, WebSocket socket, string label)
    {
        _server = server;
        _socket = socket;
        _label = label;
        // The name SDL reports, unique so the seat can be found again.
        _padName = $"{label} (phone {Interlocked.Increment(ref _serial)})";
    }

    /// Plugs the virtual controller in, on the controller thread.
    public Task<bool> Attach()
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _self = GCHandle.Alloc(this);
        _server.Pads.RunOnPadThread(() =>
        {
            try
            {
                done.SetResult(Plug());
            }
            catch (Exception error)
            {
                Models.Log.Write("phone pads: " + error.Message);
                done.TrySetResult(false);
            }
        });
        return done.Task;
    }

    /// The await-free part, in an unsafe context (C# 14 doesn't allow unsafe code beside awaits in one type's methods).
    private unsafe bool Plug()
    {
        {
            {
                _nameMemory = Marshal.StringToCoTaskMemUTF8(_padName);
                var desc = new Sdl.VirtualJoystickDesc
                {
                    version = 1, type = Sdl.JoystickTypeGameController, naxes = 6, nbuttons = 15, nhats = 0,
                    name = _nameMemory, userdata = GCHandle.ToIntPtr(_self),
                    Rumble = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, ushort, ushort, int>)&OnRumble,
                };
                var index = Sdl.SDL_JoystickAttachVirtualEx(&desc);
                if (index < 0) { Models.Log.Write("phone pads: " + Sdl.Error()); return false; }
                _joystick = Sdl.SDL_JoystickOpen(index);
                return _joystick != IntPtr.Zero;
            }
        }
    }

    public void Detach()
    {
        var joystick = _joystick;
        _joystick = IntPtr.Zero;
        _server.Pads.RunOnPadThread(() =>
        {
            if (joystick == IntPtr.Zero) return;
            var instance = Sdl.SDL_JoystickInstanceID(joystick);
            Sdl.SDL_JoystickClose(joystick);
            for (var index = 0; index < Sdl.SDL_NumJoysticks(); index++)
                if (Sdl.SDL_JoystickGetDeviceInstanceID(index) == instance) { Sdl.SDL_JoystickDetachVirtual(index); break; }
            if (_nameMemory != IntPtr.Zero) Marshal.FreeCoTaskMem(_nameMemory);
            _nameMemory = IntPtr.Zero;
            if (_self.IsAllocated) _self.Free();
        });
    }

    public void Close()
    {
        try { _ = PhonePadServer.Send(_socket, new { t = "bye" }); _socket.Abort(); } catch (Exception) { }
    }

    public async Task Run(byte[] buffer)
    {
        Welcome();
        while (_socket.State == WebSocketState.Open)
        {
            // Nothing for 3 seconds (phones send at least 4 times a second): the phone is gone.
            using var quiet = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            JsonElement? message;
            try { message = await PhonePadServer.Receive(_socket, buffer, quiet.Token); }
            catch (OperationCanceledException) { return; }
            if (message is not { } m || !m.TryGetProperty("t", out var type)) return;
            switch (type.GetString())
            {
                case "pad": Apply(m); break;
                case "motion": Motion(m); break;
                case "aim": Aim(m); break;
                case "bye": return;
            }
        }
    }

    public void Welcome()
    {
        var player = _server.PlayerOf(_padName);
        var system = _server.SystemName;
        if (player == _lastPlayer && system == _lastSystem) return;
        _lastPlayer = player;
        _lastSystem = system;
        _ = PhonePadServer.Send(_socket, new { t = "welcome", player, system });
    }

    private void Apply(JsonElement m)
    {
        var joystick = _joystick;
        if (joystick == IntPtr.Zero) return;
        var buttons = m.TryGetProperty("b", out var b) && b.TryGetInt32(out var bits) ? bits : 0;
        var changed = buttons ^ _buttons;
        _buttons = buttons;
        for (var i = 0; i < 15; i++)
            if ((changed & (1 << i)) != 0) Sdl.SDL_JoystickSetVirtualButton(joystick, i, (byte)((buttons >> i) & 1));
        Axis(joystick, 0, m, "lx", -32768);
        Axis(joystick, 1, m, "ly", -32768);
        Axis(joystick, 2, m, "rx", -32768);
        Axis(joystick, 3, m, "ry", -32768);
        // SDL's triggers run -32768 (released) to 32767 on a virtual joystick's raw axis; the game controller layer
        // reads them as 0 to 32767.
        Axis(joystick, 4, m, "lt", 0, trigger: true);
        Axis(joystick, 5, m, "rt", 0, trigger: true);
    }

    private static void Axis(IntPtr joystick, int axis, JsonElement m, string key, int min, bool trigger = false)
    {
        var value = m.TryGetProperty(key, out var v) && v.TryGetInt32(out var number) ? Math.Clamp(number, min, 32767) : 0;
        if (trigger) value = value * 2 - 32768;
        Sdl.SDL_JoystickSetVirtualAxis(joystick, axis, (short)Math.Clamp(value, -32768, 32767));
    }

    /// The app's gyro (deg/s) and accelerometer (g, gravity included, as Core Motion reports it: flat face up is
    /// (0,0,-1)), in the phone's own axes (x across the screen, y up it, z out of it), held sideways with the home bar
    /// on the right. Turned into the SDL controller frame (+X right, +Y up out of the face, +Z toward the player; the
    /// accelerometer as the reaction to gravity) and fed like a gyro controller's, while this phone is the motion player (WiiMotion.Player).
    private void Motion(JsonElement m)
    {
        if (!Emulation.WiiMotion.WantsControllerGyro || _server.PlayerOf(_padName) != Emulation.WiiMotion.Player + 1) return;
        if (!m.TryGetProperty("g", out var g) || !m.TryGetProperty("a", out var a) || g.GetArrayLength() < 3 || a.GetArrayLength() < 3) return;
        var now = System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;
        var dt = _lastMotion > 0 ? now - _lastMotion : 0;
        _lastMotion = now;
        const float radians = MathF.PI / 180;
        float F(JsonElement array, int i) => array[i].TryGetSingle(out var f) ? f : 0;
        // SDL frame: X = -phone y, Y = phone z, Z = -phone x; then ControllerManager's mapping into the remote's frame.
        Emulation.WiiMotion.Feed(-F(a, 1), F(a, 0), -F(a, 2), F(g, 1) * radians, -F(g, 0) * radians, F(g, 2) * radians, dt);
    }

    /// The iPhone app's Wii pointer (0 to 1 across the picture), for this phone's player's Wii Remote.
    private void Aim(JsonElement m)
    {
        if (_server.SystemName != "wii" || _server.PlayerOf(_padName) is not (var player and > 0)) return;
        if (m.TryGetProperty("x", out var x) && m.TryGetProperty("y", out var y) && x.TryGetDouble(out var px) && y.TryGetDouble(out var py))
            Emulation.WiiMotion.Point(player - 1, px, py);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int OnRumble(IntPtr userdata, ushort low, ushort high)
    {
        try
        {
            if (GCHandle.FromIntPtr(userdata).Target is not PhonePad phone) return -1;
            // libretro and SDL: low is the strong (left) motor, high the weak one.
            var key = (long)low << 16 | high;
            if (key == phone._lastRumble) return 0;
            phone._lastRumble = key;
            _ = PhonePadServer.Send(phone._socket, new { t = "rumble", strong = Math.Round(low / 65535.0, 3), weak = Math.Round(high / 65535.0, 3) });
            return 0;
        }
        catch (Exception) { return -1; }
    }
}
