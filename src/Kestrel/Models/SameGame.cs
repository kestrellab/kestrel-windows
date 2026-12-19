using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Kestrel.Models;

/// Whether two files are the same game: for the same console, with the same name (the Android app's SameGame.kt, the
/// same rule). The name is the database's when the file was recognised, else the file's own or the one the player gave
/// it, so a renamed, zipped or second copy is found out.
///
/// Another region, language, revision or dump of a game is the same game. Anything else a name says in brackets (a hack,
/// a translation, a demo, another disc, an update) makes it a game of its own. A file whose name says nothing
/// ("disc.gdi", "EBOOT.PBP") is only compared once it is recognised.
///
/// Only games being added are checked: games already in the library are never taken out for this
/// (LibraryStore.RemoveDuplicates has its own, stricter rule).
public static class SameGame
{
    /// What a game goes by: its names, plain, and what sets it apart from others of that name.
    public sealed record Name(IReadOnlyCollection<string> Titles, IReadOnlySet<string> Apart);

    private static readonly ConcurrentDictionary<(string?, string, string), Name> Names = new();

    /// The names of one of a game's files (a game of several discs has one for each).
    private static Name Of(Game game, string path)
    {
        // An engine game's file is called the same in every game: its folder has the name.
        var file = Path.GetFileName(ConsoleFolders.EngineFolder(path, game.System) ?? path);
        var known = path == game.Path && GameVerification.For(game) is { Status: VerifyStatus.verified, DatabaseName: { Length: > 0 } name } && !name.Contains(" + ") ? name : null;
        return Names.GetOrAdd((known, game.DisplayTitle, file), key => Of(key.Item1, key.Item2, key.Item3));
    }

    internal static Name Of(string? known, string title, string file)
    {
        // A name in the database is a whole name: what follows its last full stop isn't a file's ending.
        var said = known ?? Copy.Replace(Path.GetFileNameWithoutExtension(file), "");
        var titles = new[] { Plain(Swapped(title)), Plain(Swapped(Game.CleanTitle(said + ".x"))) }.OfType<string>().Distinct().ToList();
        var apart = Tag.Matches(said).Select(m => ApartBy(m.Groups[1].Value.Trim(), m.Value.StartsWith('['))).OfType<string>().ToHashSet();
        return new Name(titles, apart);
    }

    /// "Zelda - Copy", as Windows names a second copy.
    private static readonly Regex Copy = new(@"\s+-\s+copy$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Tag = new(@"[(\[]([^)\]]*)[)\]]");
    private static readonly Regex Article = new(@"^(the|an|a)\s+(?=\S)");
    private static readonly Regex ArticleLast = new(@"^(.*?), (The|A|An)(?= - |$)");
    /// Names many different games' files have.
    private static readonly Regex SaysNothing = Whole(@"(eboot|boot|main|default|game|rom|disc|disk|cd|dvd|gd|track|image|img|iso|file|download|backup|dump|unknown|untitled|index|param|content|data|base|floppy|tape|autorun)[0-9]*");

    private static Regex Whole(string pattern, RegexOptions options = RegexOptions.None) => new($@"\A(?:{pattern})\z", options | RegexOptions.CultureInvariant);

    /// "Legend of Kestrel, The - Wings" as "The Legend of Kestrel - Wings".
    private static string Swapped(string title) => ArticleLast.Replace(title, "$2 $1");

    /// A title as letters and digits only: no case, accents, punctuation or leading article. Null when it says nothing.
    internal static string? Plain(string title)
    {
        // Latin accents only: the marks that make one kana another stay.
        var bare = new string(title.Normalize(NormalizationForm.FormD).Where(c => c is < '\u0300' or > '\u036F').ToArray()).Normalize(NormalizationForm.FormC);
        var flat = Article.Replace(bare.ToLowerInvariant().Replace("&", " and ").Replace("+", " plus ").Trim(), "");
        var plain = new string(flat.Where(char.IsLetterOrDigit).ToArray());
        return plain.Length == 0 || SaysNothing.IsMatch(plain) ? null : plain;
    }

    private static readonly HashSet<string> Places = new(StringComparer.Ordinal)
    {
        "USA", "Europe", "Japan", "World", "Korea", "Brazil", "Asia", "Australia", "Canada", "China", "Taiwan", "Hong Kong", "France",
        "Germany", "Spain", "Italy", "Netherlands", "Sweden", "Denmark", "Norway", "Finland", "Russia", "UK", "Scandinavia", "Portugal",
        "Greece", "Poland", "India", "Mexico", "Argentina", "New Zealand", "Belgium", "Switzerland", "Austria", "Ireland", "Israel",
        "South Africa", "Latin America", "Unknown",
        "U", "E", "J", "W", "K", "G", "F", "S", "I", "UE", "EU", "JU", "UJ", "JE", "JUE", "UEJ", "US", "JP", "PAL", "NTSC", "NTSC-U", "NTSC-J",
    };
    private static readonly Regex[] Same =
    {
        Whole(@"[A-Z][a-z](-[A-Z][A-Za-z]+)?(\+[A-Z][a-z])*|M[0-9]{1,2}|english|french|german|spanish|italian|japanese"),
        // Revisions and versions, years, and the number a browser gives a file downloaded twice.
        Whole(@"(rev|version|ver|v)[\s.]*[a-z0-9][0-9.]*[a-z]?", RegexOptions.IgnoreCase),
        Whole(@"[0-9]{1,2}|(19|20)[0-9]{2}(-[0-9]{2}(-[0-9]{2})?)?"),
        // Reprints, and what the cartridge can do besides.
        Whole(@"re-?release|reprint|greatest hits|platinum( hits)?|player'?s choice|nintendo selects|the best|virtual console|unl|aftermarket|alt( [0-9]+)?|(sgb|gb|ndsi|cgb|gba|rumble)[ -](enhanced|compatible|version)|made in .*", RegexOptions.IgnoreCase),
        // A disc's serial: each region has its own.
        Whole(@"[A-Z]{4}[-_ ]?[0-9]{3}\.?[0-9]{2}"),
    };
    private static readonly Regex Dump = Whole(@"!|[abfo][0-9]*");
    private static readonly Regex DiscCode = Whole(@"(?=.*[0-9])[A-Z][A-Z0-9]{3}[A-Z0-9]{2}");
    /// A title ID that is the game itself; an update's or add-on's ends otherwise.
    private static readonly Regex BaseId = Whole(@"[0-9A-F]{13}000", RegexOptions.IgnoreCase);
    private static readonly Regex Disc = Whole(@"(?:disc|disk|cd)\s*0*([0-9]{1,2})(?:\s*(?:of|/)\s*[0-9]{1,2})?", RegexOptions.IgnoreCase);

    /// What a tag says that makes this another game, or null when it doesn't.
    private static string? ApartBy(string tag, bool square)
    {
        if (tag.Length == 0 || BaseId.IsMatch(tag) || square && (Dump.IsMatch(tag) || DiscCode.IsMatch(tag))) return null;
        // A game's first disc stands for the game, as a list of its discs does.
        if (Disc.Match(tag) is { Success: true } disc)
            return int.Parse(disc.Groups[1].Value, CultureInfo.InvariantCulture) is var number && number == 1 ? null : "disc " + number;
        return tag.Split(',').Select(part => part.Trim()).All(part => Places.Contains(part) || Same.Any(rule => rule.IsMatch(part))) ? null : tag.ToLowerInvariant();
    }

    /// Games to compare others with, found by console and name. `exists`: a library game whose file is gone (moved to
    /// another folder, say) doesn't keep the file that is there out.
    public sealed class Library
    {
        private readonly Dictionary<(GameSystem, string), List<(Game Game, Name Name)>> _by = new();
        private readonly Func<string, bool> _exists;

        public Library(IEnumerable<Game> games, Func<string, bool>? exists = null)
        {
            _exists = exists ?? File.Exists;
            foreach (var game in games) Add(game);
        }

        public void Add(Game game)
        {
            foreach (var path in DiscSets.All(game))
            {
                var name = Of(game, path);
                foreach (var title in name.Titles)
                {
                    if (!_by.TryGetValue((game.System, title), out var list)) _by[(game.System, title)] = list = new();
                    list.Add((game, name));
                }
            }
        }

        /// The game here that this one is a copy of, or null.
        public Game? Find(Game game)
        {
            var own = Of(game, game.Path);
            foreach (var title in own.Titles)
                if (_by.TryGetValue((game.System, title), out var list))
                    foreach (var (here, name) in list)
                        if (here.Id != game.Id && name.Apart.SetEquals(own.Apart) && !Parts(here, game) && _exists(here.Path)) return here;
            return null;
        }

        /// A list of discs and a disc beside it belong together.
        private static bool Parts(Game one, Game other) =>
            IsList(one) != IsList(other) && string.Equals(Path.GetDirectoryName(one.Path), Path.GetDirectoryName(other.Path), StringComparison.OrdinalIgnoreCase);

        private static bool IsList(Game game) => Path.GetExtension(game.Path).Equals(".m3u", StringComparison.OrdinalIgnoreCase);
    }

    /// Which of the games being added are copies, and of what: a game in the library, or another of those being added.
    public static Dictionary<Guid, Game> Copies(Library library, IReadOnlyList<Game> adding, Func<string, bool>? exists = null)
    {
        var copies = new Dictionary<Guid, Game>();
        foreach (var game in adding)
            if (library.Find(game) is { } here) copies[game.Id] = here;
        LaterDiscs();
        // Then the games being added among themselves, a disc's sheet first: of two files of one game, it is the one to
        // keep. After the library, so a copy's second disc isn't taken for the one a set here is missing.
        var batch = new Library(Array.Empty<Game>(), exists);
        foreach (var game in adding.Where(g => !copies.ContainsKey(g.Id)).OrderBy(g => Path.GetExtension(g.Path).ToLowerInvariant() is ".cue" or ".gdi" or ".m3u" ? 0 : 1).ToList())
        {
            if (batch.Find(game) is { } here) copies[game.Id] = here;
            else batch.Add(game);
        }
        LaterDiscs();
        return copies;

        // The later discs of a set whose first disc is a copy go with it; alone they would be games that can't start.
        // Not when they belong to the very set that is here, which may be waiting for them.
        void LaterDiscs()
        {
            var sets = adding.Where(g => DiscSets.Number(g.Path) == 1 && copies.ContainsKey(g.Id) && DiscSets.SetKey(g) is { } key && key != DiscSets.SetKey(copies[g.Id]))
                .GroupBy(g => DiscSets.SetKey(g)!).ToDictionary(s => s.Key, s => copies[s.First().Id]);
            foreach (var game in adding)
                if (!copies.ContainsKey(game.Id) && DiscSets.Number(game.Path) > 1 && DiscSets.SetKey(game) is { } set && sets.TryGetValue(set, out var first)) copies[game.Id] = first;
        }
    }

    /// `KestrelLab.exe --same-game-check <report.txt>` (the package check): the Android app's SameGameTest cases.
    public static int SelfCheck(string report)
    {
        var lines = new List<string>();
        var failed = false;
        void Check(bool ok, string what) { lines.Add((ok ? "ok   " : "FAIL ") + what); failed |= !ok; }
        Game Make(string file, GameSystem system = GameSystem.snes, string folder = "") =>
            new() { Title = Game.CleanTitle(file), System = system, Path = Path.Combine(folder, file) };
        Game? Found(Game here, Game adding) => new Library(new[] { here }, _ => true).Find(adding);
        void Is(string one, string other) => Check(Found(Make(one, folder: "a"), Make(other, folder: "b")) != null, $"the same: {one} = {other}");
        void Not(string one, string other) => Check(Found(Make(one, folder: "a"), Make(other, folder: "b")) == null, $"apart: {one}, {other}");
        try
        {
            Is("Kestrel Quest.sfc", "kestrel_quest.smc");
            Is("Legend of Kestrel, The (USA).sfc", "The Legend of Kestrel.sfc");
            Is("Legend of Kestrel, The - Wings (USA).sfc", "Legend of Kestrel - Wings.sfc");
            Is("Pok\u00e9 Kestrel.sfc", "Poke Kestrel.sfc");
            Is("Moss & Stone.sfc", "Moss and Stone.sfc");
            Is("Kestrel Quest.sfc", "Kestrel Quest (1).sfc");
            Is("Kestrel Quest.sfc", "Kestrel Quest - Copy.sfc");
            Is("Kestrel Quest.sfc", "Kestrel Quest.zip");
            Is("Kestrel Quest (USA).sfc", "Kestrel Quest (Europe) (En,Fr,De) (Rev 1).sfc");
            Is("Kestrel Quest (U) [!].sfc", "Kestrel Quest (Japan) (v1.1).sfc");
            Is("Kestrel Quest (USA, Europe).sfc", "Kestrel Quest (E) (M5) [a1].sfc");
            Is("Kestrel Quest (USA).iso", "Kestrel Quest (USA) (Greatest Hits) [SLUS-00594].chd");
            Is("Kestrel Quest (USA).nkit.iso", "Kestrel Quest (Europe).rvz");
            Is("Kestrel Quest.3ds", "Kestrel Quest [0100ABCD12345000][v0].3ds");
            Is("Kestrel Quest [RMCE01].wbfs", "Kestrel Quest [RMCP01].rvz");
            Not("Kestrel Quest (USA).sfc", "Kestrel Quest (Hack).sfc");
            Not("Kestrel Quest (USA).sfc", "Kestrel Quest (USA) [T+Spa].sfc");
            Not("Kestrel Quest (USA).sfc", "Kestrel Quest (USA) (Beta).sfc");
            Not("Kestrel Quest (Disc 1).cue", "Kestrel Quest (Disc 2).cue");
            Not("Kestrel Quest (Side A).tap", "Kestrel Quest (Side B).tap");
            Not("Kestrel Quest.3ds", "Kestrel Quest [0100ABCD12345800][v65536].3ds");
            Not("Kestrel Quest.sfc", "Kestrel Quest 2.sfc");
            Not("Kestrel Fit.sfc", "Kestrel Fit+.sfc");
            Is("Kestrel Quest (Disc 1).cue", "Kestrel Quest.chd");
            Is("Kestrel Quest (Disc 2).cue", "Kestrel Quest (Europe) (Disc 2 of 3).chd");
            Not("disc.gdi", "disc.gdi");
            Not("EBOOT.PBP", "EBOOT.PBP");
            Not("game1.iso", "game1.iso");
            Check(Found(Make("Kestrel Quest.sfc"), Make("Kestrel Quest.md", GameSystem.genesis)) == null, "another console's game is another");
            Check(Plain("The Kestrel: Quest!") == "kestrelquest" && Plain("\u304c") == "\u304c" && Plain("???") == null, "plain names");

            // Recognised games go by the database's name.
            var known = Of("Kestrel Quest, The (USA)", "kq final", "kq_final.sfc");
            Check(known.Titles.Contains("kestrelquest") && known.Apart.Count == 0, "a recognised game goes by the database's name");
            Check(!Of("Comet Run (USA)", "Comet Run", "kq_final.sfc").Titles.Intersect(known.Titles).Any(), "and not by its file's");
            var named = Make("zz07.sfc", folder: "a");
            named.CustomTitle = "My Quest";
            Check(Found(named, Make("My Quest.sfc", folder: "b")) != null, "the player's own name for it counts");

            // Engine games whose files are all called the same go by their folders.
            var saga = Make("RPG_RT.ldb", GameSystem.rpgMaker, Path.Combine("a", "Kestrel Saga"));
            saga.Title = "Kestrel Saga";
            var comet = Make("RPG_RT.ldb", GameSystem.rpgMaker, Path.Combine("a", "Comet Saga"));
            comet.Title = "Comet Saga";
            Check(Found(saga, comet) == null, "two engine games aren't one for their file's name");

            var disc = Make("Kestrel Quest (Disc 1).cue", GameSystem.ps1, "a");
            Check(Found(disc, Make("Kestrel Quest.m3u", GameSystem.ps1, "a")) == null && Found(disc, Make("Kestrel Quest.m3u", GameSystem.ps1, "b")) != null,
                "a list of discs isn't a copy of the disc beside it");

            // A whole add: the library's game, a set of discs, and two of one game among the new.
            var here = new Library(new[] { Make("Kestrel Quest (USA) (Disc 1).cue", GameSystem.ps1, "a") }, _ => true);
            var adding = new[]
            {
                Make("Kestrel Quest (Europe) (Disc 1).cue", GameSystem.ps1, "b"), Make("Kestrel Quest (Europe) (Disc 2).cue", GameSystem.ps1, "b"),
                Make("Kestrel Quest (USA) (Disc 2).cue", GameSystem.ps1, "b"), Make("Comet Run (USA).chd", GameSystem.ps1, "b"), Make("Comet Run (Japan).cue", GameSystem.ps1, "b"),
            };
            var copies = Copies(here, adding, _ => true);
            Check(copies.ContainsKey(adding[0].Id) && copies.ContainsKey(adding[1].Id) && !copies.ContainsKey(adding[2].Id), "a copy's other discs go with it; a set's missing disc comes in");
            Check(copies.ContainsKey(adding[3].Id) && !copies.ContainsKey(adding[4].Id), "two of one game in one add: the sheet is kept");
            Check(new Library(new[] { Make("Kestrel Quest.sfc", folder: "a") }, _ => false).Find(Make("Kestrel Quest.sfc", folder: "b")) == null, "a game whose file has gone keeps nothing out");
        }
        catch (Exception error) { Check(false, error.ToString()); }
        lines.Add(failed ? "FAILED" : "PASSED");
        File.WriteAllLines(report, lines);
        return failed ? 1 : 0;
    }
}
