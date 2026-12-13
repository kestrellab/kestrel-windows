using System.Buffers.Binary;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using SharpCompress.Archives.SevenZip;

namespace Kestrel.Models;

/// What checking a game against No-Intro (cartridges) or Redump (discs) found.
[JsonConverter(typeof(JsonStringEnumConverter<VerifyStatus>))]
public enum VerifyStatus { verified, notInDatabase, unsupportedFormat, unavailable }

/// One game's check. DatabaseName is the entry it matched ("Super Mario Bros. (World)"; discs of a playlist joined with
/// " + "), Source "No-Intro" or "Redump" ("" when no list covers the game). Detail says, for unsupportedFormat, what
/// can't be checked (".rvz files", "Arcade games") and, for unavailable, why it couldn't be checked this time.
public sealed record VerifyResult(VerifyStatus Status, string? DatabaseName, string Source, DateTime Checked, string? Detail = null);

/// Verified games: a game's checksums looked up in the No-Intro (cartridges) and Redump (discs) lists libretro-database
/// carries (metadat/no-intro and metadat/redump, clrmamepro DATs with each rom's name, size, CRC-32, MD5 and SHA-1).
/// Each list is downloaded once and kept for 30 days under Cache\Verification, as GameFactsDatabase does with its own.
///
/// Cartridges match by CRC-32 and size: the file as it is and, for consoles whose dumps come with a header, without
/// it. libretro's No-Intro NES list names every game twice, with its 16-byte iNES header (.nes) and without (.unh), so a
/// .nes matches either way; the FDS list is headerless (a fwNES "FDS\x1A" header is skipped), Lynx and 7800 are listed
/// both ways (.lnx/.lyx, .a78/.bin), SNES and PC Engine without copier headers, N64 in big-endian (.z64) order.
/// A zipped game matches by the CRC its archive records, then (games up to 64 MB) by its header-less CRC read from the
/// archive without unpacking it to disk.
///
/// Discs match by track: libretro's Redump lists name one track per disc (the data track the frontend identifies discs
/// by), and a disc matches an entry when every track the entry lists is one of the disc's tracks by CRC and size. A .cue
/// is read track by track (a single .bin holding every track is cut at the cue's indexes), a .gdi by its track files,
/// a CloneCD .ccd by its .img and indexes, a single .iso/.bin/.img whole, and an .m3u disc by disc. Containers that would
/// have to be unpacked first (.chd, .rvz, .wbfs, .cso, .pbp, .nsp ...) aren't checked.
///
/// Results are kept in Cache\Verification\results.json by game Id, with the file's path, size and write time: a
/// changed file is checked again.
public static class GameVerification
{
    public const string NoIntroName = "No-Intro";
    public const string RedumpName = "Redump";

    /// Raised when a game's result changes (a first result too): on the UI thread when the app is running (directly on
    /// the checking thread in the command-line checks, where there is no UI).
    public static event Action<Guid>? Changed;

    private static readonly HttpClient Http = CreateClient();
    private static readonly Dictionary<string, Dat> Dats = new();
    private static readonly SemaphoreSlim DatGate = new(1, 1);
    private static readonly object ResultsGate = new();
    private static Dictionary<Guid, Entry>? _results;

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("KestrelLab");
        return client;
    }

    private static string Folder => AppPaths.Ensure(Path.Combine(AppPaths.Root, "Cache", "Verification"));

    // MARK: Which lists, which formats

    private enum Kind { cartridge, disc }

    private const string NoIntro = "no-intro";
    private const string Redump = "redump";

    /// Disc images that are a container of their own: their tracks can't be read without unpacking them.
    private static readonly HashSet<string> Containers = new(StringComparer.OrdinalIgnoreCase)
    {
        "chd", "rvz", "wia", "wbfs", "gcz", "ciso", "cso", "zso", "dax", "jso", "pbp", "cdi", "nrg", "mds", "mdf", "ecm", "cbn",
        "nsp", "xci", "nsz", "xcz", "nup", "nro", "vpk", "wud", "wux", "wua", "rpx", "tmd", "xex", "3dsx", "z3dsx", "cxi", "zcxi", "zcci",
        "axf", "bcci", "bcxi", "nkit",
    };

    /// The formats a disc is checked in.
    private static readonly HashSet<string> DiscFormats = new(StringComparer.OrdinalIgnoreCase) { "cue", "gdi", "ccd", "m3u", "iso", "gcm", "img", "bin" };

    /// Systems that have both cartridges (or floppies) and discs: a disc format goes to Redump, anything else to No-Intro.
    private static readonly HashSet<string> SharedDiscFormats = new(StringComparer.OrdinalIgnoreCase) { "cue", "gdi", "ccd", "m3u", "iso" };

    /// The lists a game is looked up in, by console and file extension, and whether it is a cartridge or a disc. Null:
    /// no list covers this console (arcade sets, computers, engines, the newer consoles' digital games).
    private static (Kind kind, (string folder, string name)[] dats)? Plan(GameSystem system, string ext)
    {
        static (string, string) N(string name) => (NoIntro, name);
        static (string, string) R(string name) => (Redump, name);
        (Kind, (string, string)[]) Cart(params (string, string)[] dats) => (Kind.cartridge, dats);
        (Kind, (string, string)[]) Disc(params (string, string)[] dats) => (Kind.disc, dats);
        var shared = SharedDiscFormats.Contains(ext);
        return system switch
        {
            GameSystem.nes when ext is "fds" or "qd" => Cart(N("Nintendo - Family Computer Disk System")),
            GameSystem.nes => Cart(N("Nintendo - Nintendo Entertainment System")),
            GameSystem.snes => Cart(N("Nintendo - Super Nintendo Entertainment System"), N("Nintendo - Satellaview"), N("Nintendo - Sufami Turbo")),
            GameSystem.genesis => Cart(N("Sega - Mega Drive - Genesis")),
            GameSystem.gb or GameSystem.gbc => Cart(N(system == GameSystem.gb ? "Nintendo - Game Boy" : "Nintendo - Game Boy Color"),
                N(system == GameSystem.gb ? "Nintendo - Game Boy Color" : "Nintendo - Game Boy")),
            GameSystem.gba => Cart(N("Nintendo - Game Boy Advance")),
            GameSystem.n64 when ext == "ndd" => Cart(N("Nintendo - Nintendo 64DD")),
            GameSystem.n64 => Cart(N("Nintendo - Nintendo 64")),
            GameSystem.nds => Cart(N("Nintendo - Nintendo DS"), N("Nintendo - Nintendo DSi"), N("Nintendo - Nintendo DS (Download Play)")),
            GameSystem.n3ds when ext == "cia" => Cart(N("Nintendo - Nintendo 3DS (Digital)"), N("Nintendo - New Nintendo 3DS (Digital)")),
            GameSystem.n3ds when ext is "3ds" or "cci" => Cart(N("Nintendo - Nintendo 3DS"), N("Nintendo - New Nintendo 3DS")),
            GameSystem.pcEngine when shared => Disc(R("NEC - PC Engine CD - TurboGrafx-CD")),
            GameSystem.pcEngine => Cart(N("NEC - PC Engine - TurboGrafx 16")),
            GameSystem.superGrafx => Cart(N("NEC - PC Engine SuperGrafx"), N("NEC - PC Engine - TurboGrafx 16")),
            GameSystem.atari2600 => Cart(N("Atari - 2600")),
            GameSystem.atari5200 => Cart(N("Atari - 5200")),
            GameSystem.atari7800 => Cart(N("Atari - 7800")),
            GameSystem.lynx => Cart(N("Atari - Lynx")),
            GameSystem.jaguar when shared => Disc(R("Atari - Jaguar CD")),
            GameSystem.jaguar => Cart(N("Atari - Jaguar")),
            GameSystem.virtualBoy => Cart(N("Nintendo - Virtual Boy")),
            GameSystem.pokemonMini => Cart(N("Nintendo - Pokemon Mini")),
            GameSystem.ngp => Cart(N("SNK - Neo Geo Pocket Color"), N("SNK - Neo Geo Pocket")),
            GameSystem.wonderSwan => Cart(N("Bandai - WonderSwan Color"), N("Bandai - WonderSwan"), N("Benesse - Pocket Challenge V2")),
            GameSystem.sg1000 => Cart(N("Sega - SG-1000")),
            GameSystem.masterSystem => Cart(N("Sega - Master System - Mark III")),
            GameSystem.gameGear => Cart(N("Sega - Game Gear")),
            GameSystem.colecoVision => Cart(N("Coleco - ColecoVision")),
            GameSystem.intellivision => Cart(N("Mattel - Intellivision")),
            GameSystem.msx => Cart(N("Microsoft - MSX"), N("Microsoft - MSX2")),
            GameSystem.channelF => Cart(N("Fairchild - Channel F")),
            GameSystem.odyssey2 => Cart(N("Magnavox - Odyssey2"), N("Philips - Videopac+")),
            GameSystem.vectrex => Cart(N("GCE - Vectrex")),
            GameSystem.superCassetteVision => Cart(N("Epoch - Super Cassette Vision")),
            GameSystem.supervision => Cart(N("Watara - Supervision")),
            GameSystem.creatiVision => Cart(N("VTech - CreatiVision")),
            GameSystem.arduboy => Cart(N("Arduboy Inc - Arduboy")),
            GameSystem.ps1 => Disc(R("Sony - PlayStation")),
            GameSystem.ps2 => Disc(R("Sony - PlayStation 2")),
            GameSystem.psp => Disc(R("Sony - PlayStation Portable"), N("Sony - PlayStation Portable")),
            GameSystem.saturn => Disc(R("Sega - Saturn")),
            GameSystem.segaCD => Disc(R("Sega - Mega-CD - Sega CD")),
            GameSystem.dreamcast => Disc(R("Sega - Dreamcast")),
            GameSystem.gamecube => Disc(R("Nintendo - GameCube")),
            GameSystem.wii => Disc(R("Nintendo - Wii")),
            GameSystem.neoGeoCD => Disc(R("SNK - Neo Geo CD")),
            GameSystem.pcfx => Disc(R("NEC - PC-FX")),
            GameSystem.cd32 => Disc(R("Commodore - CD32"), R("Commodore - CDTV")),
            GameSystem.cdi => Disc(R("Philips - CD-i")),
            GameSystem.fmTowns when shared => Disc(R("Fujitsu - FM Towns")),
            GameSystem.pc98 when shared => Disc(R("NEC - PC-98")),
            GameSystem.xbox360 when ext == "iso" => Disc(R("Microsoft - Xbox 360")),
            GameSystem.xbox when ext == "iso" => Disc(R("Microsoft - Xbox")),
            GameSystem.ps3 when ext == "iso" => Disc(R("Sony - PlayStation 3")),
            _ => null,
        };
    }

    /// Whether games of this console can be checked at all (in some format).
    public static bool Covers(GameSystem system) => Plan(system, "") != null || Plan(system, "iso") != null || Plan(system, "cia") != null;

    // MARK: Results

    private sealed class Entry
    {
        public string Path { get; set; } = "";
        public long Size { get; set; }
        public long Written { get; set; }
        public VerifyResult Result { get; set; } = null!;
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private static Dictionary<Guid, Entry> Results
    {
        get
        {
            lock (ResultsGate)
            {
                if (_results != null) return _results;
                _results = new();
                try
                {
                    var file = Path.Combine(Folder, "results.json");
                    if (File.Exists(file) && JsonSerializer.Deserialize<Dictionary<Guid, Entry>>(File.ReadAllText(file), JsonOptions) is { } saved)
                        _results = saved.Where(pair => pair.Value?.Result != null).ToDictionary(pair => pair.Key, pair => pair.Value);
                }
                catch (Exception error) { Log.Write("verification: " + error.Message); }
                return _results;
            }
        }
    }

    private static void Save()
    {
        try
        {
            string text;
            lock (ResultsGate)
                text = JsonSerializer.Serialize(Results.Where(pair => pair.Value.Result.Status != VerifyStatus.unavailable)
                    .ToDictionary(pair => pair.Key, pair => pair.Value), JsonOptions);
            var file = Path.Combine(Folder, "results.json");
            File.WriteAllText(file + ".tmp", text);
            File.Move(file + ".tmp", file, overwrite: true);
        }
        catch (Exception error) { Log.Write("verification: " + error.Message); }
    }

    private static (long size, long written)? Stamp(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? (info.Length, info.LastWriteTimeUtc.Ticks) : null;
        }
        catch (Exception) { return null; }
    }

    /// The game's last result, while its file is unchanged (instant: no checksum, no network). Null: not checked yet.
    public static VerifyResult? For(Game game)
    {
        if (Stamp(game.Path) is not { } stamp) return null;
        lock (ResultsGate)
            return Results.TryGetValue(game.Id, out var entry) && entry.Path == game.Path && entry.Size == stamp.size && entry.Written == stamp.written
                ? entry.Result : null;
    }

    private static void Store(Game game, (long size, long written)? stamp, VerifyResult result, bool save)
    {
        bool changed;
        lock (ResultsGate)
        {
            var before = Results.TryGetValue(game.Id, out var old) ? old.Result : null;
            changed = before == null || before.Status != result.Status || before.DatabaseName != result.DatabaseName || before.Source != result.Source;
            Results[game.Id] = new Entry { Path = game.Path, Size = stamp?.size ?? -1, Written = stamp?.written ?? -1, Result = result };
        }
        if (save) Save();
        if (!changed || Changed is not { } handler) return;
        if (Application.Current != null) Dispatcher.UIThread.Post(() => handler(game.Id));
        else handler(game.Id);
    }

    // MARK: Checking

    /// Checks one game (downloading its list the first time), stores and returns the result. The file is read on a
    /// background thread at below-normal priority; `cancel` stops it between reads (OperationCanceledException).
    public static Task<VerifyResult> VerifyAsync(Game game, CancellationToken cancel = default) => VerifyAsync(game, cancel, save: true);

    private static async Task<VerifyResult> VerifyAsync(Game game, CancellationToken cancel, bool save)
    {
        var stamp = Stamp(game.Path);
        var result = await CheckAsync(game.Path, game.System, cancel);
        Store(game, stamp, result, save);
        return result;
    }

    /// Checks every game without a current result, one at a time: cartridges first, then discs. A result of
    /// "unavailable", and a "not in the list" over 30 days old (the list may have it now), is checked again.
    /// `progress` gets (games done, games in all), skipped ones included.
    public static async Task VerifyAllAsync(IEnumerable<Game> games, IProgress<(int done, int total)>? progress = null, CancellationToken cancel = default)
    {
        var list = games.ToList();
        var ordered = list.OrderBy(game => IsDisc(game) ? 1 : 0).ToList();
        var done = 0;
        var unsaved = 0;
        progress?.Report((0, ordered.Count));
        try
        {
            foreach (var game in ordered)
            {
                cancel.ThrowIfCancellationRequested();
                var known = For(game);
                if (known == null || known.Status == VerifyStatus.unavailable
                    || known.Status == VerifyStatus.notInDatabase && DateTime.UtcNow - known.Checked > TimeSpan.FromDays(30))
                {
                    await VerifyAsync(game, cancel, save: false);
                    if (++unsaved >= 25) { Save(); unsaved = 0; }
                }
                progress?.Report((++done, ordered.Count));
            }
        }
        finally { if (unsaved > 0) Save(); }
    }

    private static bool IsDisc(Game game)
    {
        var ext = Path.GetExtension(game.Path).TrimStart('.').ToLowerInvariant();
        return Plan(game.System, ext)?.kind == Kind.disc;
    }

    /// One sentence for the game page.
    public static string Describe(VerifyResult r) => r.Status switch
    {
        VerifyStatus.verified => $"Verified: matches {r.Source}'s {r.DatabaseName}",
        VerifyStatus.notInDatabase => r.Source == RedumpName
            ? "Not in Redump: a modified or bad dump, an unlisted disc, or a disc image made another way"
            : $"Not in {r.Source}: a hack, translation, bad dump or unlisted release",
        VerifyStatus.unsupportedFormat => $"Kestrel Lab can't check {r.Detail ?? "this format"}",
        _ => $"Couldn't check this game: {r.Detail ?? "try again later"}",
    };

    /// The consoles a header-less cartridge file could be from (a .bin or .rom says nothing by itself).
    private static readonly GameSystem[] LookAlikes =
    {
        GameSystem.genesis, GameSystem.atari2600, GameSystem.atari7800, GameSystem.atari5200, GameSystem.colecoVision,
        GameSystem.masterSystem, GameSystem.sg1000, GameSystem.intellivision,
    };

    /// For a game filed under the wrong console (a header-less .bin taken for a Mega Drive game): when it isn't in its
    /// own console's list but is in another's, that console and the list's name for it. Null otherwise (also for
    /// discs and the formats a header names). Reads the file once per console tried, in the background.
    public static async Task<(GameSystem System, string Name)?> SuggestSystemAsync(Game game, CancellationToken cancel = default)
    {
        var ext = Path.GetExtension(game.Path).TrimStart('.').ToLowerInvariant();
        if (ext is not ("bin" or "rom") || !LookAlikes.Contains(game.System) || !File.Exists(game.Path)) return null;
        if (new FileInfo(game.Path).Length > 8L << 20) return null;
        var own = For(game) ?? await VerifyAsync(game, cancel);
        if (own.Status != VerifyStatus.notInDatabase) return null;
        foreach (var other in LookAlikes)
        {
            if (other == game.System) continue;
            var result = await CheckAsync(game.Path, other, cancel);
            if (result.Status == VerifyStatus.verified && result.DatabaseName != null) return (other, result.DatabaseName);
        }
        return null;
    }

    private static VerifyResult Result(VerifyStatus status, string? name, string source, string? detail = null) => new(status, name, source, DateTime.UtcNow, detail);

    private static string SourceName(string folder) => folder == Redump ? RedumpName : NoIntroName;

    private static async Task<VerifyResult> CheckAsync(string path, GameSystem system, CancellationToken cancel)
    {
        var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        if (!Covers(system)) return Result(VerifyStatus.unsupportedFormat, null, "", $"{system.Name()} games");
        if (!File.Exists(path)) return Result(VerifyStatus.unavailable, null, "", "the game's file isn't there");
        var archive = Archives.IsArchive(path);
        (string entry, GameSystem system, string ext)? inside = archive ? Archives.GameInside(path) : null;
        if (archive && inside == null) return Result(VerifyStatus.unsupportedFormat, null, "", $".{ext} files without a cartridge game in them");
        var gameExt = inside?.ext ?? ext;
        if (Containers.Contains(gameExt)) return Result(VerifyStatus.unsupportedFormat, null, "", $".{gameExt} files");
        if (Plan(system, gameExt) is not { } plan)
            return Result(VerifyStatus.unsupportedFormat, null, "", $".{gameExt} files");
        if (plan.kind == Kind.disc && !DiscFormats.Contains(gameExt)) return Result(VerifyStatus.unsupportedFormat, null, "", $".{gameExt} files");
        if (plan.kind == Kind.disc && archive) return Result(VerifyStatus.unsupportedFormat, null, "", $"discs in .{ext} files");
        var primary = SourceName(plan.dats[0].folder);

        // The lists first (the network), then the file (the disk).
        var dats = new List<Dat>();
        var missing = false;
        foreach (var (folder, name) in plan.dats)
        {
            if (await DatAsync(folder, name, cancel) is { } dat) dats.Add(dat);
            else missing = true;
        }
        if (dats.Count == 0) return Result(VerifyStatus.unavailable, null, primary, $"the {primary} list couldn't be downloaded (try again later)");

        try
        {
            if (plan.kind == Kind.cartridge)
            {
                var keys = await Background(() => archive ? ArchiveKeys(path, inside!.Value.entry, system, gameExt, dats, cancel) : CartridgeKeys(path, system, gameExt, cancel), cancel);
                foreach (var dat in dats)
                    foreach (var key in keys)
                        if (dat.ByRom.TryGetValue(key, out var found)) return Result(VerifyStatus.verified, found[0].Name, dat.Source);
            }
            else
            {
                var discs = Discs(path);
                if (discs.error is { } problem) return problem;
                var names = new List<string>();
                VerifyResult? miss = null;
                foreach (var disc in discs.discs!)
                {
                    var tracks = await Background(() => HashTracks(disc, cancel), cancel);
                    var match = dats.Select(dat => (dat, game: MatchDisc(dat, tracks))).FirstOrDefault(m => m.game != null);
                    if (match.game == null) { miss ??= Result(VerifyStatus.notInDatabase, null, primary); continue; }
                    names.Add(match.game.Name);
                    primary = match.dat.Source;
                }
                if (miss == null) return Result(VerifyStatus.verified, string.Join(" + ", names), primary);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return Result(VerifyStatus.unavailable, null, primary, "the file couldn't be read (" + error.Message + ")");
        }
        return missing
            ? Result(VerifyStatus.unavailable, null, primary, "one of the lists couldn't be downloaded (try again later)")
            : Result(VerifyStatus.notInDatabase, null, primary);
    }

    /// Runs file reading on a thread of its own at below-normal priority, so a multi-gigabyte disc doesn't slow the app.
    private static Task<T> Background<T>(Func<T> work, CancellationToken cancel) => Task.Factory.StartNew(() =>
    {
        var thread = Thread.CurrentThread;
        var priority = thread.Priority;
        try
        {
            thread.Priority = ThreadPriority.BelowNormal;
            return work();
        }
        finally { thread.Priority = priority; }
    }, cancel, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    // MARK: Cartridges

    /// The header a dump of this console may carry, which No-Intro's list doesn't count (or counts both ways).
    private static long HeaderSize(GameSystem system, string ext, ReadOnlySpan<byte> head, long length)
    {
        static bool Starts(ReadOnlySpan<byte> head, string magic) => head.Length >= magic.Length && head[..magic.Length].SequenceEqual((ReadOnlySpan<byte>)Encoding.Latin1.GetBytes(magic));
        return system switch
        {
            GameSystem.nes when Starts(head, "NES\x1A") => 16,
            GameSystem.nes when Starts(head, "FDS\x1A") => 16,
            GameSystem.lynx when Starts(head, "LYNX") => 64,
            GameSystem.atari7800 when head.Length >= 10 && Encoding.ASCII.GetString(head.Slice(1, 9)) == "ATARI7800" => 128,
            GameSystem.snes when length % 1024 == 512 => 512,
            GameSystem.pcEngine or GameSystem.superGrafx when length % 8192 == 512 => 512,
            _ => 0,
        };
    }

    /// The (CRC-32, size) pairs a cartridge file may be listed by: as it is and without its header; N64 in .z64 order.
    private static List<(uint crc, long size)> CartridgeKeys(string path, GameSystem system, string ext, CancellationToken cancel)
    {
        using var stream = OpenRead(path);
        var length = stream.Length;
        var head = new byte[128];
        var got = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        stream.Position = 0;
        if (system == GameSystem.n64 && got >= 4 && (head[0] == 0x37 && head[1] == 0x80 || head[0] == 0x40 && head[1] == 0x12))
            return new() { (HashSwapped(stream, head[0] == 0x37 ? 2 : 4, cancel), length) };
        return StreamKeys(stream, length, HeaderSize(system, ext, head.AsSpan(0, got), length), cancel);
    }

    private static List<(uint crc, long size)> StreamKeys(Stream stream, long length, long header, CancellationToken cancel)
    {
        var ranges = new List<(long offset, long length)> { (0, length) };
        if (header > 0 && length > header) ranges.Add((header, length - header));
        var crcs = HashRanges(stream, length, ranges, cancel);
        return ranges.Select((range, i) => (crcs[i], range.length)).ToList();
    }

    /// A zipped game: the CRC its archive records; if the list doesn't have that and the game is small, the game read
    /// from the archive (not unpacked to disk) without its header.
    private static List<(uint crc, long size)> ArchiveKeys(string path, string entry, GameSystem system, string ext, List<Dat> dats, CancellationToken cancel)
    {
        var keys = new List<(uint crc, long size)>();
        if (Archives.GameChecksum(path) is { } recorded)
        {
            keys.Add((recorded.crc, recorded.size));
            if (dats.Any(dat => dat.ByRom.ContainsKey((recorded.crc, recorded.size)))) return keys;
            if (recorded.size > 64L << 20) return keys;
        }
        using var data = new MemoryStream();
        if (path.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))
        {
            using var seven = SevenZipArchive.OpenArchive(path);
            var item = seven.Entries.FirstOrDefault(e => e.Key == entry) ?? throw new InvalidDataException("the game in the archive couldn't be read");
            using var input = item.OpenEntryStream();
            input.CopyTo(data);
        }
        else
        {
            using var zip = ZipFile.OpenRead(path);
            var item = zip.GetEntry(entry) ?? throw new InvalidDataException("the game in the archive couldn't be read");
            using var input = item.Open();
            input.CopyTo(data);
        }
        cancel.ThrowIfCancellationRequested();
        data.Position = 0;
        var head = data.GetBuffer().AsSpan(0, (int)Math.Min(128, data.Length));
        if (system == GameSystem.n64 && head.Length >= 4 && (head[0] == 0x37 && head[1] == 0x80 || head[0] == 0x40 && head[1] == 0x12))
            keys.Add((HashSwapped(data, head[0] == 0x37 ? 2 : 4, cancel), data.Length));
        else
            keys.AddRange(StreamKeys(data, data.Length, HeaderSize(system, ext, head, data.Length), cancel));
        return keys.Distinct().ToList();
    }

    // MARK: Discs

    /// Part of a file that is one track of a disc.
    private sealed record TrackPart(string File, long Offset, long Length);

    /// Every disc of a .cue, .gdi, .ccd, .m3u or single image, as its tracks; or a result saying why it can't be checked.
    private static (List<List<TrackPart>>? discs, VerifyResult? error) Discs(string path)
    {
        var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        var discs = new List<List<TrackPart>>();
        if (ext == "m3u")
        {
            var folder = Path.GetDirectoryName(path) ?? "";
            foreach (var raw in File.ReadLines(path).Take(64))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                var disc = Path.Combine(folder, line);
                var discExt = Path.GetExtension(disc).TrimStart('.').ToLowerInvariant();
                if (Containers.Contains(discExt) || !DiscFormats.Contains(discExt) || discExt == "m3u")
                    return (null, Result(VerifyStatus.unsupportedFormat, null, "", $".{discExt} files"));
                if (!File.Exists(disc)) return (null, Result(VerifyStatus.unavailable, null, "", $"{Path.GetFileName(disc)} isn't there"));
                discs.Add(Tracks(disc));
            }
            return discs.Count == 0 ? (null, Result(VerifyStatus.unavailable, null, "", "the playlist names no discs")) : (discs, null);
        }
        var tracks = Tracks(path);
        if (tracks.FirstOrDefault(part => !File.Exists(part.File)) is { } lost)
            return (null, Result(VerifyStatus.unavailable, null, "", $"{Path.GetFileName(lost.File)} isn't there"));
        discs.Add(tracks);
        return (discs, null);
    }

    private static List<TrackPart> Tracks(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".cue" => CueTracks(path, File.ReadAllText(path)),
        ".gdi" => GdiTracks(path, File.ReadAllText(path)),
        ".ccd" => CcdTracks(path, File.ReadAllText(path)),
        _ => new() { new TrackPart(path, 0, -1) },
    };

    private static long FileLength(string path) => File.Exists(path) ? new FileInfo(path).Length : 0;

    /// A cue sheet's tracks: each FILE is cut at its tracks' first index (INDEX 00 where there is one, as Redump cuts
    /// tracks), so a cue with one .bin per track gives the files whole and one with a single .bin gives its tracks.
    private static List<TrackPart> CueTracks(string cuePath, string text, Func<string, long>? lengthOf = null)
    {
        lengthOf ??= FileLength;
        var folder = Path.GetDirectoryName(cuePath) ?? "";
        var parts = new List<TrackPart>();
        string? file = null;
        var tracks = new List<(int sectorSize, long start)>();
        var sectorSize = 2352;
        long? start = null;

        void EndTrack()
        {
            if (file != null && start != null) tracks.Add((sectorSize, start.Value));
            start = null;
        }

        void EndFile()
        {
            EndTrack();
            if (file == null) return;
            var length = lengthOf(file);
            if (tracks.Count <= 1) parts.Add(new TrackPart(file, 0, -1));
            else
            {
                // Byte offsets: track 1 from the file's start, each later track where its first index is.
                var offsets = new long[tracks.Count];
                offsets[0] = tracks[0].start * tracks[0].sectorSize;
                for (var i = 1; i < tracks.Count; i++) offsets[i] = offsets[i - 1] + (tracks[i].start - tracks[i - 1].start) * tracks[i - 1].sectorSize;
                for (var i = 0; i < tracks.Count; i++)
                {
                    var from = i == 0 ? 0 : offsets[i];
                    var to = i + 1 < tracks.Count ? offsets[i + 1] : length;
                    parts.Add(new TrackPart(file, from, Math.Max(0, to - from)));
                }
            }
            tracks.Clear();
            file = null;
        }

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("FILE ", StringComparison.OrdinalIgnoreCase))
            {
                EndFile();
                var rest = line[5..].Trim();
                string name;
                if (rest.StartsWith('"')) { var end = rest.IndexOf('"', 1); name = end > 0 ? rest[1..end] : rest.Trim('"'); }
                else { var space = rest.LastIndexOf(' '); name = space > 0 ? rest[..space] : rest; }
                file = Path.IsPathRooted(name) ? name : Path.Combine(folder, name);
            }
            else if (line.StartsWith("TRACK ", StringComparison.OrdinalIgnoreCase))
            {
                EndTrack();
                var mode = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(2)?.ToUpperInvariant() ?? "";
                var slash = mode.IndexOf('/');
                sectorSize = mode == "CDG" ? 2448 : slash > 0 && int.TryParse(mode[(slash + 1)..], out var size) ? size : 2352;
            }
            else if (line.StartsWith("INDEX ", StringComparison.OrdinalIgnoreCase))
            {
                var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length >= 3 && Msf(fields[2]) is long frames) start = start == null ? frames : Math.Min(start.Value, frames);
            }
        }
        EndFile();
        return parts;
    }

    private static long? Msf(string text)
    {
        var bits = text.Split(':');
        return bits.Length == 3 && int.TryParse(bits[0], out var m) && int.TryParse(bits[1], out var s) && int.TryParse(bits[2], out var f)
            ? (m * 60L + s) * 75 + f : null;
    }

    /// A .gdi's track files, whole.
    private static List<TrackPart> GdiTracks(string gdiPath, string text)
    {
        var folder = Path.GetDirectoryName(gdiPath) ?? "";
        var parts = new List<TrackPart>();
        foreach (var raw in text.Split('\n').Skip(1))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            // number lba type sector-size file offset; the file may be quoted.
            string? name = null;
            var quote = line.IndexOf('"');
            if (quote >= 0) { var end = line.IndexOf('"', quote + 1); if (end > quote) name = line[(quote + 1)..end]; }
            else if (line.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: >= 5 } fields) name = fields[4];
            if (name != null) parts.Add(new TrackPart(Path.Combine(folder, name), 0, -1));
        }
        return parts;
    }

    /// A CloneCD image: the .img beside the .ccd, cut at each track's first index.
    private static List<TrackPart> CcdTracks(string ccdPath, string text)
    {
        var image = Path.ChangeExtension(ccdPath, ".img");
        var starts = new SortedDictionary<int, long>();
        var track = -1;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("[TRACK ", StringComparison.OrdinalIgnoreCase) && int.TryParse(line[7..].TrimEnd(']'), out var number)) { track = number; continue; }
            if (line.StartsWith('[')) { track = -1; continue; }
            if (track < 0 || !line.StartsWith("INDEX ", StringComparison.OrdinalIgnoreCase)) continue;
            var equals = line.IndexOf('=');
            if (equals > 0 && long.TryParse(line[(equals + 1)..].Trim(), out var lba))
                starts[track] = starts.TryGetValue(track, out var known) ? Math.Min(known, lba) : lba;
        }
        if (starts.Count <= 1) return new() { new TrackPart(image, 0, -1) };
        var length = FileLength(image);
        var offsets = starts.Values.Select((lba, i) => i == 0 ? 0 : lba * 2352).ToList();
        return offsets.Select((from, i) => new TrackPart(image, from, Math.Max(0, (i + 1 < offsets.Count ? offsets[i + 1] : length) - from))).ToList();
    }

    /// Each track's CRC-32 and size, reading each file once.
    private static List<(uint crc, long size)> HashTracks(List<TrackPart> disc, CancellationToken cancel)
    {
        var tracks = new List<(uint crc, long size)>();
        foreach (var group in disc.GroupBy(part => part.File))
        {
            using var stream = OpenRead(group.Key);
            var length = stream.Length;
            var ranges = group.Select(part => part.Length < 0 ? (0L, length) : (part.Offset, Math.Min(part.Length, Math.Max(0, length - part.Offset)))).ToList();
            var crcs = HashRanges(stream, length, ranges, cancel);
            tracks.AddRange(ranges.Select((range, i) => (crcs[i], range.Item2)));
        }
        return tracks;
    }

    /// The list's entry all of whose tracks are among the disc's.
    private static DatGame? MatchDisc(Dat dat, List<(uint crc, long size)> tracks)
    {
        var have = tracks.ToHashSet();
        foreach (var track in tracks)
            if (dat.ByRom.TryGetValue(track, out var games))
                foreach (var game in games)
                    if (game.Roms.All(have.Contains)) return game;
        return null;
    }

    // MARK: Reading

    private static FileStream OpenRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, FileOptions.SequentialScan);

    private static readonly uint[] Table = BuildTable();

    /// CRC-32 (IEEE) eight bytes at a time, the same values as Crc32.Of.
    private static uint[] BuildTable()
    {
        var table = new uint[8 * 256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        for (var n = 0; n < 256; n++)
        {
            var c = table[n];
            for (var slice = 1; slice < 8; slice++)
            {
                c = table[c & 0xFF] ^ (c >> 8);
                table[slice * 256 + n] = c;
            }
        }
        return table;
    }

    internal static uint Update(uint crc, ReadOnlySpan<byte> data)
    {
        var t = Table;
        var i = 0;
        for (; data.Length - i >= 8; i += 8)
        {
            var one = BinaryPrimitives.ReadUInt32LittleEndian(data[i..]) ^ crc;
            var two = BinaryPrimitives.ReadUInt32LittleEndian(data[(i + 4)..]);
            crc = t[7 * 256 + (one & 0xFF)] ^ t[6 * 256 + ((one >> 8) & 0xFF)] ^ t[5 * 256 + ((one >> 16) & 0xFF)] ^ t[4 * 256 + (one >> 24)]
                ^ t[3 * 256 + (two & 0xFF)] ^ t[2 * 256 + ((two >> 8) & 0xFF)] ^ t[1 * 256 + ((two >> 16) & 0xFF)] ^ t[two >> 24];
        }
        for (; i < data.Length; i++) crc = t[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    /// The CRC-32 of each byte range of a stream (ranges may overlap), reading it once from the start.
    private static uint[] HashRanges(Stream stream, long length, IReadOnlyList<(long offset, long length)> ranges, CancellationToken cancel)
    {
        var crcs = Enumerable.Repeat(0xFFFFFFFFu, ranges.Count).ToArray();
        var end = ranges.Count == 0 ? 0 : ranges.Max(r => r.offset + r.length);
        var buffer = new byte[1 << 20];
        long position = 0;
        stream.Position = 0;
        while (position < end)
        {
            cancel.ThrowIfCancellationRequested();
            var read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, end - position));
            if (read <= 0) break;
            for (var i = 0; i < ranges.Count; i++)
            {
                var from = Math.Max(position, ranges[i].offset);
                var to = Math.Min(position + read, ranges[i].offset + ranges[i].length);
                if (to > from) crcs[i] = Update(crcs[i], buffer.AsSpan((int)(from - position), (int)(to - from)));
            }
            position += read;
        }
        return crcs.Select(c => ~c).ToArray();
    }

    /// The CRC-32 of an N64 dump put in big-endian order: .v64 swaps byte pairs, .n64 reverses each four.
    private static uint HashSwapped(Stream stream, int word, CancellationToken cancel)
    {
        var crc = 0xFFFFFFFFu;
        var buffer = new byte[1 << 20];
        stream.Position = 0;
        int read;
        while ((read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false)) > 0)
        {
            cancel.ThrowIfCancellationRequested();
            for (var i = 0; i + word <= read; i += word) buffer.AsSpan(i, word).Reverse();
            crc = Update(crc, buffer.AsSpan(0, read));
        }
        return ~crc;
    }

    // MARK: The lists

    private sealed record DatGame(string Name, (uint crc, long size)[] Roms);

    private sealed class Dat
    {
        public string Name { get; init; } = "";
        public string Source { get; init; } = "";
        public string Version { get; set; } = "";
        public List<DatGame> Games { get; } = new();
        public Dictionary<(uint crc, long size), List<DatGame>> ByRom { get; } = new();
    }

    /// A list from libretro-database (memory, then the cache under 30 days old, then the network, then an older cache).
    private static async Task<Dat?> DatAsync(string folder, string name, CancellationToken cancel)
    {
        var key = folder + "/" + name;
        await DatGate.WaitAsync(cancel);
        try
        {
            if (Dats.TryGetValue(key, out var known)) return known;
            var cacheFolder = AppPaths.Ensure(Path.Combine(Folder, folder));
            var file = Path.Combine(cacheFolder, name + ".dat");
            string? text = null;
            try
            {
                if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromDays(30)) text = await File.ReadAllTextAsync(file, cancel);
            }
            catch (IOException) { }
            if (text == null)
            {
                try
                {
                    var url = "https://raw.githubusercontent.com/libretro/libretro-database/master/metadat/" + folder + "/" + Uri.EscapeDataString(name + ".dat");
                    using var response = await Http.GetAsync(url, cancel);
                    if (response.IsSuccessStatusCode)
                    {
                        text = await response.Content.ReadAsStringAsync(cancel);
                        try { await File.WriteAllTextAsync(file, text, CancellationToken.None); } catch (IOException) { }
                    }
                    else Log.Write($"verification: {name}: HTTP {(int)response.StatusCode}");
                }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
                catch (Exception error) { Log.Write($"verification: {name}: {error.Message}"); }
                if (text == null && File.Exists(file))
                    try { text = await File.ReadAllTextAsync(file, cancel); } catch (IOException) { }
            }
            if (text == null) return null;
            var dat = ParseDat(text, name, SourceName(folder));
            Dats[key] = dat;
            return dat;
        }
        finally { DatGate.Release(); }
    }

    /// Reads a clrmamepro DAT: `game ( name "..." ... rom ( name "..." size N crc XXXXXXXX md5 ... ) )`. Values may
    /// be quoted or bare; a game may have several roms (a disc's tracks).
    private static Dat ParseDat(string text, string name, string source)
    {
        var dat = new Dat { Name = name, Source = source };
        string? gameName = null;
        var roms = new List<(uint, long)>();
        var depth = 0;

        void Flush()
        {
            if (gameName != null && roms.Count > 0)
            {
                var game = new DatGame(gameName, roms.Distinct().ToArray());
                dat.Games.Add(game);
                foreach (var rom in game.Roms)
                {
                    if (!dat.ByRom.TryGetValue(rom, out var list)) dat.ByRom[rom] = list = new();
                    list.Add(game);
                }
            }
            gameName = null;
            roms.Clear();
        }

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var tokens = Tokens(line);
            if (tokens.Count >= 2 && tokens[0] is "game" or "machine" or "clrmamepro" && tokens[1] == "(")
            {
                Flush();
                depth = tokens[0] == "clrmamepro" ? -1 : 1;
                tokens.RemoveRange(0, 2);
                if (tokens.Count == 0) continue;
            }
            if (depth == -1)
            {
                if (tokens.Count >= 2 && tokens[0] == "version") dat.Version = tokens[1];
                if (tokens.Count > 0 && tokens[0] == ")") depth = 0;
                continue;
            }
            if (depth == 0) continue;
            for (var i = 0; i < tokens.Count; i++)
            {
                if (tokens[i] == "name" && i + 1 < tokens.Count && gameName == null) { gameName = tokens[++i]; continue; }
                if (tokens[i] is "rom" && i + 1 < tokens.Count && tokens[i + 1] == "(")
                {
                    string? romName = null;
                    long? size = null;
                    uint? crc = null;
                    var j = i + 2;
                    for (; j < tokens.Count && tokens[j] != ")"; j++)
                    {
                        if (j + 1 >= tokens.Count) break;
                        switch (tokens[j])
                        {
                            case "name": romName = tokens[++j]; break;
                            case "size": size = long.TryParse(tokens[++j], out var s) ? s : null; break;
                            case "crc": crc = uint.TryParse(tokens[++j], System.Globalization.NumberStyles.HexNumber, null, out var c) ? c : null; break;
                            default: if (tokens[j + 1] != ")") j++; break;
                        }
                    }
                    i = j;
                    var skip = romName != null && (romName.EndsWith(".cue", StringComparison.OrdinalIgnoreCase) || romName.EndsWith(".gdi", StringComparison.OrdinalIgnoreCase));
                    if (size != null && crc != null && !skip) roms.Add((crc.Value, size.Value));
                    continue;
                }
                if (tokens[i] == ")") { Flush(); depth = 0; }
            }
        }
        Flush();
        return dat;
    }

    /// A DAT line as words, quoted strings and parentheses.
    private static List<string> Tokens(string line)
    {
        var tokens = new List<string>();
        var i = 0;
        while (i < line.Length)
        {
            var c = line[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c is '(' or ')') { tokens.Add(c.ToString()); i++; continue; }
            if (c == '"')
            {
                var end = line.IndexOf('"', i + 1);
                if (end < 0) end = line.Length;
                tokens.Add(line[(i + 1)..end]);
                i = end + 1;
                continue;
            }
            var start = i;
            while (i < line.Length && !char.IsWhiteSpace(line[i]) && line[i] is not '(' and not ')') i++;
            tokens.Add(line[start..i]);
        }
        return tokens;
    }

    // MARK: Command-line checks

    /// `KestrelLab.exe --verify-file <game> <system> <report.txt>`: checks one file as the library would (downloading
    /// its list), without adding it to the library. Read only.
    public static int CheckFile(string path, string systemName, string report)
    {
        var lines = new List<string>();
        try
        {
            if (GameSystems.FromRawValue(systemName) is not GameSystem system) { File.WriteAllText(report, "unknown system " + systemName); return 2; }
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var result = CheckAsync(Path.GetFullPath(path), system, CancellationToken.None).GetAwaiter().GetResult();
            lines.Add($"file: {Path.GetFileName(path)} ({system.Name()})");
            lines.Add($"status: {result.Status}");
            lines.Add($"database name: {result.DatabaseName ?? "-"}");
            lines.Add($"source: {result.Source}");
            if (result.Detail != null) lines.Add($"detail: {result.Detail}");
            foreach (var dat in Dats.Values) lines.Add($"list: {dat.Source} {dat.Name}, version {dat.Version}, {dat.Games.Count} entries");
            lines.Add($"describe: {Describe(result)}");
            if (result.Status == VerifyStatus.notInDatabase
                && SuggestSystemAsync(new Game { Title = Path.GetFileNameWithoutExtension(path), System = system, Path = Path.GetFullPath(path) }).GetAwaiter().GetResult() is { } other)
                lines.Add($"suggested: {other.System.Name()} ({other.Name})");
            lines.Add($"time: {clock.ElapsedMilliseconds} ms");
            File.WriteAllLines(report, lines);
            return result.Status == VerifyStatus.unavailable ? 1 : 0;
        }
        catch (Exception error)
        {
            lines.Add("error: " + error);
            File.WriteAllLines(report, lines);
            return 1;
        }
    }

    /// `KestrelLab.exe --verify-check <report.txt>` (CI): made-up lists and made-up games, no network: a DAT parsed, a
    /// cartridge matched by CRC and size, a headered NES game (loose and zipped) matched to a headerless entry, a
    /// two-track cue matched (one .bin per track, and one .bin cut at the cue's indexes), mismatches, unsupported
    /// formats, and results kept until the file changes.
    public static int SelfCheck(string report)
    {
        var lines = new List<string>();
        var failed = false;
        void Check(bool ok, string what)
        {
            lines.Add((ok ? "ok   " : "FAIL ") + what);
            failed |= !ok;
        }

        var work = Path.Combine(AppPaths.Root, "verify-check");
        try
        {
            if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
            Directory.CreateDirectory(work);
            var random = new Random(1983);
            byte[] Bytes(int count) { var b = new byte[count]; random.NextBytes(b); return b; }
            uint Crc(byte[] data) => Crc32.Of(new MemoryStream(data));

            // The fast CRC gives Crc32.Of's values.
            var sample = Bytes(1_000_003);
            Check(~Update(0xFFFFFFFF, sample) == Crc(sample) && ~Update(0xFFFFFFFF, Encoding.ASCII.GetBytes("123456789")) == 0xCBF43926,
                "the eight-bytes-at-a-time CRC-32 matches Crc32.Of (and CBF43926 for \"123456789\")");

            // A made-up DAT, quoted and bare values, one game with two roms.
            var cart = Bytes(32768);
            var other = Bytes(32768);
            var nesData = Bytes(24576);
            var nesHeader = new byte[16];
            Encoding.ASCII.GetBytes("NES\x1A").CopyTo(nesHeader, 0);
            nesHeader[4] = 1; nesHeader[5] = 1;
            var nes = nesHeader.Concat(nesData).ToArray();
            var gbDat = $$"""
                clrmamepro (
                	name "Nintendo - Game Boy"
                	version "20990101-000000"
                )

                game (
                	name "Kestrel Test Cart (World)"
                	region "World"
                	rom ( name "Kestrel Test Cart (World).gb" size {{cart.Length}} crc {{Crc(cart):X8}} md5 00000000000000000000000000000000 sha1 0000000000000000000000000000000000000000 )
                )
                game ( name "Two Roms (Japan) (Rev 1)" rom ( name "a.gb" size 4 crc 0BADF00D ) rom ( name b.gb size 8 crc deadbeef ) )
                """;
            var parsed = ParseDat(gbDat, "Nintendo - Game Boy", NoIntroName);
            Check(parsed.Version == "20990101-000000" && parsed.Games.Count == 2, $"a made-up DAT: version {parsed.Version}, {parsed.Games.Count} games");
            Check(parsed.Games[0].Name == "Kestrel Test Cart (World)" && parsed.Games[0].Roms.Single() == (Crc(cart), cart.Length),
                "its first game: name, size and CRC");
            Check(parsed.Games[1].Name == "Two Roms (Japan) (Rev 1)" && parsed.Games[1].Roms.SequenceEqual(new[] { (0x0BADF00Du, 4L), (0xDEADBEEFu, 8L) }),
                "a one-line game with two roms, bare and lower-case values");
            Dats[NoIntro + "/Nintendo - Game Boy"] = parsed;
            Dats[NoIntro + "/Nintendo - Game Boy Color"] = ParseDat("", "Nintendo - Game Boy Color", NoIntroName);
            Dats[NoIntro + "/Nintendo - Nintendo Entertainment System"] = ParseDat($$"""
                game (
                	name "Kestrel Test NES (World)"
                	rom ( name "Kestrel Test NES (World).unh" size {{nesData.Length}} crc {{Crc(nesData):X8}} )
                )
                """, "Nintendo - Nintendo Entertainment System", NoIntroName);

            Game Make(string name, byte[]? data, GameSystem system)
            {
                var path = Path.Combine(work, name);
                if (data != null) File.WriteAllBytes(path, data);
                return new Game { Title = name, Path = path, System = system };
            }
            VerifyResult Run(Game game) => VerifyAsync(game).GetAwaiter().GetResult();
            var changes = new List<Guid>();
            Changed += changes.Add;

            // A cartridge by CRC and size.
            var good = Make("Kestrel Test Cart.gb", cart, GameSystem.gb);
            var result = Run(good);
            Check(result.Status == VerifyStatus.verified && result.DatabaseName == "Kestrel Test Cart (World)" && result.Source == NoIntroName,
                "a cartridge matched by CRC and size: " + Describe(result));

            // The same bytes under a different size don't match; different bytes don't either.
            var longer = Make("Longer.gb", cart.Concat(new byte[] { 0 }).ToArray(), GameSystem.gb);
            var bad = Make("Other.gb", other, GameSystem.gb);
            var r1 = Run(longer);
            var r2 = Run(bad);
            Check(r1.Status == VerifyStatus.notInDatabase && r2.Status == VerifyStatus.notInDatabase, "a mismatch: " + Describe(r2));

            // A headered NES game whose list entry is headerless, loose and zipped.
            var loose = Make("Kestrel Test NES.nes", nes, GameSystem.nes);
            result = Run(loose);
            Check(result.Status == VerifyStatus.verified && result.DatabaseName == "Kestrel Test NES (World)", "a .nes with its iNES header, listed without it: " + Describe(result));
            var zipPath = Path.Combine(work, "Kestrel Test NES.zip");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            using (var entry = zip.CreateEntry("Kestrel Test NES.nes").Open()) entry.Write(nes);
            result = Run(new Game { Title = "zipped", Path = zipPath, System = GameSystem.nes });
            Check(result.Status == VerifyStatus.verified && result.DatabaseName == "Kestrel Test NES (World)", "the same game zipped: " + Describe(result));

            // A two-track disc: one .bin per track, and both in one .bin cut at the cue's indexes.
            var track1 = Bytes(2352 * 40);
            var track2 = Bytes(2352 * 25);
            Dats[Redump + "/Sony - PlayStation"] = ParseDat($$"""
                game (
                	name "Kestrel Test Disc (Europe)"
                	rom ( name "Kestrel Test Disc (Europe) (Track 1).bin" size {{track1.Length}} crc {{Crc(track1):X8}} )
                	rom ( name "Kestrel Test Disc (Europe) (Track 2).bin" size {{track2.Length}} crc {{Crc(track2):X8}} )
                )
                """, "Sony - PlayStation", RedumpName);
            File.WriteAllBytes(Path.Combine(work, "Disc (Track 1).bin"), track1);
            File.WriteAllBytes(Path.Combine(work, "Disc (Track 2).bin"), track2);
            var split = Make("Disc.cue", null, GameSystem.ps1);
            File.WriteAllText(split.Path, "FILE \"Disc (Track 1).bin\" BINARY\r\n  TRACK 01 MODE2/2352\r\n    INDEX 01 00:00:00\r\n"
                + "FILE \"Disc (Track 2).bin\" BINARY\r\n  TRACK 02 AUDIO\r\n    INDEX 00 00:00:00\r\n    INDEX 01 00:02:00\r\n");
            result = Run(split);
            Check(result.Status == VerifyStatus.verified && result.DatabaseName == "Kestrel Test Disc (Europe)" && result.Source == RedumpName,
                "a two-track .cue, one .bin per track: " + Describe(result));
            File.WriteAllBytes(Path.Combine(work, "Merged.bin"), track1.Concat(track2).ToArray());
            var merged = Make("Merged.cue", null, GameSystem.ps1);
            // Track 2's pregap (INDEX 00) starts 40 sectors in, its INDEX 01 two seconds (150 sectors) later would be past
            // the end of this small image, so INDEX 01 is put 10 sectors after.
            File.WriteAllText(merged.Path, "FILE Merged.bin BINARY\n  TRACK 01 MODE2/2352\n    INDEX 01 00:00:00\n  TRACK 02 AUDIO\n    INDEX 00 00:00:40\n    INDEX 01 00:00:50\n");
            result = Run(merged);
            Check(result.Status == VerifyStatus.verified && result.DatabaseName == "Kestrel Test Disc (Europe)", "the same disc as one .bin cut at the cue's indexes: " + Describe(result));

            // A disc whose second track differs: every track the entry lists has to match.
            var changed = track2.ToArray();
            changed[100] ^= 0xFF;
            File.WriteAllBytes(Path.Combine(work, "Bad (Track 2).bin"), changed);
            var badDisc = Make("Bad.cue", null, GameSystem.ps1);
            File.WriteAllText(badDisc.Path, "FILE \"Disc (Track 1).bin\" BINARY\n  TRACK 01 MODE2/2352\n    INDEX 01 00:00:00\nFILE \"Bad (Track 2).bin\" BINARY\n  TRACK 02 AUDIO\n    INDEX 01 00:00:00\n");
            result = Run(badDisc);
            Check(result.Status == VerifyStatus.notInDatabase && result.Source == RedumpName, "a disc with one changed track: " + Describe(result));
            var lostDisc = Make("Lost.cue", null, GameSystem.ps1);
            File.WriteAllText(lostDisc.Path, "FILE \"Nowhere (Track 1).bin\" BINARY\n  TRACK 01 MODE2/2352\n    INDEX 01 00:00:00\n");
            result = Run(lostDisc);
            Check(result.Status == VerifyStatus.unavailable, "a cue whose track file is missing: " + Describe(result));

            // Formats and consoles that aren't checked.
            var rvz = Make("Game.rvz", Bytes(64), GameSystem.wii);
            result = Run(rvz);
            Check(result.Status == VerifyStatus.unsupportedFormat && Describe(result) == "Kestrel Lab can't check .rvz files", "an .rvz: " + Describe(result));
            result = Run(Make("Game.chd", Bytes(64), GameSystem.ps1));
            Check(result.Status == VerifyStatus.unsupportedFormat, "a .chd: " + Describe(result));
            result = Run(Make("game.zip", Bytes(64), GameSystem.arcade));
            Check(result.Status == VerifyStatus.unsupportedFormat, "an arcade set: " + Describe(result));

            // Results stay while the file is unchanged, are read back from results.json, and go when it changes.
            Check(For(good)?.Status == VerifyStatus.verified && For(bad)?.Status == VerifyStatus.notInDatabase, "results are kept by game");
            lock (ResultsGate) _results = null;
            Check(For(good)?.DatabaseName == "Kestrel Test Cart (World)" && File.Exists(Path.Combine(Folder, "results.json")), "results.json is read back");
            Check(For(lostDisc) == null || For(lostDisc)!.Status == VerifyStatus.unavailable, "an unavailable result isn't written to results.json");
            File.WriteAllBytes(good.Path, other);
            File.SetLastWriteTimeUtc(good.Path, DateTime.UtcNow.AddMinutes(1));
            Check(For(good) == null, "a changed file has no result until it is checked again");
            Check(changes.Contains(good.Id) && changes.Contains(split.Id), $"Changed was raised ({changes.Count} times)");

            // VerifyAllAsync: cartridges first, discs after, with progress.
            var order = new List<(int, int)>();
            var all = new[] { split, good, merged, bad };
            File.SetLastWriteTimeUtc(split.Path, DateTime.UtcNow.AddMinutes(2));
            changes.Clear();
            VerifyAllAsync(all, new SyncProgress(order.Add)).GetAwaiter().GetResult();
            Check(order.Count == 5 && order[^1] == (4, 4), $"VerifyAllAsync went through {order.Count - 1} games");
            Check(changes.Count >= 1 && changes[0] == good.Id && For(good)?.Status == VerifyStatus.notInDatabase && For(split)?.Status == VerifyStatus.verified,
                "the changed cartridge was checked before the disc");
            Changed -= changes.Add;
        }
        catch (Exception error)
        {
            lines.Add("FAIL " + error);
            failed = true;
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch (Exception) { }
        }
        lines.Add(failed ? "FAIL" : "PASS");
        File.WriteAllLines(report, lines);
        return failed ? 1 : 0;
    }

    /// Progress reported where it happens (Progress<T> would post to a thread pool with no UI).
    private sealed class SyncProgress(Action<(int, int)> report) : IProgress<(int done, int total)>
    {
        public void Report((int done, int total) value) => report(value);
    }
}
