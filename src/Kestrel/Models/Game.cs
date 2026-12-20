using System.Text.RegularExpressions;

namespace Kestrel.Models;

/// One game in the library. The file stays where the player keeps it; the library only remembers it.
public sealed class Game
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public string? CustomTitle { get; set; }
    public GameSystem System { get; set; }
    public string Path { get; set; } = "";
    public long SizeBytes { get; set; }
    public DateTime AddedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastPlayedAt { get; set; }
    /// Seconds played on this PC, counted only while the game runs and isn't paused (PlayClock).
    public double PlaySeconds { get; set; }
    /// Seconds played on the player's other devices, from Cloud Sync. Replaced on every sync.
    public double OtherPlaySeconds { get; set; }
    [global::System.Text.Json.Serialization.JsonIgnore]
    public double TotalPlaySeconds => PlaySeconds + OtherPlaySeconds;
    public bool IsFavorite { get; set; }
    /// SHA-256 of the file, filled in the background; the cloud library knows games by it (docs/sync-format.md).
    public string? Sha256 { get; set; }
    /// What the game is whatever its file is called, where it is, or whether it is zipped (LibraryStore.ContentKey):
    /// two entries with the same key and console are one game.
    public string? ContentKey { get; set; }

    /// Other files of the same game that were folded into this entry (a byte-identical copy, or another dump of the
    /// same edition such as a CHD and a BIN/CUE). Scans skip them so they don't come back as separate games.
    public List<string>? OtherCopies { get; set; }

    /// The player added this copy of a game they already had on purpose (SameGame): it is never folded into the other.
    public bool KeepApart { get; set; }

    /// The other discs of a game on several, in order after `Path` (DiscSets).
    public List<string>? MoreDiscs { get; set; }

    /// The game's own ID as its emulator reported it while playing (a GameCube/Wii disc ID, a 3DS title ID), for
    /// files whose ID can't be read without the emulator (GCZ, WBFS, encrypted 3DS games). Texture packs use it.
    public string? MediaId { get; set; }

    /// Release year, genre and number of players: from the libretro database (GameFactsDatabase) or the player's own.
    public int? ReleaseYear { get; set; }
    public string? Genre { get; set; }
    public int? Players { get; set; }
    public string? Developer { get; set; }
    /// The database was asked (or the player set them), so it isn't asked again.
    public bool FactsChecked { get; set; }
    /// What it was asked for: 2 also asks for the developer, once, for games checked before that was kept.
    public int FactsVersion { get; set; }

    /// "1991 · Platform · 2 players", or null with none.
    public string? FactsText
    {
        get
        {
            var parts = new List<string>();
            if (ReleaseYear is int year) parts.Add(year.ToString());
            if (!string.IsNullOrEmpty(Genre)) parts.Add(Genre!);
            if (Players is int players) parts.Add(players == 1 ? "1 player" : $"{players} players");
            return parts.Count > 0 ? string.Join(" · ", parts) : null;
        }
    }

    public string DisplayTitle => string.IsNullOrEmpty(CustomTitle) ? Title : CustomTitle!;

    public string SizeText => FormatBytes(SizeBytes);

    /// Apple's ByteCountFormatter with countStyle .file: decimal units.
    public static string FormatBytes(long bytes)
    {
        if (bytes < 1000) return bytes == 1 ? "1 byte" : $"{bytes} bytes";
        string[] units = { "KB", "MB", "GB", "TB" };
        double value = bytes;
        var unit = -1;
        while (value >= 1000 && unit < units.Length - 1) { value /= 1000; unit++; }
        return unit == 0 ? $"{Math.Round(value):0} KB" : $"{value:0.#} {units[unit]}";
    }

    /// "3 h 5 min", "12 min" or "Under a minute".
    public static string PlaytimeText(double seconds)
    {
        if (seconds < 60) return "Under a minute";
        var total = (int)(seconds / 60);
        if (seconds >= 3600) return $"{total / 60} h {total % 60} min";
        return $"{total} min";
    }

    /// Turns "Some_Game (USA) [!].iso" into "Some Game" (RomIdentifier.cleanTitle).
    private static readonly string[] InnerExtensions = { ".nkit", ".xiso", ".iso", ".cso", ".gcm", ".wbfs" };

    private static string? InnerExtension(string name) =>
        InnerExtensions.FirstOrDefault(e => name.Length > e.Length && name.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    /// A title an earlier version made with an extension still on it ("Curious George.xiso"), without it; null if none.
    public static string? WithoutLeftoverExtension(string title)
    {
        if (InnerExtension(title) == null) return null;
        while (InnerExtension(title) is { } inner) title = title[..^inner.Length];
        return title.Trim();
    }

    public static string CleanTitle(string path)
    {
        var name = global::System.IO.Path.GetFileNameWithoutExtension(path);
        var original = name;
        // A second extension left on the name: "Game.nkit.iso", "Game (USA).xiso.iso".
        while (InnerExtension(name) is { } inner) name = name[..^inner.Length];
        name = Regex.Replace(name, @"\s*[\(\[][^\)\]]*[\)\]]", "");
        name = name.Replace("_", " ");
        name = Regex.Replace(name, @"\s{2,}", " ");
        name = name.Trim();
        return name.Length == 0 ? original : name;
    }
}
