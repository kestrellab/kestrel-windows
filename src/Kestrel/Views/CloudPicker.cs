using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Models;
using Kestrel.Sync;

namespace Kestrel.Views;

/// Choosing what to sync, console by console (the Android app's WifiPick): each console's page has its BIOS and firmware
/// at the top and its games below. Marks last from one page to the next, and after closing Settings, until they're added.
public sealed partial class SettingsView
{
    private const string CloudPage = "Cloud Sync";
    private const string CloudFromPage = "From your other devices";
    private const string CloudToPage = "To your other devices";
    private const string CloudFromPrefix = "CloudFrom:";
    private const string CloudToPrefix = "CloudTo:";
    private const int CloudShownAtOnce = 200;

    private static string? After(string? page, string prefix) =>
        page != null && page.StartsWith(prefix, StringComparison.Ordinal) ? page[prefix.Length..] : null;
    private string? CloudFromSystem => After(_detail, CloudFromPrefix);
    private string? CloudToSystem => After(_detail, CloudToPrefix);
    private bool PicksFrom => _detail == CloudFromPage || CloudFromSystem != null;
    private bool PicksTo => _detail == CloudToPage || CloudToSystem != null;
    private bool CloudPicking => PicksFrom || PicksTo;
    /// The page a picker page goes back to.
    private string? CloudParent => CloudFromSystem != null ? CloudFromPage : CloudToSystem != null ? CloudToPage : CloudPicking ? CloudPage : null;
    private string? CloudTitle => (CloudFromSystem ?? CloudToSystem) is string system ? SyncConsoles.Label(system) : null;

    private string _cloudQuery = "";
    private TextBox? _cloudSearchBox;
    private IDisposable? _cloudSearchTimer;
    private SyncLibrary? _cloudRead;
    private List<SyncConsoles.Item> _cloudFiles = new();
    private Dictionary<string, HashSet<int>> _cloudPieces = new();
    private HashSet<string> _cloudHere = new();
    private string? _cloudReadProblem;

    /// The sync folder as last read: walking it for every page would be slow on a cloud drive.
    private SyncLibrary? CloudLibrary()
    {
        if (_cloudRead != null) return _cloudRead;
        _cloudReadProblem = null;
        if (_app.Settings.EffectiveSyncFolder is not string folder) { _cloudReadProblem = "Choose a sync folder first."; return null; }
        try
        {
            var library = SyncLibrary.Read(folder);
            _cloudPieces = SyncLibrary.Pieces(folder);
            _cloudFiles = SyncConsoles.Files(library, _app.Settings.SyncDeviceId, _cloudPieces);
            var local = _app.Library.Games.Where(g => g.Sha256 != null).Select(g => SyncLibrary.SingleFileKey(g.System.RawValue(), g.Sha256!)).ToHashSet();
            _cloudHere = library.Games.Where(g => local.Contains(g.Key) || SyncEngine.Downloaded(g.Value)).Select(g => g.Key).ToHashSet();
            // Marks on what isn't listed any more, or is here by now, go.
            _app.CloudPickedGames.RemoveWhere(key => !library.Games.ContainsKey(key) || _cloudHere.Contains(key));
            _app.CloudPickedFiles.RemoveWhere(group => !_cloudFiles.Any(f => f.Group == group && !f.Here));
            return _cloudRead = library;
        }
        catch (Exception error)
        {
            _cloudReadProblem = error.Message;
            return null;
        }
    }

    private void GoTo(string page)
    {
        if (_detail == CloudPage) _cloudRead = null;
        _cloudQuery = "";
        _detail = page;
        _focus = 0;
        Build();
        _scroll.Offset = default;
    }

    private static string Counted(int n, string one, string many) => n == 1 ? "1 " + one : $"{n} {many}";

    private Control CloudProblem() => Section(null, null, Labeled("Couldn't read the sync folder", _cloudReadProblem ?? ""));

    // MARK: From your other devices

    private bool CanMark(string key, SyncedGame game)
    {
        var (have, need) = SyncLibrary.Arrived(game, _cloudPieces);
        return !_cloudHere.Contains(key) && have >= need;
    }

    private void BuildCloudFrom(StackPanel form)
    {
        var library = CloudLibrary();
        if (library == null) { form.Children.Add(CloudProblem()); return; }
        if (library.Games.Count > 0) form.Children.Add(CloudSearch("Search every console's games"));
        if (_cloudQuery.Trim().Length > 0)
        {
            var found = library.Games.Where(g => CloudMatches(g.Value.Title, g.Value.System)).OrderBy(g => g.Value.Title).ToList();
            form.Children.Add(Section("Games", More(found.Count), found.Count == 0 ? new[] { Labeled("No games match", "") }
                : found.Take(CloudShownAtOnce).Select(g => CloudGameRow(g.Key, g.Value, true)).ToArray()));
            return;
        }
        var games = library.Games.GroupBy(g => g.Value.System).ToDictionary(g => g.Key, g => g.ToList());
        var files = _cloudFiles.GroupBy(f => f.System).ToDictionary(g => g.Key, g => g.ToList());
        var consoles = games.Keys.Union(files.Keys).OrderBy(s => s == SyncConsoles.Other).ThenBy(SyncConsoles.Label, StringComparer.OrdinalIgnoreCase).ToList();
        form.Children.Add(Section("Consoles",
            "Each console shows the space everything not on this PC yet would take. Open one to mark its system files and games. What you mark stays marked while you look at the others; Add brings everything at once. Nothing already on this PC is replaced.",
            consoles.Count == 0 ? new[] { Labeled("Your other devices haven't synced anything here yet", "") } : consoles.Select(system =>
            {
                var itsGames = games.GetValueOrDefault(system) ?? new();
                var itsFiles = files.GetValueOrDefault(system) ?? new();
                var marked = itsGames.Count(g => _app.CloudPickedGames.Contains(g.Key)) + itsFiles.Count(f => _app.CloudPickedFiles.Contains(f.Group));
                var parts = new List<string>();
                if (marked > 0) parts.Add(marked + " marked");
                if (itsGames.Count > 0) parts.Add(Counted(itsGames.Count, "game", "games"));
                if (itsFiles.Count > 0) parts.Add(Counted(itsFiles.Count, "system file", "system files"));
                parts.Add(SpaceFor(itsGames, itsFiles));
                return Row(SyncConsoles.Label(system), Chevron(string.Join(" · ", parts)), () => GoTo(CloudFromPrefix + system), Icons.Controller);
            }).ToArray()));
        var all = new ToggleSwitch { IsChecked = _app.Settings.SyncAllSystemFiles, OnContent = null, OffContent = null };
        all.IsCheckedChanged += (_, _) => { _app.Settings.SyncAllSystemFiles = all.IsChecked == true; _app.Settings.Save(); };
        form.Children.Add(Section(null,
            "Off: BIOS, keys and firmware come only when you mark them. On: every sync brings all of them that this PC is missing.",
            Row("Bring all system files by themselves", all, () => all.IsChecked = !(all.IsChecked == true), Icons.Key)));
    }

    /// The room everything of a console's that isn't on this PC yet would take.
    private string SpaceFor(IEnumerable<KeyValuePair<string, SyncedGame>> games, IEnumerable<SyncConsoles.Item> files)
    {
        var bytes = games.Where(g => !_cloudHere.Contains(g.Key)).Sum(g => g.Value.Files.Values.Sum(f => f.Size)) + files.Where(f => !f.Here).Sum(f => f.Size);
        return bytes > 0 ? Game.FormatBytes(bytes) : "All on this PC";
    }

    private void BuildCloudFromConsole(StackPanel form, string system)
    {
        var library = CloudLibrary();
        if (library == null) { form.Children.Add(CloudProblem()); return; }
        var files = _cloudFiles.Where(f => f.System == system).ToList();
        var games = library.Games.Where(g => g.Value.System == system).OrderBy(g => g.Value.Title).ToList();
        var freeFiles = files.Where(f => !f.Here && f.Arrived).Select(f => f.Group).ToList();
        var freeGames = games.Where(g => CanMark(g.Key, g.Value)).Select(g => g.Key).ToList();
        if (freeFiles.Count + freeGames.Count > 1)
        {
            var all = freeFiles.All(_app.CloudPickedFiles.Contains) && freeGames.All(_app.CloudPickedGames.Contains);
            form.Children.Add(Section(null, null, Row(all ? "Unmark all" : "Mark all", Chevron(Counted(freeFiles.Count + freeGames.Count, "item", "items") + " · " + SpaceFor(games.Where(g => CanMark(g.Key, g.Value)), files.Where(f => f.Arrived))), () =>
            {
                // Asked again: marks made since the page was drawn count.
                if (freeFiles.All(_app.CloudPickedFiles.Contains) && freeGames.All(_app.CloudPickedGames.Contains))
                {
                    _app.CloudPickedFiles.ExceptWith(freeFiles);
                    _app.CloudPickedGames.ExceptWith(freeGames);
                }
                else
                {
                    _app.CloudPickedFiles.UnionWith(freeFiles);
                    _app.CloudPickedGames.UnionWith(freeGames);
                }
                Build();
            }, Icons.Check)));
        }
        if (files.Count > 0)
            form.Children.Add(Section("BIOS and firmware", null, files.Select(file =>
                file.Here ? Labeled(file.Title, "On this PC")
                : !file.Arrived ? Labeled(file.Title, "Still uploading")
                : MarkRow(file.Title, Game.FormatBytes(file.Size), _app.CloudPickedFiles, file.Group, Icons.Key)).ToArray()));
        if (games.Count == 0) return;
        if (games.Count > 12) form.Children.Add(CloudSearch($"Search {games.Count} games"));
        var shown = games.Where(g => CloudMatches(g.Value.Title, null)).ToList();
        form.Children.Add(Section("Games", More(shown.Count), shown.Count == 0 ? new[] { Labeled("No games match", "") }
            : shown.Take(CloudShownAtOnce).Select(g => CloudGameRow(g.Key, g.Value, false)).ToArray()));
    }

    private static string? More(int count) => count > CloudShownAtOnce ? $"{count - CloudShownAtOnce} more: search to find them." : null;

    private bool CloudMatches(string title, string? system)
    {
        var query = _cloudQuery.Trim();
        return query.Length == 0 || title.Contains(query, StringComparison.OrdinalIgnoreCase)
            || (system != null && (SyncConsoles.Label(system).Contains(query, StringComparison.OrdinalIgnoreCase)
                || (GameSystems.FromRawValue(system)?.Tag() ?? "").Contains(query, StringComparison.OrdinalIgnoreCase)));
    }

    private Control CloudGameRow(string key, SyncedGame game, bool withConsole)
    {
        var console = withConsole ? (GameSystems.FromRawValue(game.System)?.Tag() ?? game.System) + " · " : "";
        if (_cloudHere.Contains(key)) return Labeled(game.Title, console + "On this PC");
        // A big game reaches the cloud in 32 MB pieces; until all of them have, it can't be downloaded here.
        var (have, need) = SyncLibrary.Arrived(game, _cloudPieces);
        if (have < need)
            return Row(game.Title, Chevron($"{console}Still uploading · {have} of {need} pieces"), () =>
                _app.Window.ShowToast($"{game.Title} is still uploading from your other device: {have} of {need} pieces are in the cloud. Keep Kestrel Lab open on it, on Wi-Fi, and check its cloud storage isn't full."), Icons.Cloud);
        return MarkRow(game.Title, console + Game.FormatBytes(game.Files.Values.Sum(f => f.Size)), _app.CloudPickedGames, key, Icons.Cloud);
    }

    private Control MarkRow(string title, string detail, HashSet<string> marks, string key, string glyph)
    {
        var box = new CheckBox { IsChecked = marks.Contains(key), VerticalAlignment = VerticalAlignment.Center };
        box.IsCheckedChanged += (_, _) =>
        {
            if (box.IsChecked == true) marks.Add(key); else marks.Remove(key);
            UpdateCloudBar();
        };
        var accessory = UI.HStack(10, KTheme.Body(detail, 14, opacity: 0.55).With(t => t.VerticalAlignment = VerticalAlignment.Center), box);
        return Row(title, accessory, () => box.IsChecked = !(box.IsChecked == true), glyph);
    }

    private Control CloudSearch(string hint)
    {
        var search = new TextBox { Text = _cloudQuery, Watermark = hint, Margin = new Thickness(12, 8) };
        search.TextChanged += (_, _) =>
        {
            if (_cloudQuery == (search.Text ?? "")) return;
            _cloudQuery = search.Text ?? "";
            _cloudSearchTimer?.Dispose();
            _cloudSearchTimer = DispatcherTimer.RunOnce(() =>
            {
                if (!CloudPicking) return;
                Build();
                // The page is built again with the narrowed list; typing carries on in the new box.
                if (_cloudSearchBox is { } box) { box.Focus(); box.CaretIndex = box.Text?.Length ?? 0; }
            }, TimeSpan.FromMilliseconds(300));
        };
        _cloudSearchBox = search;
        return Section(null, null, search);
    }

    // MARK: To your other devices

    private void BuildCloudTo(StackPanel form)
    {
        var games = _app.Library.Games.Where(SyncEngine.CanSend).GroupBy(g => g.System).OrderBy(g => g.Key.Name(), StringComparer.OrdinalIgnoreCase).ToList();
        var chosen = _app.Settings.SyncSendGames.ToHashSet();
        form.Children.Add(Section("Consoles",
            "Open a console to choose which of this PC's games go to your other devices, with their saves. Unmarking a game stops sending it; what's already in the sync folder stays.",
            games.Count == 0 ? new[] { Labeled("No games that can be sent", "") } : games.Select(group =>
            {
                var sending = group.Count(g => chosen.Contains(g.Id));
                return Row(group.Key.Name(), Chevron((sending > 0 ? sending + " marked · " : "") + Counted(group.Count(), "game", "games") + " · " + Game.FormatBytes(group.Sum(g => g.SizeBytes))),
                    () => GoTo(CloudToPrefix + group.Key.RawValue()), Icons.Controller);
            }).ToArray()));
    }

    private void BuildCloudToConsole(StackPanel form, string system)
    {
        var games = _app.Library.Games.Where(g => g.System.RawValue() == system && SyncEngine.CanSend(g)).OrderBy(g => g.DisplayTitle).ToList();
        var chosen = _app.Settings.SyncSendGames;
        if (games.Count > 1)
        {
            var all = games.All(g => chosen.Contains(g.Id));
            form.Children.Add(Section(null, null, Row(all ? "Unmark all" : "Mark all", Chevron(Counted(games.Count, "game", "games") + " · " + Game.FormatBytes(games.Sum(g => g.SizeBytes))), () =>
            {
                var ids = games.Select(g => g.Id).ToHashSet();
                var unmark = ids.All(chosen.Contains);
                chosen.RemoveAll(ids.Contains);
                if (!unmark) chosen.AddRange(ids);
                _app.Settings.Save();
                Build();
            }, Icons.Check)));
        }
        if (games.Count > 12) form.Children.Add(CloudSearch($"Search {games.Count} games"));
        var shown = games.Where(g => CloudMatches(g.DisplayTitle, null)).ToList();
        form.Children.Add(Section("Games", More(shown.Count), shown.Count == 0 ? new[] { Labeled("No games match", "") } : shown.Take(CloudShownAtOnce).Select(game =>
        {
            var box = new CheckBox { IsChecked = chosen.Contains(game.Id), VerticalAlignment = VerticalAlignment.Center };
            box.IsCheckedChanged += (_, _) =>
            {
                chosen.Remove(game.Id);
                if (box.IsChecked == true) chosen.Add(game.Id);
                _app.Settings.Save();
                UpdateCloudBar();
            };
            var size = game.SizeBytes > 0 ? Game.FormatBytes(game.SizeBytes) : "";
            return Row(game.DisplayTitle, UI.HStack(10, KTheme.Body(size, 14, opacity: 0.55).With(t => t.VerticalAlignment = VerticalAlignment.Center), box),
                () => box.IsChecked = !(box.IsChecked == true), Icons.Controller);
        }).ToArray()));
    }

    // MARK: The bar at the bottom

    private TextBlock? _cloudBarText;
    private int _cloudBarFocus;

    /// What is marked, with Clear and one Add for everything. Last in the controller's order; RB goes straight to it.
    private Control CloudBar()
    {
        _cloudBarText = KTheme.Body("", 14, opacity: 0.8).With(t =>
        {
            t.VerticalAlignment = VerticalAlignment.Center;
            t.TextWrapping = TextWrapping.Wrap;
            t.Margin = new Thickness(36, 0, 8, 0);
        });
        _cloudBarFocus = _focusables.Count;
        var clear = Row("Clear", null, () =>
        {
            if (PicksFrom) { _app.CloudPickedGames.Clear(); _app.CloudPickedFiles.Clear(); }
            else { _app.Settings.SyncSendGames.Clear(); _app.Settings.Save(); }
            Build();
        });
        var add = Row(PicksFrom ? "Add" : "Send now", null, () => { if (PicksFrom) AddCloudMarked(); else SendCloudMarked(); }, Icons.Cloud);
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(0, 6, 20, 10) };
        Grid.SetColumn(clear, 1);
        Grid.SetColumn(add, 2);
        bar.Children.Add(_cloudBarText);
        bar.Children.Add(clear);
        bar.Children.Add(add);
        UpdateCloudBar();
        return new Border { Child = bar, BorderBrush = new SolidColorBrush(KTheme.V, 0.25), BorderThickness = new Thickness(0, 1, 0, 0) };
    }

    private void UpdateCloudBar()
    {
        if (_cloudBarText == null || !CloudPicking) return;
        if (_app.Syncing) { _cloudBarText.Text = _app.SyncStatus ?? "Syncing…"; return; }
        if (PicksTo)
        {
            var chosen = _app.Settings.SyncSendGames.ToHashSet();
            var games = _app.Library.Games.Where(g => chosen.Contains(g.Id)).ToList();
            _cloudBarText.Text = Summary(games.Count, 0, games.Sum(g => g.SizeBytes), games.Select(g => g.System.RawValue()));
            return;
        }
        if (_cloudRead is not { } library) { _cloudBarText.Text = ""; return; }
        var marked = library.Games.Where(g => _app.CloudPickedGames.Contains(g.Key)).Select(g => g.Value).ToList();
        var files = _cloudFiles.Where(f => _app.CloudPickedFiles.Contains(f.Group)).ToList();
        _cloudBarText.Text = Summary(marked.Count, files.Count, marked.Sum(g => g.Files.Values.Sum(f => f.Size)) + files.Sum(f => f.Size),
            marked.Select(g => g.System).Concat(files.Select(f => f.System)));
    }

    private static string Summary(int games, int files, long bytes, IEnumerable<string> systems)
    {
        if (games + files == 0) return "Nothing marked yet";
        var parts = new List<string>();
        if (games > 0) parts.Add(Counted(games, "game", "games"));
        if (files > 0) parts.Add(Counted(files, "system file", "system files"));
        return $"{string.Join(", ", parts)} · {Game.FormatBytes(bytes)} · from {Counted(systems.Distinct().Count(), "console", "consoles")}";
    }

    private void AddCloudMarked()
    {
        if (_app.Syncing) { _app.Window.ShowToast("A sync is running. Try again when it finishes."); return; }
        if (CloudLibrary() is not { } library) return;
        var games = library.Games.Where(g => _app.CloudPickedGames.Contains(g.Key)).Select(g => g.Value).ToList();
        var files = _app.CloudPickedFiles.ToHashSet();
        if (games.Count + files.Count == 0) { _app.Window.ShowToast("Mark the games or system files to add first."); return; }
        _ = _app.AddFromCloud(games, files);
    }

    private void SendCloudMarked()
    {
        if (!_app.Settings.SyncBothWays) { _app.Window.ShowToast("Turn on Sync saves both ways in Settings › Cloud Sync to send games"); return; }
        if (_app.Syncing) { _app.Window.ShowToast("A sync is running. Try again when it finishes."); return; }
        _app.SyncNow();
    }
}
