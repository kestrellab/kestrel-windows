using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Kestrel.Sync;

/// Wi-Fi sync (PLAN step 4c): while it is on, this PC serves a sync folder in its data folder to the player's paired
/// iPhones on the home network, with no cloud in between. The iPhone syncs to it exactly as to a cloud folder (the same
/// catalogs, blobs and merge rules, docs/sync-format.md), so nothing about sync itself is new: this is only a way to
/// reach the folder. Found by Bonjour (`_kestrelsync._tcp`), paired once with a code shown on this PC.
///
/// Protocol (docs/wifi-sync.md): HTTP/1.1. `POST /pair` exchanges the code for a key; every other request carries
/// `X-Kestrel-Phone` (the phone's ID), `X-Kestrel-Time` (Unix seconds) and `X-Kestrel-Sign`, an HMAC-SHA256 with that
/// key over the method, path and query, time and the body's SHA-256. Replies to list and catalog requests are signed
/// the same way; blobs are checked by the SHA-256 in their names.
public sealed class WifiSyncServer : IDisposable
{
    public const int Port = 52_757;
    public const string ServiceType = "_kestrelsync._tcp";

    /// The served folder: `<data folder>\Wi-Fi Sync\Kestrel Lab Sync`, on whatever drive the data folder is on.
    public static string Folder => Path.Combine(Models.AppPaths.Root, "Wi-Fi Sync", SyncLibrary.FolderName);
    private static string PairingsFile => Path.Combine(Models.AppPaths.Root, "Wi-Fi Sync", "paired-phones.json");

    public sealed record Phone(string Id, string Name, string Key, DateTime Paired)
    {
        /// When it last read this folder's list, the start of each sync (UTC). Null: not since this was noted.
        public DateTime? LastSync { get; init; }
    }

    private static readonly object PhonesLock = new();

    /// Notes that a phone is syncing, at most once a minute.
    private static void NoteSync(Phone phone)
    {
        if (phone.LastSync is DateTime last && DateTime.UtcNow - last < TimeSpan.FromMinutes(1)) return;
        try
        {
            lock (PhonesLock) SavePhones(Phones().Select(p => p.Id == phone.Id ? p with { LastSync = DateTime.UtcNow } : p).ToList());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Models.Log.Write("wi-fi sync: last sync not noted: " + error.Message); }
    }

    /// `changed` in /hello: a phone asks for it now and then, and syncs when it isn't what it was. Kept in memory, so a
    /// question costs nothing.
    private static volatile string _changed = Mark(null, null);

    /// Works out `changed` again: once at the start and after each pass, never while one is writing.
    public static void NoteLists(Guid? device)
    {
        try { _changed = Mark(Folder, device); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Models.Log.Write("wi-fi sync: this PC's lists: " + error.Message); }
    }

    /// A hash over the names and contents of the lists this PC itself keeps in a sync folder. The phones' own lists don't
    /// count, or each phone's sync would set off another.
    public static string Mark(string? root, Guid? device)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var devices = root == null ? "" : Path.Combine(root, "Devices");
        if (device is Guid id && Directory.Exists(devices))
            foreach (var file in Directory.EnumerateDirectories(devices)
                .Where(d => d.EndsWith($"[{id}]", StringComparison.OrdinalIgnoreCase))
                .SelectMany(d => Directory.EnumerateFiles(d, "*.json"))
                .Where(f => !Path.GetFileName(f).StartsWith('.'))
                .OrderBy(f => f, StringComparer.Ordinal))
            {
                hash.AppendData(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetRelativePath(devices, file))));
                hash.AppendData(SHA256.HashData(File.ReadAllBytes(file)));
            }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private readonly TcpListener _listener = new(IPAddress.Any, Port);
    private readonly CancellationTokenSource _stop = new();
    private IntPtr _bonjour;
    private string? _code;
    private DateTime _codeUntil;
    private int _codeTries;

    public static WifiSyncServer? Running { get; private set; }
    /// Set by the UI to hear when a phone paired or synced ("Sam's iPhone paired", "Sam's iPhone synced").
    public static Action<string>? Notice;
    /// Set by the UI: a phone (its ID) has just paired.
    public static Action<Guid>? PhonePaired;

    /// What a paired phone said it is doing in its latest request ("Uploading Mario Kart · game 2 of 5 · …"), and when.
    public static string? PhoneProgress { get; private set; }
    public static DateTime PhoneProgressAt { get; private set; }
    public static Action? PhoneProgressChanged;

    /// The phone's line while it is still sending (nothing heard for 30 seconds: it has stopped).
    public static string? CurrentPhoneProgress => PhoneProgress != null && DateTime.UtcNow - PhoneProgressAt < TimeSpan.FromSeconds(30) ? PhoneProgress : null;

    public static List<Phone> Phones()
    {
        try { return File.Exists(PairingsFile) ? JsonSerializer.Deserialize<List<Phone>>(File.ReadAllText(PairingsFile)) ?? new() : new(); }
        catch (Exception) { return new(); }
    }

    private static void SavePhones(List<Phone> phones)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PairingsFile)!);
        // Written aside, then swapped in: a request reading the file never finds it half written.
        var aside = PairingsFile + ".new";
        File.WriteAllText(aside, JsonSerializer.Serialize(phones));
        File.Move(aside, PairingsFile, overwrite: true);
    }

    /// Whether a VPN is connected. Tailscale and the like leave the home network alone, so they aren't counted.
    public static bool VpnIsOn
    {
        get
        {
            try
            {
                return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().Any(n =>
                    n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up
                    && (n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Ppp
                        || new[] { "wireguard", "wintun", "openvpn", "tap-windows", "nordlynx", "vpn" }.Any(w => (n.Description + " " + n.Name).Contains(w, StringComparison.OrdinalIgnoreCase))));
            }
            catch (System.Net.NetworkInformation.NetworkInformationException) { return false; }
        }
    }

    public static void Forget(string id)
    {
        lock (PhonesLock) SavePhones(Phones().Where(p => p.Id != id).ToList());
    }

    public static WifiSyncServer Start()
    {
        if (Running != null) return Running;
        Directory.CreateDirectory(Folder);
        var server = new WifiSyncServer();
        server._listener.Start();
        server.Advertise();
        _ = server.AcceptLoop();
        Running = server;
        Models.Log.Write($"wi-fi sync: listening on port {Port}");
        return server;
    }

    public static void Stop()
    {
        Running?.Dispose();
        Running = null;
    }

    /// A new pairing code, good for 5 minutes or 5 wrong tries: 8 letters and digits, shown on this PC.
    public string NewCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        _code = new string(Enumerable.Range(0, 8).Select(_ => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]).ToArray());
        _codeUntil = DateTime.UtcNow.AddMinutes(5);
        _codeTries = 0;
        return _code;
    }

    public string? Code => _code != null && DateTime.UtcNow < _codeUntil ? _code : null;

    // MARK: Connections

    private async Task AcceptLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
            catch (Exception) { return; }
            _ = Task.Run(() => Serve(client));
        }
    }

    private sealed class Request
    {
        public string Method = "", Target = "", Path = "", Query = "";
        public Dictionary<string, string> Headers = new(StringComparer.OrdinalIgnoreCase);
        public long Length;
    }

    private async Task Serve(TcpClient client)
    {
        using var _ = client;
        client.NoDelay = true;
        var stream = client.GetStream();
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var request = await ReadHead(stream);
                if (request == null) return;
                await Handle(request, stream);
            }
        }
        catch (Exception error) when (error is IOException or SocketException or OperationCanceledException) { }
        catch (Exception error) { Models.Log.Write("wi-fi sync: " + error.Message); }
    }

    private static async Task<Request?> ReadHead(NetworkStream stream)
    {
        var bytes = new List<byte>(512);
        var one = new byte[1];
        while (true)
        {
            if (await stream.ReadAsync(one) == 0) return null;
            bytes.Add(one[0]);
            if (bytes.Count > 16_384) throw new IOException("request head too long");
            var n = bytes.Count;
            if (n >= 4 && bytes[n - 4] == '\r' && bytes[n - 3] == '\n' && bytes[n - 2] == '\r' && bytes[n - 1] == '\n') break;
        }
        var lines = Encoding.ASCII.GetString(bytes.ToArray()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var first = lines[0].Split(' ');
        if (first.Length < 3) throw new IOException("bad request line");
        var request = new Request { Method = first[0], Target = first[1] };
        var question = request.Target.IndexOf('?');
        request.Path = question < 0 ? request.Target : request.Target[..question];
        request.Query = question < 0 ? "" : request.Target[(question + 1)..];
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon > 0) request.Headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }
        request.Length = request.Headers.TryGetValue("Content-Length", out var length) && long.TryParse(length, out var value) ? value : 0;
        return request;
    }

    private static string? QueryValue(Request request, string name) =>
        request.Query.Split('&').Select(p => p.Split('=', 2)).Where(p => p.Length == 2 && p[0] == name)
            .Select(p => Uri.UnescapeDataString(p[1])).FirstOrDefault();

    /// A path inside the served folder from a name the phone sent, or null for anything unsafe (as SyncedGame.safePath).
    private static string? Resolve(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Contains('\\') || name.Contains('\0') || name.Contains(':')) return null;
        var parts = name.Split('/');
        if (parts.Any(p => p.Length == 0 || p.StartsWith('.') || Encoding.UTF8.GetByteCount(p) > 255)) return null;
        var full = Path.GetFullPath(Path.Combine(Folder, Path.Combine(parts)));
        return full.StartsWith(Path.GetFullPath(Folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    private async Task Handle(Request request, NetworkStream stream)
    {
        // Every request is logged with its answer (never its keys or contents), so a failed sync can be followed.
        var status = 0;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        Task Send(int code, byte[] body, byte[]? key) { status = code; return Reply(stream, code, body, key); }
        try { await HandleLogged(); }
        catch (Exception error)
        {
            Models.Log.Write($"wi-fi sync: {request.Method} {request.Path} {QueryValue(request, "name")} failed: {error.Message}");
            throw;
        }
        var ms = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000 / System.Diagnostics.Stopwatch.Frequency;
        if (request.Path != "/hello" || status != 200)
            Models.Log.Write($"wi-fi sync: {request.Method} {request.Path}{(QueryValue(request, "name") is string n ? " " + n : "")}{(request.Length > 0 ? $" ({request.Length} bytes)" : "")} -> {status} in {ms} ms");
        return;

        async Task HandleLogged()
        {
        if (request.Method == "GET" && request.Path == "/hello")
        {
            await Send(200, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { name = Environment.MachineName, format = SyncLibrary.CurrentFormat, changed = _changed })), null);
            return;
        }
        // A long transfer keeps the PC awake: each request resets Windows' sleep timer (the screen may still turn off).
        // Not /hello, which an open phone asks every few seconds.
        SetThreadExecutionState(0x00000001);
        if (request.Method == "POST" && request.Path == "/pair") { await Pair(request, stream); return; }
        var phone = Phones().FirstOrDefault(p => request.Headers.TryGetValue("X-Kestrel-Phone", out var id) && id == p.Id);
        if (phone == null) { await Drain(request, stream); await Send(401, Array.Empty<byte>(), null); return; }
        var key = Convert.FromBase64String(phone.Key);
        // Display only: shown on the PC while the phone syncs; a forged line could only show odd text.
        if (request.Headers.TryGetValue("X-Kestrel-Progress", out var said))
        {
            var text = Uri.UnescapeDataString(said);
            PhoneProgress = phone.Name + ": " + (text.Length > 200 ? text[..200] : text);
            PhoneProgressAt = DateTime.UtcNow;
            PhoneProgressChanged?.Invoke();
        }

        // The body is read to a staging file first (uploads can be gigabytes), hashed on the way.
        string? staged = null;
        var bodyHash = SHA256.HashData(Array.Empty<byte>());
        if (request.Length > 0)
        {
            Directory.CreateDirectory(Folder);
            staged = Path.Combine(Folder, ".upload-" + Guid.NewGuid().ToString("N"));
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var file = File.Create(staged))
            {
                var buffer = new byte[1 << 20];
                for (long left = request.Length; left > 0;)
                {
                    var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, left)));
                    if (read == 0) throw new IOException("connection closed during upload");
                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read));
                    left -= read;
                }
            }
            bodyHash = hash.GetHashAndReset();
        }
        try
        {
            if (!Verify(request, key, bodyHash)) { await Send(403, Array.Empty<byte>(), null); return; }
            var name = QueryValue(request, "name");
            switch (request.Method, request.Path)
            {
                case ("GET", "/list"):
                    NoteSync(phone);
                    var names = Directory.Exists(Folder)
                        ? Directory.EnumerateFiles(Folder, "*", SearchOption.AllDirectories)
                            .Select(f => Path.GetRelativePath(Folder, f).Replace('\\', '/'))
                            .Where(n => !n.Split('/').Any(p => p.StartsWith('.'))).Union(SyncServed.Names()).ToList()
                        : new List<string>();
                    await Send(200, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(names)), key);
                    break;
                case ("GET", "/file"):
                    if (Resolve(name) is { } inside && !File.Exists(inside) && SyncServed.Open(name!, out var length) is { } own)
                    {
                        await using (own) { status = 200; await ReplyPiece(stream, own, length); }
                        break;
                    }
                    if (Resolve(name) is not { } path || !File.Exists(path)) { await Send(404, Array.Empty<byte>(), null); break; }
                    if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                        await Send(200, await File.ReadAllBytesAsync(path), key);
                    else { status = 200; await ReplyFile(stream, path); }
                    break;
                case ("PUT", "/file"):
                    if (Resolve(name) is not { } target) { await Send(400, Array.Empty<byte>(), null); break; }
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    if (staged != null) { File.Move(staged, target, overwrite: true); staged = null; }
                    else File.WriteAllBytes(target, Array.Empty<byte>());
                    await Send(200, Array.Empty<byte>(), key);
                    if (name!.EndsWith("catalog.json", StringComparison.Ordinal)) { PhoneProgress = null; PhoneProgressChanged?.Invoke(); Notice?.Invoke($"{phone.Name} synced"); }
                    break;
                case ("DELETE", "/file"):
                    if (Resolve(name) is { } doomed)
                    {
                        if (File.Exists(doomed)) File.Delete(doomed);
                        SyncServed.Remove(name!); // the PC's own file stays
                    }
                    await Send(200, Array.Empty<byte>(), key);
                    break;
                case ("POST", "/move"):
                    if (Resolve(name) is not { } from || Resolve(QueryValue(request, "to")) is not { } to) { await Send(400, Array.Empty<byte>(), null); break; }
                    if (File.Exists(from))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                        if (File.Exists(to)) File.Delete(from); // the same bytes are there already (the name carries the hash)
                        else File.Move(from, to);
                    }
                    else SyncServed.Rename(name!, QueryValue(request, "to")!);
                    await Send(200, Array.Empty<byte>(), key);
                    break;
                default:
                    await Send(404, Array.Empty<byte>(), null);
                    break;
            }
        }
        finally
        {
            if (staged != null) try { File.Delete(staged); } catch (Exception) { }
        }
        }
    }

    private static async Task Drain(Request request, NetworkStream stream)
    {
        var buffer = new byte[65536];
        for (long left = Math.Min(request.Length, 1 << 20); left > 0;)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, left)));
            if (read == 0) break;
            left -= read;
        }
    }

    // MARK: Signing

    public static byte[] Signature(byte[] key, string text) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(text));

    private static bool Verify(Request request, byte[] key, byte[] bodyHash)
    {
        if (!request.Headers.TryGetValue("X-Kestrel-Time", out var timeText) || !long.TryParse(timeText, out var time)) return false;
        if (Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - time) > 600) return false; // a replay from long ago
        if (!request.Headers.TryGetValue("X-Kestrel-Sign", out var signText)) return false;
        byte[] sign;
        try { sign = Convert.FromBase64String(signText); } catch (FormatException) { return false; }
        var expected = Signature(key, $"{request.Method}\n{request.Target}\n{timeText}\n{Convert.ToHexString(bodyHash).ToLowerInvariant()}");
        return CryptographicOperations.FixedTimeEquals(sign, expected);
    }

    private static async Task Reply(NetworkStream stream, int status, byte[] body, byte[]? key)
    {
        var head = new StringBuilder($"HTTP/1.1 {status} {(status == 200 ? "OK" : "Error")}\r\nContent-Length: {body.Length}\r\nContent-Type: application/octet-stream\r\n");
        if (key != null)
            head.Append("X-Kestrel-Sign: ").Append(Convert.ToBase64String(Signature(key, $"{status}\n{Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant()}"))).Append("\r\n");
        head.Append("\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()));
        await stream.WriteAsync(body);
    }

    private static async Task ReplyFile(NetworkStream stream, string path)
    {
        await using var file = File.OpenRead(path);
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {file.Length}\r\nContent-Type: application/octet-stream\r\n\r\n"));
        await file.CopyToAsync(stream, 1 << 20);
    }

    /// A piece of one of this PC's own files (SyncServed).
    private static async Task ReplyPiece(NetworkStream stream, FileStream file, long length)
    {
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {length}\r\nContent-Type: application/octet-stream\r\n\r\n"));
        var buffer = new byte[1 << 20];
        while (length > 0)
        {
            var read = await file.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, length)));
            if (read == 0) throw new IOException("a served file ended early");
            await stream.WriteAsync(buffer.AsMemory(0, read));
            length -= read;
        }
    }

    // MARK: Pairing

    /// The phone sends {"phone": id, "name": "Sam's iPhone", "salt": base64(16), "proof": base64(HMAC(codeKey, "pair\n"+phone+"\n"+salt))}
    /// where codeKey = PBKDF2-SHA256(code, salt, 200 000 iterations). This PC answers with a new 32-byte key encrypted
    /// with AES-GCM under codeKey, so someone who sees the exchange but not the code can't learn it.
    private async Task Pair(Request request, NetworkStream stream)
    {
        if (request.Length is <= 0 or > 4096) { await Reply(stream, 400, Array.Empty<byte>(), null); return; }
        var body = new byte[request.Length];
        await stream.ReadExactlyAsync(body);
        var code = Code;
        if (code == null || _codeTries >= 5) { await Reply(stream, 410, Array.Empty<byte>(), null); return; }
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            var phoneId = root.GetProperty("phone").GetString()!;
            var name = root.GetProperty("name").GetString() ?? "iPhone";
            var salt = Convert.FromBase64String(root.GetProperty("salt").GetString()!);
            var proof = Convert.FromBase64String(root.GetProperty("proof").GetString()!);
            if (!Guid.TryParse(phoneId, out _) || salt.Length != 16) throw new FormatException();
            var codeKey = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(code), salt, 200_000, HashAlgorithmName.SHA256, 32);
            if (!CryptographicOperations.FixedTimeEquals(proof, Signature(codeKey, $"pair\n{phoneId}\n{Convert.ToBase64String(salt)}")))
            {
                _codeTries++;
                await Reply(stream, 403, Array.Empty<byte>(), null);
                return;
            }
            var key = RandomNumberGenerator.GetBytes(32);
            var nonce = RandomNumberGenerator.GetBytes(12);
            var sealedKey = new byte[32];
            var tag = new byte[16];
            using (var aes = new AesGcm(codeKey, 16)) aes.Encrypt(nonce, key, sealedKey, tag, Encoding.UTF8.GetBytes(phoneId));
            lock (PhonesLock)
            {
                var phones = Phones().Where(p => p.Id != phoneId).ToList();
                phones.Add(new Phone(phoneId, name, Convert.ToBase64String(key), DateTime.UtcNow));
                SavePhones(phones);
            }
            _code = null;
            var reply = JsonSerializer.Serialize(new
            {
                pc = Environment.MachineName,
                nonce = Convert.ToBase64String(nonce),
                key = Convert.ToBase64String(sealedKey),
                tag = Convert.ToBase64String(tag),
            });
            await Reply(stream, 200, Encoding.UTF8.GetBytes(reply), null);
            PhonePaired?.Invoke(Guid.Parse(phoneId));
            Notice?.Invoke($"{name} paired");
        }
        catch (Exception error) when (error is JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            await Reply(stream, 400, Array.Empty<byte>(), null);
        }
    }

    // MARK: Bonjour (Windows' own DNS-SD, dnsapi.dll, Windows 10 1809 and later)

    private void Advertise()
    {
        try
        {
            var instance = $"{Environment.MachineName}.{ServiceType}.local";
            var host = Dns.GetHostName() + ".local";
            _bonjour = DnsServiceConstructInstance(instance, host, IntPtr.Zero, IntPtr.Zero, (ushort)Port, 0, 0, 0, null, null);
            if (_bonjour == IntPtr.Zero) return;
            var registration = new DNS_SERVICE_REGISTER_REQUEST
            {
                Version = 1, InterfaceIndex = 0, pServiceInstance = _bonjour, pRegisterCompletionCallback = Registered,
                pQueryContext = IntPtr.Zero, hCredentials = IntPtr.Zero, unicastEnabled = false,
            };
            var status = DnsServiceRegister(ref registration, IntPtr.Zero);
            if (status != 9506) Models.Log.Write($"wi-fi sync: Bonjour registration returned {status}"); // DNS_REQUEST_PENDING
        }
        catch (Exception error) { Models.Log.Write("wi-fi sync: no Bonjour (" + error.Message + "); the phone can still connect by address"); }
    }

    private static readonly DnsServiceRegisterComplete Registered = (status, context, instance) =>
    {
        if (status != 0) Models.Log.Write($"wi-fi sync: Bonjour registration finished with {status}");
    };

    public void Dispose()
    {
        _stop.Cancel();
        try { _listener.Stop(); } catch (Exception) { }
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

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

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
