using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Kestrel.Models;

/// One cheat (iOS GameCheat): a name, the code as the core takes it, on or off.
public sealed class GameCheat
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public bool Enabled { get; set; }

    public string DisplayName => System.Net.WebUtility.HtmlDecode(Name);
}

/// Cheats for each game, kept by library id in cheats.json; codes from the libretro-database catalog on GitHub, a
/// .cht file, or typed in. GameCube, Wii, PSP, 3DS and Dreamcast use their own formats (ConsoleCheats), found in
/// Dolphin's own game settings, the libretro database and FlagBrew's Sharkive, as on iPhone.
public static class GameCheats
{
    public static string? CatalogFolder(GameSystem system) => system switch
    {
        GameSystem.nes => "Nintendo - Nintendo Entertainment System",
        GameSystem.snes => "Nintendo - Super Nintendo Entertainment System",
        GameSystem.genesis => "Sega - Mega Drive - Genesis",
        GameSystem.gb => "Nintendo - Game Boy",
        GameSystem.gbc => "Nintendo - Game Boy Color",
        GameSystem.gba => "Nintendo - Game Boy Advance",
        GameSystem.nds => "Nintendo - Nintendo DS",
        GameSystem.n64 => "Nintendo - Nintendo 64",
        GameSystem.ps1 => "Sony - PlayStation",
        GameSystem.psp => "Sony - PlayStation Portable",
        GameSystem.dreamcast => "Sega - Dreamcast",
        _ => null,
    };

    public static bool Supports(GameSystem system) => CatalogFolder(system) != null || system is GameSystem.gamecube or GameSystem.wii or GameSystem.n3ds;

    /// The code as this console's core takes it, or null when it isn't one.
    public static string? Normalize(GameSystem system, string input) => system switch
    {
        GameSystem.gamecube or GameSystem.wii => ConsoleCheats.DolphinCanonical(input),
        GameSystem.psp => ConsoleCheats.PspCanonical(input),
        GameSystem.n3ds => ConsoleCheats.N3dsCanonical(input),
        GameSystem.dreamcast => ConsoleCheats.DreamcastCanonical(input),
        _ => Normalize(input),
    };

    /// Codes for the libretro cheat interface: lines joined by "+", upper case. Null when it isn't a code at all.
    public static string? Normalize(string input)
    {
        var lines = input.Split('\n', '\r').Select(line => line.Trim()).Where(line => line.Length > 0);
        var code = string.Join("+", lines).ToUpperInvariant();
        return code.Length is >= 6 and <= 4096 && Regex.IsMatch(code, @"^[0-9A-Z+:\-? ]+$") ? code : null;
    }

    /// The codes to hand the core: NES, SNES and Mega Drive cores take one code per call (iOS installCheats).
    public static List<string> CoreCodes(GameSystem system, IEnumerable<GameCheat> cheats)
    {
        var codes = new List<string>();
        foreach (var cheat in cheats.Where(cheat => cheat.Enabled))
        {
            if (Normalize(cheat.Code) is not string code) continue;
            if (system is GameSystem.nes or GameSystem.snes or GameSystem.genesis) codes.AddRange(code.Split('+'));
            else codes.Add(code);
        }
        return codes;
    }

    /// A RetroArch .cht file: cheatN_desc / cheatN_code; memory-poke entries (handler 1) are skipped as on iPhone.
    public static List<GameCheat> Parse(string text, GameSystem system, string? discId = null)
    {
        if (system == GameSystem.n3ds) return ConsoleCheats.ParseSharkive(text);
        if (system == GameSystem.psp && ConsoleCheats.LooksLikePspIni(text)) return ConsoleCheats.ParsePspIni(text, discId);
        if (system is GameSystem.gamecube or GameSystem.wii && ConsoleCheats.LooksLikeDolphinIni(text)) return ConsoleCheats.ParseDolphinIni(text);
        var entries = new SortedDictionary<int, Dictionary<string, string>>();
        foreach (var line in text.Split('\n'))
        {
            var at = line.IndexOf('=');
            if (at <= 0) continue;
            var key = line[..at].Trim();
            var match = Regex.Match(key, @"^cheat(\d+)_(\w+)$");
            if (!match.Success) continue;
            var number = int.Parse(match.Groups[1].Value);
            if (!entries.TryGetValue(number, out var row)) entries[number] = row = new();
            row[match.Groups[2].Value] = line[(at + 1)..].Trim().Trim('"');
        }
        if (system == GameSystem.dreamcast) return ConsoleCheats.DreamcastFromCht(entries);
        var result = new List<GameCheat>();
        foreach (var (number, row) in entries)
        {
            if (row.GetValueOrDefault("handler") == "1" || !row.TryGetValue("code", out var raw) || Normalize(system, raw) is not string code) continue;
            var name = row.GetValueOrDefault("desc");
            result.Add(new GameCheat { Name = string.IsNullOrEmpty(name) ? $"Cheat {result.Count + 1}" : name, Code = code });
        }
        return result;
    }

    // MARK: Storage

    private static string FilePath => Path.Combine(AppPaths.Root, "cheats.json");
    private static readonly object Lock = new();
    private static Dictionary<Guid, List<GameCheat>>? _all;

    private static Dictionary<Guid, List<GameCheat>> All()
    {
        if (_all != null) return _all;
        try
        {
            if (File.Exists(FilePath)) _all = JsonSerializer.Deserialize<Dictionary<Guid, List<GameCheat>>>(File.ReadAllText(FilePath));
        }
        catch (Exception error) { Log.Write("cheats: " + error.Message); }
        return _all ??= new();
    }

    public static List<GameCheat> For(Guid game)
    {
        lock (Lock) return All().TryGetValue(game, out var list) ? list.ToList() : new List<GameCheat>();
    }

    public static void Save(Guid game, List<GameCheat> cheats)
    {
        lock (Lock)
        {
            if (cheats.Count == 0) All().Remove(game); else All()[game] = cheats.ToList();
            try { AtomicFile.Write(FilePath, JsonSerializer.SerializeToUtf8Bytes(All(), new JsonSerializerOptions { WriteIndented = true })); }
            catch (IOException error) { Log.Write("cheats: " + error.Message); }
        }
    }

    /// Adds cheats not already in the list (same code), keeping the list's order.
    public static int Merge(List<GameCheat> into, IEnumerable<GameCheat> found)
    {
        var known = into.Select(cheat => cheat.Code).ToHashSet();
        var added = 0;
        foreach (var cheat in found)
            if (known.Add(cheat.Code)) { into.Add(cheat); added++; }
        return added;
    }

    // MARK: The libretro-database catalog (iOS CheatCatalog)

    private static readonly HttpClient Http = CreateClient();
    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("KestrelLab");
        return client;
    }

    private sealed record Entry(string path, string sha);
    private sealed record Tree(List<Entry> tree);

    /// The cheat files for a console, cached on disk for a week.
    public static async Task<List<string>> CatalogAsync(GameSystem system, CancellationToken cancel = default)
    {
        if (CatalogFolder(system) is not string folder) return new();
        var cache = Path.Combine(AppPaths.Ensure(Path.Combine(AppPaths.Root, "Cache", "CheatCatalog")), system.RawValue() + ".json");
        try
        {
            if (File.Exists(cache) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cache) < TimeSpan.FromDays(7))
                return JsonSerializer.Deserialize<List<string>>(await File.ReadAllTextAsync(cache, cancel)) ?? new();
        }
        catch (Exception) { }
        var root = JsonSerializer.Deserialize<List<Entry>>(await Http.GetStringAsync("https://api.github.com/repos/libretro/libretro-database/contents/cht", cancel));
        var sha = root?.FirstOrDefault(entry => entry.path == "cht/" + folder)?.sha;
        if (sha == null) return new();
        var tree = JsonSerializer.Deserialize<Tree>(await Http.GetStringAsync($"https://api.github.com/repos/libretro/libretro-database/git/trees/{sha}?recursive=1", cancel));
        var names = tree?.tree.Select(entry => entry.path).Where(path => path.EndsWith(".cht", StringComparison.Ordinal)).ToList() ?? new();
        if (names.Count > 0) await File.WriteAllTextAsync(cache, JsonSerializer.Serialize(names), cancel);
        return names;
    }

    /// Catalog files for a title, best first: the same name, then the same words, then names that start with them.
    public static List<string> Matches(List<string> catalog, string fileName, string title, int take = 8)
    {
        var exact = Path.GetFileNameWithoutExtension(fileName);
        var key = CoverArt.Key(title);
        if (key.Length < 3) return new();
        return catalog
            .Select(path => (path, name: Path.GetFileNameWithoutExtension(path)))
            .Select(item => (item.path, rank: item.name == exact ? 0 : CoverArt.Key(item.name) == key ? 1 : CoverArt.Key(item.name).StartsWith(key, StringComparison.Ordinal) ? 2 : 9,
                usa: item.name.Contains("(USA") ? 0 : 1))
            .Where(item => item.rank < 9)
            .OrderBy(item => item.rank).ThenBy(item => item.usa).ThenBy(item => item.path.Length)
            .Select(item => item.path).Take(take).ToList();
    }

    /// Every catalog file that could be this game's, best first (the cheats screen's matching files, iOS
    /// CheatCatalog.matches): the player picks another when the first isn't right.
    public static async Task<List<string>> MatchingFilesAsync(Game game, CancellationToken cancel = default) =>
        CatalogFolder(game.System) == null ? new() : Matches(await CatalogAsync(game.System, cancel), Path.GetFileName(game.Path), game.Title, 400);

    /// The community list's warning (iOS GameCheats: CheatFreezeWatch's note).
    public const string FreezeWarning = "These codes come from a community list (libretro). Some, especially Game Genie codes that change the game's program, can freeze a game. If a game freezes, turn cheats off one at a time to find the one causing it.";

    public static async Task<List<GameCheat>> DownloadAsync(GameSystem system, string file, CancellationToken cancel = default)
    {
        var folder = CatalogFolder(system)!;
        var url = "https://raw.githubusercontent.com/libretro/libretro-database/master/cht/" + Uri.EscapeDataString(folder) + "/" + Uri.EscapeDataString(file);
        return Parse(await Http.GetStringAsync(url, cancel), system);
    }

    /// What identifies the running game to its cheat source: the GameCube/Wii disc ID and revision, the 3DS title ID.
    public sealed record Identity(string? DiscId = null, int Revision = 0, ulong TitleId = 0);

    /// Finds cheats for a game: Dolphin's own game settings (shipped with the core) by disc ID, Sharkive by 3DS title
    /// ID, else the libretro database by name. Returns the cheats and where they came from, or null for none.
    public static async Task<(List<GameCheat> cheats, string source)?> FindAsync(Game game, Identity identity, CancellationToken cancel = default)
    {
        switch (game.System)
        {
            case GameSystem.gamecube or GameSystem.wii:
                if (identity.DiscId is not string disc) return null;
                var local = ConsoleCheats.DolphinLocal(AppPaths.SystemFiles, disc, identity.Revision);
                return local.Count == 0 ? null : (local, "Dolphin's game settings");
            case GameSystem.n3ds:
                if (identity.TitleId == 0) return null;
                using (var response = await Http.GetAsync($"https://raw.githubusercontent.com/FlagBrew/Sharkive/master/3ds/{identity.TitleId:X16}.txt", cancel))
                {
                    if (!response.IsSuccessStatusCode) return null;
                    var sharkive = ConsoleCheats.ParseSharkive(await response.Content.ReadAsStringAsync(cancel));
                    return sharkive.Count == 0 ? null : (sharkive, "Sharkive");
                }
            default:
                var catalog = await CatalogAsync(game.System, cancel);
                var file = Matches(catalog, Path.GetFileName(game.Path), game.Title).FirstOrDefault();
                if (file == null) return null;
                return (await DownloadAsync(game.System, file, cancel), Path.GetFileNameWithoutExtension(file));
        }
    }
}
