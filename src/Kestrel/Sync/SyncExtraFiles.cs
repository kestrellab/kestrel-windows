using Kestrel.Models;

namespace Kestrel.Sync;

/// HD texture packs and manuals in the catalog's extras, as the iPhone lists them (SyncExtras.swift), so no file goes
/// across twice: each device lists what it has by hash, a device never sends a file the folder already has, and over
/// Wi-Fi the folder reads this PC's own file instead of keeping a copy of it.
///
/// Texture paths are the iPhone's, relative to its Texture Packs folder: "GameCube and Wii/GALE01/…", "PSP/ULUS10041/…",
/// "3DS/0004000000030800/…". Here those are Dolphin's, PPSSPP's and Azahar's own texture folders. Manuals on the PC are
/// Manuals/<game ID>.<ext>; they're listed under the game's title (the iPhone matches a manual to a game by its name),
/// or under the name another device already lists the same file by.
public static class SyncTextures
{
    private static readonly (string Folder, GameSystem System)[] Consoles =
    {
        ("GameCube and Wii", GameSystem.gamecube), ("PSP", GameSystem.psp), ("3DS", GameSystem.n3ds),
        // Folders of pictures under the cartridge's header name, as GLideN64 reads them on both devices.
        ("Nintendo 64", GameSystem.n64),
    };

    /// This PC's texture files, by catalog path. A pack folder may be a link to the player's own folder (TexturePacks
    /// links them), so links are followed at that level only.
    public static Dictionary<string, string> Local()
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (folder, system) in Consoles)
        {
            if (TexturePacks.Root(system) is not string root || !Directory.Exists(root)) continue;
            IEnumerable<string> packs;
            try { packs = Directory.EnumerateDirectories(root).ToList(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { continue; }
            foreach (var pack in packs)
                Walk(pack, folder + "/" + Path.GetFileName(pack), files, 0);
        }
        return files;
    }

    private static void Walk(string directory, string prefix, Dictionary<string, string> files, int depth)
    {
        if (depth >= 8) return;
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory))
            {
                var name = Path.GetFileName(file);
                if (name.StartsWith('.') || name.EndsWith(".adding", StringComparison.OrdinalIgnoreCase)) continue;
                var path = prefix + "/" + name;
                if (SyncBios.SafePath(path)) files[path] = file;
            }
            foreach (var sub in Directory.EnumerateDirectories(directory))
            {
                var info = new DirectoryInfo(sub);
                if (info.Name.StartsWith('.') || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                Walk(sub, prefix + "/" + info.Name, files, depth + 1);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    /// Where a texture path from another device goes on this PC; null for consoles the PC loads no packs for.
    public static string? LocalPath(string path)
    {
        if (!SyncBios.SafePath(path)) return null;
        var slash = path.IndexOf('/');
        if (slash < 0 || path.IndexOf('/', slash + 1) < 0) return null; // a console folder, then a pack folder
        var console = path[..slash];
        foreach (var (folder, system) in Consoles)
            if (folder == console && TexturePacks.Root(system) is string root)
                return Path.Combine(root, path[(slash + 1)..].Replace('/', Path.DirectorySeparatorChar));
        return null;
    }
}

public static class SyncManuals
{
    /// This PC's manuals, by game: Manuals/<game ID>.<ext> of games in the library.
    public static List<(Game Game, string File)> Local(IReadOnlyList<Game> games)
    {
        var list = new List<(Game, string)>();
        foreach (var game in games)
            if (Manuals.Find(game) is string file) list.Add((game, file));
        return list;
    }

    /// The name a manual is listed by when no other device lists it: the game's title, which the iPhone matches by.
    public static string PathFor(Game game, string file)
    {
        var title = string.Concat(game.DisplayTitle.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == '/' ? ' ' : c)).Trim().TrimEnd('.');
        if (title.Length == 0) title = "Manual";
        if (title.Length > 200) title = title[..200].Trim();
        return title + Path.GetExtension(file).ToLowerInvariant();
    }
}

public sealed partial class SyncEngine
{
    /// Brings every HD texture pack file this PC is missing, and lists this PC's own (`HD texture packs` in Cloud Sync).
    /// Over Wi-Fi this PC's packs are always listed, so a phone never sends one the PC already has.
    public bool TexturePackFiles;
    /// The same for manuals.
    public bool ManualFiles = true;

    /// Lists this PC's texture packs and manuals in its catalog and puts in the folder those it doesn't have yet (over
    /// Wi-Fi: served from this PC's own files). A copy already in the folder of a file this PC has gives way to it.
    private void PublishExtraFiles(IReadOnlyList<Game> games, Action<string> status)
    {
        if (TexturePackFiles || _hosting)
        {
            status("Checking texture packs");
            PublishExtra("textures", "Texture packs", SyncTextures.Local(), "Texture packs");
        }
        else _own.Extras.Remove("textures");

        if (ManualFiles || _hosting)
        {
            // Under the path another device already lists the same file by, so the two lists agree.
            var theirs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var catalog in _catalogs.Values.Where(c => c.Writer != _writer))
                if (catalog.Extras.TryGetValue("manuals", out var files))
                    foreach (var (path, blob) in files) theirs.TryAdd(blob.Hash, path);
            var paths = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (game, file) in SyncManuals.Local(games))
            {
                _cancel.ThrowIfCancellationRequested();
                SyncBlob blob;
                try { blob = Fingerprint(new FileInfo(file)); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { continue; }
                var path = theirs.TryGetValue(blob.Hash, out var listed) && SyncBios.SafePath(listed) ? listed : SyncManuals.PathFor(game, file);
                paths.TryAdd(path, file);
            }
            PublishExtra("manuals", "Manuals", paths, "Manuals");
        }
        else _own.Extras.Remove("manuals");
    }

    private void PublishExtra(string kind, string folder, Dictionary<string, string> paths, string title)
    {
        var blobs = new Dictionary<string, SyncBlob>(StringComparer.Ordinal);
        foreach (var (path, file) in paths)
        {
            _cancel.ThrowIfCancellationRequested();
            try { blobs[path] = Fingerprint(new FileInfo(file)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("sync: " + error.Message); }
        }
        foreach (var path in paths.Keys.Where(p => !blobs.ContainsKey(p)).ToList()) paths.Remove(path);
        foreach (var (path, blob) in blobs) KeepOne(blob, paths[path]);
        var pending = blobs.Where(p => Missing(p.Value)).ToList();
        if (pending.Count > 0)
        {
            Progress.Begin("Sending", 1, pending.Sum(p => p.Value.Size));
            Progress.Next(title);
            try { Upload(blobs, paths, (path, blob) => SyncLayout.Extra(folder, path, blob.Hash), serve: true); }
            catch (Exception error) when (error is SyncException or IOException or UnauthorizedAccessException)
            {
                // What didn't go up isn't listed; it goes next time.
                Log.Write("sync: " + title + ": " + error.Message);
                foreach (var path in blobs.Where(p => Missing(p.Value)).Select(p => p.Key).ToList()) blobs.Remove(path);
            }
            Progress.End();
        }
        if (blobs.Count > 0) _own.Extras[kind] = blobs;
        else _own.Extras.Remove(kind);
    }

    /// Other devices' texture packs and manuals this PC doesn't have, put where its emulators and Manuals read them.
    /// Never replaces a file. A file whose bytes this PC already has (under any name) is copied from here, not fetched.
    private void InstallExtraFiles(IReadOnlyList<Game> games, Action<string> status)
    {
        var mine = new Dictionary<string, string>(StringComparer.Ordinal); // hash -> a file of this PC's
        var wanted = new List<(SyncBlob Blob, string Target)>();
        var others = _catalogs.Values.Where(c => c.Writer != _writer).OrderBy(c => Upper(c.Writer), StringComparer.Ordinal).ToList();

        if (TexturePackFiles)
        {
            var local = SyncTextures.Local();
            var own = _own.Extras.GetValueOrDefault("textures") ?? new();
            foreach (var (path, blob) in own) if (local.TryGetValue(path, out var file)) mine.TryAdd(blob.Hash, file);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var catalog in others)
                if (catalog.Extras.TryGetValue("textures", out var files))
                    foreach (var (path, blob) in files)
                        if (!own.ContainsKey(path) && SyncTextures.LocalPath(path) is string target && seen.Add(target) && !File.Exists(target))
                            wanted.Add((blob, target));
        }

        if (ManualFiles)
        {
            var ownHashes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (_, file) in SyncManuals.Local(games))
                try { var blob = Fingerprint(new FileInfo(file)); ownHashes.Add(blob.Hash); mine.TryAdd(blob.Hash, file); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            var without = games.Where(g => Manuals.Find(g) == null).ToList();
            var taken = new HashSet<Guid>();
            foreach (var catalog in others)
                if (catalog.Extras.TryGetValue("manuals", out var files))
                    foreach (var (path, blob) in files.OrderBy(p => p.Key, StringComparer.Ordinal))
                    {
                        if (ownHashes.Contains(blob.Hash) || !SyncBios.SafePath(path) || !Manuals.IsManual(path)) continue;
                        if (Manuals.Match(path.Split('/')[^1], without) is not Game game || !taken.Add(game.Id)) continue;
                        wanted.Add((blob, Path.Combine(Manuals.Folder, game.Id + Path.GetExtension(path).ToLowerInvariant())));
                    }
        }

        wanted = wanted.Where(w => mine.ContainsKey(w.Blob.Hash) || !Missing(w.Blob)).ToList();
        if (wanted.Count == 0) return;
        status("Downloading texture packs and manuals");
        Progress.Begin("Downloading", wanted.Count, wanted.Where(w => !mine.ContainsKey(w.Blob.Hash)).Sum(w => w.Blob.Size));
        foreach (var (blob, target) in wanted)
        {
            _cancel.ThrowIfCancellationRequested();
            Progress.Next(Path.GetFileName(target));
            var staged = Path.Combine(_scratch, Guid.NewGuid().ToString("N"));
            try
            {
                if (mine.TryGetValue(blob.Hash, out var here) && File.Exists(here))
                {
                    File.Copy(here, staged);
                    if (Hash(staged) != blob) { File.Delete(staged); if (Missing(blob)) continue; Fetch(blob, staged); }
                }
                else Fetch(blob, staged);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (!File.Exists(target)) File.Move(staged, target);
            }
            catch (Exception error) when (error is SyncException or IOException or UnauthorizedAccessException) { Log.Write("sync: " + error.Message); }
            finally { try { File.Delete(staged); } catch (IOException) { } }
        }
        Progress.End();
    }
}
