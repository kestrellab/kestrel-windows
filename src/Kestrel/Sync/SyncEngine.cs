using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using Kestrel.Models;

namespace Kestrel.Sync;

/// A save slot two devices changed apart: the player picks which version to keep (SyncConflict in SyncCatalog.swift).
public sealed record SyncConflict(string Game, string Slot, string Title, List<SaveRevision> Versions)
{
    public HashSet<Guid> Heads => Versions.Select(v => v.Id).ToHashSet();
}

public sealed record SyncChoice(SyncConflict Conflict, Guid VersionId);

/// Two-way Cloud Sync (PLAN step 4): the iPhone's SyncEngine.swift for this PC, over a sync folder on disk (iCloud
/// Drive, OneDrive, Dropbox, Google Drive, or the Wi-Fi sync folder). Each device writes only its own catalog;
/// save revisions carry vector clocks, so offline edits merge in either order and real conflicts are shown.
///
/// What this PC takes part in (docs/sync-format.md): battery saves and save states (manual-<n>, auto-<n>, with their
/// pictures) of games the cloud library already has, matched by the game file's contents. This PC doesn't upload its
/// own games (a PC library can be hundreds of gigabytes); a cloud game is downloaded from Settings › Cloud Sync. Console
/// storage (PSP, Wii, Wii U, Vita, GameCube, PS2, Switch and 3DS saves, Wii Miis and 3DS extra data, and a game's VMUs,
/// disks and engine saves: ConsoleStorage) syncs as on iPhone; other devices' entries of other kinds are left alone.
public sealed partial class SyncEngine
{
    private readonly string _root;
    private readonly Guid _writer;
    private readonly string _deviceName;
    private readonly SyncJournal _journal;
    private readonly string _journalPath;
    private readonly CancellationToken _cancel;
    private readonly string _scratch;

    /// Every file in the sync folder, by its path relative to the root with '/'.
    private readonly HashSet<string> _objects = new(StringComparer.Ordinal);
    /// Blob paths (without .part-n) by the SHA-256 in their names.
    private readonly Dictionary<string, HashSet<string>> _byHash = new();
    private readonly Dictionary<Guid, SyncCatalog> _catalogs = new();
    private readonly List<string> _ownCatalogFiles = new();
    /// Each device's Wii Mii and 3DS extra data catalogs (miis.json, 3ds-extdata.json), and this PC's own files of them.
    private readonly Dictionary<Guid, SyncCatalog> _miiCatalogs = new();
    private readonly Dictionary<Guid, SyncCatalog> _extdataCatalogs = new();
    private readonly List<(string Kind, string Path)> _ownSideCatalogs = new();

    /// Devices the player chose to forget: their lists leave the folder at the start of the next pass. Those done are
    /// in Forgot afterwards.
    public ISet<Guid> Forget { get; init; } = new HashSet<Guid>();
    public readonly List<Guid> Forgot = new();
    /// Things that didn't come over this time, for the player (a Switch game that hasn't saved here yet).
    public readonly List<string> Warnings = new();
    /// This PC's catalog as it is in the folder, to rewrite one an older build wrote differently.
    private byte[]? _ownStored;
    private SyncCatalog _own;

    public const long PartSize = 32L << 20;

    public SyncEngine(string syncFolder, Guid writer, string deviceName, CancellationToken cancel)
    {
        _root = SyncLibrary.Root(syncFolder);
        _writer = writer;
        _deviceName = deviceName;
        _cancel = cancel;
        var folder = AppPaths.Ensure(Path.Combine(AppPaths.Root, "CloudSync"));
        // One journal per sync folder: what was seen in one folder says nothing about another.
        var place = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(_root).ToUpperInvariant())))[..12];
        _journalPath = Path.Combine(folder, Upper(writer) + "-" + place + ".json");
        _journal = SyncJournal.Load(_journalPath);
        _scratch = Path.Combine(folder, "Transfers-" + Upper(writer));
        _own = Empty(writer);
        _hosting = SyncServed.Hosts(_root);
        _onSystemDrive = string.Equals(Path.GetPathRoot(Path.GetFullPath(_root)), Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase);
    }

    /// iCloud Drive (and OneDrive or Dropbox left in the user folder) live on C:. Their files are only names until read;
    /// whatever sync reads or writes there is given back to the cloud afterwards (Explorer's "Free up space"), so the
    /// games and saves end up on the data folder's drive only. Elsewhere this does nothing.
    private readonly bool _onSystemDrive;
    /// This PC serves the folder itself over Wi-Fi: games and system files it has are served from its own copy (SyncServed).
    private readonly bool _hosting;
    private readonly Dictionary<Guid, string> _catalogFolders = new();
    private void Release(string file) { if (_onSystemDrive) CloudFiles.Free(file); }

    private static string Upper(Guid id) => id.ToString().ToUpperInvariant();
    private static SyncCatalog Empty(Guid writer) => new(1, 0, writer, new(), new());

    // MARK: Slots this PC has

    /// Battery saves and states on this PC, named as on iPhone (SyncDisk.slots).
    public static bool IsState(string name)
    {
        var parts = name.Split('-');
        return parts.Length == 2 && parts[0] is "manual" or "auto" && int.TryParse(parts[1], out var index) && index >= 0 && index.ToString() == parts[1];
    }

    /// A slot of this game that this PC keeps: a game slot only where the game's core keeps one here.
    private bool Here(string name, Guid game) =>
        PcSlot(name) && (!ConsoleStorage.KnownGameSlot(name) || (_games.TryGetValue(game, out var known) && ConsoleStorage.Applies(name, known)));

    private static bool PcSlot(string name) => name == "battery" || IsState(name) || ConsoleStorage.KnownGameSlot(name);

    private static bool Valid(string name, Dictionary<string, SyncBlob> files)
    {
        if (ConsoleStorage.KnownGameSlot(name)) return ConsoleStorage.Valid(name, files);
        if (name == "battery") return files.Count == 0 || (files.Count == 1 && files.ContainsKey("sav"));
        if (!IsState(name)) return false;
        return files.Count == 0 || (files.TryGetValue("state", out var state) && state.Size > 0 && files.Keys.All(k => k is "state" or "png"));
    }

    private sealed class LocalFiles
    {
        public Dictionary<string, SyncBlob> Blobs = new();
        public Dictionary<string, string> Paths = new();
        public DateTime Date = DateTime.MinValue;
    }

    private static string BatteryPath(Guid game) => Path.Combine(AppPaths.Saves, Upper(game) + ".sav");
    private static string StateFolder(Guid game) => Path.Combine(AppPaths.States, Upper(game));

    private void Include(string path, string name, LocalFiles files)
    {
        var info = new FileInfo(path);
        var blob = Fingerprint(info);
        files.Blobs[name] = blob;
        files.Paths[name] = path;
        if (info.LastWriteTimeUtc > files.Date) files.Date = info.LastWriteTimeUtc;
    }

    /// The file's hash, reused while its size and time are unchanged (a Wii state is 100 MB).
    private SyncBlob Fingerprint(FileInfo info)
    {
        var key = info.FullName.ToUpperInvariant();
        if (_journal.Fingerprints.TryGetValue(key, out var cached) && cached.Size == info.Length && cached.Ticks == info.LastWriteTimeUtc.Ticks)
        {
            _seenPrints.Add(key);
            return new SyncBlob(cached.Hash, cached.Size);
        }
        var blob = Hash(info.FullName);
        info.Refresh();
        if (blob.Size != info.Length) throw new IOException("A local file changed during sync. Try again.");
        _journal.Fingerprints[key] = new SyncJournal.Print(blob.Hash, blob.Size, info.LastWriteTimeUtc.Ticks);
        _seenPrints.Add(key);
        return blob;
    }

    private readonly HashSet<string> _seenPrints = new();

    public static SyncBlob Hash(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1 << 20];
        long size = 0;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            hash.AppendData(buffer, 0, read);
            size += read;
        }
        return new SyncBlob(Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant(), size);
    }

    /// This pass's library games by ID, for the files their cores keep in their own save folders.
    private readonly Dictionary<Guid, Game> _games = new();

    private Dictionary<string, LocalFiles> Slots(Guid game)
    {
        var slots = new Dictionary<string, LocalFiles>();
        // The game's VMUs, disks, an engine's saves (ConsoleStorage game slots).
        if (_games.TryGetValue(game, out var known))
            foreach (var (slot, files) in ConsoleStorage.GameSlots(known))
            {
                var entry = new LocalFiles();
                foreach (var (name, path) in files) Include(path, name, entry);
                slots[slot] = entry;
            }
        var battery = BatteryPath(game);
        if (File.Exists(battery))
        {
            var files = new LocalFiles();
            Include(battery, "sav", files);
            slots["battery"] = files;
        }
        var folder = StateFolder(game);
        if (Directory.Exists(folder))
            foreach (var state in Directory.EnumerateFiles(folder, "*.state"))
            {
                var name = Path.GetFileNameWithoutExtension(state);
                if (!IsState(name) || new FileInfo(state).Length == 0) continue;
                var files = new LocalFiles();
                Include(state, "state", files);
                var date = files.Date;
                var picture = Path.ChangeExtension(state, ".png");
                if (File.Exists(picture)) Include(picture, "png", files);
                files.Date = date;
                slots[name] = files;
            }
        return slots;
    }

    // MARK: The folder

    private string Full(string relative) => Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));

    private static (string Base, int? Part) Base(string path)
    {
        var at = path.LastIndexOf(".part-", StringComparison.Ordinal);
        if (at < 0) return (path, null);
        var number = path[(at + 6)..];
        return int.TryParse(number, out var part) && part >= 0 && part.ToString() == number ? (path[..at], part) : (path, null);
    }

    private static bool IsLegacy(string basePath) => !basePath.Contains('/');

    private static int PartCount(SyncBlob blob) => blob.Size == 0 ? 1 : (int)((blob.Size - 1) / PartSize + 1);
    private static string PartName(string name, SyncBlob blob, int index) => PartCount(blob) == 1 ? name : name + ".part-" + index;

    private void Register(string relative)
    {
        _objects.Add(relative);
        var basePath = Base(relative).Base;
        var name = basePath[(basePath.LastIndexOf('/') + 1)..];
        if (SyncLibrary.HashInName(name) is string hash)
        {
            if (!_byHash.TryGetValue(hash, out var set)) _byHash[hash] = set = new HashSet<string>(StringComparer.Ordinal);
            set.Add(basePath);
        }
    }

    /// Where a blob is in the folder, with all its parts there, preferring a format-2 path.
    private string? Locate(SyncBlob blob)
    {
        if (!_byHash.TryGetValue(blob.Hash, out var bases)) return null;
        return bases.Where(b => Enumerable.Range(0, PartCount(blob)).All(i => _objects.Contains(PartName(b, blob, i))))
            .OrderBy(b => IsLegacy(b) ? 1 : 0).ThenBy(b => b, StringComparer.Ordinal).FirstOrDefault();
    }

    private bool Missing(SyncBlob blob) => Locate(blob) == null;

    private void ReadCatalogs()
    {
        if (!Directory.Exists(_root)) Directory.CreateDirectory(_root);
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            _cancel.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(_root, file).Replace('\\', '/');
            if (relative.Split('/').Any(p => p.StartsWith('.'))) continue; // uploads in progress, hidden files
            Register(relative);
        }
        if (_hosting)
        {
            SyncServed.Prune();
            foreach (var name in SyncServed.Names()) Register(name);
        }
        foreach (var (file, id) in SyncLibrary.CatalogFiles(_root))
        {
            var relative = Path.GetRelativePath(_root, file).Replace('\\', '/');
            var bytes = File.ReadAllBytes(file);
            using var document = JsonDocument.Parse(bytes);
            Release(file);
            var catalog = SyncLibrary.ParseCatalog(document.RootElement);
            if (id == _writer)
            {
                _ownCatalogFiles.Add(relative);
                if (_ownStored == null || catalog.Generation >= (_catalogs.TryGetValue(id, out var newest) ? newest.Generation : 0)) _ownStored = bytes;
            }
            if (catalog.Format is < 1 or > SyncLibrary.CurrentFormat) throw new SyncException("This cloud library needs a newer Kestrel Lab.");
            if (catalog.Writer != id) throw new SyncException("The cloud catalog has the wrong device name.");
            if (!_catalogs.TryGetValue(id, out var seen) || catalog.Generation > seen.Generation)
            {
                _catalogs[id] = catalog;
                _catalogFolders[id] = relative.Contains('/') ? relative[..relative.LastIndexOf('/')] : "";
            }
        }
        foreach (var (file, id, kind) in SyncLibrary.SideCatalogFiles(_root))
        {
            var relative = Path.GetRelativePath(_root, file).Replace('\\', '/');
            var bytes = File.ReadAllBytes(file);
            using var document = JsonDocument.Parse(bytes);
            Release(file);
            var catalog = SyncLibrary.ParseCatalog(document.RootElement);
            if (catalog.Format is < 1 or > SyncLibrary.CurrentFormat) throw new SyncException("This cloud library needs a newer Kestrel Lab.");
            if (catalog.Writer != id) throw new SyncException("The cloud catalog has the wrong device name.");
            if (id == _writer) _ownSideCatalogs.Add((kind, relative));
            var store = kind == "miis" ? _miiCatalogs : _extdataCatalogs;
            if (!store.TryGetValue(id, out var seen) || catalog.Generation > seen.Generation) store[id] = catalog;
        }
        // A list that is gone because the player forgot that device (here or on a phone) isn't waited for. Pass keeps the
        // saves that only that list named.
        var forgotten = new Dictionary<Guid, ulong>();
        foreach (var (text, last) in _catalogs.Values.SelectMany(c => c.Forgotten).Concat(_journal.Forgotten))
            if (Guid.TryParse(text, out var device)) forgotten[device] = Math.Max(last, forgotten.TryGetValue(device, out var other) ? other : 0);
        foreach (var (device, last) in forgotten)
        {
            if (!_journal.Generations.TryGetValue(device, out var known) || known > last
                || (_catalogs.TryGetValue(device, out var still) ? still.Generation : 0) >= known) continue;
            _journal.Generations.Remove(device);
            _journal.MiiGenerations.Remove(device);
            _journal.ExtdataGenerations.Remove(device);
            Log.Write("sync: a forgotten device's list is gone: " + Upper(device));
            SyncLog.Write("a forgotten device's list is gone: " + Upper(device));
        }
        foreach (var (id, folder) in _catalogFolders)
            if (folder.Length > 0) _journal.Names[id] = SyncLibrary.DeviceFolderName(folder);
        foreach (var (id, generation) in _journal.Generations)
            if ((_catalogs.TryGetValue(id, out var catalog) ? catalog.Generation : 0) < generation)
            {
                const string text = "The cloud folder is still catching up with a previous sync. Try again shortly.";
                // A device whose list is gone altogether: the player can carry on without it (Settings › Cloud Sync).
                if (id != _writer && !_catalogs.ContainsKey(id)) throw new SyncMissingException(id, _journal.Names.GetValueOrDefault(id), text);
                throw new SyncException(text);
            }
        foreach (var (id, catalog) in _catalogs) _journal.Generations[id] = catalog.Generation;
        foreach (var (id, generation) in _journal.MiiGenerations)
            if (_catalogs.ContainsKey(id) && (_miiCatalogs.TryGetValue(id, out var miis) ? miis.Generation : 0) < generation)
                throw new SyncException("The cloud folder is still catching up with Wii Mii changes. Try again shortly.");
        foreach (var (id, generation) in _journal.ExtdataGenerations)
            if (_catalogs.ContainsKey(id) && (_extdataCatalogs.TryGetValue(id, out var extdata) ? extdata.Generation : 0) < generation)
                throw new SyncException("The cloud folder is still catching up with Nintendo 3DS extra data. Try again shortly.");
        // Mii data and 3DS extra data join each device's console saves. Early versions kept the Miis in the main list:
        // the newer of the two wins, a deletion included.
        foreach (var (id, side) in _miiCatalogs)
        {
            if (!_catalogs.TryGetValue(id, out var main) || !side.Saves.TryGetValue(SyncCatalog.ConsoleKey, out var slots)
                || !slots.TryGetValue(ConsoleStorage.Miis, out var miis)) continue;
            if (!main.Saves.TryGetValue(SyncCatalog.ConsoleKey, out var console)) main.Saves[SyncCatalog.ConsoleKey] = console = new();
            var inline = console.TryGetValue(ConsoleStorage.Miis, out var r) && r.Clock.TryGetValue(id, out var tick) ? tick : 0;
            if (!console.ContainsKey(ConsoleStorage.Miis) || side.Generation > inline) console[ConsoleStorage.Miis] = miis;
            _journal.MiiGenerations[id] = side.Generation;
        }
        foreach (var (id, side) in _extdataCatalogs)
        {
            if (!_catalogs.TryGetValue(id, out var main) || !side.Saves.TryGetValue(SyncCatalog.ConsoleKey, out var slots)) continue;
            if (!main.Saves.TryGetValue(SyncCatalog.ConsoleKey, out var console)) main.Saves[SyncCatalog.ConsoleKey] = console = new();
            foreach (var (slot, revision) in slots.Where(p => ConsoleStorage.IsExtdata(p.Key))) console[slot] = revision;
            _journal.ExtdataGenerations[id] = side.Generation;
        }
        if (_catalogs.TryGetValue(_writer, out var previous)) _own = previous;
    }

    private void Publish()
    {
        var name = $"Devices/{SyncLayout.Clean(_deviceName, "Device")} [{Upper(_writer)}]/catalog.json";
        _own = _own with { Format = SyncLibrary.CurrentFormat };
        WriteAtomically(name, SyncWire.Catalog(_own));
        foreach (var old in _ownCatalogFiles.Where(f => f != name))
        {
            try { File.Delete(Full(old)); } catch (IOException) { }
            _objects.Remove(old);
            // The small files beside a list under this PC's earlier name.
            if (old.Contains('/'))
                foreach (var side in SyncSides.Names.Select(n => old[..(old.LastIndexOf('/') + 1)] + n).Where(_objects.Contains).ToList())
                    try { File.Delete(Full(side)); _objects.Remove(side); } catch (IOException) { }
        }
        _ownCatalogFiles.Clear();
        _ownCatalogFiles.Add(name);
    }

    /// Written beside its place under a hidden name (other devices skip those), then moved in.
    private void WriteAtomically(string relative, byte[] bytes)
    {
        var target = Full(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temp = Path.Combine(Path.GetDirectoryName(target)!, ".upload-" + Guid.NewGuid().ToString("N"));
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, target, overwrite: true);
        SyncLog.Write($"put {relative} ({bytes.Length} bytes)");
        Release(target);
        Register(relative);
    }

    /// `snapshot`: copy the file first and check it against its hash (saves, which a game may write meanwhile). Games
    /// are read in place, so a big one isn't copied whole into the sync folder's scratch space.
    private void Upload(Dictionary<string, SyncBlob> files, Dictionary<string, string> paths, Func<string, SyncBlob, string> naming, bool snapshot = true, bool serve = false)
    {
        foreach (var (key, blob) in files)
        {
            _cancel.ThrowIfCancellationRequested();
            if (!Missing(blob)) continue;
            if (!paths.TryGetValue(key, out var source)) throw new SyncException("A local sync file is missing.");
            var name = naming(key, blob);
            if (serve && _hosting)
            {
                Serve(name, blob, source);
                Progress.Add(blob.Size, skipped: true);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Full(name))!);
            // A snapshot first: the file is checked against its hash, so a save written meanwhile waits for next time.
            Directory.CreateDirectory(_scratch);
            var copy = Path.Combine(_scratch, Guid.NewGuid().ToString("N"));
            try
            {
                if (snapshot)
                {
                    File.Copy(source, copy);
                    if (Hash(copy) != blob) throw new SyncException("A file changed during sync. Try again.");
                }
                else if (new FileInfo(source).Length != blob.Size) throw new SyncException("A file changed during sync. Try again.");
                var count = PartCount(blob);
                using var input = new FileStream(snapshot ? copy : source, FileMode.Open, FileAccess.Read, FileShare.Read);
                for (var i = 0; i < count; i++)
                {
                    var part = PartName(name, blob, i);
                    if (_objects.Contains(part)) { Progress.Add(Math.Min(PartSize, blob.Size - i * PartSize), skipped: true); continue; }
                    var target = Full(part);
                    var temp = Path.Combine(Path.GetDirectoryName(target)!, ".upload-" + Guid.NewGuid().ToString("N"));
                    using (var output = File.Create(temp))
                    {
                        input.Position = i * PartSize;
                        Copy(input, output, Math.Min(PartSize, blob.Size - i * PartSize));
                    }
                    File.Move(temp, target, overwrite: true);
                    SyncLog.Write($"put {part} ({Math.Min(PartSize, blob.Size - i * PartSize)} bytes)");
                    // Marked to be freed: the provider lets it go once it has uploaded it.
                    Release(target);
                    Register(part);
                    Progress.Add(Math.Min(PartSize, blob.Size - i * PartSize));
                }
            }
            finally { try { File.Delete(copy); } catch (IOException) { } }
        }
    }

    /// Lists a file of this PC's as the folder's copy, and lets a second copy in the folder go. `source` has been read
    /// through and matches `blob`.
    private void Serve(string name, SyncBlob blob, string source)
    {
        var info = new FileInfo(source);
        if (!info.Exists || info.Length != blob.Size) throw new SyncException("A file changed during sync. Try again.");
        var pieces = Enumerable.Range(0, PartCount(blob)).ToDictionary(i => PartName(name, blob, i),
            i => new SyncServed.Piece(info.FullName, i * PartSize, Math.Min(PartSize, blob.Size - i * PartSize), info.Length, info.LastWriteTimeUtc.Ticks));
        SyncServed.Add(pieces);
        foreach (var piece in pieces.Keys)
        {
            Register(piece);
            // One being sent to a phone right now stays until the next sync.
            try { if (File.Exists(Full(piece))) File.Delete(Full(piece)); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    /// The folder's own copy of something this PC has, if there is one: its name there.
    private string? SecondCopy(SyncBlob blob) =>
        _hosting && Locate(blob) is string name && Enumerable.Range(0, PartCount(blob)).Any(i => File.Exists(Full(PartName(name, blob, i)))) ? name : null;

    /// Reads this PC's file through, and only when it is the same lets the folder's copy go.
    private void KeepOne(SyncBlob blob, string source)
    {
        if (SecondCopy(blob) is not string name) return;
        try { if (Hash(source) == blob) Serve(name, blob, source); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SyncException) { Log.Write("sync: " + error.Message); }
    }

    private static void Copy(Stream input, Stream output, long bytes)
    {
        var buffer = new byte[1 << 20];
        while (bytes > 0)
        {
            var read = input.Read(buffer, 0, (int)Math.Min(buffer.Length, bytes));
            if (read == 0) throw new SyncException("A transfer ended before the entire file arrived.");
            output.Write(buffer, 0, read);
            bytes -= read;
        }
    }

    /// Copies a blob out of the folder to `destination`, checked against its hash.
    private void Fetch(SyncBlob blob, string destination)
    {
        var basePath = Locate(blob) ?? throw new SyncException("Some cloud files have not arrived yet. Sync again when they have.");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temp = destination + ".part";
        using (var output = File.Create(temp))
            for (var i = 0; i < PartCount(blob); i++)
            {
                _cancel.ThrowIfCancellationRequested();
                var name = PartName(basePath, blob, i);
                var part = Full(name);
                if (_hosting && !File.Exists(part))
                {
                    using var served = SyncServed.Open(name, out var length) ?? throw new SyncException("A file of this PC's changed during sync. Try again.");
                    Copy(served, output, length);
                }
                else
                {
                    using (var input = File.OpenRead(part)) input.CopyTo(output, 1 << 20);
                    Release(part);
                }
                Progress.Add(Math.Min(PartSize, blob.Size - i * PartSize));
            }
        if (Hash(temp) != blob)
        {
            File.Delete(temp);
            throw new SyncException("A downloaded file failed its checksum. The local copy was kept.");
        }
        File.Move(temp, destination, overwrite: true);
        SyncLog.Write($"get {basePath} ({blob.Size} bytes)");
    }

    /// `hold`: every other device can ask, so only what was chosen here, asked for there, or uploaded before goes up. The
    /// rest is offered. Returns what was chosen here.
    private SortedDictionary<string, string> PublishBios(Action<string> status, bool hold)
    {
        status("Checking system files");
        var paths = SyncBios.Local();
        var blobs = new Dictionary<string, SyncBlob>(StringComparer.Ordinal);
        foreach (var (path, file) in paths)
        {
            _cancel.ThrowIfCancellationRequested();
            blobs[path] = Fingerprint(new FileInfo(file));
        }
        var asked = OtherSides.SelectMany(s => s.Sides.Wants?.Files ?? new()).Select(f => f.Key + "|" + f.Value).ToHashSet();
        var before = _own.Extras.GetValueOrDefault("bios") ?? new();
        var chosen = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (path, blob) in blobs) if (_ask.SendFiles.Contains(SyncConsoles.Group(path))) chosen[path] = blob.Hash;
        if (hold)
        {
            _offeredFiles = blobs.Where(p => !chosen.ContainsKey(p.Key) && !asked.Contains(p.Key + "|" + p.Value.Hash)
                && !(before.TryGetValue(p.Key, out var listed) && listed == p.Value)).ToDictionary(p => p.Key, p => p.Value);
            foreach (var path in _offeredFiles.Keys) blobs.Remove(path);
        }
        foreach (var (path, blob) in blobs) KeepOne(blob, paths[path]);
        var pending = blobs.Where(p => Missing(p.Value)).ToList();
        if (pending.Count > 0)
        {
            Progress.Begin("Sending", 1, pending.Sum(p => p.Value.Size));
            Progress.Next("System files");
            Upload(blobs, paths, (path, blob) => SyncLayout.Extra("BIOS", path, blob.Hash), serve: true);
            Progress.End();
        }
        if (blobs.Count > 0) _own.Extras["bios"] = blobs;
        else _own.Extras.Remove("bios");
        return chosen;
    }

    /// `only`: what the player marked (SyncConsoles.Group names). Null: everything this PC is missing.
    private void InstallBios(Action<string> status, ISet<string>? only = null)
    {
        bool Chosen(string path) => only == null || only.Contains(SyncConsoles.Group(path));
        var have = _own.Extras.TryGetValue("bios", out var own) ? own : new Dictionary<string, SyncBlob>();
        // What the player removed here stays removed, unless they chose to download it ("only"); a file added back
        // by hand is no longer counted as removed.
        SyncBios.Forget(have.Keys);
        var removed = only == null ? SyncBios.Removed() : new HashSet<string>();
        var others = _catalogs.Values.Where(c => c.Writer != _writer).OrderBy(c => Upper(c.Writer), StringComparer.Ordinal).ToList();
        var wanted = new Dictionary<string, SyncBlob>(StringComparer.Ordinal);
        foreach (var catalog in others)
            if (catalog.Extras.TryGetValue("bios", out var files))
                foreach (var (path, blob) in files)
                    if (Chosen(path) && !removed.Contains(path) && (only != null || !have.ContainsKey(path)) && !SyncBios.IsSwitchFirmware(path) && !SyncBios.IsPs3Firmware(path)
                        && SyncBios.LocalPath(path) is string target && !File.Exists(target) && !Missing(blob))
                        wanted.TryAdd(path, blob);

        // Firmware is a set: taken whole from one device, only when this PC has none (two versions' files mixed would
        // break both), staged beside its place and moved in once every file is here.
        (Func<string, bool> Is, bool Installed, string Folder, string Prefix)[] sets =
        {
            (SyncBios.IsSwitchFirmware, SyncBios.SwitchFirmwareInstalled, SyncBios.SwitchFirmwareFolder, SyncBios.FirmwarePrefix),
            (SyncBios.IsPs3Firmware, SyncBios.Ps3FirmwareInstalled, SyncBios.Ps3FirmwareFolder, SyncBios.Ps3Prefix),
        };
        var firmware = new List<(Dictionary<string, SyncBlob> Files, string Folder, string Prefix)>();
        foreach (var set in sets)
        {
            if (set.Installed || (only == null ? have.Keys.Any(set.Is) || removed.Any(set.Is) : !only.Contains(set.Prefix))) continue;
            var source = others.Select(c => c.Extras.TryGetValue("bios", out var f) ? f.Where(p => set.Is(p.Key)).ToDictionary(p => p.Key, p => p.Value) : null)
                .FirstOrDefault(f => f is { Count: > 0 } && f.Values.All(b => !Missing(b)) && f.Keys.All(k => SyncBios.SafePath(k)));
            if (source != null) firmware.Add((source, set.Folder, set.Prefix));
        }
        var total = wanted.Values.Sum(b => b.Size) + firmware.Sum(f => f.Files.Values.Sum(b => b.Size));
        if (total == 0) return;
        status("Downloading system files");
        Progress.Begin("Downloading", wanted.Count + firmware.Count, total);
        foreach (var (path, blob) in wanted)
        {
            _cancel.ThrowIfCancellationRequested();
            Progress.Next(Path.GetFileName(path));
            var target = SyncBios.LocalPath(path)!;
            var staged = Path.Combine(_scratch, Guid.NewGuid().ToString("N"));
            Fetch(blob, staged);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (!File.Exists(target)) File.Move(staged, target); else File.Delete(staged);
        }
        foreach (var (files, folder, prefix) in firmware)
        {
            Progress.Next(prefix.StartsWith("Switch", StringComparison.Ordinal) ? "Switch firmware" : "PS3 system software");
            var staging = Path.Combine(Path.GetDirectoryName(folder)!, ".kestrel-sync-" + Path.GetFileName(folder));
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch (IOException) { }
            try
            {
                foreach (var (path, blob) in files)
                {
                    _cancel.ThrowIfCancellationRequested();
                    Fetch(blob, Path.Combine(staging, path[prefix.Length..].Replace('/', Path.DirectorySeparatorChar)));
                }
                // An empty folder of the emulator's own (it makes one) gives way; one with anything in it never does.
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
                if (!Directory.Exists(folder)) Directory.Move(staging, folder);
            }
            finally { try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch (IOException) { } }
        }
        Progress.End();
        if (only != null) SyncBios.Forget(wanted.Keys.Concat(firmware.SelectMany(f => f.Files.Keys)));
    }

    private string Download(Dictionary<string, SyncBlob> files)
    {
        var folder = Path.Combine(_scratch, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        foreach (var (key, blob) in files) Fetch(blob, Path.Combine(folder, key));
        return folder;
    }

    // MARK: Revisions

    private static bool Same(Dictionary<string, SyncBlob>? a, Dictionary<string, SyncBlob>? b)
    {
        a ??= new();
        b ??= new();
        return a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var other) && other == pair.Value);
    }

    private static bool Includes(SaveRevision a, SaveRevision b) =>
        b.Clock.All(pair => (a.Clock.TryGetValue(pair.Key, out var tick) ? tick : 0) >= pair.Value);

    private static Dictionary<Guid, ulong> JoinedClock(IEnumerable<SaveRevision> versions)
    {
        var result = new Dictionary<Guid, ulong>();
        foreach (var version in versions)
            foreach (var (device, tick) in version.Clock)
                result[device] = Math.Max(result.TryGetValue(device, out var t) ? t : 0, tick);
        return result;
    }

    private static List<SaveRevision> Heads(List<SaveRevision> versions) =>
        versions.Where(v => !versions.Any(o => o.Id != v.Id && Includes(o, v) && !Includes(v, o)))
            .OrderBy(v => Upper(v.Id), StringComparer.Ordinal).ToList();

    private List<SaveRevision> HeadsFor(string key, string slot)
    {
        var all = _catalogs.Values.Where(c => c.Writer != _writer)
            .Select(c => c.Saves.TryGetValue(key, out var slots) && slots.TryGetValue(slot, out var r) ? r : null)
            .Append(Own(key, slot))
            .OfType<SaveRevision>().ToList();
        return Heads(all);
    }

    private SaveRevision Record(Dictionary<string, SyncBlob> files, DateTime date, string key, string slot, IEnumerable<SaveRevision> parents)
    {
        var clock = JoinedClock(parents);
        var previous = Own(key, slot) is { } r && r.Clock.TryGetValue(_writer, out var t) ? t : 0;
        clock[_writer] = Math.Max(clock.TryGetValue(_writer, out var c) ? c : 0, previous) + 1;
        return new SaveRevision(Guid.NewGuid(), _writer, _deviceName, clock, date, files);
    }

    private SaveRevision? Seen(string key, string slot) =>
        _journal.Seen.TryGetValue(key, out var slots) && slots.TryGetValue(slot, out var r) ? r : null;

    private void SetSeen(string key, string slot, SaveRevision revision)
    {
        if (!_journal.Seen.TryGetValue(key, out var slots)) _journal.Seen[key] = slots = new();
        slots[slot] = revision;
    }

    private void SetOwn(string key, string slot, SaveRevision revision, SyncedGame? game)
    {
        // The saves of a game whose files aren't in the folder go in saves.json: a list may only name games that are.
        var only = game != null && !_listed.ContainsKey(key);
        if (game != null && !only) _own.Games[key] = game;
        var saves = only ? _onlySaves : _own.Saves;
        if (!saves.TryGetValue(key, out var slots)) saves[key] = slots = new();
        slots[slot] = revision;
    }

    // MARK: One pass

    /// `Again`: a save changed here while the sync ran, so it was left alone; another pass records it.
    public sealed record Result(List<SyncConflict> Conflicts, int Uploaded, int Restored, SyncReady Ready, bool Again = false);

    /// The game being played at this moment: one can start after the sync did.
    public Func<Guid?> PlayingNow = () => null;
    private bool _again;

    /// Whether a save is still what this pass recorded: one written since would be lost if another device's replaced it.
    private bool Unchanged(string title, IReadOnlyDictionary<string, SyncBlob> recorded, Func<Dictionary<string, SyncBlob>?> now)
    {
        try { if (Same(now() ?? new(), recorded.ToDictionary(p => p.Key, p => p.Value))) return true; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("sync: " + error.Message); }
        Log.Write("sync: left alone, as it changed during the sync: " + title);
        _again = true;
        return false;
    }

    /// `busy`: games being played, whose saves are left alone this time.
    /// Games and bytes sent or fetched, for the bar and the line shown while syncing.
    public readonly SyncProgress Progress = new();

    /// `send`: this PC's games the player chose to put in the cloud library for their other devices.
    public Result Run(IReadOnlyList<Game> games, ISet<Guid> busy, SyncChoice? choice, Action<string> status, ISet<Guid>? send = null, SyncAsk? ask = null)
    {
        _ask = ask ?? new SyncAsk();
        Directory.CreateDirectory(_scratch);
        try { return Pass(games, busy, choice, status, send ?? new HashSet<Guid>()); }
        finally
        {
            try { Directory.Delete(_scratch, recursive: true); } catch (IOException) { }
            _journal.Fingerprints = _journal.Fingerprints.Where(p => _seenPrints.Contains(p.Key) || File.Exists(p.Key)).ToDictionary(p => p.Key, p => p.Value);
            _journal.Save(_journalPath);
        }
    }

    /// Whether a game can go to an iPhone or iPad: one file (a .cue's tracks or a game folder would arrive incomplete)
    /// of a console the phone plays.
    public static bool CanSend(Game game) =>
        game.System is not (GameSystem.ps3 or GameSystem.xbox360 or GameSystem.xbox or GameSystem.nintendoSwitch2)
        && File.Exists(game.Path)
        && Path.GetExtension(game.Path).ToLowerInvariant() is not (".cue" or ".gdi" or ".m3u" or ".ccd" or ".toc" or ".mds" or ".plist");

    private Result Pass(IReadOnlyList<Game> games, ISet<Guid> busy, SyncChoice? choice, Action<string> status, ISet<Guid> send)
    {
        status("Checking cloud library");
        foreach (var game in games) _games[game.Id] = game;
        SyncLog.Write("sync started");
        ForgetDevices();
        ReadCatalogs();
        ReadSides(_catalogFolders);
        var ready = new SyncReady();
        foreach (var other in _catalogs.Values.Where(c => c.Writer != _writer && c.OnRequest == null))
            ready.Older.Add(_deviceNames.GetValueOrDefault(other.Writer, "Another device"));
        if (_hosting && _ask.PairedPhones > _catalogs.Keys.Count(id => id != _writer)) ready.Older.Add("A paired phone that hasn't synced yet");
        var savesBefore = Copy(_onlySaves);
        var originalWire = SyncWire.Catalog(_own);
        var original = SyncLibrary.ParseCatalog(JsonDocument.Parse(originalWire).RootElement);
        // The devices forgotten here, so every other device knows their lists left on purpose.
        foreach (var (device, last) in _journal.Forgotten)
            _own.Forgotten[device] = Math.Max(last, _own.Forgotten.TryGetValue(device, out var had) ? had : 0);
        var ownSides = _own.Saves.TryGetValue(SyncCatalog.ConsoleKey, out var ownConsole)
            ? ownConsole.Where(p => p.Key == ConsoleStorage.Miis || ConsoleStorage.IsExtdata(p.Key)).SelectMany(p => p.Value.Files.Values).Select(b => b.Hash).ToHashSet()
            : new HashSet<string>();
        // A game served from this PC's own file that has gone or changed isn't in the folder any more: off the list, its
        // saves beside it, unless another device lists it too.
        if (_hosting)
            foreach (var (key, game) in _own.Games.ToList())
            {
                if (game.Files.Values.All(b => !Missing(b)) || _catalogs.Values.Any(c => c.Writer != _writer && c.Games.ContainsKey(key))) continue;
                _own.Games.Remove(key);
                if (_own.Saves.Remove(key, out var slots)) _onlySaves[key] = slots;
            }
        _listed = new();
        foreach (var catalog in _catalogs.Values.Select(c => c.Writer == _writer ? _own : c).OrderBy(c => Upper(c.Writer), StringComparer.Ordinal))
            foreach (var (key, game) in catalog.Games) _listed.TryAdd(key, game);
        var library = new Dictionary<string, SyncedGame>(_listed);

        // Games the player chose to send: into Games/ in pieces, and into this PC's catalog, so other devices list them.
        // Pieces already there are skipped, so a big game that was interrupted carries on next time.
        var toSend = new List<(Game Game, SyncedGame Entry, SyncBlob Blob, string Key)>();
        foreach (var game in games)
        {
            if (!send.Contains(game.Id) || !CanSend(game)) continue;
            _cancel.ThrowIfCancellationRequested();
            status("Checking " + game.DisplayTitle);
            var blob = Fingerprint(new FileInfo(game.Path));
            var key = SyncLibrary.SingleFileKey(game.System.RawValue(), blob.Hash);
            var entry = library.TryGetValue(key, out var known) ? known : Entry(game, blob);
            if (entry.Files.Count == 1) toSend.Add((game, entry, blob, key));
        }
        var sendGames = new SortedSet<string>(toSend.Select(t => t.Key), StringComparer.Ordinal);
        // The rest is offered, and goes up when another device asks for it.
        var offered = Offered(games, send, busy.Count == 0, status, ready);
        foreach (var key in sendGames) offered.Remove(key);
        foreach (var key in OtherSides.SelectMany(s => s.Sides.Wants?.Games ?? new()).Distinct().ToList())
            if (offered.Remove(key, out var wanted)) toSend.Add((wanted.Game, wanted.Entry, wanted.Entry.Files.Values.First(), key));
        var pending = toSend.Where(t => Missing(t.Blob)).ToList();
        Progress.Begin("Sending", pending.Count, pending.Sum(t => t.Blob.Size));
        foreach (var (game, entry, blob, key) in toSend)
        {
            if (Missing(blob)) LookAgain();
            if (Missing(blob))
            {
                Progress.Next(entry.Title);
                Upload(entry.Files, new Dictionary<string, string> { [entry.Files.Keys.First()] = game.Path },
                    (file, b) => SyncLayout.Game(entry.System, entry.Title, file, b.Hash), snapshot: false, serve: true);
            }
            if (!_listed.ContainsKey(key)) { _own.Games[key] = entry; library[key] = entry; _listed[key] = entry; }
        }
        Progress.End();
        var moved = MoveSaves();
        foreach (var (key, offer) in offered) library.TryAdd(key, offer.Entry);
        foreach (var (_, sides) in OtherSides)
            foreach (var (key, game) in sides.Offers?.Games ?? new()) library.TryAdd(key, game);

        // BIOS, Switch keys and firmware, and PS3 system software: this PC's own, for its other devices.
        var sendFiles = PublishBios(status, hold: ready.Older.Count == 0 && !SystemFilesEveryTime);
        PublishExtraFiles(games, status);
        WantAllFiles();

        // This PC's games that the cloud library has, matched by contents. Only files of a size some cloud game has
        // are hashed, so a large library costs nothing here.
        var sizes = library.Values.Where(g => g.Files.Count == 1 && g.CopyId == null)
            .Select(g => (g.System, g.Files.Values.First().Size)).ToHashSet();
        // A console's discs are often all one size, so a game that is only offered would mean reading them all: some each time.
        var listedSizes = _listed.Values.Where(g => g.Files.Count == 1 && g.CopyId == null).Select(g => (g.System, g.Files.Values.First().Size)).ToHashSet();
        var reading = System.Diagnostics.Stopwatch.StartNew();
        var ids = new Dictionary<string, Guid>();
        foreach (var game in games)
        {
            _cancel.ThrowIfCancellationRequested();
            if (!File.Exists(game.Path)) continue;
            var info = new FileInfo(game.Path);
            if (!sizes.Contains((game.System.RawValue(), info.Length))) continue;
            if (!listedSizes.Contains((game.System.RawValue(), info.Length)) && Known(game, info) == null && (busy.Count > 0 || reading.Elapsed > TimeSpan.FromSeconds(60)))
            {
                ready.Unread++;
                continue;
            }
            status("Checking " + game.DisplayTitle);
            var blob = Known(game, info) ?? Fingerprint(info);
            var key = SyncLibrary.SingleFileKey(game.System.RawValue(), blob.Hash);
            if (!library.ContainsKey(key) || ids.ContainsKey(key)) continue;
            if (_journal.Installed.TryGetValue(key, out var was) && was != game.Id) _journal.Seen.Remove(key);
            ids[key] = game.Id;
            _journal.Installed[key] = game.Id;
            if (busy.Count == 0) KeepOne(blob, game.Path);
        }

        var uploaded = 0;
        var local = new Dictionary<string, Dictionary<string, LocalFiles>>();
        var allSlots = new Dictionary<string, SortedSet<string>>();
        foreach (var (key, id) in ids)
        {
            if (busy.Contains(id)) continue;
            var slots = Slots(id);
            local[key] = slots;
            var names = new SortedSet<string>(slots.Keys, StringComparer.Ordinal);
            foreach (var catalog in _catalogs.Values)
                if (catalog.Saves.TryGetValue(key, out var remote)) names.UnionWith(remote.Keys.Where(n => Here(n, id)));
            if (_journal.Seen.TryGetValue(key, out var seenSlots)) names.UnionWith(seenSlots.Keys.Where(n => Here(n, id)));
            allSlots[key] = names;
            foreach (var name in names)
            {
                _cancel.ThrowIfCancellationRequested();
                var current = slots.TryGetValue(name, out var files) ? files : new LocalFiles();
                var game = library[key];
                string Naming(string file, SyncBlob blob) =>
                    SyncLayout.Save(game.System, game.Title, name, file, _deviceName, current.Date, blob.Hash);
                var basis = Seen(key, name);
                var versions = HeadsFor(key, name);
                var published = Own(key, name);
                if (published != null && Same(published.Files, current.Blobs) && current.Blobs.Values.Any(Missing))
                    Upload(current.Blobs, current.Paths, Naming);
                var alreadyPublished = published != null && Same(published.Files, current.Blobs) && !(basis != null && Includes(basis, published));
                // The save here came from a device whose list is gone (it was forgotten), and no list left knows of it: it is
                // listed again as following that version, or an older save still in the folder would replace it.
                var known = JoinedClock(versions);
                var unlisted = basis != null && !(versions.Count == 0 && current.Blobs.Count == 0)
                    && basis.Clock.Any(pair => (known.TryGetValue(pair.Key, out var tick) ? tick : 0) < pair.Value);
                if ((unlisted || !Same(current.Blobs, basis?.Files)) && Valid(name, current.Blobs) && (current.Blobs.Count > 0 || basis != null)
                    && !alreadyPublished && !versions.Any(v => Same(v.Files, current.Blobs)))
                {
                    status("Uploading " + SlotTitle(name) + " of " + game.Title);
                    Upload(current.Blobs, current.Paths, Naming);
                    SetOwn(key, name, Record(current.Blobs, current.Blobs.Count == 0 ? DateTime.UtcNow : current.Date, key, name,
                        basis != null ? new[] { basis } : Array.Empty<SaveRevision>()), game);
                    uploaded++;
                }
                if (choice != null && choice.Conflict.Game == key && choice.Conflict.Slot == name)
                {
                    var now = HeadsFor(key, name);
                    if (now.Select(v => v.Id).ToHashSet().SetEquals(choice.Conflict.Heads) && now.FirstOrDefault(v => v.Id == choice.VersionId) is { } selected)
                        SetOwn(key, name, Record(selected.Files, selected.Date, key, name, now), game);
                }
            }
        }

        // Console storage (P4): memory cards and title saves, under the catalog's console-saves entry. Not while a game is
        // being played, whose emulator may have them open.
        (Dictionary<string, LocalFiles> Local, SortedSet<string> Names)? console = null;
        if (busy.Count == 0) console = ConsoleUploads(choice, status, ref uploaded);

        ready.InLibrary.UnionWith(ids.Keys);
        ready.Play = SyncPlay(games, ids);
        FindReady(ready, library, (key, game) => ids.ContainsKey(key) || Downloaded(game));
        var tidy = WriteSides(offered.ToDictionary(p => p.Key, p => p.Value.Entry), sendGames, sendFiles, ready, savesBefore, moved);

        PublishConsoleCatalogs();
        if (SyncWire.Catalog(_own).AsSpan().SequenceEqual(originalWire) is false
            // Written by an older build in a form this one doesn't write (one the iPhone app couldn't read).
            || (_ownStored != null && !_ownStored.AsSpan().SequenceEqual(originalWire))
            || (_catalogs.ContainsKey(_writer) && original.Format != SyncLibrary.CurrentFormat)
            || _ownCatalogFiles.Count > 1
            || (_ownCatalogFiles.Count == 1 && !_ownCatalogFiles[0].StartsWith("Devices/" + SyncLayout.Clean(_deviceName, "Device") + " [", StringComparison.Ordinal)))
        {
            _own = _own with { Generation = _own.Generation + 1 };
            Publish();
            _journal.Generations[_writer] = _own.Generation;
            _journal.Save(_journalPath);
        }
        tidy();

        // Other devices' BIOS files this PC doesn't have yet (never replacing one it has), when the player wants them all.
        try { if (AllSystemFiles || SystemFilesEveryTime) InstallBios(status); }
        catch (Exception error) when (error is SyncException or IOException or UnauthorizedAccessException) { Log.Write("sync: BIOS: " + error.Message); }
        // Other devices' texture packs and manuals, into the emulators' folders and Manuals.
        try { InstallExtraFiles(games, status); }
        catch (Exception error) when (error is SyncException or IOException or UnauthorizedAccessException) { Log.Write("sync: extras: " + error.Message); }

        // Apply what other devices changed.
        var conflicts = new List<SyncConflict>();
        var restored = 0;
        foreach (var (key, names) in allSlots)
        {
            var id = ids[key];
            foreach (var name in names)
            {
                _cancel.ThrowIfCancellationRequested();
                var versions = HeadsFor(key, name);
                if (versions.Count == 0) continue;
                var winner = versions[0];
                var current = local[key].TryGetValue(name, out var files) ? files.Blobs : new();
                if (!versions.All(v => Same(v.Files, winner.Files)))
                {
                    conflicts.Add(new SyncConflict(key, name, library[key].Title, versions));
                    if (versions.FirstOrDefault(v => Same(v.Files, current)) is { } match) SetSeen(key, name, match);
                    continue;
                }
                winner = winner with { Clock = JoinedClock(versions) };
                if (!Same(winner.Files, current))
                {
                    status("Restoring " + SlotTitle(name) + " of " + library[key].Title);
                    var staged = Download(winner.Files);
                    try
                    {
                        // Being played since the sync began: the sync after it records what it saves.
                        if (PlayingNow() == id) continue;
                        if (!Unchanged(SlotTitle(name) + " of " + library[key].Title, current, () => Slots(id).GetValueOrDefault(name)?.Blobs)) continue;
                        Install(name, id, winner, staged);
                        // The Saves screen's "From <device>" (Texel's SaveOrigins).
                        if (IsState(name)) Emulation.SaveOrigins.Record(id, name, winner.Writer == _writer || string.IsNullOrEmpty(winner.DeviceName) ? null : winner.DeviceName, winner.Date);
                    }
                    finally { try { Directory.Delete(staged, recursive: true); } catch (IOException) { } }
                    restored++;
                }
                SetSeen(key, name, winner);
                _journal.Save(_journalPath);
            }
        }

        if (console != null) restored += ConsoleRestores(console.Value.Local, console.Value.Names, conflicts, status);

        // Retire save files this PC no longer uses and no device names any more (games are shared and kept).
        static IEnumerable<string> Hashes(SyncCatalog catalog) => catalog.Saves.Values.SelectMany(s => s.Values).SelectMany(r => r.Files.Values).Select(b => b.Hash);
        static IEnumerable<string> OnlyHashes(Dictionary<string, Dictionary<string, SaveRevision>> saves) =>
            saves.Values.SelectMany(s => s.Values).SelectMany(r => r.Files.Values).Select(b => b.Hash);
        var retired = Hashes(original).ToHashSet();
        retired.UnionWith(ownSides);
        retired.UnionWith(OnlyHashes(savesBefore));
        retired.ExceptWith(Hashes(_own));
        retired.ExceptWith(OnlyHashes(_onlySaves));
        foreach (var catalog in _catalogs.Values.Where(c => c.Writer != _writer))
        {
            retired.ExceptWith(Hashes(catalog));
            retired.ExceptWith(catalog.Games.Values.SelectMany(g => g.Files.Values).Select(b => b.Hash));
            retired.ExceptWith(catalog.Extras.Values.SelectMany(e => e.Values).Select(b => b.Hash));
        }
        foreach (var catalog in _miiCatalogs.Values.Concat(_extdataCatalogs.Values).Where(c => c.Writer != _writer)) retired.ExceptWith(Hashes(catalog));
        foreach (var relative in _objects.ToList())
        {
            var basePath = Base(relative).Base;
            if (!basePath.StartsWith("Saves/", StringComparison.Ordinal)) continue;
            var hash = SyncLibrary.HashInName(basePath[(basePath.LastIndexOf('/') + 1)..]);
            if (hash == null || !retired.Contains(hash)) continue;
            try { File.Delete(Full(relative)); _objects.Remove(relative); SyncLog.Write("delete " + relative); } catch (IOException) { }
        }
        // Whatever the cloud app itself downloaded to C: goes back too: the sync folder there keeps only names.
        if (_onSystemDrive && CloudFiles.HasPlaceholders(_root)) CloudFiles.FreeFolder(_root);
        if (!_objects.Contains(SyncLayout.ReadMe))
            try { File.WriteAllText(Full(SyncLayout.ReadMe), SyncLayout.ReadMeText); } catch (IOException) { }
        SyncLog.Write($"sync finished: {uploaded} uploaded, {restored} restored, {conflicts.Count} conflicts");
        return new Result(conflicts.OrderBy(c => c.Title).ThenBy(c => c.Slot, StringComparer.Ordinal).ToList(), uploaded, restored, ready, _again);
    }

    // MARK: Wii Miis and 3DS extra data

    private string DeviceFolder => $"Devices/{SyncLayout.Clean(_deviceName, "Device")} [{Upper(_writer)}]/";

    /// This PC's Wii Mii data and 3DS extra data, each in a catalog of its own beside the main one, as the iPhone writes
    /// them (its main catalog holds neither). Written only when they changed, or to move them to this PC's folder.
    private void PublishConsoleCatalogs()
    {
        var console = _own.Saves.TryGetValue(SyncCatalog.ConsoleKey, out var slots) ? slots : new();
        void Retire(string kind, string name)
        {
            foreach (var old in _ownSideCatalogs.Where(f => f.Kind == kind && f.Path != name).ToList())
            {
                try { File.Delete(Full(old.Path)); _objects.Remove(old.Path); } catch (IOException) { }
                _ownSideCatalogs.Remove(old);
            }
            if (!_ownSideCatalogs.Contains((kind, name))) _ownSideCatalogs.Add((kind, name));
        }
        if (console.TryGetValue(ConsoleStorage.Miis, out var miis))
        {
            var name = DeviceFolder + "miis.json";
            var had = _miiCatalogs.TryGetValue(_writer, out var side) && side.Saves.TryGetValue(SyncCatalog.ConsoleKey, out var s) && s.TryGetValue(ConsoleStorage.Miis, out var r) ? r : null;
            if (had?.Id != miis.Id || _ownSideCatalogs.Any(f => f.Kind == "miis" && f.Path != name))
            {
                if (miis.Files.Values.Any(Missing)) throw new SyncException("Some cloud files have not arrived yet. Sync again when the provider has finished transferring them.");
                var generation = miis.Clock.TryGetValue(_writer, out var tick) ? tick : 1;
                var catalog = new SyncCatalog(SyncLibrary.CurrentFormat, generation, _writer, new(),
                    new() { [SyncCatalog.ConsoleKey] = new() { [ConsoleStorage.Miis] = miis } });
                WriteAtomically(name, SyncWire.Catalog(catalog, side: true));
                _miiCatalogs[_writer] = catalog;
                Retire("miis", name);
                _journal.MiiGenerations[_writer] = generation;
                _journal.Save(_journalPath);
            }
        }
        var extdata = console.Where(p => ConsoleStorage.IsExtdata(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        if (extdata.Count > 0)
        {
            var name = DeviceFolder + "3ds-extdata.json";
            var had = _extdataCatalogs.TryGetValue(_writer, out var side) && side.Saves.TryGetValue(SyncCatalog.ConsoleKey, out var s)
                ? s.Where(p => ConsoleStorage.IsExtdata(p.Key)).ToDictionary(p => p.Key, p => p.Value.Id) : new Dictionary<string, Guid>();
            if (had.Count != extdata.Count || extdata.Any(p => !had.TryGetValue(p.Key, out var id) || id != p.Value.Id)
                || _ownSideCatalogs.Any(f => f.Kind == "extdata" && f.Path != name))
            {
                var generation = (side?.Generation ?? 0) + 1;
                var catalog = new SyncCatalog(SyncLibrary.CurrentFormat, generation, _writer, new(), new() { [SyncCatalog.ConsoleKey] = extdata });
                WriteAtomically(name, SyncWire.Catalog(catalog, side: true));
                _extdataCatalogs[_writer] = catalog;
                Retire("extdata", name);
                _journal.ExtdataGenerations[_writer] = generation;
                _journal.Save(_journalPath);
            }
        }
    }

    // MARK: Forgetting a device

    /// Takes the forgotten devices' lists out of the folder (the iPhone's CloudSync.removeLists), noting first how far
    /// each had got, so a device that finds a list gone knows why. Game files stay. If a device syncs again, it comes back.
    private void ForgetDevices()
    {
        if (Forget.Count == 0 || !Directory.Exists(_root)) return;
        foreach (var id in Forget.Where(d => d != _writer))
        {
            _cancel.ThrowIfCancellationRequested();
            var last = _journal.Generations.TryGetValue(id, out var known) ? known : 0;
            var lists = SyncLibrary.CatalogFiles(_root).Where(c => c.id == id).Select(c => c.path).ToList();
            foreach (var list in lists)
                try
                {
                    using var document = JsonDocument.Parse(File.ReadAllBytes(list));
                    var catalog = SyncLibrary.ParseCatalog(document.RootElement);
                    if (catalog.Writer != id) continue;
                    last = Math.Max(last, catalog.Generation);
                    // The devices it had forgotten itself: a third device that hasn't synced since would wait for them again.
                    foreach (var (other, generation) in catalog.Forgotten.Where(f => f.Key != Upper(_writer)))
                        _journal.Forgotten[other] = Math.Max(generation, _journal.Forgotten.TryGetValue(other, out var g) ? g : 0);
                }
                catch (Exception error) when (error is IOException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { }
            _journal.Forgotten[Upper(id)] = Math.Max(last, _journal.Forgotten.TryGetValue(Upper(id), out var noted) ? noted : 0);
            _journal.Save(_journalPath);
            lists.AddRange(SyncLibrary.SideCatalogFiles(_root).Where(c => c.id == id).Select(c => c.path));
            foreach (var list in lists) File.Delete(list);
            // The small files beside them last: a list still there would be waiting for them.
            foreach (var folder in lists.Select(l => Path.GetDirectoryName(l)).OfType<string>().Distinct()
                         .Where(f => Path.GetFileName(Path.GetDirectoryName(f)) == "Devices"))
            {
                foreach (var side in SyncSides.Names.Select(n => Path.Combine(folder, n)).Where(File.Exists)) File.Delete(side);
                if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
            }
            _journal.Generations.Remove(id);
            _journal.MiiGenerations.Remove(id);
            _journal.ExtdataGenerations.Remove(id);
            _journal.Save(_journalPath);
            Forgot.Add(id);
            Log.Write($"sync: forgot device {Upper(id)}: {lists.Count} lists removed");
            SyncLog.Write($"forgot device {Upper(id)}: {lists.Count} lists removed");
        }
    }

    // MARK: Console storage

    /// This PC's console saves (ConsoleStorage) published as revisions of the console-saves entry, as the iPhone does
    /// for its own. Returns what is here and every slot name, for ConsoleRestores.
    private (Dictionary<string, LocalFiles> Local, SortedSet<string> Names) ConsoleUploads(SyncChoice? choice, Action<string> status, ref int uploaded)
    {
        const string key = SyncCatalog.ConsoleKey;
        var local = new Dictionary<string, LocalFiles>(StringComparer.Ordinal);
        foreach (var (slot, files) in ConsoleStorage.Slots())
        {
            _cancel.ThrowIfCancellationRequested();
            var entry = new LocalFiles();
            foreach (var (name, path) in files) Include(path, name, entry);
            local[slot] = entry;
        }
        var names = new SortedSet<string>(local.Keys, StringComparer.Ordinal);
        foreach (var catalog in _catalogs.Values)
            if (catalog.Saves.TryGetValue(key, out var remote)) names.UnionWith(remote.Keys.Where(ConsoleStorage.Known));
        if (_journal.Seen.TryGetValue(key, out var seenSlots)) names.UnionWith(seenSlots.Keys.Where(ConsoleStorage.Known));
        foreach (var name in names)
        {
            _cancel.ThrowIfCancellationRequested();
            var current = local.TryGetValue(name, out var files) ? files : new LocalFiles();
            string Naming(string file, SyncBlob blob) => SyncLayout.ConsoleSave(name, file, _deviceName, current.Date, blob.Hash);
            var basis = Seen(key, name);
            var versions = HeadsFor(key, name);
            var published = Own(key, name);
            if (published != null && Same(published.Files, current.Blobs) && current.Blobs.Values.Any(Missing))
                Upload(current.Blobs, current.Paths, Naming);
            var alreadyPublished = published != null && Same(published.Files, current.Blobs) && !(basis != null && Includes(basis, published));
            if (!Same(current.Blobs, basis?.Files) && ConsoleStorage.Valid(name, current.Blobs) && (current.Blobs.Count > 0 || basis != null)
                && !alreadyPublished && !versions.Any(v => Same(v.Files, current.Blobs)))
            {
                status("Uploading " + ConsoleStorage.Title(name));
                Upload(current.Blobs, current.Paths, Naming);
                SetOwn(key, name, Record(current.Blobs, current.Blobs.Count == 0 ? DateTime.UtcNow : current.Date, key, name,
                    basis != null ? new[] { basis } : Array.Empty<SaveRevision>()), null);
                uploaded++;
            }
            if (choice != null && choice.Conflict.Game == key && choice.Conflict.Slot == name)
            {
                var now = HeadsFor(key, name);
                if (now.Select(v => v.Id).ToHashSet().SetEquals(choice.Conflict.Heads) && now.FirstOrDefault(v => v.Id == choice.VersionId) is { } selected)
                    SetOwn(key, name, Record(selected.Files, selected.Date, key, name, now), null);
            }
        }
        return (local, names);
    }

    /// Other devices' console saves put in place here, or offered as a conflict when two changed apart.
    private int ConsoleRestores(Dictionary<string, LocalFiles> local, SortedSet<string> names, List<SyncConflict> conflicts, Action<string> status)
    {
        const string key = SyncCatalog.ConsoleKey;
        var restored = 0;
        foreach (var name in names)
        {
            _cancel.ThrowIfCancellationRequested();
            var versions = HeadsFor(key, name);
            if (versions.Count == 0) continue;
            var winner = versions[0];
            var current = local.TryGetValue(name, out var files) ? files.Blobs : new();
            if (!versions.All(v => Same(v.Files, winner.Files)))
            {
                conflicts.Add(new SyncConflict(key, name, "Console storage", versions));
                if (versions.FirstOrDefault(v => Same(v.Files, current)) is { } match) SetSeen(key, name, match);
                continue;
            }
            if (!ConsoleStorage.Valid(name, winner.Files)) continue;
            winner = winner with { Clock = JoinedClock(versions) };
            if (!Same(winner.Files, current))
            {
                status("Restoring " + ConsoleStorage.Title(name));
                var staged = Download(winner.Files);
                try
                {
                    // An emulator may have these open by now.
                    if (PlayingNow() != null) return restored;
                    if (!Unchanged(ConsoleStorage.Title(name), current, () =>
                    {
                        if (!ConsoleStorage.Slots().TryGetValue(name, out var there)) return null;
                        var entry = new LocalFiles();
                        foreach (var (file, path) in there) Include(path, file, entry);
                        return entry.Blobs;
                    })) continue;
                    ConsoleStorage.Install(name, winner, staged);
                }
                catch (SyncException error)
                {
                    // A Switch save of a game that hasn't saved here yet: it comes over once it has.
                    Log.Write("sync: " + ConsoleStorage.Title(name) + ": " + error.Message);
                    Warnings.Add(error.Message);
                    continue;
                }
                finally { try { if (Directory.Exists(staged)) Directory.Delete(staged, recursive: true); } catch (IOException) { } }
                restored++;
            }
            SetSeen(key, name, winner);
            _journal.Save(_journalPath);
        }
        return restored;
    }

    /// Puts a downloaded battery save or state in place, keeping the previous files if a step fails (SyncDisk.installSlot).
    private void Install(string slot, Guid game, SaveRevision revision, string staged)
    {
        if (ConsoleStorage.KnownGameSlot(slot))
        {
            ConsoleStorage.InstallGame(slot, _games.TryGetValue(game, out var known) ? known : throw new SyncException("The game for this save is unavailable."), revision, staged);
            return;
        }
        var destinations = slot == "battery"
            ? new[] { ("sav", BatteryPath(game)) }
            : new[] { ("state", Path.Combine(StateFolder(game), slot + ".state")), ("png", Path.Combine(StateFolder(game), slot + ".png")) };
        var undo = new List<(string target, string? backup)>();
        try
        {
            foreach (var (name, target) in destinations)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                string? backup = null;
                if (File.Exists(target))
                {
                    backup = Path.Combine(staged, ".previous-" + name);
                    File.Copy(target, backup, overwrite: true);
                }
                undo.Add((target, backup));
                if (revision.Files.ContainsKey(name))
                {
                    var file = Path.Combine(staged, name);
                    File.SetLastWriteTimeUtc(file, revision.Date);
                    File.Move(file, target, overwrite: true);
                }
                else if (backup != null) File.Delete(target);
            }
        }
        catch
        {
            foreach (var (target, backup) in Enumerable.Reverse(undo))
            {
                if (backup != null) File.Copy(backup, target, overwrite: true);
                else if (File.Exists(target)) File.Delete(target);
            }
            throw;
        }
    }

    public static string SlotTitle(string name) =>
        name == "battery" ? "Battery save"
        : name.StartsWith("manual-", StringComparison.Ordinal) ? "Save slot " + name["manual-".Length..]
        : name.StartsWith("auto-", StringComparison.Ordinal) ? "Auto save " + name["auto-".Length..]
        : ConsoleStorage.Known(name) || ConsoleStorage.KnownGameSlot(name) ? ConsoleStorage.Title(name)
        : name;

    // MARK: Cloud games

    /// Downloads a cloud game into the data folder (Games\<console>\), checked against its hashes. Returns the file to
    /// add to the library.
    public string DownloadGame(SyncedGame game, Action<string> status)
    {
        Directory.CreateDirectory(_scratch);
        try
        {
            ReadCatalogs();
            var folder = GameFolder(game);
            Progress.Begin("Downloading", 1, game.Files.Values.Sum(b => b.Size));
            Progress.Next(game.Title);
            foreach (var (path, blob) in game.Files)
            {
                if (!SafePath(path)) throw new SyncException("Invalid file path in the cloud library.");
                var target = Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(target) && new FileInfo(target).Length == blob.Size && Hash(target) == blob) Progress.Add(blob.Size, skipped: true);
                else Fetch(blob, target);
                // Read through and the same: this PC keeps this copy only.
                if (SecondCopy(blob) is string second) Serve(second, blob, target);
            }
            Progress.End();
            return Path.Combine(folder, game.Launch.Replace('/', Path.DirectorySeparatorChar));
        }
        finally
        {
            try { Directory.Delete(_scratch, recursive: true); } catch (IOException) { }
            _journal.Save(_journalPath);
        }
    }

    private static string GameFolder(SyncedGame game)
    {
        var system = Enum.TryParse<GameSystem>(game.System, out var s) ? s.Name() : game.System;
        var folder = Path.Combine(AppPaths.Root, "Games", SyncLayout.Clean(system, "Other"));
        return game.Files.Count > 1 ? Path.Combine(folder, SyncLayout.Clean(game.Title, "Game")) : folder;
    }

    /// Whether a game's files are all where DownloadGame puts them, by size.
    public static bool Downloaded(SyncedGame game)
    {
        var folder = GameFolder(game);
        return game.Files.Count > 0 && Directory.Exists(folder) && game.Files.All(f => SafePath(f.Key)
            && new FileInfo(Path.Combine(folder, f.Key.Replace('/', Path.DirectorySeparatorChar))) is { Exists: true } file && file.Length == f.Value.Size);
    }

    /// Whether a sync brings every system file this PC is missing, rather than only the ones marked.
    public bool AllSystemFiles;
    /// The player's own BIOS, system files, keys and firmware go up with every sync and come down by themselves, as on
    /// the phones (the owner's choice for Google Drive). Only files a device doesn't have come in; none is replaced.
    public bool SystemFilesEveryTime;

    /// Brings the system files the player marked (SyncConsoles.Group names).
    public void DownloadSystemFiles(ISet<string> chosen, Action<string> status)
    {
        Directory.CreateDirectory(_scratch);
        try
        {
            ReadCatalogs();
            InstallBios(status, chosen);
        }
        finally
        {
            Progress.End();
            try { Directory.Delete(_scratch, recursive: true); } catch (IOException) { }
            _journal.Save(_journalPath);
        }
    }

    public static bool SafePath(string path)
    {
        var parts = path.Split('/');
        return parts.Length > 0 && !path.Contains('\\') && !path.Contains('\0') && !path.Contains(':')
            && parts.All(p => p.Length > 0 && !p.StartsWith('.') && Encoding.UTF8.GetByteCount(p) <= 255);
    }
}

/// How far a sync's game transfers are: which game of how many, how many bytes, and a rough time left from the speed
/// so far. Only games count; saves are small and quick.
public sealed class SyncProgress
{
    /// The line to show (null: keep the current one) and how far along, 0...1 (null: no bar).
    public Action<string?, double?>? Report;
    private string _verb = "", _title = "";
    private int _games, _game;
    private long _total, _done, _moved;
    private DateTime _start;
    private bool _active;

    public void Begin(string verb, int games, long bytes)
    {
        (_verb, _games, _game, _total, _done, _moved, _start, _active) = (verb, games, 0, bytes, 0, 0, DateTime.UtcNow, games > 0);
    }

    public void Next(string title)
    {
        if (!_active) return;
        _game = Math.Min(_game + 1, _games);
        _title = title;
        Send();
    }

    /// `skipped`: bytes already in place (an earlier sync sent them), which count as done but not toward the speed.
    public void Add(long bytes, bool skipped = false)
    {
        if (!_active) return;
        _done += bytes;
        if (!skipped) _moved += bytes;
        Send();
    }

    public void End()
    {
        if (!_active) return;
        _active = false;
        Report?.Invoke(null, null);
    }

    private void Send()
    {
        var parts = new List<string> { $"{_verb} {_title}", $"game {_game} of {_games}" };
        if (_total > 0) parts.Add($"{Models.Game.FormatBytes(_done)} of {Models.Game.FormatBytes(_total)}");
        parts.AddRange(Left(_total, _done, _moved, DateTime.UtcNow - _start) is string left ? new[] { left } : Array.Empty<string>());
        Report?.Invoke(string.Join(" · ", parts), _total > 0 ? Math.Min(1, (double)_done / _total) : null);
    }

    /// "about 4 min left", once there's enough to judge the speed by.
    public static string? Left(long total, long done, long moved, TimeSpan elapsed)
    {
        if (moved < 4 << 20 || elapsed.TotalSeconds < 5 || total <= done) return null;
        var left = (total - done) / (moved / elapsed.TotalSeconds);
        if (left < 60) return "less than a minute left";
        var minutes = (int)Math.Round(left / 60);
        return minutes < 60 ? $"about {minutes} min left" : $"about {minutes / 60} h {minutes % 60} min left";
    }
}

public class SyncException : Exception
{
    public SyncException(string message) : base(message) { }
}

/// What this PC remembers between passes (SyncDisk.journal): catalog generations, which local game each cloud game is,
/// the revision of each slot last seen in place, and file hashes by size and time.
public sealed class SyncJournal
{
    public sealed record Print(string Hash, long Size, long Ticks);

    public Dictionary<Guid, ulong> Generations { get; set; } = new();
    public Dictionary<string, Guid> Installed { get; set; } = new();
    public Dictionary<string, Dictionary<string, SaveRevision>> Seen { get; set; } = new();
    public Dictionary<string, Print> Fingerprints { get; set; } = new();
    /// This PC's last published saves.json, to write it again if it is lost.
    public Dictionary<string, Dictionary<string, SaveRevision>> OnlySaves { get; set; } = new();
    /// Each device's last Wii Mii and 3DS extra data catalog seen, devices this PC forgot (upper-case ID → the last
    /// generation of their list), and each device's name, to say which one a missing list was.
    public Dictionary<Guid, ulong> MiiGenerations { get; set; } = new();
    public Dictionary<Guid, ulong> ExtdataGenerations { get; set; } = new();
    public Dictionary<string, ulong> Forgotten { get; set; } = new();
    public Dictionary<Guid, string> Names { get; set; } = new();

    public static SyncJournal Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new SyncJournal();
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = document.RootElement;
            var journal = new SyncJournal();
            foreach (var p in root.GetProperty("generations").EnumerateObject()) journal.Generations[Guid.Parse(p.Name)] = p.Value.GetUInt64();
            foreach (var p in root.GetProperty("installed").EnumerateObject()) journal.Installed[p.Name] = p.Value.GetGuid();
            foreach (var game in root.GetProperty("seen").EnumerateObject())
            {
                var slots = new Dictionary<string, SaveRevision>();
                foreach (var slot in game.Value.EnumerateObject()) slots[slot.Name] = SyncLibrary.ParseRevision(slot.Value);
                journal.Seen[game.Name] = slots;
            }
            foreach (var p in root.GetProperty("fingerprints").EnumerateObject())
                journal.Fingerprints[p.Name] = new Print(p.Value.GetProperty("hash").GetString()!, p.Value.GetProperty("size").GetInt64(), p.Value.GetProperty("ticks").GetInt64());
            if (root.TryGetProperty("onlySaves", out var only)) journal.OnlySaves = SyncLibrary.ParseSaves(only);
            if (root.TryGetProperty("miiGenerations", out var miis))
                foreach (var p in miis.EnumerateObject()) journal.MiiGenerations[Guid.Parse(p.Name)] = p.Value.GetUInt64();
            if (root.TryGetProperty("extdataGenerations", out var extdata))
                foreach (var p in extdata.EnumerateObject()) journal.ExtdataGenerations[Guid.Parse(p.Name)] = p.Value.GetUInt64();
            if (root.TryGetProperty("forgotten", out var forgotten))
                foreach (var p in forgotten.EnumerateObject()) journal.Forgotten[p.Name] = p.Value.GetUInt64();
            if (root.TryGetProperty("names", out var names))
                foreach (var p in names.EnumerateObject()) journal.Names[Guid.Parse(p.Name)] = p.Value.GetString() ?? "";
            return journal;
        }
        catch (Exception error)
        {
            // Starting over is safe: every slot is compared again and nothing is taken for a deletion without a record.
            Log.Write("sync journal: " + error.Message);
            return new SyncJournal();
        }
    }

    public void Save(string path)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteStartObject("generations");
            foreach (var (id, generation) in Generations) w.WriteNumber(id.ToString().ToUpperInvariant(), generation);
            w.WriteEndObject();
            w.WriteStartObject("installed");
            foreach (var (key, id) in Installed) w.WriteString(key, id.ToString().ToUpperInvariant());
            w.WriteEndObject();
            w.WriteStartObject("seen");
            foreach (var (key, slots) in Seen)
            {
                w.WriteStartObject(key);
                foreach (var (slot, revision) in slots) { w.WritePropertyName(slot); SyncWire.Revision(w, revision); }
                w.WriteEndObject();
            }
            w.WriteEndObject();
            w.WriteStartObject("fingerprints");
            foreach (var (key, print) in Fingerprints)
            {
                w.WriteStartObject(key);
                w.WriteString("hash", print.Hash);
                w.WriteNumber("size", print.Size);
                w.WriteNumber("ticks", print.Ticks);
                w.WriteEndObject();
            }
            w.WriteEndObject();
            w.WriteStartObject("onlySaves");
            SyncWire.Saves(w, OnlySaves);
            w.WriteEndObject();
            foreach (var (name, numbers) in new[] { ("miiGenerations", MiiGenerations), ("extdataGenerations", ExtdataGenerations) })
            {
                w.WriteStartObject(name);
                foreach (var (id, generation) in numbers) w.WriteNumber(id.ToString().ToUpperInvariant(), generation);
                w.WriteEndObject();
            }
            w.WriteStartObject("forgotten");
            foreach (var (id, generation) in Forgotten) w.WriteNumber(id, generation);
            w.WriteEndObject();
            w.WriteStartObject("names");
            foreach (var (id, name) in Names) w.WriteString(id.ToString().ToUpperInvariant(), name);
            w.WriteEndObject();
            w.WriteEndObject();
        }
        AtomicFile.Write(path, stream.ToArray());
    }
}

/// Catalogs written the way the iPhone's JSONDecoder reads them (SyncCatalog.Wire): UUIDs as upper-case strings, a
/// dictionary keyed by UUID as an array of alternating keys and values, dates as seconds since 1 January 2001.
public static class SyncWire
{
    /// `side`: a Wii Mii or 3DS extra data catalog, which keeps them. A main catalog leaves both out: they have catalogs
    /// of their own (the iPhone's main list may hold no 3DS extra data).
    public static byte[] Catalog(SyncCatalog catalog, bool side = false)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("format", catalog.Format);
            w.WriteNumber("generation", catalog.Generation);
            w.WriteString("writer", catalog.Writer.ToString().ToUpperInvariant());
            Games(w, catalog.Games);
            // Mii data goes back in its old place, as SyncCatalog.encode writes it.
            var saves = catalog.Saves.ToDictionary(p => p.Key, p => new Dictionary<string, SaveRevision>(p.Value));
            SaveRevision? miis = null;
            if (saves.TryGetValue(SyncCatalog.ConsoleKey, out var console))
            {
                if (console.Remove(ConsoleStorage.Miis, out var m) && side) miis = m;
                if (!side) foreach (var slot in console.Keys.Where(ConsoleStorage.IsExtdata).ToList()) console.Remove(slot);
                if (console.Count == 0) saves.Remove(SyncCatalog.ConsoleKey);
            }
            Saves(w, saves);
            if (miis != null) { w.WritePropertyName("wiiMiis"); Revision(w, miis); }
            if (catalog.Extras.Any(e => e.Value.Count > 0)) Extras(w, catalog.Extras);
            if (catalog.OnRequest is { } numbers)
            {
                w.WriteStartObject("onRequest");
                if (numbers.Wants is ulong wants) w.WriteNumber("wants", wants);
                if (numbers.Offers is ulong offers) w.WriteNumber("offers", offers);
                if (numbers.Saves is ulong only) w.WriteNumber("saves", only);
                w.WriteEndObject();
            }
            if (catalog.Forgotten.Count > 0)
            {
                w.WriteStartObject("forgotten");
                foreach (var (device, last) in catalog.Forgotten.OrderBy(p => p.Key, StringComparer.Ordinal)) w.WriteNumber(device, last);
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }
        return stream.ToArray();
    }

    public static void Games(Utf8JsonWriter w, Dictionary<string, SyncedGame> games)
    {
        w.WriteStartObject("games");
        foreach (var (key, game) in games.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            w.WriteStartObject(key);
            w.WriteString("title", game.Title);
            w.WriteString("system", game.System);
            w.WriteString("launch", game.Launch);
            w.WritePropertyName("files");
            Files(w, game.Files);
            if (game.CopyId is Guid copy) w.WriteString("copyID", copy.ToString().ToUpperInvariant());
            w.WriteEndObject();
        }
        w.WriteEndObject();
    }

    public static void Saves(Utf8JsonWriter w, Dictionary<string, Dictionary<string, SaveRevision>> saves)
    {
        w.WriteStartObject("saves");
        foreach (var (key, slots) in saves.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            w.WriteStartObject(key);
            foreach (var (slot, revision) in slots.OrderBy(p => p.Key, StringComparer.Ordinal)) { w.WritePropertyName(slot); Revision(w, revision); }
            w.WriteEndObject();
        }
        w.WriteEndObject();
    }

    /// The iPhone app (up to build 276) can't read extras that leave out a kind, so all three are always written, empty
    /// when this device has none.
    public static void Extras(Utf8JsonWriter w, Dictionary<string, Dictionary<string, SyncBlob>> extras)
    {
        w.WriteStartObject("extras");
        var kinds = extras.Where(e => e.Value.Count > 0).Select(e => e.Key).Union(new[] { "bios", "manuals", "textures" }).OrderBy(k => k, StringComparer.Ordinal);
        foreach (var kind in kinds)
        {
            w.WritePropertyName(kind);
            Files(w, extras.TryGetValue(kind, out var files) ? files : new Dictionary<string, SyncBlob>());
        }
        w.WriteEndObject();
    }

    public static void Revision(Utf8JsonWriter w, SaveRevision revision)
    {
        w.WriteStartObject();
        w.WriteString("id", revision.Id.ToString().ToUpperInvariant());
        w.WriteString("writer", revision.Writer.ToString().ToUpperInvariant());
        w.WriteString("deviceName", revision.DeviceName);
        w.WriteStartArray("clock");
        foreach (var (device, tick) in revision.Clock.OrderBy(p => p.Key.ToString().ToUpperInvariant(), StringComparer.Ordinal))
        {
            w.WriteStringValue(device.ToString().ToUpperInvariant());
            w.WriteNumberValue(tick);
        }
        w.WriteEndArray();
        w.WriteNumber("date", SyncLibrary.Seconds(revision.Date));
        w.WritePropertyName("files");
        Files(w, revision.Files);
        w.WriteEndObject();
    }

    private static void Files(Utf8JsonWriter w, Dictionary<string, SyncBlob> files)
    {
        w.WriteStartObject();
        foreach (var (path, blob) in files.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            w.WriteStartObject(path);
            w.WriteString("hash", blob.Hash);
            w.WriteNumber("size", blob.Size);
            w.WriteEndObject();
        }
        w.WriteEndObject();
    }
}

/// Names in the format-2 folder (SyncLayout.swift).
public static class SyncLayout
{
    public const string ReadMe = "Read me.txt";

    /// At most 80 characters and `bytes` bytes of UTF-8: file systems on phones allow 255 bytes for a whole name.
    public static string Clean(string text, string fallback = "Untitled", int bytes = 120)
    {
        var builder = new StringBuilder();
        foreach (var c in text) builder.Append("/\\:*?\"<>|".Contains(c) || char.IsControl(c) ? ' ' : c);
        var result = string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        // Whole characters only, as a reader sees them (an emoji can be several code units).
        if (result.Length > 80 || Encoding.UTF8.GetByteCount(result) > bytes)
        {
            var kept = new StringBuilder();
            int count = 0, used = 0;
            var letters = System.Globalization.StringInfo.GetTextElementEnumerator(result);
            while (letters.MoveNext())
            {
                var letter = letters.GetTextElement();
                used += Encoding.UTF8.GetByteCount(letter);
                if (++count > 80 || used > bytes) break;
                kept.Append(letter);
            }
            result = kept.ToString();
        }
        result = result.Trim('.', ' ');
        if (result.Length == 0) return fallback;
        var reserved = new[] { "CON", "PRN", "AUX", "NUL" }.Concat(Enumerable.Range(1, 9).SelectMany(i => new[] { "COM" + i, "LPT" + i }));
        return reserved.Contains(result.ToUpperInvariant()) ? result + "_" : result;
    }

    private static string Console(string system) =>
        Clean(Enum.TryParse<GameSystem>(system, out var s) ? s.Name() : system, "Other");

    /// `Games/<console>/<title> [<hash>].<ext>`, as the iPhone names a game of one file.
    public static string Game(string system, string title, string file, string hash)
    {
        var ext = Path.GetExtension(file);
        ext = ext.Length is > 1 and <= 13 ? "." + Clean(ext[1..], "bin") : "";
        return "Games/" + Console(system) + "/" + Clean(title) + " [" + hash + "]" + ext;
    }

    /// A BIOS, texture pack or manual file: `<folder>/<path's folders>/<name> [<hash>].<ext>` (iOS SyncLayout.extra).
    public static string Extra(string folder, string path, string hash)
    {
        var parts = path.Split('/');
        var last = parts[^1];
        var ext = Path.GetExtension(last);
        var stem = ext.Length is > 1 and <= 13 ? last[..^ext.Length] : last;
        ext = ext.Length is > 1 and <= 13 ? "." + Clean(ext[1..], "bin") : "";
        return string.Join("/", new[] { folder }.Concat(parts[..^1].Select(p => Clean(p, "File")))) + "/" + Clean(stem, "File") + " [" + hash + "]" + ext;
    }

    /// `Saves/<console>/<title>/<what> - <device> - <date> [<hash>].<ext>`.
    public static string Save(string system, string title, string slot, string file, string device, DateTime date, string hash)
    {
        var ext = file switch { "sav" => ".sav", "state" => ".state", "png" => ".png", _ => "" };
        var stamp = (date == DateTime.MinValue ? DateTime.UtcNow : date).ToLocalTime().ToString("yyyy-MM-dd HH.mm", System.Globalization.CultureInfo.InvariantCulture);
        return "Saves/" + Console(system) + "/" + Clean(title) + "/" + Clean(SyncEngine.SlotTitle(slot), "Save", 72) + " - "
            + Clean(device, "Device", 56) + " - " + stamp + " [" + hash + "]" + ext;
    }

    /// `Saves/Console storage/<what> - <device> - <date> [<hash>].<ext>`: a memory card or title save's file.
    public static string ConsoleSave(string slot, string file, string device, DateTime date, string hash)
    {
        var what = ConsoleStorage.Title(slot) + (file == "save" ? "" : " · " + file.Replace('/', ' '));
        var leaf = file == "save" ? slot[(slot.LastIndexOf('/') + 1)..] : file[(file.LastIndexOf('/') + 1)..];
        var ext = Path.GetExtension(leaf);
        ext = ext.Length is > 1 and <= 13 ? "." + Clean(ext[1..], "bin") : "";
        var stamp = (date == DateTime.MinValue ? DateTime.UtcNow : date).ToLocalTime().ToString("yyyy-MM-dd HH.mm", System.Globalization.CultureInfo.InvariantCulture);
        return "Saves/Console storage/" + Clean(what, "Save", 96) + " - " + Clean(device, "Device", 56) + " - " + stamp + " [" + hash + "]" + ext;
    }

    public const string ReadMeText = """
        Kestrel Lab sync folder
        =======================

        Kestrel Lab on your iPhone and PC keeps your games and saves here, so every device can play them.

        Games/          your games, one folder per console
        Saves/          battery saves and save states, one folder per game
        BIOS/           BIOS, firmware and keys you added (Settings › System files)
        Texture packs/  HD texture packs, when that switch is on in Cloud Sync settings
        Manuals/        game manuals
        Devices/        what each device has (its catalog); each device only writes its own

        The code in [brackets] at the end of each name is the file's fingerprint (SHA-256): Kestrel Lab finds files by it,
        so you can rename folders or titles, but keep the [code]. Files ending in .part-0, .part-1 … are pieces of a big
        file. Please don't edit the files in Devices; delete this folder only if you want to start syncing from scratch.
        """;
}

/// A device whose list has gone from the sync folder while this PC still waits for it: the player can carry on without it.
public sealed class SyncMissingException : SyncException
{
    public Guid Device { get; }
    public string? DeviceName { get; }
    public SyncMissingException(Guid device, string? name, string message) : base(message) { Device = device; DeviceName = name; }
}
