using System.Text;
using System.Text.RegularExpressions;

namespace Kestrel.Models;

/// Games on several discs as one library entry (the iPhone's GameCubeDiscSet, for every console whose emulator changes
/// discs from a playlist), and the same game's other regions and revisions as versions of it.
public static partial class DiscSets
{
    [GeneratedRegex(@"\s*[\(\[]\s*(?:disc|disk|cd)\s*([0-9]{1,2}|[a-h])\s*(?:of\s*[0-9]{1,2}\s*)?[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex DiscTag();

    [GeneratedRegex(@"[\(\[]([^\)\]]*)[\)\]]")]
    private static partial Regex Tag();

    /// Consoles whose emulators here take a playlist of discs.
    private static bool Takes(GameSystem system) => system is GameSystem.ps1 or GameSystem.saturn or GameSystem.dreamcast or GameSystem.gamecube;

    /// Which disc a file is, from its name ("(Disc 2)"); null without one.
    public static int? Number(string path)
    {
        var match = DiscTag().Match(Path.GetFileNameWithoutExtension(path));
        if (!match.Success) return null;
        var value = match.Groups[1].Value;
        return int.TryParse(value, out var number) ? number : char.ToLowerInvariant(value[0]) - 'a' + 1;
    }

    /// The same for every disc of one game in one edition: its console and file name without the disc, and the folder
    /// type (a .chd isn't put in a set of .cue files). Null for a file that isn't one of several discs.
    internal static string? SetKey(Game game) =>
        Takes(game.System) && Number(game.Path) != null && !Archives.IsArchive(game.Path)
            ? game.System + "|" + DiscTag().Replace(Path.GetFileNameWithoutExtension(game.Path), "").Trim().ToLowerInvariant() + "|" + Path.GetExtension(game.Path).ToLowerInvariant()
            : null;

    /// Every disc of a game, in order.
    public static List<string> All(Game game) => game.MoreDiscs is { Count: > 0 } more ? more.Prepend(game.Path).ToList() : new() { game.Path };

    /// Puts games listed once for each disc together, under the entry that has been played. An entry with saves of its own
    /// is left alone when another of the set has some too, so nothing anyone saved goes out of sight. Returns the entries
    /// that are now part of another.
    public static List<Game> Fold(IReadOnlyList<Game> games)
    {
        static bool HasSaves(Game g) => File.Exists(Emulation.EmulatorSession.BatteryFile(g)) || Emulation.SaveStateStore.Timeline(g.Id).Count > 0;
        var gone = new List<Game>();
        foreach (var set in games.Where(g => SetKey(g) != null).GroupBy(g => SetKey(g)!).Where(s => s.Count() > 1))
        {
            var keep = set.OrderByDescending(HasSaves).ThenByDescending(g => g.PlaySeconds).ThenBy(g => Number(g.Path)).First();
            var join = set.Where(g => g != keep && !HasSaves(g)).ToList();
            if (join.Count == 0) continue;
            var discs = join.Append(keep).SelectMany(All).Distinct(StringComparer.OrdinalIgnoreCase)
                .GroupBy(p => Number(p) ?? 0).OrderBy(g => g.Key).Select(g => g.First()).ToList();
            // Disc 1 is missing: there is nothing to start the game with yet.
            if (Number(discs[0]) != 1) continue;
            keep.Path = discs[0];
            keep.MoreDiscs = discs.Skip(1).ToList();
            foreach (var other in join)
            {
                keep.IsFavorite |= other.IsFavorite;
                keep.PlaySeconds += other.PlaySeconds;
                if (other.LastPlayedAt > (keep.LastPlayedAt ?? DateTime.MinValue)) keep.LastPlayedAt = other.LastPlayedAt;
                keep.CustomTitle ??= other.CustomTitle;
            }
            try { keep.SizeBytes = discs.Where(File.Exists).Sum(d => new FileInfo(d).Length); } catch (IOException) { }
            // Facts of disc 1's own file: looked at again.
            keep.ContentKey = null;
            keep.Sha256 = null;
            gone.AddRange(join);
        }
        return gone;
    }

    /// The playlist that starts a game of several discs, written in the cache and named as its first disc, so a core that
    /// names saves after the game finds the same ones. Null when the game has one disc, or only one is there.
    public static string? Playlist(Game game)
    {
        if (game.MoreDiscs is not { Count: > 0 }) return null;
        var discs = All(game).Where(File.Exists).ToList();
        if (discs.Count < 2 || discs[0] != game.Path) return null;
        var folder = AppPaths.Ensure(Path.Combine(AppPaths.Root, "Cache", "Discs", game.Id.ToString().ToUpperInvariant()));
        var playlist = Path.Combine(folder, Path.GetFileNameWithoutExtension(game.Path) + ".m3u");
        File.WriteAllText(playlist, string.Join("\n", discs) + "\n", new UTF8Encoding(false));
        return playlist;
    }

    // MARK: Versions

    /// The same for every version of a game: its console and title. A disc on its own isn't a version.
    private static string? VersionKey(Game game) =>
        string.IsNullOrWhiteSpace(game.Title) || Number(game.Path) != null && game.MoreDiscs == null ? null
            : game.System + "|" + game.Title.Trim().ToLowerInvariant();

    /// What tells a version from the others: "USA, Rev 1", or the file type when the name has nothing.
    public static string VersionLabel(Game game)
    {
        var tags = Tag().Matches(DiscTag().Replace(Path.GetFileNameWithoutExtension(game.Path), "")).Select(m => m.Groups[1].Value.Trim()).Where(t => t.Length > 0).Take(3);
        var label = string.Join(", ", tags);
        return label.Length > 0 ? label : Path.GetExtension(game.Path).TrimStart('.').ToUpperInvariant();
    }

    /// Every version of a game in the library, itself included, in a steady order.
    public static List<Game> Versions(Game game, IEnumerable<Game> library) => VersionKey(game) is string key
        ? library.Where(g => VersionKey(g) == key).OrderBy(g => VersionLabel(g), StringComparer.CurrentCultureIgnoreCase).ThenBy(g => g.Id).ToList()
        : new() { game };

    /// One game of each set of versions, in place of the first: the one played last, else a favorite, else the
    /// American or worldwide one.
    public static List<Game> OnePerGame(List<Game> games)
    {
        static int Region(Game g) => VersionLabel(g) is var label && label.Contains("USA", StringComparison.OrdinalIgnoreCase) ? 0
            : label.Contains("World", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
        var shown = games.Where(g => VersionKey(g) != null).GroupBy(g => VersionKey(g)!).Where(s => s.Count() > 1)
            .ToDictionary(s => s.Key, s => s.OrderByDescending(g => g.LastPlayedAt ?? DateTime.MinValue).ThenByDescending(g => g.IsFavorite).ThenBy(Region).First());
        if (shown.Count == 0) return games;
        var placed = new HashSet<string>();
        var result = new List<Game>();
        foreach (var game in games)
        {
            if (VersionKey(game) is string key && shown.TryGetValue(key, out var chosen)) { if (placed.Add(key)) result.Add(chosen); }
            else result.Add(game);
        }
        return result;
    }
}
