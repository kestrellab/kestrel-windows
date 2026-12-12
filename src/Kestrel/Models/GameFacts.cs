using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace Kestrel.Models;

/// A game's release year, genre, number of players and developer, as the libretro database lists them (the iPhone's GameFacts).
public sealed record GameFacts(int? Year, string? Genre, int? Players, string? Developer = null)
{
    public GameFacts Fill(GameFacts other) => new(Year ?? other.Year, Genre ?? other.Genre, Players ?? other.Players, Developer ?? other.Developer);
}

/// Looks up release year, genre and players in the libretro database: cartridges by CRC-32 (No-Intro), discs by the
/// serial (PlayStation, PSP) or disc ID (GameCube, Wii) their emulator reported. No-Intro consoles have these in
/// metadat/releaseyear, metadat/genre and metadat/maxusers; the disc consoles have one combined file. Each console's
/// table is downloaded once and kept for 30 days under Cache\GameFacts.
public static class GameFactsDatabase
{
    public enum Lookup { found, notFound, unavailable }

    private static readonly HttpClient Http = CreateClient();
    private static readonly Dictionary<GameSystem, Dictionary<string, GameFacts>> Indexes = new();
    private static readonly System.Threading.SemaphoreSlim Gate = new(1, 1);

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("KestrelLab");
        return client;
    }

    /// The No-Intro list each cartridge console's games are named in (the iPhone's GameIdentifier.source).
    private static string? NoIntro(GameSystem system) => system switch
    {
        GameSystem.nes => "Nintendo - Nintendo Entertainment System.dat",
        GameSystem.snes => "Nintendo - Super Nintendo Entertainment System.dat",
        GameSystem.genesis => "Sega - Mega Drive - Genesis.dat",
        GameSystem.gb => "Nintendo - Game Boy.dat",
        GameSystem.gbc => "Nintendo - Game Boy Color.dat",
        GameSystem.n64 => "Nintendo - Nintendo 64.dat",
        GameSystem.gba => "Nintendo - Game Boy Advance.dat",
        GameSystem.nds => "Nintendo - Nintendo DS.dat",
        GameSystem.pcEngine => "NEC - PC Engine - TurboGrafx 16.dat",
        GameSystem.atari2600 => "Atari - 2600.dat",
        GameSystem.lynx => "Atari - Lynx.dat",
        GameSystem.jaguar => "Atari - Jaguar.dat",
        GameSystem.virtualBoy => "Nintendo - Virtual Boy.dat",
        GameSystem.ngp => "SNK - Neo Geo Pocket Color.dat",
        GameSystem.wonderSwan => "Bandai - WonderSwan Color.dat",
        GameSystem.sg1000 => "Sega - SG-1000.dat",
        GameSystem.masterSystem => "Sega - Master System - Mark III.dat",
        GameSystem.gameGear => "Sega - Game Gear.dat",
        GameSystem.atari7800 => "Atari - 7800.dat",
        GameSystem.atari5200 => "Atari - 5200.dat",
        GameSystem.colecoVision => "Coleco - ColecoVision.dat",
        GameSystem.intellivision => "Mattel - Intellivision.dat",
        GameSystem.pokemonMini => "Nintendo - Pokemon Mini.dat",
        GameSystem.msx => "Microsoft - MSX.dat",
        _ => null,
    };

    private static string[] Sources(GameSystem system) => system switch
    {
        GameSystem.ps1 => new[] { "metadat/Sony - PlayStation.dat" },
        GameSystem.ps2 => new[] { "metadat/Sony - PlayStation 2.dat" },
        GameSystem.psp => new[] { "metadat/Sony - PlayStation Portable.dat", "metadat/releaseyear/Sony - PlayStation Portable.dat", "metadat/genre/Sony - PlayStation Portable.dat", "metadat/developer/Sony - PlayStation Portable.dat" },
        GameSystem.gamecube => new[] { "dat/Nintendo - GameCube.dat" },
        GameSystem.wii => new[] { "dat/Nintendo - Wii.dat" },
        _ => NoIntro(system) is string name ? new[] { "metadat/releaseyear/" + name, "metadat/genre/" + name, "metadat/maxusers/" + name, "metadat/developer/" + name } : Array.Empty<string>(),
    };

    private static bool ByChecksum(GameSystem system) => NoIntro(system) != null;

    /// Whether this console has any of the three facts in the database.
    public static bool Covers(GameSystem system) => Sources(system).Length > 0;

    /// The facts for one game. `unavailable`: the database couldn't be downloaded (try again later).
    public static async Task<(Lookup result, GameFacts? facts)> FactsAsync(Game game)
    {
        var system = game.System;
        var paths = Sources(system);
        if (paths.Length == 0) return (Lookup.notFound, null);
        var keys = ByChecksum(system)
            ? await Task.Run(() => Checksums(game.Path, system))
            : game.MediaId is { Length: > 0 } id ? new List<string> { NormalizedSerial(id) } : new List<string>();
        if (keys.Count == 0) return (Lookup.notFound, null);
        var index = await IndexAsync(system, paths);
        if (index == null) return (Lookup.unavailable, null);
        foreach (var key in keys) if (index.TryGetValue(key, out var facts)) return (Lookup.found, facts);
        return (Lookup.notFound, null);
    }

    public static string NormalizedSerial(string serial) => new(serial.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// The CRC-32s the No-Intro list may know this file by: without an iNES or copier header, N64 in big-endian order,
    /// a Lynx or 7800 file with and without its header. A zipped game: the CRC its archive records.
    private static List<string> Checksums(string path, GameSystem system)
    {
        var keys = new List<string>();
        try
        {
            if (Archives.IsArchive(path))
            {
                if (Archives.GameChecksum(path) is { } inside) keys.Add(inside.crc.ToString("X8"));
                return keys;
            }
            var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
            if (system == GameSystem.pcEngine && ext != "pce") return keys;
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0 || info.Length > 1L << 30) return keys;
            if (system == GameSystem.n64)
            {
                var bytes = File.ReadAllBytes(path);
                if (bytes.Length >= 4 && bytes[0] == 0x37 && bytes[1] == 0x80)
                    for (var i = 0; i + 1 < bytes.Length; i += 2) (bytes[i], bytes[i + 1]) = (bytes[i + 1], bytes[i]);
                else if (bytes.Length >= 4 && bytes[0] == 0x40 && bytes[1] == 0x12)
                    for (var i = 0; i + 3 < bytes.Length; i += 4) { (bytes[i], bytes[i + 3]) = (bytes[i + 3], bytes[i]); (bytes[i + 1], bytes[i + 2]) = (bytes[i + 2], bytes[i + 1]); }
                keys.Add(Crc32.Of(new MemoryStream(bytes)).ToString("X8"));
                return keys;
            }
            using var stream = File.OpenRead(path);
            var head = new byte[16];
            var got = stream.Read(head, 0, head.Length);
            var skip = system switch
            {
                GameSystem.nes when got >= 4 && head[0] == 0x4E && head[1] == 0x45 && head[2] == 0x53 && head[3] == 0x1A => 16L,
                GameSystem.snes when info.Length % 1024 == 512 => 512L,
                GameSystem.pcEngine when info.Length % 8192 == 512 => 512L,
                _ => 0L,
            };
            stream.Position = skip;
            keys.Add(Crc32.Of(stream).ToString("X8"));
            // A .lnx file opens with a 64-byte header, a .a78 with 128; the list names dumps both ways.
            var header = system switch
            {
                GameSystem.lynx when got >= 4 && head[0] == (byte)'L' && head[1] == (byte)'Y' && head[2] == (byte)'N' && head[3] == (byte)'X' => 64L,
                GameSystem.atari7800 when got >= 10 && System.Text.Encoding.ASCII.GetString(head, 1, 9) == "ATARI7800" => 128L,
                _ => 0L,
            };
            if (header > 0 && info.Length > header)
            {
                stream.Position = header;
                keys.Add(Crc32.Of(stream).ToString("X8"));
            }
        }
        catch (Exception error) { Log.Write("game facts: " + error.Message); }
        return keys;
    }

    private static async Task<Dictionary<string, GameFacts>?> IndexAsync(GameSystem system, string[] paths)
    {
        await Gate.WaitAsync();
        try
        {
            if (Indexes.TryGetValue(system, out var cached)) return cached;
            var folder = AppPaths.Ensure(Path.Combine(AppPaths.Root, "Cache", "GameFacts"));
            var file = Path.Combine(folder, system + ".2.json");
            try
            {
                if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromDays(30)
                    && JsonSerializer.Deserialize<Dictionary<string, GameFacts>>(await File.ReadAllTextAsync(file)) is { } saved)
                    return Indexes[system] = saved;
            }
            catch (Exception) { }
            var index = new Dictionary<string, GameFacts>();
            foreach (var path in paths)
            {
                var url = "https://raw.githubusercontent.com/libretro/libretro-database/master/" + string.Join("/", path.Split('/').Select(Uri.EscapeDataString));
                using var response = await Http.GetAsync(url);
                // A file the database doesn't have (yet) for this console is no reason to give up on the others.
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound) continue;
                if (!response.IsSuccessStatusCode) return null;
                foreach (var (key, facts) in Parse(await response.Content.ReadAsStringAsync()))
                    index[key] = index.TryGetValue(key, out var known) ? known.Fill(facts) : facts;
            }
            Indexes[system] = index;
            try { await File.WriteAllTextAsync(file, JsonSerializer.Serialize(index)); } catch (Exception) { }
            return index;
        }
        catch (Exception error)
        {
            Log.Write("game facts: " + error.Message);
            return null;
        }
        finally { Gate.Release(); }
    }

    /// Reads a clrmamepro DAT: each `game (` block has some of releaseyear, genre and users, and one or more crc or
    /// serial values. Values may be quoted or bare.
    public static Dictionary<string, GameFacts> Parse(string text)
    {
        var index = new Dictionary<string, GameFacts>();
        int? year = null, players = null;
        string? genre = null, developer = null;
        var keys = new List<string>();

        void Flush()
        {
            if (year != null || genre != null || players != null || developer != null)
            {
                var facts = new GameFacts(year, genre, players, developer);
                foreach (var key in keys) index[key] = index.TryGetValue(key, out var known) ? known.Fill(facts) : facts;
            }
            year = players = null;
            genre = developer = null;
            keys.Clear();
        }

        static string? Value(string line, string field)
        {
            if (!line.StartsWith(field + " ", StringComparison.Ordinal)) return null;
            var rest = line[(field.Length + 1)..].Trim();
            if (rest.StartsWith('"'))
            {
                var end = rest.IndexOf('"', 1);
                if (end < 0) return null;
                rest = rest[1..end];
            }
            rest = rest.Trim();
            return rest.Length == 0 ? null : rest;
        }

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim(' ', '\t', '\r');
            if (line.StartsWith("game (", StringComparison.Ordinal)) { Flush(); continue; }
            if (Value(line, "releaseyear") is string y && y.Length >= 4 && int.TryParse(y[..4], out var parsedYear) && parsedYear is >= 1970 and <= 2100) year = parsedYear;
            else if (Value(line, "genre") is string g) genre = g;
            else if (Value(line, "developer") is string d) developer = d;
            else if (Value(line, "users") is string u && int.TryParse(u, out var users) && users is >= 1 and <= 64) players = users;
            var crcAt = line.IndexOf(" crc ", StringComparison.Ordinal);
            var crcStart = crcAt >= 0 ? crcAt + 5 : line.StartsWith("crc ", StringComparison.Ordinal) ? 4 : -1;
            if (crcStart >= 0 && line.Length >= crcStart + 8)
            {
                var crc = line.Substring(crcStart, 8).ToUpperInvariant();
                if (crc.All(Uri.IsHexDigit)) keys.Add(crc);
            }
            var serialAt = line.IndexOf("serial \"", StringComparison.Ordinal);
            if (serialAt >= 0)
            {
                var start = serialAt + 8;
                var end = line.IndexOf('"', start);
                if (end > start && NormalizedSerial(line[start..end]) is { Length: > 0 } serial) keys.Add(serial);
            }
        }
        Flush();
        return index;
    }
}

/// A list of games the player made ("Couch co-op", "Finish this year"), kept in collections.json beside the library
/// (the iPhone's GameCollection); a game can be in any number of them.
public sealed class GameCollection
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public List<Guid> GameIds { get; set; } = new();
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
