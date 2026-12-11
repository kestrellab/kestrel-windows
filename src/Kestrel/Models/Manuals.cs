using System.Text.RegularExpressions;

namespace Kestrel.Models;

/// A game's manual: a PDF (or comic archive, image or web page) the player adds, kept in the data folder as
/// Manuals/<game ID>.<ext> and opened in Windows' own viewer.
public static class Manuals
{
    public static readonly string[] Extensions = { "pdf", "cbz", "cbr", "epub", "xps", "jpg", "jpeg", "png", "htm", "html", "txt" };

    public static string Folder => AppPaths.Ensure(Path.Combine(AppPaths.Root, "Manuals"));

    public static bool IsManual(string path) =>
        Extensions.Contains(Path.GetExtension(path).TrimStart('.').ToLowerInvariant());

    public static string? Find(Game game) => Directory.Exists(Folder)
        ? Directory.EnumerateFiles(Folder, game.Id + ".*").FirstOrDefault(path => !path.EndsWith(".adding", StringComparison.Ordinal))
        : null;

    public static void Add(Game game, string source)
    {
        if (Find(game) is string old) File.Delete(old);
        var target = Path.Combine(Folder, game.Id + Path.GetExtension(source).ToLowerInvariant());
        File.Copy(source, target + ".adding", overwrite: true);
        File.Move(target + ".adding", target, overwrite: true);
    }

    /// Saves a manual ScreenScraper found.
    public static void SaveDownloaded(Game game, byte[] pdf)
    {
        if (Find(game) is string old) File.Delete(old);
        AtomicFile.Write(Path.Combine(Folder, game.Id + ".pdf"), pdf);
        NoManual.Remove(game.Id);
        SaveNoManual();
    }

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
        if (Find(game) is string path) File.Delete(path);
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
