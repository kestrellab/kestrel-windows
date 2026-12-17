using System.Threading;
using System.Threading.Tasks;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Kestrel.Netplay;

/// What the host is playing: the joiner needs the same game, core and core options.
public sealed record NetplayGame(string Title, string System, string? Sha256, string? ContentKey, long SizeBytes, string Core, Dictionary<string, string> Options)
{
    /// Exactly which emulator it's played on (NetplayBuilds), from a host that says (welcome "v" 2); else only Core.
    public string? Build { get; init; }
    /// The BIOS files the host's options use, with their SHA-256 (NetplayBios); empty when none.
    public IReadOnlyList<(string Name, string Sha256)> Bios { get; init; } = Array.Empty<(string, string)>();
    /// A link-cable room (Android's Game Boy link, system "gbLink"): the welcome or its game says "link" 1.
    public bool Link { get; init; }

    public JsonObject ToJson()
    {
        var options = new JsonObject();
        foreach (var (key, value) in Options) options[key] = value;
        var json = new JsonObject
        {
            ["title"] = Title, ["system"] = System, ["sha256"] = Sha256, ["contentKey"] = ContentKey,
            ["size"] = SizeBytes, ["core"] = Core, ["options"] = options,
        };
        if (Build != null) json["build"] = Build;
        if (Bios.Count > 0)
        {
            var bios = new JsonArray();
            foreach (var (name, sha) in Bios) bios.Add(new JsonObject { ["name"] = name, ["sha256"] = sha });
            json["bios"] = bios;
        }
        return json;
    }

    public static NetplayGame? From(JsonNode? json)
    {
        if (json is not JsonObject o) return null;
        var options = new Dictionary<string, string>();
        if (o["options"] is JsonObject list) foreach (var (key, value) in list) if (value != null) options[key] = value.ToString();
        return new NetplayGame(o["title"]?.ToString() ?? "", o["system"]?.ToString() ?? "", o["sha256"]?.ToString(), o["contentKey"]?.ToString(),
            o["size"]?.GetValue<long>() ?? 0, o["core"]?.ToString() ?? "", options)
        {
            Build = o["build"]?.ToString() is { } build && NetplayBuilds.Valid(build) ? build : null,
            Link = o["link"] is JsonValue link && link.TryGetValue<int>(out var linked) && linked == 1,
            Bios = o["bios"] is JsonArray bios
                ? bios.OfType<JsonObject>().Select(b => (b["name"]?.ToString() ?? "", b["sha256"]?.ToString() ?? ""))
                    .Where(b => b.Item1.Length is > 0 and < 64 && !b.Item1.Contains('/') && !b.Item1.Contains('\\') && !b.Item1.Contains("..")
                        && b.Item2.Length == 64 && b.Item2.All(Uri.IsHexDigit)).Take(8).ToList()
                : Array.Empty<(string, string)>(),
        };
    }
}

/// What the emulator thread lends netplay each frame.
public interface INetplayGame
{
    byte[]? Serialize();
    bool Unserialize(byte[] state);
    /// The state the drift check compares: Serialize, less what a core keeps that isn't the game itself.
    byte[]? CheckState() => Serialize();
    /// The SHA-1 of one piece of the console's main memory (message 21's check): bytes size*piece/pieces up to
    /// size*(piece+1)/pieces of RETRO_MEMORY_SYSTEM_RAM, or of nothing when the core gives none.
    byte[] MemoryPieceHash(int piece, int pieces) => SHA1.HashData(ReadOnlySpan<byte>.Empty);
    /// This PC's Player 1 controller: buttons (libretro joypad bits) and the two sticks (left x, y, right x, y).
    (int buttons, short lx, short ly, short rx, short ry) LocalInput();
    double Fps { get; }
    /// A large console's save package for a match (docs/online-cores.md section 4): "battery" is the core's save memory,
    /// every other name a file of the console's save folder (Arcade: MAME's NVRAM files for the set). Empty when none.
    IReadOnlyDictionary<string, byte[]> SavePackage() => new Dictionary<string, byte[]>();
    /// A large console's match: starts the game again from cold with only these saves and the room's clock (seconds
    /// since 1970), and calls `done` (from any thread) once the new game waits before frame 0. False when it can't.
    bool Restart(IReadOnlyDictionary<string, byte[]> files, long clock, Action done) => false;
}

/// Kestrel netplay (docs/netplay.md): every PC runs the same game from the same start, and before each frame they all
/// have every player's buttons for it ("lockstep"), so the games stay identical. Each PC's buttons are sent a few
/// frames before they're used (the input delay, set from the connection's round trip) so nobody waits on a good
/// connection. The host's PC is the hub: it collects everyone's buttons and sends each frame's full set to the others,
/// sends its game's state when someone joins, and compares a fingerprint of the game every few seconds, sending its
/// state again if a PC has drifted. Packets go directly between PCs (UDP, through each router with STUN), or through
/// the owner's TURN relay when routers won't allow that.
public sealed class NetplaySession : IDisposable
{
    public const int MaxPlayers = 4;
    private const int Ring = 512;
    private const byte Mark = 0xC5;
    private const byte KindProbe = 1, KindProbeAck = 2, KindInputs = 3, KindReliable = 4, KindAck = 5, KindPing = 6, KindPong = 7;
    private const byte MsgHello = 10, MsgBegin = 12, MsgChunk = 13, MsgReady = 14, MsgGo = 15, MsgCheck = 16, MsgResync = 17, MsgLeave = 18, MsgStart = 20, MsgMemory = 21, MsgLobby = 22, MsgStatus = 23;
    /// Large consoles (docs/online-cores.md section 4, "20 start, exactly"): no state is sent. The host's save package and
    /// clock go to everyone with message 20, and every device starts the game again from cold. The same list as Android's
    /// LARGE_SYSTEMS: Arcade and GameCube, neither of which a PC played online before, so every other console keeps the
    /// small way unchanged.
    private static readonly HashSet<string> LargeSystems = new() { "arcade", "gamecube" };
    /// Large consoles checked by the SHA-1 of their whole state every 600 frames, sent as 16, never 21: MAME, whose
    /// libretro memory pairs one bank's start with another's size, so it can't be read safely.
    private static readonly HashSet<string> StateSystems = new() { "arcade" };
    public static bool IsLarge(string? system) => system != null && LargeSystems.Contains(system);
    private static bool ByState(string? system) => system != null && StateSystems.Contains(system);
    private bool Large => IsLarge(Game?.System);
    /// A large console's save package, unpacked, at most.
    public const int MaxPackage = 16 << 20;
    private const int StateEvery = 600;
    /// Consoles checked by their memory (message 21, docs/online-cores.md "21 memory, exactly", the same in all three
    /// apps) instead of a fingerprint of their state (16): one piece of memory a frame, 120 pieces to a check.
    private static bool ByMemory(string? system) => (system is "ps1" or "intellivision" or "neoGeo" or "segaCD" or "saturn" or "n64" or "gamecube"
        || IsLarge(system)) && !ByState(system);
    private bool ChecksMemory => ByMemory(Game?.System);
    private int CheckFrames => ByState(Game?.System) ? StateEvery : CheckEvery;
    private System.Security.Cryptography.IncrementalHash _memoryHash = System.Security.Cryptography.IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
    private int _memoryFrame = -1;
    private const int ChunkSize = 1000, CheckEvery = 300;

    public bool IsHost { get; }
    public string Code { get; private set; } = "";
    public int LocalSlot { get; private set; }
    public NetplayGame? Game { get; private set; }
    /// Running in step with the others (or hosting alone): the game reads its buttons from here.
    public bool Active { get; private set; }
    /// Shown to the player: someone joined, left, the game is being sent, waiting for someone.
    public event Action<string>? Notice;
    /// Netplay ended (the host left, or the connection was lost); the game goes on alone.
    public event Action<string>? Ended;
    /// The host: a joiner has none of this PC's build for the game. Its name, its slot, and the builds of everyone who
    /// has answered so in this room (each set a device's), for the player to change emulator or not (ChangeCore, RefuseCore).
    public event Action<string, int, IReadOnlyList<HashSet<string>>>? CoreNeeded;
    /// The joiner: why the host turned it away, when it said ("full" with a why).
    public string? RefusedWhy { get; private set; }
    /// The joiner: the host's welcome said "v" 2, so it waits for a second welcome after asking for another core.
    public bool HostWaits { get; private set; }
    public string Name => _name;

    // MARK: The room lobby (docs/online-cores.md section 7, "v" 3): everyone joins first, the host presses Start.

    /// One seat of the lobby as message 22 lists it: seat 1 to 4, the device ("iphone", "android", "pc") and its status
    /// ("checking", "ready", "missing", "file", "bios", "old").
    public sealed record LobbySeat(int Seat, string Name, string Device, string Status);
    /// The joiner: the host's welcome said "v" 3, so this device waits in the lobby and opens its game at the first 12 or
    /// 20. The host: always (its welcome says "v" 3).
    public bool Lobby { get; private set; }
    /// The build the room plays, once the host has pressed Start (the host's 22 says it); null before.
    public string? RoomBuild { get { lock (_lock) return _roomBuild; } }
    /// The lobby changed: someone took a seat, left or said they are ready, or the host started.
    public event Action? LobbyChanged;
    /// The joiner in the lobby: the host started, so the game opens now. Small consoles: null, the host's state is
    /// arriving. Large ones: the match's saves, the room's clock, and what to call once the game waits before frame 0.
    public event Action<(IReadOnlyDictionary<string, byte[]> files, long clock, Action done)?>? Opening;
    private string? _roomBuild;
    private List<LobbySeat> _seats = new();
    private bool _lobbyWaiting, _startAfterChange;
    /// The lobby joiner has sent its hello signal ("v" 3): its 10 hello waits for that, so the host knows it first.
    private volatile bool _lobbySignaled;
    private JsonObject? _status;
    private static readonly HashSet<string> Statuses = new() { "checking", "ready", "missing", "file", "bios", "old" };

    private readonly TaskCompletionSource<NetplayGame> _gameKnown = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object _lock = new();
    private readonly string _name;
    private readonly LobbyClient _lobby = new();
    private readonly NetSocket _socket = new();
    private readonly Peer?[] _peers = new Peer?[MaxPlayers];
    private readonly Thread _ticker;
    private volatile bool _closed;
    private int _token;
    private string? _hostLobbyId;
    private readonly List<string> _stunUrls = new();
    private readonly List<(string url, string user, string password)> _turnServers = new();
    private readonly TaskCompletionSource _addressesReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _helloSent;
    private TaskCompletionSource<NetplayGame?>? _again;
    private readonly List<HashSet<string>> _roomCan = new();
    private double _fps = 60;

    // Lockstep (under _lock).
    private int _generation, _delay, _frame, _nextLocal, _confirmed = -1;
    private int _activeMask = 1;
    private readonly int[,] _buttons = new int[MaxPlayers, Ring];
    private readonly short[,,] _axes = new short[MaxPlayers, Ring, 4];
    private readonly int[,] _frameOf = new int[MaxPlayers, Ring];
    private readonly int[] _maskOf = new int[Ring];
    private readonly int[] _current = new int[MaxPlayers];
    private readonly short[,] _currentAxes = new short[MaxPlayers, 4];
    private readonly string?[] _names = new string?[MaxPlayers];

    // Syncing: the host wants its state taken; a joiner has a state to load; fingerprints to compare.
    private bool _wantState, _syncing;
    private byte[]? _pendingState;
    private Dictionary<int, byte[]>? _chunks;
    private int _chunkCount, _stateLength;
    private readonly Dictionary<int, byte[]> _localChecks = new(), _hostChecks = new();
    private DateTime _lastResync = DateTime.MinValue;
    /// The joiner: a check has matched since the host's game was last asked for.
    private bool _matched;
    private readonly Patience _patience = new();
    /// A large console: the host has started a match, and no one else can join until it starts again.
    private bool _started;
    /// A large console: the start to make before the next frame (generation, saves, clock).
    private (int generation, IReadOnlyDictionary<string, byte[]> files, long clock)? _restartFor;
    /// The host: its own game has started again for this generation.
    private bool _selfReady;
    /// The joiner: the clock of the start whose chunks are arriving; null for a state's.
    private long? _startClock;

    /// How often a game that differs is sent again (as on the iPhone and Android). Some cores keep a few bytes in their
    /// states that loading doesn't put back, so every check differs though the games are the same, and each sending
    /// stops the game for a moment: when the last one didn't help, the next waits 20 s, then twice as long each time.
    private sealed class Patience
    {
        private TimeSpan _wait = TimeSpan.Zero;
        private DateTime _asked = DateTime.MinValue;

        public bool Allows(bool helped)
        {
            var now = DateTime.UtcNow;
            if (helped) _wait = TimeSpan.Zero;
            if (now - _asked < _wait) return false;
            _asked = now;
            _wait = _wait == TimeSpan.Zero ? TimeSpan.FromSeconds(20) : _wait * 2;
            return true;
        }
    }
    private DateTime? _stalledSince;
    private bool _stallNoticed;

    private sealed class Peer
    {
        public int Slot;
        public string LobbyId = "";
        public string Name = "Player";
        public List<IPEndPoint> Candidates = new();
        public IPEndPoint? Path;
        public bool Relay;
        public DateTime ProbingUntil;
        public DateTime LastHeard = DateTime.UtcNow;
        public double Rtt = -1;
        public DateTime LastPing;
        public bool Hello, Ready, InGame;
        // The lobby: a "v" 3 joiner, seated by its 10 hello, with its 23 status.
        public bool V3, Seated;
        // Its hello signal (with "v") has come through the lobby server; a 10 hello that came first waits for it.
        public bool Signaled;
        public string? PendingHello;
        public string Status = "checking", Device = "";
        public List<string> Builds = new();
        // The host: the frame this player last said its game differed at (0 after a restart).
        public int Differed;
        public readonly Patience Patience = new();
        // Reliable messages.
        public int SendSeq, ReceiveNext;
        public readonly SortedDictionary<int, (byte[] packet, DateTime sent)> Unacked = new();
        public readonly Queue<byte[]> Outbox = new();
        public readonly Dictionary<int, byte[]> Early = new();
        // Inputs. The host: the newest of their frames it holds (TheyHave) and of its sets they hold (WeHave).
        // A joiner: the newest of its own frames the host holds (TheyHave).
        public int TheyHave = -1, WeHave = -1;
    }

    private NetplaySession(bool host, string name)
    {
        IsHost = host;
        _name = string.IsNullOrWhiteSpace(name) ? Environment.MachineName : name.Trim();
        for (var p = 0; p < MaxPlayers; p++) for (var i = 0; i < Ring; i++) _frameOf[p, i] = -1;
        _socket.Received += OnPacket;
        _lobby.Message += OnLobby;
        _ticker = new Thread(Tick) { IsBackground = true, Name = "netplay" };
    }

    /// Hosts the game that's running: a new room, with this PC as Player 1.
    public static async Task<NetplaySession> HostAsync(NetplayGame game, string name)
    {
        var code = await LobbyClient.NewRoomAsync();
        var session = new NetplaySession(true, name) { Game = game, Code = code, LocalSlot = 0, _token = RandomNumberGenerator.GetInt32(int.MaxValue) };
        session._names[0] = session._name;
        try { await session._lobby.ConnectAsync(code, session._name); }
        catch (Exception) { session.Dispose(); throw; }
        session._ticker.Start();
        lock (session._lock) { session.Active = true; session.ResetInputs(0, 1); }
        return session;
    }

    /// Joins a friend's room; finishes with the host's game once the host has said what it is.
    public static async Task<(NetplaySession session, NetplayGame game)> JoinAsync(string code, string name)
    {
        var session = new NetplaySession(false, name) { Code = code.Trim().ToUpperInvariant() };
        try
        {
            await session._lobby.ConnectAsync(session.Code, session._name);
            session._ticker.Start();
            var known = await Task.WhenAny(session._gameKnown.Task, Task.Delay(TimeSpan.FromSeconds(20)));
            if (known != session._gameKnown.Task) throw new TimeoutException("No one answered in that room. Check the code with your friend.");
            return (session, await session._gameKnown.Task);
        }
        catch (Exception)
        {
            session.Dispose();
            throw;
        }
    }

    /// The joiner can't play the host's game (not in its library, another core): tells the host why, and stops.
    public async Task DeclineAsync(string why, string? code = null)
    {
        var no = new JsonObject { ["kind"] = "no", ["why"] = why };
        if (code != null) no["code"] = code;
        if (_hostLobbyId != null) await _lobby.SignalAsync(_hostLobbyId, no);
        Dispose();
    }

    /// The joiner has none of the host's build: says which builds it has, best first, and, when the host waits too
    /// ("v" 2), waits up to a minute for it to change emulator and welcome it again. Null when it didn't (RefusedWhy may
    /// say why); the session is then closed.
    public async Task<NetplayGame?> DeclineCoreAsync(string why, IReadOnlyList<string> can)
    {
        if (_hostLobbyId == null) { Dispose(); return null; }
        var again = HostWaits ? _again = new TaskCompletionSource<NetplayGame?>(TaskCreationOptions.RunContinuationsAsynchronously) : null;
        var builds = new JsonArray();
        foreach (var build in can) builds.Add(build);
        await _lobby.SignalAsync(_hostLobbyId, new JsonObject { ["kind"] = "no", ["why"] = why, ["code"] = "core", ["can"] = builds });
        if (again == null) { Dispose(); return null; }
        var answered = await Task.WhenAny(again.Task, Task.Delay(TimeSpan.FromSeconds(60)));
        _again = null;
        var game = answered == again.Task ? await again.Task : null;
        if (game == null) Dispose();
        return game;
    }

    /// The host: turns away a joiner that needs another emulator, with the reason shown on its device.
    public void RefuseCore(int slot, string why)
    {
        string? lobbyId;
        lock (_lock)
        {
            if (_peers[slot] is not { } peer || peer.Path != null) return;
            lobbyId = peer.LobbyId;
            Free(slot);
        }
        _ = _lobby.SignalAsync(lobbyId, new JsonObject { ["kind"] = "full", ["why"] = why });
    }

    /// The host has started the game again on another emulator: everyone waiting for it is welcomed again, in the same
    /// place, with a new token so that packets of the first welcome are dropped.
    public async Task ChangeCoreAsync(NetplayGame game)
    {
        List<Peer> waiting;
        lock (_lock)
        {
            Game = game;
            // Players connected in the lobby keep their token: their packets are still this room's.
            if (!_peers.Any(p => p?.Path != null)) _token = RandomNumberGenerator.GetInt32(int.MaxValue);
            waiting = _peers.OfType<Peer>().Where(p => p.Path == null).ToList();
            foreach (var old in waiting)
                _peers[old.Slot] = new Peer { Slot = old.Slot, LobbyId = old.LobbyId, Name = old.Name, V3 = old.V3, Status = old.Status, Device = old.Device, Builds = old.Builds };
            ResetInputs(0, 1);
        }
        foreach (var peer in waiting)
            await _lobby.SignalAsync(peer.LobbyId, new JsonObject
            {
                ["kind"] = "welcome", ["v"] = 3, ["slot"] = peer.Slot, ["token"] = _token, ["game"] = game.ToJson(), ["candidates"] = Candidates(), ["host"] = _name,
            });
        // Start was pressed and the game started again on the build everyone has: the match begins.
        bool start;
        lock (_lock) { start = _startAfterChange; _startAfterChange = false; }
        if (start) StartFromLobby();
    }

    /// The host: everyone seated in the lobby, itself first.
    public IReadOnlyList<LobbySeat> Seats
    {
        get
        {
            lock (_lock)
            {
                if (!IsHost) return _seats.ToList();
                var seats = new List<LobbySeat> { new(1, _name, "pc", "ready") };
                foreach (var peer in _peers)
                    if (peer is { Slot: > 0 } && (peer.Seated || peer.Hello || peer.InGame))
                        seats.Add(new(peer.Slot + 1, peer.Name, peer.Device, peer.InGame && !peer.V3 ? "ready" : peer.V3 ? peer.Status : "checking"));
                return seats;
            }
        }
    }

    /// The host: who is seated and not ready yet.
    public List<string> NotReady()
    {
        lock (_lock) return _peers.Where(p => p is { V3: true, Seated: true, InGame: false } && p.Status != "ready").Select(p => p!.Name).ToList();
    }

    /// The host: the build to start on. Its own if every ready player lists it, else the first of `mine` that all of them
    /// list; with none, who has nothing in common with it. Players already in the game play the room's build, so it
    /// can't change while anyone is.
    public (string? Build, List<string> Lacking) PickBuild(IReadOnlyList<string> mine)
    {
        lock (_lock)
        {
            var ready = _peers.Where(p => p is { V3: true, Seated: true, Status: "ready" } && !p.InGame).Select(p => p!).ToList();
            if (Game?.Build is { } own && ready.All(p => p.Builds.Contains(own, StringComparer.OrdinalIgnoreCase))) return (own, new());
            if (!_peers.Any(p => p is { InGame: true }))
                foreach (var build in mine)
                    if (ready.All(p => p.Builds.Contains(build, StringComparer.OrdinalIgnoreCase))) return (build, new());
            return (null, ready.Where(p => !p.Builds.Intersect(mine, StringComparer.OrdinalIgnoreCase).Any() || _peers.Any(q => q is { InGame: true }))
                .Select(p => p.Name).ToList());
        }
    }

    /// The host: Start (or Restart with everyone). Everyone seated and ready, with the room's build, joins: the lobby
    /// says the build, then the usual 12 begin or 20 start follow.
    public void StartFromLobby()
    {
        lock (_lock)
        {
            if (_closed || Game == null) return;
            _roomBuild = Game.Build ?? "";
            var joining = 0;
            foreach (var peer in _peers)
                if (peer is { V3: true, Seated: true, Hello: false, Status: "ready" } && (Game.Build == null || peer.Builds.Contains(Game.Build, StringComparer.OrdinalIgnoreCase)))
                {
                    peer.Hello = true;
                    joining++;
                }
            SendLobby();
            if (joining == 0 && !_peers.Any(p => p is { InGame: true })) return;
            Models.Log.Write($"netplay: starting from the lobby on {Game.Build} with {joining} joining");
            if (Large) _started = true;
            Resync();
        }
    }

    /// The host: Start needs another build. The game starts again on it, and Start goes on once it is back (ChangeCoreAsync).
    public void StartAfterChange() { lock (_lock) _startAfterChange = true; }

    /// The host: takes a player out of the lobby before they play.
    public void Remove(int slot)
    {
        string lobbyId;
        lock (_lock)
        {
            if (_peers[slot] is not { InGame: false } peer) return;
            lobbyId = peer.LobbyId;
            Goodbye(peer);
            Free(slot);
        }
        Models.Log.Write("netplay: removed a player from the lobby");
        _ = _lobby.SignalAsync(lobbyId, new JsonObject { ["kind"] = "full", ["why"] = "The host removed you from the room." });
    }

    /// The host: message 22 to everyone in the lobby. Under _lock.
    private void SendLobby()
    {
        var players = new JsonArray();
        foreach (var seat in Seats)
            players.Add(new JsonObject { ["seat"] = seat.Seat, ["name"] = seat.Name, ["device"] = seat.Device, ["status"] = seat.Status });
        var json = new JsonObject { ["players"] = players, ["build"] = _roomBuild is { Length: > 0 } build ? build : null };
        var bytes = Encoding.UTF8.GetBytes(json.ToJsonString());
        var message = new byte[1 + bytes.Length];
        message[0] = MsgLobby;
        bytes.CopyTo(message, 1);
        foreach (var peer in _peers) if (peer is { V3: true, Seated: true }) peer.Outbox.Enqueue(message);
        LobbyChanged?.Invoke();
    }

    /// The host: a small console's room that has started takes a ready player with its build straight into the game.
    private void LateJoin(Peer peer)
    {
        if (Large || _roomBuild == null || !peer.Seated || peer.Hello || peer.Status != "ready") return;
        if (Game?.Build is { } build && !peer.Builds.Contains(build, StringComparer.OrdinalIgnoreCase)) return;
        peer.Hello = true;
        Notice?.Invoke($"{peer.Name} joined. Sending the game…");
        Resync();
    }

    /// The joiner: waits in the host's lobby with its status (23), connecting now; the game opens when the host starts.
    public async Task ConnectLobbyAsync(string status, IReadOnlyList<string> builds, string? need = null)
    {
        var list = new JsonArray();
        foreach (var build in builds) list.Add(build);
        var json = new JsonObject { ["status"] = status, ["builds"] = list, ["device"] = "pc" };
        if (need != null) json["need"] = need;
        lock (_lock) { _status = json; _lobbyWaiting = true; }
        await GatherAsync();
        if (_hostLobbyId == null) return;
        await _lobby.SignalAsync(_hostLobbyId, new JsonObject { ["kind"] = "hello", ["v"] = 3, ["candidates"] = Candidates() });
        // A moment for the lobby server to pass it on before the direct path's hello.
        await Task.Delay(300);
        _lobbySignaled = true;
        lock (_lock) if (!_helloSent && _peers[0] is { Path: not null } host) SendHello(host);
    }

    /// The joiner, from the lobby: the game as the host started it (its build, and the shared mode's options with it).
    public void UseRoomGame(NetplayGame game) { lock (_lock) Game = game; }

    /// The joiner, from the lobby: its game is open now.
    public void GameOpened() { lock (_lock) { Active = true; _lobbyWaiting = false; } }

    /// The joiner has the game open: sends its addresses to the host and starts connecting.
    public async Task AcceptAsync()
    {
        if (Lobby) { GameOpened(); return; }
        await GatherAsync();
        if (_hostLobbyId == null) return;
        lock (_lock) { Active = true; _syncing = true; }
        await _lobby.SignalAsync(_hostLobbyId, new JsonObject { ["kind"] = "hello", ["candidates"] = Candidates() });
    }

    public int Players { get { lock (_lock) return 1 + _peers.Count(p => p is { InGame: true }); } }

    // MARK: Lobby

    private void OnLobby(JsonObject message)
    {
        switch (message["t"]?.ToString())
        {
            case "joined":
                if (message["iceServers"] is JsonArray servers)
                    foreach (var server in servers.OfType<JsonObject>())
                    {
                        var urls = server["urls"] is JsonArray many ? many.Select(u => u?.ToString() ?? "").ToList() : new List<string> { server["urls"]?.ToString() ?? "" };
                        foreach (var url in urls)
                        {
                            if (url.StartsWith("stun:", StringComparison.OrdinalIgnoreCase)) _stunUrls.Add(url);
                            else if (url.StartsWith("turn:", StringComparison.OrdinalIgnoreCase))
                                _turnServers.Add((url, server["username"]?.ToString() ?? "", server["credential"]?.ToString() ?? ""));
                        }
                    }
                if (!IsHost) _hostLobbyId = message["host"]?.ToString();
                _ = Task.Run(GatherCoreAsync);
                break;
            case "peer" when IsHost:
                _ = WelcomeAsync(message["id"]?.ToString() ?? "", message["name"]?.ToString() ?? "Player");
                break;
            case "left" when IsHost:
                lock (_lock)
                {
                    // Gone before answering: the place is free again. Once connected, the game's own packets decide.
                    var gone = message["id"]?.ToString();
                    for (var s = 1; s < MaxPlayers; s++)
                        if (_peers[s] is { Path: null, Candidates.Count: 0 } early && early.LobbyId == gone) Free(s);
                }
                break;
            case "left" when !IsHost:
                if (message["id"]?.ToString() == _hostLobbyId && _peers[0]?.Path == null) End("The host left");
                break;
            case "full":
                _gameKnown.TrySetException(new InvalidOperationException("That room is full"));
                break;
            case "signal":
                if (message["data"] is JsonObject data) OnSignal(message["from"]?.ToString() ?? "", data);
                break;
        }
    }

    private async Task WelcomeAsync(string lobbyId, string name)
    {
        Peer peer;
        lock (_lock)
        {
            // A large console's match that has begun: a lobby joiner waits for Restart with everyone, an older one is
            // turned away at its hello.
            var slot = Enumerable.Range(1, MaxPlayers - 1).FirstOrDefault(s => _peers[s] == null);
            if (slot == 0)
            {
                _ = _lobby.SignalAsync(lobbyId, new JsonObject { ["kind"] = "full" });
                return;
            }
            peer = new Peer { Slot = slot, LobbyId = lobbyId, Name = name };
            _peers[slot] = peer;
        }
        Notice?.Invoke($"{name} is joining…");
        await GatherAsync();
        await _lobby.SignalAsync(lobbyId, new JsonObject
        {
            ["kind"] = "welcome", ["v"] = 3, ["slot"] = peer.Slot, ["token"] = _token, ["game"] = Game!.ToJson(), ["candidates"] = Candidates(), ["host"] = _name,
        });
    }

    private void OnSignal(string from, JsonObject data)
    {
        List<IPAddress>? permit = null;
        switch (data["kind"]?.ToString())
        {
            case "welcome" when !IsHost && _again != null:
                // The host changed emulator: same place, new token, new game.
                if (from != _hostLobbyId || NetplayGame.From(data["game"]) is not { } changed) return;
                lock (_lock)
                {
                    _token = data["token"]?.GetValue<int>() ?? 0;
                    if (_peers[0] is { } first) { first.Candidates = ParseCandidates(data["candidates"]); first.ProbingUntil = DateTime.UtcNow.AddSeconds(25); }
                }
                permit = _peers[0]?.Candidates.Select(c => c.Address).ToList();
                Game = changed;
                _again?.TrySetResult(changed);
                break;
            case "welcome" when !IsHost:
                _hostLobbyId = from;
                HostWaits = (data["v"]?.GetValue<int>() ?? 1) >= 2;
                Lobby = (data["v"]?.GetValue<int>() ?? 1) >= 3;
                var host = new Peer { Slot = 0, LobbyId = from, Name = data["host"]?.ToString() ?? "Host" };
                host.Candidates = ParseCandidates(data["candidates"]);
                host.ProbingUntil = DateTime.UtcNow.AddSeconds(25);
                lock (_lock)
                {
                    LocalSlot = data["slot"]?.GetValue<int>() ?? 1;
                    _token = data["token"]?.GetValue<int>() ?? 0;
                    _peers[0] = host;
                    _names[0] = host.Name;
                    _names[LocalSlot] = _name;
                }
                permit = host.Candidates.Select(c => c.Address).ToList();
                if (NetplayGame.From(data["game"]) is { } game)
                {
                    if (data["link"] is JsonValue link && link.TryGetValue<int>(out var linked) && linked == 1) game = game with { Link = true };
                    Game = game;
                    _gameKnown.TrySetResult(game);
                }
                else _gameKnown.TrySetException(new InvalidOperationException("The host's game couldn't be read"));
                break;
            case "full" when !IsHost:
                RefusedWhy = data["why"]?.ToString();
                if (_lobbyWaiting) { End(RefusedWhy ?? "That room is full"); return; }
                _again?.TrySetResult(null);
                _gameKnown.TrySetException(new InvalidOperationException(RefusedWhy ?? "That room is full"));
                break;
            case "hello" when IsHost:
                lock (_lock)
                {
                    var peer = _peers.FirstOrDefault(p => p?.LobbyId == from);
                    if (peer == null) return;
                    peer.V3 = data["v"] is JsonValue v && v.TryGetValue<int>(out var version) && version >= 3;
                    if (!peer.V3 && _started)
                    {
                        // A large console's match can't take anyone in the old way: everyone started it together.
                        Free(peer.Slot);
                        _ = _lobby.SignalAsync(from, new JsonObject { ["kind"] = "full", ["why"] = "The match has begun. Ask the host to start again to join." });
                        return;
                    }
                    peer.Candidates = ParseCandidates(data["candidates"]);
                    peer.ProbingUntil = DateTime.UtcNow.AddSeconds(25);
                    permit = peer.Candidates.Select(c => c.Address).ToList();
                    peer.Signaled = true;
                    if (peer.PendingHello is { } name) { peer.PendingHello = null; Hello(peer, name); }
                }
                break;
            case "no" when IsHost && data["code"]?.ToString() == "core" && data["can"] is JsonArray can && Game?.Build != null:
            {
                // Another emulator might do: the seat is kept a minute while the player decides.
                Peer? asking;
                List<HashSet<string>> everyone;
                lock (_lock)
                {
                    asking = _peers.FirstOrDefault(p => p?.LobbyId == from);
                    if (asking == null) return;
                    _roomCan.Add(can.Select(b => b?.ToString()).Where(NetplayBuilds.Valid).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase));
                    everyone = _roomCan.ToList();
                }
                Models.Log.Write($"netplay: {asking.Name} needs another build ({Game.Build} here; theirs: {string.Join(", ", can.Select(b => b?.ToString()))})");
                var seat = asking;
                _ = Task.Delay(TimeSpan.FromSeconds(60)).ContinueWith(_ => { lock (_lock) if (_peers[seat.Slot] == seat) Free(seat.Slot); });
                CoreNeeded?.Invoke(asking.Name, asking.Slot, everyone);
                break;
            }
            case "no" when IsHost:
                lock (_lock)
                {
                    var peer = _peers.FirstOrDefault(p => p?.LobbyId == from);
                    if (peer == null) return;
                    Free(peer.Slot);
                    Notice?.Invoke($"{peer.Name} can't join: {data["why"]}");
                }
                break;
        }
        if (permit != null) _ = _socket.PermitAsync(permit.Where(IsPublic));
    }

    private Task GatherAsync() => Task.WhenAny(_addressesReady.Task, Task.Delay(TimeSpan.FromSeconds(8)));

    /// This PC's addresses: on its own networks, as the internet sees it (STUN), and its relay (TURN).
    private async Task GatherCoreAsync()
    {
        try
        {
            var work = new List<Task>();
            foreach (var url in _stunUrls.Take(2))
                work.Add(Task.Run(async () => { if (await NetSocket.ResolveAsync(url) is { } server) await _socket.MapAsync(server); }));
            foreach (var (url, user, password) in _turnServers)
            {
                if (await NetSocket.ResolveAsync(url) is not { } server) continue;
                work.Add(Task.Run(async () =>
                {
                    var relay = await _socket.AllocateAsync(server, user, password);
                    Models.Log.Write(relay != null ? "netplay: relay ready" : "netplay: the relay didn't answer");
                }));
                break;
            }
            await Task.WhenAny(Task.WhenAll(work), Task.Delay(TimeSpan.FromSeconds(6)));
        }
        catch (Exception error) { Models.Log.Write("netplay: " + error.Message); }
        finally { _addressesReady.TrySetResult(); }
    }

    private JsonArray Candidates()
    {
        var list = new JsonArray();
        foreach (var endpoint in _socket.LocalEndpoints()) list.Add(endpoint.ToString());
        if (_socket.Mapped is { } mapped) list.Add(mapped.ToString());
        if (_socket.Relayed is { } relayed) list.Add(relayed.ToString());
        return list;
    }

    private static List<IPEndPoint> ParseCandidates(JsonNode? node) =>
        node is JsonArray list ? list.Select(c => IPEndPoint.TryParse(c?.ToString() ?? "", out var e) ? e : null).OfType<IPEndPoint>().Distinct().ToList() : new();

    private static bool IsPublic(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address)) return false;
        var b = address.GetAddressBytes();
        return b[0] != 10 && !(b[0] == 172 && b[1] >= 16 && b[1] < 32) && !(b[0] == 192 && b[1] == 168) && !(b[0] == 169 && b[1] == 254)
            && !(b[0] == 100 && b[1] >= 64 && b[1] < 128);
    }

    // MARK: Packets

    private byte[] Packet(byte kind, int extra)
    {
        var packet = new byte[7 + extra];
        packet[0] = Mark;
        packet[1] = kind;
        packet[2] = (byte)LocalSlot;
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(3), _token);
        return packet;
    }

    private void SendTo(Peer peer, byte[] packet)
    {
        if (peer.Path is { } path) _socket.Send(path, peer.Relay, packet);
    }

    private void OnPacket(IPEndPoint from, bool relayed, byte[] data)
    {
        if (data.Length < 7 || data[0] != Mark || _closed) return;
        var kind = data[1];
        var slot = data[2];
        if (slot >= MaxPlayers) return;
        lock (_lock)
        {
            if (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(3)) != _token) return;
            var peer = IsHost ? _peers[slot] : _peers[0];
            if (peer == null || (IsHost && slot == 0) || (!IsHost && slot != 0)) return;
            peer.LastHeard = DateTime.UtcNow;
            // A direct path beats the relay; otherwise the first path that answers is kept.
            if (kind is KindProbe or KindProbeAck && (peer.Path == null || (peer.Relay && !relayed)))
            {
                var first = peer.Path == null;
                peer.Path = from;
                peer.Relay = relayed;
                Models.Log.Write($"netplay: {(first ? "connected to" : "found a direct path to")} {peer.Name} " + (relayed ? "through the relay" : "directly"));
            }
            var body = data.AsSpan(7);
            switch (kind)
            {
                case KindProbe:
                    _socket.Send(from, relayed, Packet(KindProbeAck, 0));
                    if (!IsHost && !_helloSent && (!Lobby || _lobbySignaled)) SendHello(peer);
                    break;
                case KindProbeAck:
                    if (!IsHost && !_helloSent && (!Lobby || _lobbySignaled)) SendHello(peer);
                    break;
                case KindPing when body.Length >= 8:
                    var pong = Packet(KindPong, 8);
                    body[..8].CopyTo(pong.AsSpan(7));
                    SendTo(peer, pong);
                    break;
                case KindPong when body.Length >= 8:
                    var rtt = (DateTime.UtcNow.Ticks - BinaryPrimitives.ReadInt64LittleEndian(body)) / (double)TimeSpan.TicksPerMillisecond;
                    if (rtt >= 0 && rtt < 5000) peer.Rtt = peer.Rtt < 0 ? rtt : peer.Rtt * 0.8 + rtt * 0.2;
                    break;
                case KindAck when body.Length >= 4:
                    peer.Unacked.Remove(BinaryPrimitives.ReadInt32LittleEndian(body));
                    break;
                case KindReliable when body.Length >= 4:
                    var seq = BinaryPrimitives.ReadInt32LittleEndian(body);
                    var ack = Packet(KindAck, 4);
                    BinaryPrimitives.WriteInt32LittleEndian(ack.AsSpan(7), seq);
                    SendTo(peer, ack);
                    if (seq < peer.ReceiveNext || seq > peer.ReceiveNext + 4096) break;
                    peer.Early[seq] = body[4..].ToArray();
                    while (peer.Early.Remove(peer.ReceiveNext, out var next))
                    {
                        peer.ReceiveNext++;
                        OnReliable(peer, next);
                        if (_closed) return;
                    }
                    break;
                case KindInputs:
                    OnInputs(peer, body);
                    break;
            }
        }
    }

    private void SendHello(Peer host)
    {
        _helloSent = true;
        var name = Encoding.UTF8.GetBytes(_name);
        var message = new byte[1 + name.Length];
        message[0] = MsgHello;
        name.CopyTo(message, 1);
        host.Outbox.Enqueue(message);
        if (Lobby && _status != null)
        {
            var status = Encoding.UTF8.GetBytes(_status.ToJsonString());
            var statusMessage = new byte[1 + status.Length];
            statusMessage[0] = MsgStatus;
            status.CopyTo(statusMessage, 1);
            host.Outbox.Enqueue(statusMessage);
            return;
        }
        Notice?.Invoke($"Connected to {host.Name}" + (host.Relay ? " through the relay" : "") + ". Receiving the game…");
    }

    private void OnReliable(Peer peer, byte[] message)
    {
        if (message.Length == 0) return;
        var body = message.AsSpan(1);
        switch (message[0])
        {
            case MsgHello when IsHost:
                // Over the direct path it can come before the hello signal that says whether it has the lobby.
                var helloName = Encoding.UTF8.GetString(body);
                if (peer.Signaled) Hello(peer, helloName); else peer.PendingHello = helloName;
                break;
            case MsgStatus when IsHost:
                try
                {
                    if (JsonNode.Parse(Encoding.UTF8.GetString(body)) is not JsonObject status) break;
                    var said = status["status"]?.ToString() ?? "";
                    peer.Status = Statuses.Contains(said) ? said : "checking";
                    peer.Device = status["device"]?.ToString() is "iphone" or "android" or "pc" ? status["device"]!.ToString() : "";
                    peer.Builds = status["builds"] is JsonArray builds ? builds.Select(b => b?.ToString()).Where(NetplayBuilds.Valid).OfType<string>().Take(16).ToList() : new();
                }
                catch (Exception) { break; }
                Models.Log.Write($"netplay: {peer.Name} ({peer.Device}) is {peer.Status}; builds: {string.Join(", ", peer.Builds)}");
                if (!peer.V3 || !peer.Seated) break;
                LateJoin(peer);
                SendLobby();
                break;
            case MsgLobby when !IsHost:
                try
                {
                    if (JsonNode.Parse(Encoding.UTF8.GetString(body)) is not JsonObject lobby) break;
                    _seats = lobby["players"] is JsonArray players
                        ? players.OfType<JsonObject>().Select(p => new LobbySeat(p["seat"] is JsonValue seat && seat.TryGetValue<int>(out var at) ? at : 0,
                            p["name"]?.ToString() ?? "Player", p["device"]?.ToString() ?? "", p["status"]?.ToString() ?? "checking")).Take(MaxPlayers).ToList()
                        : new();
                    _roomBuild = lobby["build"]?.ToString() is { } build && NetplayBuilds.Valid(build) ? build : null;
                }
                catch (Exception) { break; }
                LobbyChanged?.Invoke();
                break;
            case MsgBegin or MsgStart when !IsHost && body.Length >= (message[0] == MsgStart ? 20 : 12):
                _generation = BinaryPrimitives.ReadInt32LittleEndian(body);
                _stateLength = BinaryPrimitives.ReadInt32LittleEndian(body[4..]);
                _chunkCount = BinaryPrimitives.ReadInt32LittleEndian(body[8..]);
                _startClock = message[0] == MsgStart ? BinaryPrimitives.ReadInt64LittleEndian(body[12..]) : null;
                if (_startClock != null)
                {
                    if (_stateLength is < 0 or > MaxPackage || _chunkCount < 0 || _chunkCount > MaxPackage / ChunkSize + 1024 || (_chunkCount == 0) != (_stateLength == 0))
                    {
                        End("The host's game can't be read");
                        return;
                    }
                    Models.Log.Write($"netplay: the host is starting the match: generation {_generation}, {_stateLength / 1024} KB of saves in {_chunkCount} pieces, clock {_startClock}");
                    if (_chunkCount == 0)
                    {
                        // An empty package: no saves to start from.
                        _chunks = null;
                        _pendingState = null;
                        _syncing = true;
                        Active = true;
                        StartLarge(new Dictionary<string, byte[]>(), _startClock.Value);
                        break;
                    }
                }
                _chunks = new Dictionary<int, byte[]>();
                _pendingState = null;
                _syncing = true;
                Active = true;
                // Waiting in the lobby: the host started, and its state is on the way while the game opens.
                if (_startClock == null && _lobbyWaiting) { _lobbyWaiting = false; Opening?.Invoke(null); }
                break;
            case MsgChunk when !IsHost && body.Length >= 8 && _chunks != null:
                if (BinaryPrimitives.ReadInt32LittleEndian(body) != _generation) break;
                _chunks[BinaryPrimitives.ReadInt32LittleEndian(body[4..])] = body[8..].ToArray();
                if (_chunks.Count == _chunkCount && Enumerable.Range(0, _chunkCount).All(_chunks.ContainsKey))
                {
                    var packed = Enumerable.Range(0, _chunkCount).SelectMany(i => _chunks[i]).ToArray();
                    _chunks = null;
                    if (_startClock is long clock)
                    {
                        // A large console's start: the host's saves, then the game starts again from cold.
                        var files = Unzip(packed, _stateLength) is { } whole ? UnpackSaves(whole) : null;
                        if (files == null) { End("The host's saves can't be read"); return; }
                        StartLarge(files, clock);
                        break;
                    }
                    using var stream = new MemoryStream(packed);
                    using var unzip = new ZLibStream(stream, CompressionMode.Decompress);
                    var state = new MemoryStream(_stateLength);
                    unzip.CopyTo(state);
                    _pendingState = state.ToArray();
                }
                break;
            case MsgReady when IsHost && body.Length >= 4:
                if (BinaryPrimitives.ReadInt32LittleEndian(body) == _generation) { peer.Ready = true; MaybeGo(); }
                break;
            case MsgGo when !IsHost && body.Length >= 6:
                if (BinaryPrimitives.ReadInt32LittleEndian(body) != _generation) break;
                var delay = body[4];
                var mask = body[5];
                var at = 6;
                for (var s = 0; s < MaxPlayers; s++)
                {
                    if ((mask & (1 << s)) == 0 || at >= body.Length) continue;
                    var length = Math.Min((int)body[at++], body.Length - at);
                    _names[s] = Encoding.UTF8.GetString(body.Slice(at, length));
                    at += length;
                }
                ResetInputs(delay, mask);
                _syncing = false;
                Notice?.Invoke("Playing with " + string.Join(", ", Others()) + $" · you're Player {LocalSlot + 1}");
                break;
            case MsgCheck or MsgMemory when !IsHost && body.Length >= 16 && (message[0] == MsgMemory) == ChecksMemory:
                if (BinaryPrimitives.ReadInt32LittleEndian(body) != _generation) break;
                var frame = BinaryPrimitives.ReadInt32LittleEndian(body[4..]);
                _hostChecks[frame] = body[8..16].ToArray();
                Compare(frame);
                break;
            case MsgResync when IsHost && !_syncing:
                // Differing at one check after the other, from the first: sending the game didn't help.
                var helped = _frame - peer.Differed > CheckEvery * 3 / 2;
                peer.Differed = _frame;
                if (DateTime.UtcNow - _lastResync > TimeSpan.FromSeconds(3) && peer.Patience.Allows(helped))
                {
                    Models.Log.Write($"netplay: {peer.Name}'s game drifted; sending it again");
                    Resync();
                }
                break;
            case MsgLeave:
                Drop(peer, $"{peer.Name} left");
                break;
        }
    }

    /// The host: a player's 10 hello. A lobby joiner takes its seat and plays once the host starts (or at once, in a small
    /// console's room that has started, when it is ready with the room's build); an older one starts playing now.
    private void Hello(Peer peer, string name)
    {
        peer.Name = name;
        _names[peer.Slot] = peer.Name;
        if (peer.V3)
        {
            if (peer.Seated) return;
            peer.Seated = true;
            Notice?.Invoke($"{peer.Name} is in the room");
            LateJoin(peer);
            SendLobby();
            return;
        }
        peer.Hello = true;
        if (Large)
        {
            Notice?.Invoke($"{peer.Name} joined. Starting the match…");
            _started = true;
        }
        else Notice?.Invoke($"{peer.Name} joined. Sending the game…");
        Resync();
    }

    // MARK: Large consoles (message 20)

    /// The host: the save package and the clock for everyone (message 20 and its chunks as 13); this PC starts again too.
    private void StartMatch(INetplayGame game, int taken)
    {
        var files = game.SavePackage();
        byte[]? whole;
        try { whole = PackSaves(files); } catch (Exception) { whole = null; }
        var clock = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        lock (_lock)
        {
            if (_closed || taken != _generation) return;
            if (whole == null || whole.Length > MaxPackage)
            {
                foreach (var peer in _peers.ToList()) if (peer != null) { Goodbye(peer); _peers[peer.Slot] = null; }
                _started = false;
                ResetInputs(0, 1);
                _syncing = false;
                Notice?.Invoke("This game's saves are too large to start a match with");
                return;
            }
            var packed = Zip(whole);
            var count = whole.Length == 0 ? 0 : (packed.Length + ChunkSize - 1) / ChunkSize;
            var start = new byte[21];
            start[0] = MsgStart;
            BinaryPrimitives.WriteInt32LittleEndian(start.AsSpan(1), _generation);
            BinaryPrimitives.WriteInt32LittleEndian(start.AsSpan(5), whole.Length);
            BinaryPrimitives.WriteInt32LittleEndian(start.AsSpan(9), count);
            BinaryPrimitives.WriteInt64LittleEndian(start.AsSpan(13), clock);
            foreach (var peer in _peers)
            {
                if (peer is not { InGame: true }) continue;
                peer.Outbox.Enqueue(start);
                for (var i = 0; i < count; i++) peer.Outbox.Enqueue(ChunkMessage(packed, i));
            }
            Models.Log.Write($"netplay: starting the match (generation {_generation}): {files.Count} saves, {whole.Length / 1024} KB, clock {clock}");
            _restartFor = (taken, files, clock);
        }
    }

    /// The joiner has a large console's match package: the game in the window starts again from it, or, waiting in the
    /// lobby, the game opens with it. Under _lock.
    private void StartLarge(IReadOnlyDictionary<string, byte[]> files, long clock)
    {
        if (!_lobbyWaiting) { _restartFor = (_generation, files, clock); return; }
        _lobbyWaiting = false;
        var at = _generation;
        Opening?.Invoke((files, clock, () => Restarted(at)));
    }

    /// The game has started again for that generation: the host counts itself ready, a joiner tells the host.
    private void Restarted(int at)
    {
        lock (_lock)
        {
            if (_closed || at != _generation) return;
            Models.Log.Write($"netplay: started again for the match, ready (generation {at})");
            if (IsHost) { _selfReady = true; MaybeGo(); return; }
            var ready = new byte[5];
            ready[0] = MsgReady;
            BinaryPrimitives.WriteInt32LittleEndian(ready.AsSpan(1), at);
            _peers[0]?.Outbox.Enqueue(ready);
        }
    }

    private byte[] ChunkMessage(byte[] packed, int i)
    {
        var length = Math.Max(0, Math.Min(ChunkSize, packed.Length - i * ChunkSize));
        var chunk = new byte[9 + length];
        chunk[0] = MsgChunk;
        BinaryPrimitives.WriteInt32LittleEndian(chunk.AsSpan(1), _generation);
        BinaryPrimitives.WriteInt32LittleEndian(chunk.AsSpan(5), i);
        Array.Copy(packed, i * ChunkSize, chunk, 9, length);
        return chunk;
    }

    /// One zlib stream, header included.
    public static byte[] Zip(byte[] data)
    {
        using var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true)) zip.Write(data);
        return packed.ToArray();
    }

    /// The bytes a zlib stream holds, or null when they aren't exactly `length` long (or it isn't one).
    public static byte[]? Unzip(byte[] data, int length)
    {
        if (length < 0) return null;
        try
        {
            using var unzip = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
            var whole = new byte[length];
            var at = 0;
            while (at < length)
            {
                var read = unzip.Read(whole, at, length - at);
                if (read <= 0) return null;
                at += read;
            }
            return unzip.Read(new byte[1], 0, 1) == 0 ? whole : null;
        }
        catch (InvalidDataException) { return null; }
    }

    /// A large console's save package: for each file, a name length (byte), the name (UTF-8), its size (uint32,
    /// little-endian), its bytes.
    public static byte[] PackSaves(IReadOnlyDictionary<string, byte[]> files)
    {
        using var output = new MemoryStream();
        Span<byte> size = stackalloc byte[4];
        foreach (var (name, data) in files)
        {
            var label = Encoding.UTF8.GetBytes(name);
            if (label.Length is < 1 or > 255) throw new ArgumentException("A save's name must be 1 to 255 bytes");
            output.WriteByte((byte)label.Length);
            output.Write(label);
            BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)data.Length);
            output.Write(size);
            output.Write(data);
        }
        return output.ToArray();
    }

    /// The files of a save package, or null when it isn't one: a name with a slash, a backslash or "..", cut short, or
    /// more than 16 MB.
    public static Dictionary<string, byte[]>? UnpackSaves(byte[] data)
    {
        if (data.Length > MaxPackage) return null;
        var files = new Dictionary<string, byte[]>();
        var at = 0;
        while (at < data.Length)
        {
            int length = data[at++];
            if (length == 0 || data.Length - at < length + 4) return null;
            var name = Encoding.UTF8.GetString(data, at, length);
            at += length;
            if (name.Contains('/') || name.Contains('\\') || name.Contains("..")) return null;
            var size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
            at += 4;
            if (size > (uint)(data.Length - at)) return null;
            files[name] = data.AsSpan(at, (int)size).ToArray();
            at += (int)size;
        }
        return files;
    }

    private IEnumerable<string> Others() =>
        Enumerable.Range(0, MaxPlayers).Where(s => (_activeMask & (1 << s)) != 0 && s != LocalSlot).Select(s => _names[s] ?? "Player");

    // MARK: Lockstep

    /// Starts again from frame 0 with everyone's first `delay` frames empty.
    private void ResetInputs(int delay, int mask)
    {
        _delay = delay;
        _activeMask = mask;
        _frame = 0;
        for (var p = 0; p < MaxPlayers; p++) for (var i = 0; i < Ring; i++) _frameOf[p, i] = -1;
        for (var f = 0; f < delay; f++)
        {
            _maskOf[f % Ring] = mask;
            for (var p = 0; p < MaxPlayers; p++)
            {
                if ((mask & (1 << p)) == 0) continue;
                _frameOf[p, f % Ring] = f;
                _buttons[p, f % Ring] = 0;
                for (var a = 0; a < 4; a++) _axes[p, f % Ring, a] = 0;
            }
        }
        _confirmed = delay - 1;
        _nextLocal = delay;
        foreach (var peer in _peers) if (peer != null) { peer.TheyHave = delay - 1; peer.WeHave = delay - 1; peer.Differed = 0; }
        _localChecks.Clear();
        _hostChecks.Clear();
        _memoryHash.GetHashAndReset();
        _memoryFrame = -1;
        // A long send isn't counted against the players once the game goes on.
        _stalledSince = null;
        _stallNoticed = false;
    }

    /// The host: everyone's game is sent again (someone joined, left, or a game drifted). Its game waits until all
    /// have it.
    private void Resync()
    {
        _lastResync = DateTime.UtcNow;
        _generation++;
        _syncing = true;
        _wantState = true;
        _selfReady = false;
        foreach (var peer in _peers) if (peer is { Hello: true }) { peer.Ready = false; peer.InGame = true; }
    }

    private void SendState(byte[] state)
    {
        using var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true)) zip.Write(state);
        var bytes = packed.ToArray();
        var count = Math.Max(1, (bytes.Length + ChunkSize - 1) / ChunkSize);
        foreach (var peer in _peers)
        {
            if (peer is not { InGame: true }) continue;
            var begin = new byte[13];
            begin[0] = MsgBegin;
            BinaryPrimitives.WriteInt32LittleEndian(begin.AsSpan(1), _generation);
            BinaryPrimitives.WriteInt32LittleEndian(begin.AsSpan(5), state.Length);
            BinaryPrimitives.WriteInt32LittleEndian(begin.AsSpan(9), count);
            peer.Outbox.Enqueue(begin);
            for (var i = 0; i < count; i++)
            {
                var length = Math.Max(0, Math.Min(ChunkSize, bytes.Length - i * ChunkSize));
                var chunk = new byte[9 + length];
                chunk[0] = MsgChunk;
                BinaryPrimitives.WriteInt32LittleEndian(chunk.AsSpan(1), _generation);
                BinaryPrimitives.WriteInt32LittleEndian(chunk.AsSpan(5), i);
                Array.Copy(bytes, i * ChunkSize, chunk, 9, length);
                peer.Outbox.Enqueue(chunk);
            }
        }
        Models.Log.Write($"netplay: sending the game ({state.Length / 1024} KB, {bytes.Length / 1024} KB packed)");
        MaybeGo();
    }

    private void MaybeGo()
    {
        if (!IsHost || _wantState || !_syncing || _peers.Any(p => p is { InGame: true, Ready: false }) || (Large && !_selfReady)) return;
        var mask = 1;
        foreach (var peer in _peers) if (peer is { InGame: true }) mask |= 1 << peer.Slot;
        var frameMs = 1000 / Math.Max(1, _fps);
        var worst = _peers.Where(p => p is { InGame: true }).Select(p => p!.Rtt < 0 ? 60 : p.Rtt).DefaultIfEmpty(0).Max();
        var delay = mask == 1 ? 0 : Math.Clamp((int)Math.Ceiling(worst / 2 / frameMs) + 2, 2, 8);
        if (mask != 1 && int.TryParse(Environment.GetEnvironmentVariable("KESTREL_NETPLAY_DELAY"), out var forced)) delay = Math.Clamp(forced, 1, 30);
        var names = new List<byte>();
        for (var s = 0; s < MaxPlayers; s++)
        {
            if ((mask & (1 << s)) == 0) continue;
            var name = Encoding.UTF8.GetBytes(_names[s] ?? "Player").Take(60).ToArray();
            names.Add((byte)name.Length);
            names.AddRange(name);
        }
        foreach (var peer in _peers)
        {
            if (peer is not { InGame: true }) continue;
            var go = new byte[7 + names.Count];
            go[0] = MsgGo;
            BinaryPrimitives.WriteInt32LittleEndian(go.AsSpan(1), _generation);
            go[5] = (byte)delay;
            go[6] = (byte)mask;
            names.CopyTo(go, 7);
            peer.Outbox.Enqueue(go);
        }
        ResetInputs(delay, mask);
        _syncing = false;
        if (mask != 1) Notice?.Invoke("Playing with " + string.Join(", ", Others()) + (delay > 3 ? $" · {delay} frames of input delay" : ""));
    }

    /// Called by the emulator thread before each frame. Takes or loads the game's state when netplay asks, sends this
    /// PC's buttons, and says whether every player's buttons for the next frame are here.
    public bool BeforeFrame(INetplayGame game)
    {
        bool take;
        byte[]? load;
        int loading;
        bool large;
        lock (_lock)
        {
            if (_closed || !Active) return true;
            _fps = game.Fps;
            take = IsHost && _wantState;
            _wantState = false;
            large = Large;
            load = _pendingState;
            loading = _generation;
            _pendingState = null;
            // Taking or loading a state can run the game a frame (mupen64plus_next saves and loads at its next
            // interrupt and returns at the next picture, reading the buttons on the way): no buttons for that frame,
            // the same on both sides, instead of whatever each PC last had.
            if ((take && !large) || load != null) ClearCurrent();
        }
        // A large console's match: the host's saves instead of its state.
        if (take && large) { StartMatch(game, loading); take = false; }
        // The host's state, taken on the emulator thread.
        if (take)
        {
            var state = game.Serialize();
            // The host loads the very state it sends: a core keeps a little out of its states (sound timing), so a
            // game that only sent its state would start from a slightly different one than its friends'.
            if (state != null) game.Unserialize(state);
            lock (_lock)
            {
                if (state != null) SendState(state);
                else
                {
                    Notice?.Invoke("This game can't be played online: it has no save states");
                    foreach (var peer in _peers.ToList()) if (peer != null) Drop(peer, "");
                    _syncing = false;
                }
            }
        }
        if (load != null)
        {
            // A state from another kind of device whose core lays its state out differently (raw structs, other type
            // sizes) can load as nonsense: on the cores played between devices, a state of another size isn't loaded.
            var loaded = !(Game != null && NetplayBuilds.Shared(Game.Core) && game.Serialize() is { } own && own.Length != load.Length)
                && game.Unserialize(load);
            lock (_lock)
            {
                if (!loaded) { End("The host's game didn't load on this PC"); return true; }
                var ready = new byte[5];
                ready[0] = MsgReady;
                // The one that was loaded: a newer one may have begun to arrive meanwhile.
                BinaryPrimitives.WriteInt32LittleEndian(ready.AsSpan(1), loading);
                _peers[0]?.Outbox.Enqueue(ready);
            }
        }
        (int generation, IReadOnlyDictionary<string, byte[]> files, long clock)? starting;
        lock (_lock) { starting = _restartFor; _restartFor = null; }
        if (starting is { } start)
        {
            Models.Log.Write($"netplay: starting the game again for the match (generation {start.generation}): {start.files.Count} saves, clock {start.clock}");
            var at = start.generation;
            if (!game.Restart(start.files, start.clock, () => Restarted(at)))
            {
                End("This game can't be started again for a match");
                return true;
            }
        }
        byte[]? state2 = null;
        var checkAt = -1;
        lock (_lock)
        {
            if (!Active) return true;
            if (_syncing) return Stalled();
            if (ChecksMemory)
            {
                // Message 21: piece f mod 120 of the memory, just before frame f runs, once per frame.
                if (_activeMask != 1 && _memoryFrame != _frame) checkAt = _frame;
            }
            else if (_frame > 0 && _frame % CheckFrames == 0 && _activeMask != 1 && !_localChecks.ContainsKey(_frame)) checkAt = _frame;
        }
        if (checkAt >= 0 && ChecksMemory)
        {
            var piece = game.MemoryPieceHash(checkAt % MemoryPieces, MemoryPieces);
            lock (_lock)
            {
                if (!Active) return true;
                if (_syncing) return Stalled();
                if (checkAt == _frame && _memoryFrame != _frame)
                {
                    _memoryFrame = _frame;
                    _memoryHash.AppendData(piece);
                    if (_frame % MemoryPieces == MemoryPieces - 1)
                    {
                        var hash = _memoryHash.GetHashAndReset()[..8];
                        _localChecks[_frame + 1] = hash;
                        if (IsHost) SendCheck(_frame + 1, hash, MsgMemory); else Compare(_frame + 1);
                    }
                }
            }
            checkAt = -1;
        }
        // A fingerprint of the game every few seconds, to find drift.
        if (checkAt >= 0) state2 = game.CheckState();
        lock (_lock)
        {
            if (!Active) return true;
            if (_syncing) return Stalled();
            if (checkAt == _frame && state2 != null)
            {
                var hash = SHA1.HashData(state2)[..8];
                if (Environment.GetEnvironmentVariable("KESTREL_NETPLAY_DUMP") is { Length: > 0 } dump)
                    File.WriteAllBytes(Path.Combine(dump, $"{(IsHost ? "host" : "join")}-{_generation}-{_frame}.state"), state2);
                _localChecks[_frame] = hash;
                if (IsHost) SendCheck(_frame, hash); else Compare(_frame);
            }
            // This PC's buttons for `delay` frames from now (once per frame).
            if (_nextLocal <= _frame + _delay)
            {
                var (buttons, lx, ly, rx, ry) = game.LocalInput();
                while (_nextLocal <= _frame + _delay)
                {
                    var i = _nextLocal % Ring;
                    _frameOf[LocalSlot, i] = _nextLocal;
                    _buttons[LocalSlot, i] = buttons;
                    _axes[LocalSlot, i, 0] = lx; _axes[LocalSlot, i, 1] = ly; _axes[LocalSlot, i, 2] = rx; _axes[LocalSlot, i, 3] = ry;
                    _nextLocal++;
                }
                if (IsHost) Confirm();
                SendInputs();
            }
            if (_frame > _confirmed) return Stalled();
            var at = _frame % Ring;
            var mask = _maskOf[at];
            for (var p = 0; p < MaxPlayers; p++)
            {
                var present = (mask & (1 << p)) != 0 && _frameOf[p, at] == _frame;
                _current[p] = present ? _buttons[p, at] : 0;
                for (var a = 0; a < 4; a++) _currentAxes[p, a] = present ? _axes[p, at, a] : (short)0;
            }
            if (_stalledSince != null) { _stalledSince = null; _stallNoticed = false; }
            return true;
        }
    }

    private bool Stalled()
    {
        _stalledSince ??= DateTime.UtcNow;
        if (!_stallNoticed && DateTime.UtcNow - _stalledSince.Value > TimeSpan.FromSeconds(1.5))
        {
            _stallNoticed = true;
            Notice?.Invoke(_syncing ? (IsHost ? "Sending the game…" : "Receiving the game…") : "Waiting for " + string.Join(", ", Waiting().Select(p => p.Name)) + "…");
        }
        return false;
    }

    private List<Peer> Waiting()
    {
        if (!IsHost) return _peers[0] is { } host ? new List<Peer> { host } : new List<Peer>();
        var next = _confirmed + 1;
        return _peers.Where(p => p is { InGame: true } && _frameOf[p.Slot, next % Ring] != next).Select(p => p!).ToList();
    }

    /// After a frame ran.
    public void AfterFrame()
    {
        lock (_lock) if (Active && !_syncing) _frame++;
    }

    /// The host: frames with every player's buttons are final, and go to the others.
    private void Confirm()
    {
        while (true)
        {
            var next = _confirmed + 1;
            var i = next % Ring;
            for (var s = 0; s < MaxPlayers; s++)
                if ((_activeMask & (1 << s)) != 0 && _frameOf[s, i] != next) return;
            _maskOf[i] = _activeMask;
            _confirmed = next;
        }
    }

    /// Up to 24 frames each packet, from the first the other side doesn't have yet (sent every frame and on a timer,
    /// so a lost packet costs nothing).
    private void SendInputs()
    {
        foreach (var peer in _peers)
        {
            if (peer?.Path == null || (IsHost && !peer.InGame)) continue;
            var to = IsHost ? _confirmed : _nextLocal - 1;
            var from = Math.Max((IsHost ? peer.WeHave : peer.TheyHave) + 1, to - 23);
            // Nothing new: the newest frame again, so the other side still hears what this one has.
            if (to < from) from = to;
            if (to < 0) continue;
            var packet = Packet(KindInputs, 9 + (to - from + 1) * (1 + MaxPlayers * 12));
            var span = packet.AsSpan(7);
            span[0] = (byte)_generation;
            BinaryPrimitives.WriteInt32LittleEndian(span[1..], IsHost ? peer.TheyHave : _confirmed);
            BinaryPrimitives.WriteInt32LittleEndian(span[5..], from);
            var at = 9;
            for (var f = from; f <= to; f++)
            {
                var i = f % Ring;
                var mask = IsHost ? _maskOf[i] : 1 << LocalSlot;
                span[at++] = (byte)mask;
                for (var s = 0; s < MaxPlayers; s++)
                {
                    if ((mask & (1 << s)) == 0) continue;
                    BinaryPrimitives.WriteInt32LittleEndian(span[at..], _frameOf[s, i] == f ? _buttons[s, i] : 0);
                    for (var a = 0; a < 4; a++) BinaryPrimitives.WriteInt16LittleEndian(span[(at + 4 + a * 2)..], _axes[s, i, a]);
                    at += 12;
                }
            }
            SendTo(peer, packet.AsSpan(0, 7 + at).ToArray());
        }
    }

    private void OnInputs(Peer peer, ReadOnlySpan<byte> body)
    {
        if (body.Length < 9 || body[0] != (byte)_generation || _syncing || !Active) return;
        var theirAck = BinaryPrimitives.ReadInt32LittleEndian(body[1..]);
        if (IsHost) peer.WeHave = Math.Max(peer.WeHave, theirAck); else peer.TheyHave = Math.Max(peer.TheyHave, theirAck);
        var frame = BinaryPrimitives.ReadInt32LittleEndian(body[5..]);
        var at = 9;
        while (at < body.Length)
        {
            var mask = body[at++];
            var i = ((frame % Ring) + Ring) % Ring;
            var fresh = IsHost ? frame == peer.TheyHave + 1 && frame <= _confirmed + Ring / 2 : frame == _confirmed + 1;
            for (var s = 0; s < MaxPlayers; s++)
            {
                if ((mask & (1 << s)) == 0) continue;
                if (at + 12 > body.Length) return;
                // The host takes only that player's own buttons; a joiner takes the host's whole frame.
                if (fresh && (!IsHost || s == peer.Slot))
                {
                    _frameOf[s, i] = frame;
                    _buttons[s, i] = BinaryPrimitives.ReadInt32LittleEndian(body[at..]);
                    for (var a = 0; a < 4; a++) _axes[s, i, a] = BinaryPrimitives.ReadInt16LittleEndian(body[(at + 4 + a * 2)..]);
                }
                at += 12;
            }
            if (fresh)
            {
                if (IsHost) peer.TheyHave = frame;
                else { _maskOf[i] = mask; _confirmed = frame; }
            }
            frame++;
        }
        if (IsHost) Confirm();
    }

    private const int MemoryPieces = 120;

    private void SendCheck(int frame, byte[] hash, byte type = MsgCheck)
    {
        var message = new byte[17];
        message[0] = type;
        BinaryPrimitives.WriteInt32LittleEndian(message.AsSpan(1), _generation);
        BinaryPrimitives.WriteInt32LittleEndian(message.AsSpan(5), frame);
        hash.CopyTo(message, 9);
        foreach (var peer in _peers) if (peer is { InGame: true }) peer.Outbox.Enqueue(message);
    }

    private void Compare(int frame)
    {
        if (!_localChecks.TryGetValue(frame, out var mine) || !_hostChecks.TryGetValue(frame, out var theirs)) return;
        _localChecks.Remove(frame);
        _hostChecks.Remove(frame);
        if (mine.AsSpan().SequenceEqual(theirs)) { _matched = true; if (frame % (CheckEvery * 4) == 0) Models.Log.Write($"netplay: in step at frame {frame}"); return; }
        Models.Log.Write($"netplay: the games differ at frame {frame} (generation {_generation})");
        // A large console's game is never sent again: the match is over.
        if (Large) { End("The two games no longer match. You're playing on alone."); return; }
        if (_peers[0] is not { } host || !_patience.Allows(_matched)) return;
        _matched = false;
        Models.Log.Write($"netplay: this PC's game drifted at frame {frame}; asking the host to send it again");
        host.Outbox.Enqueue(new[] { MsgResync });
    }

    /// No buttons or sticks for the frame a state is taken or loaded in (the same on every device).
    private void ClearCurrent()
    {
        Array.Clear(_current);
        Array.Clear(_currentAxes);
    }

    /// The buttons and sticks the game sees on `port` this frame.
    public int Buttons(int port) => port is >= 0 and < MaxPlayers ? _current[port] : 0;
    public short Axis(int port, int index, int axis) =>
        port is >= 0 and < MaxPlayers && index is 0 or 1 && axis is 0 or 1 ? _currentAxes[port, index * 2 + axis] : (short)0;

    // MARK: The netplay thread: connecting, resends, pings, timeouts

    private void Tick()
    {
        var lastInputs = DateTime.UtcNow;
        var lastProbe = DateTime.MinValue;
        while (!_closed)
        {
            Thread.Sleep(15);
            lock (_lock)
            {
                if (_closed) return;
                var now = DateTime.UtcNow;
                var probeNow = now - lastProbe > TimeSpan.FromMilliseconds(100);
                if (probeNow) lastProbe = now;
                foreach (var peer in _peers.ToList())
                {
                    if (peer == null || _closed) continue;
                    // Connecting: knock on every address it has, directly and through this PC's relay.
                    if (peer.Candidates.Count > 0 && now < peer.ProbingUntil && (peer.Path == null || peer.Relay) && probeNow)
                    {
                        var probe = Packet(KindProbe, 0);
                        foreach (var candidate in peer.Candidates)
                        {
                            _socket.Send(candidate, false, probe);
                            if (_socket.Relayed != null && IsPublic(candidate.Address)) _socket.Send(candidate, true, probe);
                        }
                    }
                    if (peer.Path == null)
                    {
                        if (peer.ProbingUntil != default && now >= peer.ProbingUntil)
                        {
                            if (IsHost) { Free(peer.Slot); Notice?.Invoke($"Couldn't connect to {peer.Name}"); }
                            else End("Couldn't connect to the host");
                        }
                        continue;
                    }
                    if (now - peer.LastHeard > TimeSpan.FromSeconds(10)) { Drop(peer, $"Lost the connection to {peer.Name}"); continue; }
                    if (now - peer.LastPing > TimeSpan.FromMilliseconds(500))
                    {
                        peer.LastPing = now;
                        var ping = Packet(KindPing, 8);
                        BinaryPrimitives.WriteInt64LittleEndian(ping.AsSpan(7), now.Ticks);
                        SendTo(peer, ping);
                    }
                    // Reliable messages: resend the unanswered, then send more while fewer than 128 are out.
                    var resend = TimeSpan.FromMilliseconds(Math.Clamp(peer.Rtt < 0 ? 200 : peer.Rtt * 2, 80, 1000));
                    foreach (var (seq, entry) in peer.Unacked.ToList())
                        if (now - entry.sent > resend) { SendTo(peer, entry.packet); peer.Unacked[seq] = (entry.packet, now); }
                    while (peer.Unacked.Count < 128 && peer.Outbox.TryDequeue(out var message))
                    {
                        var packet = Packet(KindReliable, 4 + message.Length);
                        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(7), peer.SendSeq);
                        message.CopyTo(packet, 11);
                        peer.Unacked[peer.SendSeq++] = (packet, now);
                        SendTo(peer, packet);
                    }
                }
                if (_closed) return;
                if (now - lastInputs > TimeSpan.FromMilliseconds(30) && Active && !_syncing) { lastInputs = now; SendInputs(); }
                // A frame waiting 20 seconds on a player: that player is left behind.
                if (IsHost && _stalledSince is { } since && !_syncing && now - since > TimeSpan.FromSeconds(20))
                {
                    _stalledSince = now;
                    foreach (var peer in Waiting()) Drop(peer, $"{peer.Name} stopped answering");
                }
            }
        }
    }

    /// A seat is free again. A large console's room whose match hasn't begun with anyone takes joiners again: one who
    /// said hello and then left, or was turned away, doesn't keep it closed ("The match has begun") for the next.
    private void Free(int slot)
    {
        var seated = _peers[slot] is { Seated: true };
        _peers[slot] = null;
        if (_started && Large && !_peers.Any(p => p is { InGame: true } or { Hello: true })) _started = false;
        if (IsHost && seated) SendLobby();
    }

    private void Drop(Peer peer, string why)
    {
        if (!IsHost) { End(why); return; }
        if (_peers[peer.Slot] != peer) return;
        Free(peer.Slot);
        if (why.Length > 0) Notice?.Invoke(why);
        // A large console's match can't be sent to anyone again: it is over, and the host plays on alone.
        if (Large && peer.InGame && !_closed) { End($"{why}, so the match is over. You're playing on alone."); return; }
        if (peer.InGame && !_closed)
        {
            // The others go on from the host's game as it is now.
            _activeMask &= ~(1 << peer.Slot);
            Resync();
        }
    }

    /// A goodbye, sent three times without waiting for an answer.
    private void Goodbye(Peer peer)
    {
        if (peer.Path == null) return;
        var packet = Packet(KindReliable, 5);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(7), peer.SendSeq + peer.Outbox.Count);
        packet[11] = MsgLeave;
        for (var i = 0; i < 3; i++) SendTo(peer, packet);
    }

    private void End(string why)
    {
        if (_closed) return;
        Models.Log.Write("netplay: " + why);
        _gameKnown.TrySetException(new InvalidOperationException(why));
        _again?.TrySetResult(null);
        Dispose();
        Ended?.Invoke(why);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_closed) return;
            foreach (var peer in _peers) if (peer != null) Goodbye(peer);
            _closed = true;
            Active = false;
        }
        _lobby.Dispose();
        _socket.Dispose();
    }
}
