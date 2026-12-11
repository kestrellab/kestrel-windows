using System.Threading;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Kestrel.Netplay;

/// One UDP socket for a netplay game: the players' packets, STUN to learn this PC's internet address, and a TURN
/// relay (the owner's Metered server) for when a direct connection can't get through. Packets that come through the
/// relay arrive as STUN Data indications from the TURN server and are handed on as if direct, flagged as relayed.
internal sealed class NetSocket : IDisposable
{
    private readonly UdpClient _udp;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<byte[]>> _pending = new();
    private volatile bool _closed;
    public int Port { get; }

    /// A packet from another player: where from, whether it came through the relay, and its bytes.
    public event Action<IPEndPoint, bool, byte[]>? Received;

    /// This PC's address as the internet sees it (STUN), and its relay's address (TURN).
    public IPEndPoint? Mapped { get; private set; }
    public IPEndPoint? Relayed { get; private set; }

    private IPEndPoint? _turn;
    private string _user = "", _realm = "", _nonce = "";
    private byte[]? _key;
    private readonly HashSet<IPAddress> _permitted = new();
    private Timer? _refresh;

    public NetSocket()
    {
        _udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0));
        // Windows reports an earlier send's "port unreachable" as an error on the next receive; ignore those.
        if (OperatingSystem.IsWindows()) _udp.Client.IOControl(-1744830452, new byte[] { 0 }, null);
        _udp.Client.ReceiveBufferSize = 1 << 20;
        Port = ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;
        _ = Task.Run(ReceiveLoop);
    }

    private async Task ReceiveLoop()
    {
        while (!_closed)
        {
            UdpReceiveResult result;
            try { result = await _udp.ReceiveAsync(); }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { continue; }
            try { Handle(result.Buffer, result.RemoteEndPoint); }
            catch (Exception error) { Models.Log.Write("netplay: " + error.Message); }
        }
    }

    private void Handle(byte[] data, IPEndPoint from)
    {
        if (Stun.IsStun(data))
        {
            var type = Stun.Type(data);
            if (type == Stun.DataIndication)
            {
                if (_turn == null || !from.Equals(_turn)) return;
                var attributes = Stun.Attributes(data);
                if (Stun.ReadXorAddress(attributes.GetValueOrDefault(Stun.AttrPeer)) is { } peer && attributes.TryGetValue(Stun.AttrData, out var inner))
                    Received?.Invoke(peer, true, inner);
                return;
            }
            if ((type & 0x0110) != 0 && _pending.TryRemove(Stun.Transaction(data), out var waiting)) waiting.TrySetResult(data);
            return;
        }
        Received?.Invoke(from, false, data);
    }

    public void Send(IPEndPoint to, bool viaRelay, byte[] data)
    {
        if (_closed) return;
        try
        {
            if (viaRelay)
            {
                if (_turn == null) return;
                var message = new Stun.Builder(Stun.SendIndication).AddAddress(Stun.AttrPeer, to).Add(Stun.AttrData, data).Build();
                _udp.Send(message, message.Length, _turn);
            }
            else _udp.Send(data, data.Length, to);
        }
        catch (Exception) { }
    }

    /// Sends a STUN request and waits for its answer, asking again after 0.5, 1 and 2 seconds.
    private async Task<byte[]?> RequestAsync(Stun.Builder request, byte[] message, IPEndPoint to)
    {
        var id = Convert.ToHexString(request.TransactionId);
        var answer = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = answer;
        try
        {
            for (var wait = 500; wait <= 2000; wait *= 2)
            {
                try { _udp.Send(message, message.Length, to); } catch (Exception) { return null; }
                if (await Task.WhenAny(answer.Task, Task.Delay(wait)) == answer.Task) return answer.Task.Result;
            }
            return null;
        }
        finally { _pending.TryRemove(id, out _); }
    }

    /// This PC's internet address, from a STUN server.
    public async Task<IPEndPoint?> MapAsync(IPEndPoint server)
    {
        var request = new Stun.Builder(Stun.BindingRequest);
        var answer = await RequestAsync(request, request.Build(), server);
        if (answer == null) return null;
        var attributes = Stun.Attributes(answer);
        Mapped = Stun.ReadXorAddress(attributes.GetValueOrDefault(Stun.AttrXorMapped)) ?? Stun.ReadPlainAddress(attributes.GetValueOrDefault(Stun.AttrMapped));
        return Mapped;
    }

    /// A relay on a TURN server for 10 minutes at a time, kept until the socket closes.
    public async Task<IPEndPoint?> AllocateAsync(IPEndPoint server, string username, string password)
    {
        _turn = server;
        var first = new Stun.Builder(Stun.AllocateRequest).Add(Stun.AttrTransport, Stun.Transport());
        var challenge = await RequestAsync(first, first.Build(), server);
        if (challenge == null) return null;
        var attributes = Stun.Attributes(challenge);
        if (Stun.ErrorCode(attributes) != 401) return null;
        _user = username;
        _realm = System.Text.Encoding.UTF8.GetString(attributes.GetValueOrDefault(Stun.AttrRealm) ?? Array.Empty<byte>());
        _nonce = System.Text.Encoding.UTF8.GetString(attributes.GetValueOrDefault(Stun.AttrNonce) ?? Array.Empty<byte>());
        _key = Stun.LongTermKey(username, _realm, password);
        var answer = await AuthenticatedAsync(Stun.AllocateRequest, b => b.Add(Stun.AttrTransport, Stun.Transport()).Add(Stun.AttrLifetime, Stun.Lifetime(600)));
        if (answer == null || Stun.Type(answer) != 0x0103) return null;
        var allocated = Stun.Attributes(answer);
        Relayed = Stun.ReadXorAddress(allocated.GetValueOrDefault(Stun.AttrRelayed));
        Mapped ??= Stun.ReadXorAddress(allocated.GetValueOrDefault(Stun.AttrXorMapped));
        _refresh = new Timer(_ => _ = RefreshAsync(), null, TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(4));
        return Relayed;
    }

    /// Lets these addresses send to this PC through its relay (TURN permissions last 5 minutes; refreshed every 4).
    public async Task PermitAsync(IEnumerable<IPAddress> addresses)
    {
        if (_key == null) return;
        List<IPAddress> all;
        lock (_permitted)
        {
            foreach (var address in addresses) _permitted.Add(address);
            all = _permitted.ToList();
        }
        if (all.Count == 0) return;
        await AuthenticatedAsync(Stun.CreatePermissionRequest, b =>
        {
            foreach (var address in all) b.AddAddress(Stun.AttrPeer, new IPEndPoint(address, 0));
            return b;
        });
    }

    private async Task RefreshAsync()
    {
        if (_closed || _key == null) return;
        await AuthenticatedAsync(Stun.RefreshRequest, b => b.Add(Stun.AttrLifetime, Stun.Lifetime(600)));
        await PermitAsync(Array.Empty<IPAddress>());
    }

    /// A request with the long-term credentials; a stale nonce (438) is answered once with the new one.
    private async Task<byte[]?> AuthenticatedAsync(ushort type, Func<Stun.Builder, Stun.Builder> fill)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var request = fill(new Stun.Builder(type)).Add(Stun.AttrUsername, _user).Add(Stun.AttrRealm, _realm).Add(Stun.AttrNonce, _nonce);
            var answer = await RequestAsync(request, request.Build(_key), _turn!);
            if (answer == null) return null;
            var attributes = Stun.Attributes(answer);
            if (Stun.ErrorCode(attributes) == 438 && attributes.TryGetValue(Stun.AttrNonce, out var nonce))
            {
                _nonce = System.Text.Encoding.UTF8.GetString(nonce);
                continue;
            }
            return answer;
        }
        return null;
    }

    /// This PC's addresses on its own networks, for players in the same home (and 127.0.0.1 for two copies on one PC).
    public IEnumerable<IPEndPoint> LocalEndpoints()
    {
        yield return new IPEndPoint(IPAddress.Loopback, Port);
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
                if (unicast.Address.AddressFamily == AddressFamily.InterNetwork) yield return new IPEndPoint(unicast.Address, Port);
        }
    }

    /// "turn:host:port" (UDP only) or "stun:host:port" as an address.
    public static async Task<IPEndPoint?> ResolveAsync(string url)
    {
        var text = url;
        var colon = text.IndexOf(':');
        if (colon < 0) return null;
        text = text[(colon + 1)..];
        var query = text.IndexOf('?');
        if (query >= 0)
        {
            if (!text[query..].Contains("transport=udp", StringComparison.OrdinalIgnoreCase)) return null;
            text = text[..query];
        }
        var portAt = text.LastIndexOf(':');
        var host = portAt > 0 ? text[..portAt] : text;
        var port = portAt > 0 && int.TryParse(text[(portAt + 1)..], out var p) ? p : 3478;
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host);
            var v4 = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            return v4 == null ? null : new IPEndPoint(v4, port);
        }
        catch (Exception) { return null; }
    }

    public void Dispose()
    {
        _closed = true;
        _refresh?.Dispose();
        try { _udp.Dispose(); } catch (Exception) { }
    }
}
