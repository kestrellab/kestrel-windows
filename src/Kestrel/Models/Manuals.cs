using System.Text.RegularExpressions;

namespace Kestrel.Models;

/// A game's manual: a PDF (or comic archive, image or web page). In the data folder's Manuals folder: one the player
/// chose for a game is kept as Manuals/<game ID>.<ext>; one ScreenScraper found as Manuals/Downloaded/<game ID>.pdf; and
/// any other file there goes with the game whose name it matches (iOS ManualLibrary). PDFs and pictures open in Kestrel
/// Lab's own reader (ManualReaderView), anything else in Windows' own viewer.
public static class Manuals
{
    public static readonly string[] Extensions = { "pdf", "cbz", "cbr", "epub", "xps", "jpg", "jpeg", "png", "htm", "html", "txt" };

    public static string Folder => AppPaths.Ensure(Path.Combine(AppPaths.Root, "Manuals"));

    /// Manuals fetched from ScreenScraper, apart from the player's own so they can be counted and removed together.
    public static string DownloadedFolder => AppPaths.Ensure(Path.Combine(Folder, "Downloaded"));

    /// The library, for matching loose files in the Manuals folder to games by name (set by AppModel).
    public static Func<IEnumerable<Game>>? Library;

    public static bool IsManual(string path) =>
        Extensions.Contains(Path.GetExtension(path).TrimStart('.').ToLowerInvariant());

    /// The game's manual: the one chosen for it, else the one downloaded for it, else a file matching its name.
    public static string? Find(Game game) => Chosen(game) ?? Downloaded(game) ?? ByName(game);

    /// A manual the player chose for this game (Add manual, Choose another manual, or dropped on the app).
    public static string? Chosen(Game game) => Directory.Exists(Folder)
        ? Directory.EnumerateFiles(Folder, game.Id + ".*").FirstOrDefault(path => !path.EndsWith(".adding", StringComparison.Ordinal))
        : null;

    public static string? Downloaded(Game game) => Directory.Exists(Path.Combine(Folder, "Downloaded"))
        ? Directory.EnumerateFiles(Path.Combine(Folder, "Downloaded"), game.Id + ".*").FirstOrDefault(path => !path.EndsWith(".tmp", StringComparison.Ordinal))
        : null;

    /// The game's own copy (chosen or downloaded), which "Remove manual" deletes; a file matched by name is the player's.
    public static bool HasCopy(Game game) => Chosen(game) != null || Downloaded(game) != null;

    // Loose files in the Manuals folder matched to games by name, worked out again when the folder or library changes.
    private static (DateTime stamp, int games, Dictionary<Guid, string> map)? _byName;

    public static string? ByName(Game game)
    {
        if (Library == null || !Directory.Exists(Folder)) return null;
        try
        {
            var games = Library().ToList();
            var stamp = Directory.GetLastWriteTimeUtc(Folder);
            var cached = _byName;
            if (cached is not { } known || known.stamp != stamp || known.games != games.Count)
            {
                var map = new Dictionary<Guid, string>();
                foreach (var file in Directory.EnumerateFiles(Folder).Where(IsManual).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    if (Guid.TryParse(Path.GetFileNameWithoutExtension(file), out _)) continue;
                    if (Match(file, games) is Game match && !map.ContainsKey(match.Id)) map[match.Id] = file;
                }
                _byName = cached = (stamp, games.Count, map);
            }
            return cached!.Value.map.TryGetValue(game.Id, out var path) && File.Exists(path) ? path : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    /// Every manual file in the folder (the player's, the chosen copies and the downloaded ones).
    public static int FileCount()
    {
        try
        {
            return Directory.EnumerateFiles(Folder).Count(IsManual)
                + (Directory.Exists(Path.Combine(Folder, "Downloaded")) ? Directory.EnumerateFiles(Path.Combine(Folder, "Downloaded")).Count(IsManual) : 0);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// The space the manuals fetched from ScreenScraper take.
    public static long DownloadedBytes()
    {
        try
        {
            return Directory.Exists(Path.Combine(Folder, "Downloaded"))
                ? Directory.EnumerateFiles(Path.Combine(Folder, "Downloaded")).Sum(f => new FileInfo(f).Length) : 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// Removes the manuals fetched from ScreenScraper; the player's own stay. They can be fetched again later.
    public static int RemoveDownloaded()
    {
        var removed = 0;
        if (!Directory.Exists(Path.Combine(Folder, "Downloaded"))) return 0;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Folder, "Downloaded")).ToList())
            try { File.Delete(file); removed++; } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("manuals: " + error.Message); }
        // Looked up again by the next "Get all missing manuals" rather than waiting 30 days.
        return removed;
    }

    public static void Add(Game game, string source)
    {
        if (Chosen(game) is string old) File.Delete(old);
        var target = Path.Combine(Folder, game.Id + Path.GetExtension(source).ToLowerInvariant());
        File.Copy(source, target + ".adding", overwrite: true);
        File.Move(target + ".adding", target, overwrite: true);
        SetLastPage(game, 0);
    }

    /// "Match by name instead": forgets the manual chosen for this game (Kestrel Lab's copy; the file it was chosen from
    /// stays where it is), so the downloaded one or one matching its name is used. Returns that one, if any.
    public static string? ForgetChoice(Game game)
    {
        if (Chosen(game) is string chosen) File.Delete(chosen);
        SetLastPage(game, 0);
        return Find(game);
    }

    /// Saves a manual ScreenScraper found.
    public static void SaveDownloaded(Game game, byte[] pdf)
    {
        if (Downloaded(game) is string old) File.Delete(old);
        AtomicFile.Write(Path.Combine(DownloadedFolder, game.Id + ".pdf"), pdf);
        NoManual.Remove(game.Id);
        SaveNoManual();
    }

    // MARK: Reading place (the iPhone's manual.page.<id>)

    private static string PagesFile => Path.Combine(AppPaths.Root, "Cache", "manual-pages.json");
    private static Dictionary<Guid, int>? _pages;
    private static Dictionary<Guid, int> Pages
    {
        get
        {
            if (_pages != null) return _pages;
            try { _pages = System.Text.Json.JsonSerializer.Deserialize<Dictionary<Guid, int>>(File.ReadAllText(PagesFile)); }
            catch (Exception) { }
            return _pages ??= new();
        }
    }

    /// The page the reader was on last time (from 0).
    public static int LastPage(Game game) => Pages.TryGetValue(game.Id, out var page) ? Math.Max(0, page) : 0;

    public static void SetLastPage(Game game, int page)
    {
        if (LastPage(game) == page && (page != 0 || !Pages.ContainsKey(game.Id))) return;
        if (page == 0) Pages.Remove(game.Id); else Pages[game.Id] = page;
        try
        {
            AppPaths.Ensure(Path.GetDirectoryName(PagesFile)!);
            AtomicFile.Write(PagesFile, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(Pages));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("manuals: " + error.Message); }
    }

    /// Opens in Kestrel Lab's own reader: PDFs and pictures.
    public static bool ReadsInApp(string path) => Path.GetExtension(path).ToLowerInvariant() is ".pdf" or ".jpg" or ".jpeg" or ".png";

    // Games ScreenScraper had no manual for, so "find manuals for all games" doesn't ask again for 30 days.
    private static string NoManualFile => Path.Combine(AppPaths.Root, "Cache", "no-manual.json");
    private static Dictionary<Guid, DateTime>? _noManual;
    private static Dictionary<Guid, DateTime> NoManual
    {
        get
        {
            if (_noManual != null) return _noManual;
            try { _noManual = System.Text.Json.JsonSerializer.Deserialize<Dictionary<Guid, DateTime>>(File.ReadAllText(NoManualFile)); }
            catch (Exception) { }
            return _noManual ??= new();
        }
    }
    public static bool KnownMissing(Game game) => NoManual.TryGetValue(game.Id, out var when) && DateTime.UtcNow - when < TimeSpan.FromDays(30);
    public static void MarkMissing(Game game) { NoManual[game.Id] = DateTime.UtcNow; SaveNoManual(); }
    private static void SaveNoManual()
    {
        AppPaths.Ensure(Path.GetDirectoryName(NoManualFile)!);
        AtomicFile.Write(NoManualFile, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(NoManual));
    }

    public static void Remove(Game game)
    {
        if (Chosen(game) is string path) File.Delete(path);
        if (Downloaded(game) is string downloaded) File.Delete(downloaded);
    }

    public static void Open(Game game)
    {
        if (Find(game) is string path)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
    }

    /// The game a manual file is for, from its name: "Super Mario Bros. (USA) - Manual.pdf" matches "Super Mario
    /// Bros.". The longest title that the file's name contains wins; null when none does (or two consoles' versions
    /// tie and the name doesn't say which).
    public static Game? Match(string path, IEnumerable<Game> games)
    {
        var name = Simplify(Regex.Replace(Path.GetFileNameWithoutExtension(path), @"\b(manual|instructions?|booklet)\b", " ", RegexOptions.IgnoreCase));
        if (name.Length < 3) return null;
        var matches = games.Select(game => (game, title: Simplify(game.DisplayTitle)))
            .Where(g => g.title.Length >= 3 && (name == g.title || (" " + name + " ").Contains(" " + g.title + " ", StringComparison.Ordinal)))
            .OrderByDescending(g => g.title.Length).ToList();
        if (matches.Count == 0) return null;
        var best = matches.Where(m => m.title.Length == matches[0].title.Length).ToList();
        if (best.Count == 1) return best[0].game;
        // The same game on two consoles: the file's name may carry the console's tag ("N64", "GameCube").
        var tagged = best.Where(m => Path.GetFileName(path).Contains(m.game.System.Tag(), StringComparison.OrdinalIgnoreCase)).ToList();
        return tagged.Count == 1 ? tagged[0].game : null;
    }

    /// Lower case, brackets and punctuation dropped, single spaces.
    private static string Simplify(string text)
    {
        text = Regex.Replace(text, @"[\(\[][^\)\]]*[\)\]]", " ");
        text = Regex.Replace(text.ToLowerInvariant().Replace("&", " and "), @"[^a-z0-9]+", " ");
        return Regex.Replace(text, @"\s+", " ").Trim();
    }
}
