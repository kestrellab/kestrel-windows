using System.Diagnostics;
using System.Text.RegularExpressions;
using Kestrel.Emulation;

namespace Kestrel.Models;

/// HD texture packs (iOS TexturePacks). Each emulator loads replacements from its own folder, named by the game's ID:
///
/// | Console | Folder (in the data folder) | Pack named by |
/// |---|---|---|
/// | GameCube, Wii | Saves\User\Load\Textures\&lt;ID&gt; (Dolphin) | disc ID, GALE01 (or its first three characters) |
/// | PSP | Saves\PSP\TEXTURES\&lt;ID&gt; (PPSSPP) | ULUS10041 |
/// | 3DS | Saves\Azahar\load\textures\&lt;title ID&gt; (Azahar) | 0004000000030800 |
/// | Switch | Emulators\Ryujinx\mods\contents\&lt;title ID&gt;\&lt;pack&gt; (Ryujinx, as a romfs mod) | 0100000000010000 |
/// | Nintendo 64 | System\Mupen64plus\hires_texture\&lt;name&gt; (GLideN64), caches in System\Mupen64plus\cache | header name, SUPER MARIO 64 |
///
/// PS2 isn't here: the PC's PS2 core (LRPS2) has no texture replacement. On the PC a pack folder is linked (an NTFS
/// junction: no copy, no administrator rights), since packs run to gigabytes; a .zip is unpacked into place.
public static partial class TexturePacks
{
    public static bool Supports(GameSystem system) =>
        system is GameSystem.gamecube or GameSystem.wii or GameSystem.psp or GameSystem.n3ds or GameSystem.nintendoSwitch or GameSystem.n64;

    /// The folder that holds every pack for this console.
    public static string? Root(GameSystem system) => system switch
    {
        GameSystem.gamecube or GameSystem.wii => Path.Combine(AppPaths.Saves, "User", "Load", "Textures"),
        GameSystem.psp => Path.Combine(AppPaths.Saves, "PSP", "TEXTURES"),
        GameSystem.n3ds => Path.Combine(AppPaths.Saves, "Azahar", "load", "textures"),
        GameSystem.nintendoSwitch => Path.Combine(AppPaths.Root, "Emulators", "Ryujinx", "mods", "contents"),
        // GLideN64 (mupen64plus_next) reads <system folder>\Mupen64plus\hires_texture\<header name>.
        GameSystem.n64 => Path.Combine(AppPaths.SystemFiles, "Mupen64plus", "hires_texture"),
        _ => null,
    };

    /// Where GLideN64 keeps ready-made caches, <name>_HIRESTEXTURES.htc (or .hts), and saves one it builds.
    public static string N64CacheRoot => Path.Combine(AppPaths.SystemFiles, "Mupen64plus", "cache");

    /// The core option that turns texture loading on (Switch mods need none).
    public static string? Option(GameSystem system) => system switch
    {
        GameSystem.gamecube or GameSystem.wii => "dolphin_load_custom_textures",
        GameSystem.psp => "ppsspp_texture_replacement",
        GameSystem.n3ds => "citra_custom_textures",
        GameSystem.n64 => "mupen64plus-txHiresEnable",
        _ => null,
    };

    /// The value that turns that option on: mupen64plus_next's options are True and False.
    public static string OptionOn(GameSystem system) => system == GameSystem.n64 ? "True" : "enabled";

    /// A pack named for another game than the one it is being added to (iOS: "Pack for another game").
    public sealed class OtherGameException(string pack, string game) : Exception($"This pack is named for {pack}, but this game is {game}.")
    {
        public string Pack { get; } = pack;
        public string GameName { get; } = game;
    }

    /// Whether a pack's name and the game's own name are the same game. Dolphin also reads a pack named by the first
    /// three characters of the ID (all regions of a game); N64 names are compared as GLideN64 writes them.
    private static bool SameGame(string pack, string game, GameSystem system) =>
        string.Equals(N64Folder(pack), N64Folder(game), StringComparison.OrdinalIgnoreCase)
        || (system is GameSystem.gamecube or GameSystem.wii && pack.Length == 3 && game.StartsWith(pack, StringComparison.OrdinalIgnoreCase));

    private static string N64Folder(string name) => name.Trim().Replace(':', '-');

    [GeneratedRegex(@"^([A-Z0-9]{6}|[A-Z0-9]{3})$")] private static partial Regex DolphinId();
    [GeneratedRegex(@"^[A-Z]{4}\d{5}$")] private static partial Regex PspId();
    [GeneratedRegex(@"^0004[0-9A-Fa-f]{12}$")] private static partial Regex N3dsId();
    [GeneratedRegex(@"^01[0-9A-Fa-f]{14}$")] private static partial Regex SwitchId();

    public static bool IsGameId(string name, GameSystem system) => system switch
    {
        GameSystem.gamecube or GameSystem.wii => DolphinId().IsMatch(name),
        GameSystem.psp => PspId().IsMatch(name),
        GameSystem.n3ds => N3dsId().IsMatch(name),
        GameSystem.nintendoSwitch => SwitchId().IsMatch(name),
        _ => false,
    };

    /// The consoles a folder name could be a pack ID for (a dropped pack with no game picked).
    private static IEnumerable<GameSystem> SystemsFor(string name) =>
        new[] { GameSystem.gamecube, GameSystem.psp, GameSystem.n3ds, GameSystem.nintendoSwitch }.Where(system => IsGameId(name, system));

    // MARK: Game IDs from the game files

    /// The name the game's packs go under: its ID, or for N64 the name inside the cartridge header.
    public static string? PackId(Game game)
    {
        if (game.System != GameSystem.n64) return GameId(game);
        try { return N64HeaderName(game.Path); }
        catch (Exception) { return null; }
    }

    /// The game's ID as its console's packs name it, read from the file. Null when the file doesn't say.
    public static string? GameId(Game game)
    {
        try
        {
            return game.System switch
            {
                GameSystem.gamecube or GameSystem.wii => DiscId(game.Path),
                GameSystem.psp => PspDiscId(game.Path),
                GameSystem.n3ds => N3dsTitleId(game.Path) is ulong id ? id.ToString("X16") : null,
                GameSystem.nintendoSwitch => SwitchContent.TitleId(game.Path) is ulong id ? id.ToString("X16") : null,
                _ => null,
            } ?? game.MediaId;
        }
        catch (Exception) { return game.MediaId; }
    }

    /// A GameCube or Wii disc's six-character ID: a plain image (ISO, GCM, NKit) starts with it; RVZ and WIA keep a
    /// copy of the disc header at 0x58; CISO's data starts at 0x8000. GCZ and WBFS are read when the game is played.
    private static string? DiscId(string path)
    {
        using var file = File.OpenRead(path);
        var head = new byte[0x8006];
        var read = file.Read(head, 0, head.Length);
        int at = head.AsSpan(0, 4).SequenceEqual("RVZ\x01"u8) || head.AsSpan(0, 4).SequenceEqual("WIA\x01"u8) ? 0x58
            : head.AsSpan(0, 4).SequenceEqual("CISO"u8) ? 0x8000 : 0;
        if (read < at + 6) return null;
        var id = global::System.Text.Encoding.ASCII.GetString(head, at, 6);
        return DolphinId().IsMatch(id) ? id : null;
    }

    /// A PSP ISO's disc ID, from UMD_DATA.BIN in the image's root ("ULUS-10041|…" → ULUS10041). CSO images are
    /// compressed: their ID comes from playing the game or the pack's folder name.
    private static string? PspDiscId(string path)
    {
        if (!path.EndsWith(".iso", StringComparison.OrdinalIgnoreCase)) return null;
        using var file = File.OpenRead(path);
        var pvd = new byte[2048];
        file.Position = 16 * 2048;
        if (file.Read(pvd, 0, 2048) < 2048 || pvd[0] != 1 || global::System.Text.Encoding.ASCII.GetString(pvd, 1, 5) != "CD001") return null;
        var rootLba = BitConverter.ToInt32(pvd, 156 + 2);
        var rootSize = Math.Min(BitConverter.ToInt32(pvd, 156 + 10), 64 * 1024);
        var dir = new byte[rootSize];
        file.Position = (long)rootLba * 2048;
        rootSize = file.Read(dir, 0, rootSize);
        for (var at = 0; at < rootSize;)
        {
            int length = dir[at];
            if (length == 0) { at = (at / 2048 + 1) * 2048; continue; }
            var nameLength = dir[at + 32];
            var name = global::System.Text.Encoding.ASCII.GetString(dir, at + 33, nameLength);
            if (name.StartsWith("UMD_DATA.BIN", StringComparison.OrdinalIgnoreCase))
            {
                var buffer = new byte[16];
                file.Position = (long)BitConverter.ToInt32(dir, at + 2) * 2048;
                file.ReadExactly(buffer);
                var id = global::System.Text.Encoding.ASCII.GetString(buffer, 0, 10).Replace("-", "");
                return PspId().IsMatch(id) ? id : null;
            }
            at += length;
        }
        return null;
    }

    /// The name in an N64 cartridge header (20 characters at 0x20, trailing spaces dropped), which GLideN64 names a
    /// game's pack folder and caches by, with ':' made '-' as GLideN64 does. Reads all three byte orders.
    public static string? N64HeaderName(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".z64" or ".n64" or ".v64" or ".bin" or ".rom")) return null;
        using var file = File.OpenRead(path);
        var header = new byte[0x40];
        if (file.Read(header, 0, header.Length) < header.Length) return null;
        switch (header[0])
        {
            case 0x80: break;
            case 0x37: for (var i = 0; i + 1 < header.Length; i += 2) (header[i], header[i + 1]) = (header[i + 1], header[i]); break;
            case 0x40: for (var i = 0; i + 3 < header.Length; i += 4) { Array.Reverse(header, i, 4); } break;
            default: return null;
        }
        var bytes = header.AsSpan(0x20, 20);
        foreach (var b in bytes) if (b != 0 && (b < 0x20 || b > 0x7E)) return null;
        var name = global::System.Text.Encoding.ASCII.GetString(bytes).TrimEnd(' ', '\0').Replace(':', '-');
        return name.Length == 0 ? null : name;
    }

    /// A .3ds/.cci image's media ID or a .cxi's program ID: the title ID Azahar names texture folders by.
    private static ulong? N3dsTitleId(string path)
    {
        using var file = File.OpenRead(path);
        var header = new byte[0x200];
        if (file.Read(header, 0, header.Length) < header.Length) return null;
        var magic = global::System.Text.Encoding.ASCII.GetString(header, 0x100, 4);
        return magic switch
        {
            "NCSD" => BitConverter.ToUInt64(header, 0x108),
            "NCCH" => BitConverter.ToUInt64(header, 0x118),
            _ => null,
        };
    }

    // MARK: Installed packs

    /// The game's installed packs (their folder names): its ID's folder, plus a three-character GameCube/Wii one.
    public static List<string> Installed(Game game)
    {
        if (Root(game.System) is not string root || PackId(game) is not string id) return new();
        var names = new List<string> { id };
        if (game.System is GameSystem.gamecube or GameSystem.wii) names.Add(id[..3]);
        return names.Where(name => HasFiles(Path.Combine(root, name))).ToList();
    }

    /// An N64 game's ready-made caches that are in place.
    private static List<string> N64Caches(Game game) => game.System == GameSystem.n64 && PackId(game) is string id
        ? new[] { ".htc", ".hts" }.Select(ext => Path.Combine(N64CacheRoot, id + "_HIRESTEXTURES" + ext)).Where(File.Exists).ToList()
        : new();

    public static bool HasPack(Game game) => Supports(game.System) && (Installed(game).Count > 0 || N64Caches(game).Count > 0);

    /// Removes the game's packs: a linked pack is unlinked (the player's own folder stays); an unpacked one is deleted.
    public static void Remove(Game game)
    {
        if (Root(game.System) is not string root) return;
        foreach (var name in Installed(game))
        {
            var folder = new DirectoryInfo(Path.Combine(root, name));
            if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) folder.Delete();
            else folder.Delete(recursive: true);
        }
        foreach (var cache in N64Caches(game)) File.Delete(cache);
    }

    private static bool HasFiles(string folder)
    {
        try { return Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Any(); }
        catch (Exception) { return false; }
    }

    // MARK: Adding a pack

    /// Whether a dropped folder looks like a texture pack: named by a game ID (or holding one a level or two down)
    /// and holding images, or a Dolphin pack's tex1_… files.
    public static bool IsPack(string folder)
    {
        try
        {
            if (IdFolder(folder, null, 2) is string) return true;
            return Directory.EnumerateFiles(folder, "tex1_*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true }).Any();
        }
        catch (Exception) { return false; }
    }

    /// Whether a .zip is a texture pack rather than a zipped game: images inside a folder named by a game ID (or
    /// Dolphin's tex1_… names), and nothing a console would play.
    public static bool IsPackArchive(string path)
    {
        if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            using var zip = global::System.IO.Compression.ZipFile.OpenRead(path);
            var images = 0;
            var named = false;
            foreach (var entry in zip.Entries.Take(5000))
            {
                var ext = Path.GetExtension(entry.Name).TrimStart('.').ToLowerInvariant();
                if (ext is "png" or "dds" or "jpg" or "ktx" or "ktx2" or "basis") images++;
                else if (ext.Length > 0 && RomIdentifier.KnownExtensions.Contains(ext) && ext is not ("bin" or "txt")) return false;
                if (entry.Name.StartsWith("tex1_", StringComparison.OrdinalIgnoreCase)) named = true;
                foreach (var part in entry.FullName.Split('/', '\\').SkipLast(1))
                    if (SystemsFor(part).Any()) named = true;
            }
            return named && images > 0;
        }
        catch (Exception) { return false; }
    }

    /// A folder named by a game ID at most `depth` levels down (the pack itself). With `system` null, any console's.
    private static string? IdFolder(string folder, GameSystem? system, int depth)
    {
        var name = Path.GetFileName(folder.TrimEnd('\\', '/'));
        if (system is GameSystem known ? IsGameId(name, known) : SystemsFor(name).Any())
        {
            // A Switch title ID folder is only a pack when it holds a romfs or exefs mod.
            var switchFolder = SwitchId().IsMatch(name) && (system == null || system == GameSystem.nintendoSwitch);
            if (!switchFolder || LooksLikeSwitchMod(folder)) return folder;
        }
        if (depth == 0) return null;
        foreach (var child in SafeFolders(folder))
            if (IdFolder(child, system, depth - 1) is string found) return found;
        return null;
    }

    private static bool LooksLikeSwitchMod(string folder) =>
        SafeFolders(folder).Any(child => SafeFolders(child).Any(inner => Path.GetFileName(inner).ToLowerInvariant() is "romfs" or "exefs")
            || Path.GetFileName(child).ToLowerInvariant() is "romfs" or "exefs");

    private static IEnumerable<string> SafeFolders(string folder)
    {
        try { return Directory.EnumerateDirectories(folder).Where(d => !Path.GetFileName(d).StartsWith('.') && Path.GetFileName(d) != "__MACOSX").ToList(); }
        catch (Exception) { return Array.Empty<string>(); }
    }

    /// Adds a pack (a folder or a .zip). `game` is the game it's for when the player picked it from that game's page;
    /// otherwise the pack's folder name says, and the library is looked through for the game. Returns the game it
    /// went to (or its ID when that game isn't in the library), or throws with words for the player.
    public static string Install(string source, Game? game, IReadOnlyList<Game> library, bool addAnyway = false)
    {
        string? staging = null;
        try
        {
            var folder = source;
            if (File.Exists(source))
            {
                staging = Path.Combine(AppPaths.Root, "Cache", "TexturePack-" + Guid.NewGuid().ToString("N"));
                global::System.IO.Compression.ZipFile.ExtractToDirectory(source, staging);
                folder = staging;
            }

            // N64 packs are named by the name inside the game file: they go under this game's own name.
            if (game?.System == GameSystem.n64) return InstallN64(source, folder, game, addAnyway, link: staging == null);

            // Which console and ID: the pack's ID folder, else the picked game's own ID.
            string id;
            string content;
            GameSystem system;
            if (IdFolder(folder, game?.System, 2) is string named)
            {
                id = Path.GetFileName(named.TrimEnd('\\', '/'));
                content = named;
                system = game?.System ?? Match(id, library)?.System ?? SystemsFor(id).First();
                // Named for a different game than the one it's being added to: asked first, then put under this
                // game's own ID so the game uses it (iOS TexturePacks: mismatch).
                if (game != null && GameId(game) is string own && !SameGame(id, own, game.System))
                {
                    if (!addAnyway) throw new OtherGameException(id, own);
                    id = own;
                }
            }
            else if (game != null && Supports(game.System) && GameId(game) is string own)
            {
                id = own;
                content = SingleWrapper(folder) ?? folder;
                system = game.System;
            }
            else throw new InvalidDataException(
                $"Kestrel Lab couldn't tell which game {Path.GetFileName(source)} is for. Name its folder with the game's ID (for example GALE01, ULUS10041, a 3DS title ID or a Switch title ID) and add it again.");
            if (!HasFiles(content)) throw new InvalidDataException($"There are no textures in {Path.GetFileName(source)}.");

            var root = AppPaths.Ensure(Root(system)!);
            var target = Path.Combine(root, id);
            if (system == GameSystem.nintendoSwitch)
            {
                // Ryujinx reads mods\contents\<title id>\<mod name>\romfs: the pack keeps its own name inside.
                var mod = SafeFolders(content).Any(f => Path.GetFileName(f).ToLowerInvariant() is "romfs" or "exefs") ? content : SingleWrapper(content) ?? content;
                target = Path.Combine(AppPaths.Ensure(target), staging == null ? Path.GetFileName(source.TrimEnd('\\', '/')) : "HD textures");
                content = mod;
            }
            Place(content, target, link: staging == null);
            var owner = game ?? Match(id, library);
            Log.Write($"texture pack {id} ({system}) -> {target}");
            return owner?.DisplayTitle ?? id;
        }
        finally
        {
            if (staging != null) try { Directory.Delete(staging, recursive: true); } catch (Exception) { }
        }
    }

    /// N64: a folder of PNGs (Rice format, under the game's header name) and/or ready-made .htc/.hts caches, which go
    /// to the cache folder as <name>_HIRESTEXTURES.<ext>, the only name GLideN64 looks for.
    private static string InstallN64(string source, string folder, Game game, bool addAnyway, bool link)
    {
        var id = PackId(game) ?? throw new InvalidDataException(
            "Kestrel Lab couldn't read the name inside this game's file, which N64 texture packs are matched by. Unzip the game (.z64, .n64 or .v64) and add the pack again.");
        var caches = Directory.EnumerateFiles(folder, "*.*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true })
            .Where(file => Path.GetExtension(file).ToLowerInvariant() is ".htc" or ".hts").ToList();
        var content = SingleWrapper(folder) ?? folder;
        var pictures = HasPicture(content);
        if (caches.Count == 0 && !pictures) throw new InvalidDataException($"There are no textures in {Path.GetFileName(source)}.");
        // The name the pack gives: a cache's name, else its folder's.
        var packName = caches.Count > 0
            ? Regex.Replace(Path.GetFileNameWithoutExtension(caches[0]), "_HIRESTEXTURES$", "", RegexOptions.IgnoreCase)
            : Path.GetFileName(content.TrimEnd('\\', '/'));
        var looksNamed = packName.Length > 0 && packName.ToUpperInvariant() == packName && packName.Any(char.IsLetter);
        if (looksNamed && !SameGame(packName, id, GameSystem.n64) && !addAnyway) throw new OtherGameException(packName, id);
        foreach (var cache in caches)
            File.Copy(cache, Path.Combine(AppPaths.Ensure(N64CacheRoot), id + "_HIRESTEXTURES" + Path.GetExtension(cache).ToLowerInvariant()), overwrite: true);
        if (pictures) Place(content, Path.Combine(AppPaths.Ensure(Root(GameSystem.n64)!), id), link);
        Log.Write($"texture pack {id} (n64) -> {Root(GameSystem.n64)}");
        return game.DisplayTitle;
    }

    private static bool HasPicture(string folder)
    {
        try { return Directory.EnumerateFiles(folder, "*.png", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Any(); }
        catch (Exception) { return false; }
    }

    /// The library game whose ID this is (a three-character GameCube/Wii ID matches all regions).
    private static Game? Match(string id, IReadOnlyList<Game> library) => library
        .Where(game => Supports(game.System) && IsGameId(id, game.System))
        .FirstOrDefault(game => GameId(game) is string own && (own.Equals(id, StringComparison.OrdinalIgnoreCase) || (id.Length == 3 && own.StartsWith(id, StringComparison.Ordinal))));

    /// An archive's one top-level folder, which packs often wrap everything in.
    private static string? SingleWrapper(string folder)
    {
        var items = Directory.EnumerateFileSystemEntries(folder).Where(i => !Path.GetFileName(i).StartsWith('.') && Path.GetFileName(i) != "__MACOSX").ToList();
        return items.Count == 1 && Directory.Exists(items[0]) ? items[0] : null;
    }

    /// Puts a pack in place: a folder of the player's is linked (replacing an earlier link); an unpacked archive is
    /// moved in, its files replacing ones of the same name so a pack can be updated.
    private static void Place(string content, string target, bool link)
    {
        if (Directory.Exists(target) && new DirectoryInfo(target).Attributes.HasFlag(FileAttributes.ReparsePoint))
            new DirectoryInfo(target).Delete();
        if (link)
        {
            if (Directory.Exists(target))
            {
                if (HasFiles(target)) throw new InvalidOperationException($"There's already a texture pack in {target}. Remove it from the game's page first.");
                Directory.Delete(target, recursive: true);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var arg in new[] { "/c", "mklink", "/J", target, Path.GetFullPath(content) }) start.ArgumentList.Add(arg);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Windows couldn't link the texture pack.");
            var error = process.StandardError.ReadToEnd();
            process.WaitForExit(10000);
            if (!Directory.Exists(target)) throw new InvalidOperationException("Windows couldn't link the texture pack" + (error.Trim() is { Length: > 0 } why ? ": " + why : "."));
            return;
        }
        Merge(content, AppPaths.Ensure(target));
    }

    private static void Merge(string source, string destination)
    {
        foreach (var item in Directory.EnumerateFileSystemEntries(source))
        {
            var name = Path.GetFileName(item);
            if (name.StartsWith('.') || name == "__MACOSX") continue;
            var target = Path.Combine(destination, name);
            if (Directory.Exists(item)) Merge(item, AppPaths.Ensure(target));
            else File.Move(item, target, overwrite: true);
        }
    }
}
