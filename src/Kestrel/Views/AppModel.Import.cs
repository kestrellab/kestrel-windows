using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Kestrel.Design;
using Kestrel.Models;

namespace Kestrel.Views;

/// Adding games as the iPhone does: archives of every kind unpacked (with their password), the new games shown in a list
/// to check before they join the library, the database's name for a game it identifies, a manual it couldn't match
/// given to the game the player picks, a game renamed or moved to another system from the library, and a game started
/// with a room open for a friend.
public sealed partial class AppModel
{
    // MARK: Online from the game page

    private bool _hostOnStart;

    /// The game page's "Play online with a friend": the game starts, then its window opens a room.
    public async Task PlayOnlineAsync(Game game)
    {
        _hostOnStart = true;
        Emulation.OnlinePlay.OffForRoom = game.Id;
        try { await PlayAsync(game); }
        finally { _hostOnStart = false; Emulation.OnlinePlay.OffForRoom = null; }
    }

    /// Whether the game window opening now should open a room, once.
    public bool TakeHostOnStart()
    {
        var host = _hostOnStart;
        _hostOnStart = false;
        return host;
    }

    // MARK: Rename and change system from the library

    /// The name shown in the library (the file keeps its own name). Empty goes back to the game's name.
    public async Task<bool> RenameAsync(Game game)
    {
        var name = await TextPrompt.AskAsync(Window, "Rename", $"Shown in your library. Leave it empty for \"{game.Title}\".", game.CustomTitle ?? game.Title);
        if (name == null) return false;
        name = name.Trim();
        game.CustomTitle = name.Length == 0 || name == game.Title ? null : name[..Math.Min(name.Length, 120)];
        Library.NotifyChanged();
        return true;
    }

    // MARK: Games left out

    /// Every path a folder scan passes over: the library's games and the games the player left out of an add.
    private List<string> KnownForScans() => Library.KnownPaths.Concat(Settings.LeftOutGames).ToList();

    // MARK: The database's name

    private bool _namesHooked;
    /// Games added in this run of Kestrel Lab: the only ones whose title the database's name replaces, so a game the
    /// player already knows (and whose cloud saves are filed by its title) keeps its name.
    private readonly HashSet<Guid> _freshGames = new();

    /// A database name without its region, language and version tags: "Super Mario Bros. (World)" is "Super Mario Bros.".
    public static string? CanonicalTitle(string databaseName)
    {
        var name = Regex.Replace(databaseName, @"\s*[\(\[][^\)\]]*[\)\]]", "").Trim();
        return name.Length == 0 ? null : name;
    }

    /// A new game the database identified by its checksum takes the database's name (unless the player renamed it).
    private void HookDatabaseNames()
    {
        if (_namesHooked) return;
        _namesHooked = true;
        GameVerification.Changed += id =>
        {
            if (!_freshGames.Contains(id) || Library.Games.FirstOrDefault(g => g.Id == id) is not Game game) return;
            if (game.CustomTitle != null || game.LastPlayedAt != null || game.MoreDiscs != null) return;
            if (GameVerification.For(game) is not { Status: VerifyStatus.verified, DatabaseName: string name } || CanonicalTitle(name) is not string title) return;
            if (title == game.Title) return;
            game.Title = title;
            Library.NotifyChanged();
        };
    }

    // MARK: Archives

    /// Unpacks the archives among `files` that aren't kept as they are (Archives.UnpacksOnImport), asking for a password
    /// when one needs it. Returns the folders they were unpacked into, the archives handled (unpacked or skipped), and
    /// what to say about them.
    private async Task<(List<string> folders, List<string> handled, List<string> notes)> UnpackArchivesAsync(List<string> files)
    {
        var folders = new List<string>();
        var handled = new List<string>();
        var notes = new List<string>();
        var archives = await Task.Run(() => files.Where(file =>
        {
            try
            {
                if (!Archives.IsAnyArchive(file) || SystemFile.Recognise(file) != null || Manuals.IsManual(file) || SaveImport.Handles(file)) return false;
                if (Library.KnownPaths.Contains(file, StringComparer.OrdinalIgnoreCase)) return false;
                return Archives.UnpacksOnImport(file, Archives.IsArchive(file) && RomIdentifier.Classify(file) != null);
            }
            catch (Exception) { return false; }
        }).ToList());
        if (archives.Count == 0) return (folders, handled, notes);
        Window.ShowToast(archives.Count == 1 ? $"Unpacking {Path.GetFileName(archives[0])}…" : $"Unpacking {archives.Count} archives…");
        string? lastPassword = null;
        foreach (var archive in archives)
        {
            handled.Add(archive);
            var name = Path.GetFileName(archive);
            string? password = lastPassword;
            var asked = false;
            while (true)
            {
                try
                {
                    var (folder, problems) = await Task.Run(() => Archives.Unpack(archive, password));
                    folders.Add(folder);
                    if (password != null) lastPassword = password;
                    notes.AddRange(problems.Take(2).Select(problem => "couldn't open " + problem));
                    Log.Write($"archives: unpacked {name} into {folder}");
                    break;
                }
                catch (Archives.PasswordNeededException)
                {
                    password = await ArchivePassword.AskAsync(Window, name, again: asked);
                    asked = true;
                    if (password == null) { notes.Add($"skipped {name}"); break; }
                }
                catch (Exception error)
                {
                    Log.Write($"archives: {name}: {error.Message}");
                    notes.Add($"couldn't open {name}: {error.Message}");
                    break;
                }
            }
        }
        return (folders, handled, notes);
    }

    /// A folder made by unpacking an archive: its games are added, but it isn't one of the library folders.
    private static bool IsUnpacked(string folder) =>
        Path.GetFullPath(folder).StartsWith(Path.GetFullPath(Archives.UnpackedGames) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    // MARK: The list before adding

    /// More new games than this go straight in: a list that long is no help.
    private const int LongestReview = 400;

    /// Shows the games an add found (the iPhone's AddGamesView) and takes out those the player leaves out, who then stay
    /// out of folder scans. Returns how many were left out.
    /// Copies of games already here (SameGame) start unticked. `onlyCopies`: the player chose the files already, so only
    /// the copies among them are asked about.
    private async Task<int> ReviewNewGamesAsync(IReadOnlyCollection<Guid> before, int already, bool onlyCopies = false)
    {
        HookDatabaseNames();
        var fresh = Library.Games.Where(game => !before.Contains(game.Id)).ToList();
        foreach (var game in fresh) _freshGames.Add(game.Id);
        if (fresh.Count == 0) return 0;
        // Games added again after being left out once are wanted now.
        if (Settings.LeftOutGames.RemoveAll(path => fresh.Any(game => string.Equals(game.Path, path, StringComparison.OrdinalIgnoreCase))) > 0) Settings.Save();
        var here = Library.Games.Where(game => before.Contains(game.Id)).ToList();
        var (library, copies) = await Task.Run(() =>
        {
            var index = new SameGame.Library(here);
            return (index, SameGame.Copies(index, fresh));
        });
        if (onlyCopies) fresh = fresh.Where(game => copies.ContainsKey(game.Id)).ToList();
        if (fresh.Count == 0) return 0;
        // A list too long to show: the copies are left out, the rest go in.
        var leftOut = fresh.Count > LongestReview ? fresh.Where(game => copies.ContainsKey(game.Id)).ToList()
            : await AddGamesReview.ShowAsync(this, fresh, already, library, copies);
        foreach (var game in leftOut)
        {
            Library.Games.Remove(game);
            _freshGames.Remove(game.Id);
            Settings.LeftOutGames.Add(game.Path);
            // A cover fetched for the list goes with it.
            try { if (File.Exists(CoverArt.FetchedPath(game))) File.Delete(CoverArt.FetchedPath(game)); } catch (Exception) { }
        }
        if (leftOut.Count > 0) Settings.Save();
        return leftOut.Count;
    }

    /// Games the player chose one by one elsewhere (Google Drive): asks about the copies among them, but not those they
    /// were already told about and still wanted (`anyway`, by path). Returns how many were left out.
    public Task<int> AskAboutCopiesAsync(IReadOnlyCollection<Guid> before, IReadOnlyCollection<string> anyway)
    {
        var told = new HashSet<Guid>(before);
        foreach (var game in Library.Games.Where(game => !before.Contains(game.Id) && anyway.Contains(game.Path, StringComparer.OrdinalIgnoreCase)))
        {
            game.KeepApart = true;
            told.Add(game.Id);
        }
        return ReviewNewGamesAsync(told, 0, onlyCopies: true);
    }

    /// Games a folder or drive scan found, without the copies of games already here (SameGame). Those stay out of later
    /// scans too; their files are left alone.
    private async Task<(List<Game> Fresh, string? LeftOut)> WithoutCopiesAsync(List<Game> found)
    {
        if (found.Count == 0) return (found, null);
        var here = Library.Games.ToList();
        var copies = await Task.Run(() => SameGame.Copies(new SameGame.Library(here), found));
        if (copies.Count == 0) return (found, null);
        var left = found.Where(game => copies.ContainsKey(game.Id)).ToList();
        foreach (var game in left) Log.Write($"library: left out {game.Path}, a copy of {copies[game.Id].Path}");
        Settings.LeftOutGames.AddRange(left.Select(game => game.Path).Except(Settings.LeftOutGames, StringComparer.OrdinalIgnoreCase).ToList());
        Settings.Save();
        return (found.Except(left).ToList(), (left.Count == 1 ? $"left out a copy of {copies[left[0].Id].DisplayTitle}" : $"left out {left.Count} copies of games you have")
            + $" (use Add files to add {(left.Count == 1 ? "it" : "them")} anyway)");
    }

    // MARK: Manuals

    /// Manuals added by hand that no game's name matched, for the player to give to a game.
    private readonly List<string> _manualsToPlace = new();

    /// "Manual for which game?" (the iPhone's ManualImportViews): one question for each manual Kestrel Lab couldn't match
    /// by name, the likely games first. Returns what to add to the toast.
    private async Task<string> PlaceManualsAsync()
    {
        List<string> waiting;
        lock (_manualsToPlace) { waiting = _manualsToPlace.ToList(); _manualsToPlace.Clear(); }
        var placed = new List<string>();
        var left = 0;
        var games = Library.Games.OrderBy(g => g.DisplayTitle, StringComparer.CurrentCultureIgnoreCase).ToList();
        foreach (var manual in waiting)
        {
            if (games.Count == 0) { left++; continue; }
            var words = Words(Path.GetFileNameWithoutExtension(manual));
            var likely = games.Select(game => (game, score: Words(game.DisplayTitle).Count(words.Contains)))
                .Where(x => x.score > 0).OrderByDescending(x => x.score).Take(5).Select(x => x.game).ToList();
            Game? chosen = null;
            var list = new PadList(Window);
            var lines = new List<PadList.Line> { new("Skip", null, Icons.Close, () => list.Close()) };
            lines.AddRange(likely.Select(game => new PadList.Line(game.DisplayTitle, "Likely", Icons.StarFill, () => { chosen = game; list.Close(); })));
            lines.AddRange(games.Select(game => new PadList.Line(game.DisplayTitle, game.System.Name(), null, () => { chosen = game; list.Close(); })));
            list.ShowLines("Manual for which game?", $"{Path.GetFileName(manual)} · pick the game for each manual Kestrel Lab couldn't match by name", lines, null, likely.Count > 0 ? 1 : 0);
            await list.ShowDialog(Window);
            if (chosen is not Game game) { left++; continue; }
            try
            {
                await Task.Run(() => Manuals.Add(game, manual));
                placed.Add(game.DisplayTitle);
            }
            catch (Exception error) { Log.Write($"manual: {error.Message}"); left++; }
        }
        var parts = new List<string>();
        if (placed.Count > 0) parts.Add(placed.Count == 1 ? $"added the manual for {placed[0]}" : $"added {placed.Count} manuals");
        if (left > 0) parts.Add(left == 1 ? "left 1 manual out; add it from the game's page" : $"left {left} manuals out; add them from each game's page");
        return string.Concat(parts.Select(part => "; " + part));

        static HashSet<string> Words(string text) =>
            Regex.Split(Regex.Replace(text.ToLowerInvariant(), @"[\(\[][^\)\]]*[\)\]]", " "), @"[^\p{L}\p{N}]+")
                .Where(word => word.Length > 1 && word is not ("the" or "of" or "and" or "manual")).ToHashSet();
    }
}
