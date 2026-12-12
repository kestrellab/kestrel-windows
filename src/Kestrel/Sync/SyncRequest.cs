using System.Text.Json;
using Kestrel.Models;

namespace Kestrel.Sync;

// Sending only what was chosen (docs/sync-on-request.md, agreed with the iPhone and Android apps): three small files
// beside a device's catalog.json. offers.json is what it has and hasn't uploaded, wants.json what it asks for, and
// saves.json the saves of games that are only offered. Readers that don't know them skip them.

/// The catalog's "onRequest": which generation of each small file it goes with. A catalog that has it is from a device
/// that knows all this, whether or not its files have arrived.
public sealed record OnRequest(ulong? Wants, ulong? Offers, ulong? Saves);

/// wants.json: games by key, system files by path and SHA-256 (two devices can have different ones at one path).
public sealed record SideWants(ulong Generation, SortedSet<string> Games, SortedDictionary<string, string> Files);

/// offers.json. `SendGames` and `SendFiles`: what its player picked on purpose to send, which the others add by themselves.
public sealed record SideOffers(ulong Generation, Dictionary<string, SyncedGame> Games, Dictionary<string, SyncBlob> Files,
    SortedSet<string> SendGames, SortedDictionary<string, string> SendFiles);

/// saves.json.
public sealed record SideSaves(ulong Generation, Dictionary<string, Dictionary<string, SaveRevision>> Saves);

/// A device's small files as they are in the folder. One that is missing, or half arrived, is null.
public sealed record SyncSides(SideWants? Wants, SideOffers? Offers, SideSaves? Saves)
{
    public const string WantsName = "wants.json", OffersName = "offers.json", SavesName = "saves.json";
    public static readonly string[] Names = { WantsName, OffersName, SavesName };
    public static readonly SyncSides None = new(null, null, null);

    public static SyncSides Read(string folder, Guid writer)
    {
        T? File<T>(string name, Func<JsonElement, ulong, T> parse) where T : class
        {
            var path = Path.Combine(folder, name);
            try
            {
                if (!System.IO.File.Exists(path)) return null;
                using var document = JsonDocument.Parse(System.IO.File.ReadAllBytes(path));
                var json = document.RootElement;
                if (json.GetProperty("format").GetInt32() != 1 || json.GetProperty("writer").GetGuid() != writer) return null;
                return parse(json, json.GetProperty("generation").GetUInt64());
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException
                or InvalidOperationException or FormatException)
            {
                Log.Write($"sync: {name} couldn't be read: {error.Message}");
                return null;
            }
        }
        return new SyncSides(
            File(WantsName, (json, generation) => new SideWants(generation, Keys(json), Hashes(json))),
            File(OffersName, (json, generation) =>
            {
                var sends = json.TryGetProperty("sends", out var s) && s.ValueKind == JsonValueKind.Object ? s : (JsonElement?)null;
                return new SideOffers(generation, SyncLibrary.ParseGames(json), SyncLibrary.ParseExtras(json).GetValueOrDefault("bios") ?? new(),
                    sends is { } a ? Keys(a) : new(StringComparer.Ordinal), sends is { } b ? Hashes(b) : new(StringComparer.Ordinal));
            }),
            File(SavesName, (json, generation) => new SideSaves(generation, SyncLibrary.ParseSaves(json))));
    }

    private static SortedSet<string> Keys(JsonElement json) => new(
        json.TryGetProperty("games", out var games) && games.ValueKind == JsonValueKind.Array
            ? games.EnumerateArray().Select(g => g.GetString() ?? "").Where(g => g.Length > 0) : Array.Empty<string>(), StringComparer.Ordinal);

    private static SortedDictionary<string, string> Hashes(JsonElement json)
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (json.TryGetProperty("bios", out var files) && files.ValueKind == JsonValueKind.Object)
            foreach (var file in files.EnumerateObject()) result[file.Name] = file.Value.GetString() ?? "";
        return result;
    }

    // MARK: Writing

    private static byte[] Json(Guid writer, ulong generation, Action<Utf8JsonWriter> body)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("format", 1);
            w.WriteNumber("generation", generation);
            w.WriteString("writer", writer.ToString().ToUpperInvariant());
            body(w);
            w.WriteEndObject();
        }
        return stream.ToArray();
    }

    private static void Chosen(Utf8JsonWriter w, SortedSet<string> games, SortedDictionary<string, string> files)
    {
        w.WriteStartArray("games");
        foreach (var key in games) w.WriteStringValue(key);
        w.WriteEndArray();
        w.WriteStartObject("bios");
        foreach (var (path, hash) in files) w.WriteString(path, hash);
        w.WriteEndObject();
    }

    public static byte[] Wire(Guid writer, SideWants wants, ulong? generation = null) =>
        Json(writer, generation ?? wants.Generation, w => Chosen(w, wants.Games, wants.Files));

    public static byte[] Wire(Guid writer, SideOffers offers, ulong? generation = null) => Json(writer, generation ?? offers.Generation, w =>
    {
        SyncWire.Games(w, offers.Games);
        // All three kinds, as in the catalog: the iPhone app reads extras only with every kind there.
        SyncWire.Extras(w, new Dictionary<string, Dictionary<string, SyncBlob>> { ["bios"] = offers.Files });
        w.WriteStartObject("sends");
        Chosen(w, offers.SendGames, offers.SendFiles);
        w.WriteEndObject();
    });

    public static byte[] Wire(Guid writer, SideSaves saves, ulong? generation = null) =>
        Json(writer, generation ?? saves.Generation, w => SyncWire.Saves(w, saves.Saves));
}

/// What the player chose on this PC, for a sync.
public sealed class SyncAsk
{
    /// System files picked to send, by SyncConsoles.Group.
    public ISet<string> SendFiles = new HashSet<string>();
    /// Lets the other devices see (and ask for) this PC's games that nobody chose to send.
    public bool OfferGames;
    /// Asked of the other devices: games by key, system files by path and hash.
    public ISet<string> WantGames = new HashSet<string>();
    public IReadOnlyDictionary<string, string> WantFiles = new Dictionary<string, string>();
    /// What was added here once because another device sent it (a game's key, or "path|hash"): never added again by itself.
    public ISet<string> Added = new HashSet<string>();
    /// This PC's play-history ID. Null: play history isn't synced.
    public Guid? PlayDevice;
    /// Phones paired with this PC's own Wi-Fi folder: one without a catalog yet may be an older version.
    public int PairedPhones;
}

/// What a sync found for this PC to bring: the app downloads it next.
public sealed class SyncReady
{
    /// Asked for or sent on purpose, with their files in the folder.
    public List<SyncedGame> Games = new();
    public HashSet<string> Files = new(StringComparer.Ordinal);
    /// Sent on purpose and here already: remembered, so removing one doesn't bring it back.
    public List<string> Here = new();
    /// What is still asked for.
    public List<string> WantGames = new();
    public Dictionary<string, string> WantFiles = new();
    /// Games to offer whose contents haven't been read yet: the next sync reads more.
    public int Unread;
    /// Each game's play history on every device, by its ID here.
    public Dictionary<Guid, PlayUpdate> Play = new();
    /// Games that are in this PC's library, by key.
    public HashSet<string> InLibrary = new(StringComparer.Ordinal);
    /// Devices whose version doesn't know about asking, so system files are uploaded as before.
    public List<string> Older = new();
}

public sealed partial class SyncEngine
{
    private readonly Dictionary<Guid, SyncSides> _sides = new();
    private readonly Dictionary<Guid, string> _deviceNames = new();
    /// This PC's saves of games that are only offered (its saves.json).
    private Dictionary<string, Dictionary<string, SaveRevision>> _onlySaves = new();
    /// Every game some catalog lists: its files are in the folder.
    private Dictionary<string, SyncedGame> _listed = new();
    private Dictionary<string, SyncBlob> _offeredFiles = new();
    private SyncAsk _ask = new();

    /// After the catalogs: each device's small files. Another device's saves.json joins its catalog's saves; one that is
    /// still on its way stops the sync, as comparing saves without it can go wrong.
    private void ReadSides(Dictionary<Guid, string> folders)
    {
        foreach (var (id, folder) in folders)
        {
            if (!_catalogs.TryGetValue(id, out var catalog) || !folder.StartsWith("Devices/", StringComparison.Ordinal)) continue;
            _deviceNames[id] = SyncLibrary.DeviceFolderName(folder);
            var sides = SyncSides.Read(Full(folder), id);
            foreach (var name in SyncSides.Names) if (_objects.Contains(folder + "/" + name)) Release(Full(folder + "/" + name));
            var numbers = catalog.OnRequest;
            if (id == _writer)
            {
                _sides[id] = sides;
                var lost = numbers?.Saves is ulong due && (sides.Saves?.Generation ?? 0) < due;
                _onlySaves = Copy(lost ? _journal.OnlySaves : sides.Saves?.Saves ?? new());
                continue;
            }
            if (numbers?.Saves is ulong number && (sides.Saves?.Generation ?? 0) < number)
                throw new SyncException("The cloud folder is still catching up with a previous sync. Try again shortly.");
            // Older wants wait for the next sync; older offers are shown as last seen.
            if (numbers?.Wants is ulong wants && sides.Wants?.Generation < wants) sides = sides with { Wants = null };
            _sides[id] = sides;
            if (sides.Saves == null || numbers == null) continue;
            var merged = Copy(catalog.Saves);
            foreach (var (key, slots) in sides.Saves.Saves)
            {
                if (!merged.TryGetValue(key, out var there)) merged[key] = there = new();
                foreach (var (slot, revision) in slots)
                    if (!there.TryGetValue(slot, out var listed) || (Includes(revision, listed) && !Includes(listed, revision))) there[slot] = revision;
            }
            _catalogs[id] = catalog with { Saves = merged };
        }
    }

    private static Dictionary<string, Dictionary<string, SaveRevision>> Copy(Dictionary<string, Dictionary<string, SaveRevision>> saves) =>
        saves.ToDictionary(p => p.Key, p => new Dictionary<string, SaveRevision>(p.Value));

    private IEnumerable<(Guid Id, SyncSides Sides)> OtherSides => _sides.Where(p => p.Key != _writer).OrderBy(p => Upper(p.Key), StringComparer.Ordinal).Select(p => (p.Key, p.Value));

    /// This PC's published version of a save, in its catalog or its saves.json.
    private SaveRevision? Own(string key, string slot) =>
        _own.Saves.TryGetValue(key, out var slots) && slots.TryGetValue(slot, out var listed) ? listed
        : _onlySaves.TryGetValue(key, out var only) && only.TryGetValue(slot, out var revision) ? revision : null;

    /// Once a game's files are in the folder, its saves belong in the catalog, with their ids and clocks as they are.
    private bool MoveSaves()
    {
        var moved = false;
        foreach (var key in _onlySaves.Keys.Where(_listed.ContainsKey).ToList())
        {
            if (!_own.Saves.TryGetValue(key, out var slots)) _own.Saves[key] = slots = new();
            foreach (var (slot, revision) in _onlySaves[key]) slots.TryAdd(slot, revision);
            _own.Games[key] = _listed[key];
            _onlySaves.Remove(key);
            moved = true;
        }
        return moved;
    }

    /// A game file's fingerprint if it is known without reading the file.
    private SyncBlob? Known(Game game, FileInfo info)
    {
        if (game.Sha256 != null && info.Length <= 64L << 20) return new SyncBlob(game.Sha256, info.Length);
        return _journal.Fingerprints.TryGetValue(info.FullName.ToUpperInvariant(), out var print) && print.Size == info.Length && print.Ticks == info.LastWriteTimeUtc.Ticks
            ? Fingerprint(info) : null;
    }

    /// This PC's games the other devices may ask for, by key. A game's contents have to be read once for that: a minute's
    /// worth each sync, never while a game is played, so a big library takes several syncs.
    private Dictionary<string, (Game Game, SyncedGame Entry)> Offered(IReadOnlyList<Game> games, ISet<Guid> send, bool mayRead, Action<string> status, SyncReady ready)
    {
        var result = new Dictionary<string, (Game, SyncedGame)>();
        if (!_ask.OfferGames) return result;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var game in games.OrderBy(g => g.SizeBytes))
        {
            if (send.Contains(game.Id) || !CanSend(game)) continue;
            _cancel.ThrowIfCancellationRequested();
            var info = new FileInfo(game.Path);
            if (Known(game, info) is not { } blob)
            {
                if (!mayRead || clock.Elapsed > TimeSpan.FromSeconds(60)) { if (mayRead) ready.Unread++; continue; }
                status("Reading " + game.DisplayTitle);
                try { blob = Fingerprint(info); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("sync: " + error.Message); continue; }
            }
            var key = SyncLibrary.SingleFileKey(game.System.RawValue(), blob.Hash);
            if (!_listed.ContainsKey(key)) result.TryAdd(key, (game, Entry(game, blob)));
        }
        return result;
    }

    private static SyncedGame Entry(Game game, SyncBlob blob)
    {
        var name = Path.GetFileName(game.Path).TrimStart('.');
        if (name.Length == 0 || System.Text.Encoding.UTF8.GetByteCount(name) > 255) name = "game" + Path.GetExtension(game.Path);
        return new SyncedGame(game.DisplayTitle, game.System.RawValue(), name, new Dictionary<string, SyncBlob> { [name] = blob }, null);
    }

    /// The files another device put in the folder since it was read, so nothing is uploaded twice.
    private void LookAgain()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(_root, file).Replace('\\', '/');
            if (!_objects.Contains(relative) && !relative.Split('/').Any(p => p.StartsWith('.'))) Register(relative);
        }
    }

    /// With every system file wanted, what other devices only offer is asked for, each from the first that has it.
    private void WantAllFiles()
    {
        if (!AllSystemFiles) return;
        var wants = _ask.WantFiles.ToDictionary(p => p.Key, p => p.Value);
        var groups = wants.Keys.Select(SyncConsoles.Group).ToHashSet();
        foreach (var (_, sides) in OtherSides)
            foreach (var set in (sides.Offers?.Files ?? new()).Where(f => SyncBios.LocalPath(f.Key) != null).GroupBy(f => SyncConsoles.Group(f.Key)))
            {
                if (SyncConsoles.Installed(set.Key) || !groups.Add(set.Key)) continue;
                foreach (var (path, blob) in set) wants[path] = blob.Hash;
            }
        _ask.WantFiles = wants;
    }

    private string OwnFolder => $"Devices/{SyncLayout.Clean(_deviceName, "Device")} [{Upper(_writer)}]";

    /// Writes wants.json, offers.json and saves.json where they changed, were lost, or are older than this PC's own catalog
    /// says, and puts their generations in the catalog, which is published after them. Returns what is left to do once it is.
    private Action WriteSides(Dictionary<string, SyncedGame> offers, SortedSet<string> sendGames, SortedDictionary<string, string> sendFiles, SyncReady ready,
        Dictionary<string, Dictionary<string, SaveRevision>> savesBefore, bool moved)
    {
        var sides = _sides.GetValueOrDefault(_writer) ?? SyncSides.None;
        var numbers = _own.OnRequest;
        ulong Write(string name, ulong? last, ulong? number, byte[]? before, Func<ulong, byte[]> wire)
        {
            var path = OwnFolder + "/" + name;
            if (last is ulong there && there >= (number ?? 0) && _objects.Contains(path) && before != null && before.AsSpan().SequenceEqual(wire(0))) return number ?? there;
            var generation = Math.Max(last ?? 0, number ?? 0) + 1;
            WriteAtomically(path, wire(generation));
            return generation;
        }
        var wants = new SideWants(0, new(ready.WantGames, StringComparer.Ordinal), new(ready.WantFiles, StringComparer.Ordinal));
        var offer = new SideOffers(0, offers, _offeredFiles, sendGames, sendFiles);
        // What moved to the catalog stays here too until the catalog that has it is in the folder.
        var between = Copy(_onlySaves);
        if (moved) foreach (var (key, slots) in savesBefore) between.TryAdd(key, slots);
        ulong? saves = null;
        if (_onlySaves.Count > 0)
            saves = Write(SyncSides.SavesName, sides.Saves?.Generation, numbers?.Saves, sides.Saves is { } s ? SyncSides.Wire(_writer, s, 0) : null,
                g => SyncSides.Wire(_writer, new SideSaves(g, between)));
        _journal.OnlySaves = Copy(_onlySaves);
        var offered = Write(SyncSides.OffersName, sides.Offers?.Generation, numbers?.Offers, sides.Offers is { } o ? SyncSides.Wire(_writer, o, 0) : null,
            g => SyncSides.Wire(_writer, offer, g));
        var wanted = Write(SyncSides.WantsName, sides.Wants?.Generation, numbers?.Wants, sides.Wants is { } w ? SyncSides.Wire(_writer, w, 0) : null,
            g => SyncSides.Wire(_writer, wants, g));
        _own = _own with { OnRequest = new OnRequest(wanted, offered, saves) };
        return () =>
        {
            var path = OwnFolder + "/" + SyncSides.SavesName;
            if (_onlySaves.Count > 0) { if (moved) WriteAtomically(path, SyncSides.Wire(_writer, new SideSaves(saves!.Value + 1, _onlySaves))); }
            else if (_objects.Contains(path)) try { File.Delete(Full(path)); _objects.Remove(path); } catch (IOException) { }
        };
    }

    /// What this PC asked for and what others sent on purpose, as it stands in the folder now.
    private void FindReady(SyncReady ready, Dictionary<string, SyncedGame> library, Func<string, SyncedGame, bool> here)
    {
        bool Arrived(SyncedGame game) => game.Files.Values.All(b => !Missing(b));
        var games = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in _ask.WantGames)
        {
            if (!library.TryGetValue(key, out var game) || !Arrived(game)) { ready.WantGames.Add(key); continue; }
            if (here(key, game)) continue;
            ready.WantGames.Add(key);
            if (games.Add(key)) ready.Games.Add(game);
        }
        var listed = _catalogs.Values.Where(c => c.Writer != _writer).Select(c => c.Extras.GetValueOrDefault("bios")).OfType<Dictionary<string, SyncBlob>>().ToList();
        bool FilesArrived(IEnumerable<KeyValuePair<string, string>> set) =>
            listed.Any(files => set.All(f => files.TryGetValue(f.Key, out var blob) && blob.Hash == f.Value && !Missing(blob)));
        foreach (var set in _ask.WantFiles.GroupBy(f => SyncConsoles.Group(f.Key)))
        {
            if (SyncConsoles.Installed(set.Key)) continue;
            foreach (var (path, hash) in set) ready.WantFiles[path] = hash;
            if (FilesArrived(set)) ready.Files.Add(set.Key);
        }
        foreach (var (_, sides) in OtherSides)
        {
            if (sides.Offers is not { } offers) continue;
            foreach (var key in offers.SendGames.Where(k => !_ask.Added.Contains(k)))
            {
                if (!library.TryGetValue(key, out var game) || GameSystems.FromRawValue(game.System) == null || !Arrived(game)) continue;
                if (here(key, game)) ready.Here.Add(key);
                else if (games.Add(key)) ready.Games.Add(game);
            }
            foreach (var set in offers.SendFiles.Where(f => SyncBios.LocalPath(f.Key) != null).GroupBy(f => SyncConsoles.Group(f.Key)))
            {
                if (set.All(f => _ask.Added.Contains(f.Key + "|" + f.Value))) continue;
                if (SyncConsoles.Installed(set.Key)) ready.Here.AddRange(set.Select(f => f.Key + "|" + f.Value));
                else if (FilesArrived(set)) ready.Files.Add(set.Key);
            }
        }
    }
}
