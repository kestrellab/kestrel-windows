using System.Threading;
using System.Threading.Tasks;
using Kestrel.Design;
using Kestrel.Models;
using Kestrel.Sync;

namespace Kestrel.Views;

/// Google Drive as a game source: connect, browse My Drive or Shared with me, tick folders and files, scan them for
/// games, then tick the games to download into the library, as the other cloud sources work.
public sealed class GoogleDriveView : IPage
{
    private readonly AppModel _app;
    private readonly Border _root;
    private readonly StackPanel _body = new() { Spacing = 6 };
    private readonly TextBlock _state;
    private readonly ProgressBar _busy = new() { Height = 4, MinHeight = 4, IsVisible = false, Minimum = 0, Maximum = 1 };
    private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, Spacing = 10 };
    private CancellationTokenSource? _work;

    // Browsing: the path of folders opened (id, name) and the ticked items with the folder each was ticked in.
    private readonly List<(string Id, string Name)> _path = new() { (GoogleDrive.MyDrive, "My Drive") };
    private readonly Dictionary<string, (GoogleDrive.Item Item, string Folder)> _ticked = new();
    // After a scan: the games found, and which are ticked to download.
    private List<GoogleDrive.Found>? _found;
    private readonly HashSet<string> _pickedGames = new();
    private bool _downloading;

    private Border? _frame;
    public Control View => _frame ??= KTheme.Lifted(_root);

    public GoogleDriveView(AppModel app)
    {
        _app = app;
        _state = KTheme.Body("", 13, opacity: 0.65).With(t => t.TextWrapping = TextWrapping.Wrap);
        var close = UI.GlassIconButton(Icons.Close, () => _app.Window.CloseSheet());
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(close, Dock.Left);
        header.Children.Add(close);
        header.Children.Add(KTheme.Display("Google Drive", 18, FontWeight.SemiBold).With(t => { t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(14, 0, 0, 0); }));
        var top = UI.VStack(10, header, _actions, _busy, _state);
        var layout = new DockPanel { Margin = new Thickness(24) };
        DockPanel.SetDock(top, Dock.Top);
        layout.Children.Add(top);
        layout.Children.Add(new ScrollViewer { Content = _body, Margin = new Thickness(0, 14, 0, 0) });
        _root = new Border
        {
            CornerRadius = new CornerRadius(28), ClipToBounds = true, MaxWidth = 900, MaxHeight = 760, Margin = new Thickness(32),
            Background = new SolidColorBrush(KTheme.Graphite), BorderBrush = KTheme.Tint(0.16), BorderThickness = new Thickness(1),
            BoxShadow = KTheme.SheetShadow, Child = layout,
        };
        Show();
    }

    /// A controller's way around the page.
    private PadWalk? _walk;

    public void Activate()
    {
        _walk ??= new PadWalk(() => _root);
        _app.Pad.Push("googleDrive", command =>
        {
            if (command == Kestrel.Controller.PadCommand.back) _app.Window.CloseSheet();
            else _walk.Handle(command);
        });
        _walk.Start();
    }

    public void Deactivate() { _walk?.Clear(); _app.Pad.Pop("googleDrive"); if (!_downloading) _work?.Cancel(); }
    public void Refresh() { }

    private static Control Button(string title, string glyph, Action action)
    {
        var row = UI.HStack(8, KTheme.Icon(glyph, 15), KTheme.Body(title, 14, FontWeight.SemiBold).With(t => t.VerticalAlignment = VerticalAlignment.Center));
        row.VerticalAlignment = VerticalAlignment.Center;
        row.Margin = new Thickness(14, 0);
        var card = KTheme.GlassCard(row, 14);
        card.MinHeight = 36;
        return card.Tap(action);
    }

    private static Control Line(Control left, string text, string? detail, Action? open)
    {
        var name = KTheme.Body(text, 14, open != null ? FontWeight.SemiBold : FontWeight.Normal).With(t => { t.TextTrimming = TextTrimming.CharacterEllipsis; t.VerticalAlignment = VerticalAlignment.Center; });
        var right = KTheme.Body(detail ?? "", 12.5, opacity: 0.55).With(t => t.VerticalAlignment = VerticalAlignment.Center);
        var line = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(left, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        line.Children.Add(left);
        line.Children.Add(right);
        line.Children.Add(name.Pad(8, 0, 10, 0));
        var row = new Border { Child = line, Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(10), Background = KTheme.Tint(0.045) };
        if (open != null) name.Tap(open);
        return row;
    }

    // MARK: States

    private void Show()
    {
        _actions.Children.Clear();
        _body.Children.Clear();
        if (!GoogleDrive.IsConfigured)
        {
            _state.Text = "Google Drive isn't set up in this build yet: it needs Kestrel Lab's own Google client ID, added when the app is built.";
            return;
        }
        if (!GoogleDrive.Connected)
        {
            _state.Text = "Connect your Google account to add games straight from Google Drive, without Google Drive for desktop. Kestrel Lab asks only to read your Drive, and downloads only the games you pick, into its data folder.";
            _actions.Children.Add(Button("Connect Google Drive", Icons.Cloud, () => _ = ConnectAsync()));
            return;
        }
        if (_found != null) { ShowFound(); return; }
        _ = BrowseAsync();
    }

    private async Task ConnectAsync()
    {
        _busy.IsIndeterminate = true;
        _busy.IsVisible = true;
        _state.Text = "Finish signing in in your browser…";
        var problem = await GoogleDrive.ConnectAsync();
        _busy.IsVisible = false;
        if (problem != null) { _state.Text = problem; return; }
        _app.Window.ShowToast("Google Drive connected" + (GoogleDrive.Email is string email ? ": " + email : ""));
        Show();
    }

    private async Task BrowseAsync()
    {
        _work?.Cancel();
        var cancel = (_work = new CancellationTokenSource()).Token;
        _actions.Children.Clear();
        _actions.Children.Add(Button("My Drive", Icons.Drive, () => Open(GoogleDrive.MyDrive, "My Drive", root: true)));
        _actions.Children.Add(Button("Shared with me", Icons.Cloud, () => Open(GoogleDrive.SharedWithMe, "Shared with me", root: true)));
        _actions.Children.Add(Button(_ticked.Count == 0 ? "Scan" : $"Scan {_ticked.Count} ticked", Icons.Search, () => _ = ScanAsync()));
        _actions.Children.Add(Button("Disconnect", Icons.Close, () => _ = DisconnectAsync()));
        _body.Children.Clear();
        var crumbs = string.Join("  ›  ", _path.Select(p => p.Name));
        if (_path.Count > 1)
            _body.Children.Add(Line(KTheme.Icon(Icons.LoadState, 14), "Back to " + _path[^2].Name, null, () => { _path.RemoveAt(_path.Count - 1); _ = BrowseAsync(); }));
        _busy.IsIndeterminate = true;
        _busy.IsVisible = true;
        _state.Text = $"{crumbs}{(GoogleDrive.Email is string email ? "  ·  " + email : "")}. Tick folders or games, then Scan. Click a folder's name to open it.";
        try
        {
            var items = await GoogleDrive.ListAsync(_path[^1].Id, cancel);
            if (cancel.IsCancellationRequested) return;
            _busy.IsVisible = false;
            var shown = items.Where(i => i.IsFolder || RomIdentifier.KnownExtensions.Contains(Path.GetExtension(i.Name).TrimStart('.').ToLowerInvariant())).ToList();
            if (shown.Count == 0) _body.Children.Add(KTheme.Body("No folders or games here.", 13, opacity: 0.55).Pad(4, 8, 0, 0));
            var here = _path[^1].Name;
            foreach (var item in shown)
            {
                var box = new CheckBox { IsChecked = _ticked.ContainsKey(item.Id), VerticalAlignment = VerticalAlignment.Center };
                box.IsCheckedChanged += (_, _) =>
                {
                    if (box.IsChecked == true) _ticked[item.Id] = (item, item.IsFolder ? item.Name : here);
                    else _ticked.Remove(item.Id);
                    _actions.Children[2] = Button(_ticked.Count == 0 ? "Scan" : $"Scan {_ticked.Count} ticked", Icons.Search, () => _ = ScanAsync());
                };
                var detail = item.IsFolder ? "Folder" : $"{(item.System is { } s ? s.Name() + " · " : "")}{Game.FormatBytes(item.Size)}";
                _body.Children.Add(Line(box, item.Name, detail, item.IsFolder ? () => Open(item.Id, item.Name, root: false) : null));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            _busy.IsVisible = false;
            _state.Text = error is GoogleDrive.DriveException ? error.Message : "Couldn't reach Google Drive. Check the connection and try again.";
            Log.Write("google drive: " + error.Message);
            if (!GoogleDrive.Connected) Show();
        }
    }

    private void Open(string id, string name, bool root)
    {
        if (root) _path.Clear();
        _path.Add((id, name));
        _ = BrowseAsync();
    }

    private async Task DisconnectAsync()
    {
        await GoogleDrive.DisconnectAsync();
        _ticked.Clear();
        _found = null;
        _app.Window.ShowToast("Google Drive disconnected");
        Show();
    }

    private async Task ScanAsync()
    {
        // Nothing ticked: scan the folder that's open.
        var chosen = _ticked.Values.Select(t => (t.Item, t.Folder)).ToList();
        if (chosen.Count == 0) chosen.Add((new GoogleDrive.Item(_path[^1].Id, _path[^1].Name, true, 0), _path[^1].Name));
        _work?.Cancel();
        var cancel = (_work = new CancellationTokenSource()).Token;
        _actions.Children.Clear();
        _actions.Children.Add(Button("Stop", Icons.Close, () => { _work?.Cancel(); Show(); }));
        _body.Children.Clear();
        _busy.IsIndeterminate = true;
        _busy.IsVisible = true;
        try
        {
            var found = await GoogleDrive.ScanAsync(chosen, text => Avalonia.Threading.Dispatcher.UIThread.Post(() => _state.Text = text), cancel);
            _busy.IsVisible = false;
            _found = found;
            _pickedGames.Clear();
            // Ticked from the start: games not in the library yet.
            var have = _app.Library.Games.Select(g => Path.GetFileName(g.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            // Nor another copy of a game that's there (SameGame), where the file's name says its console.
            var games = _app.Library.Games.ToList();
            _copies = await Task.Run(() =>
            {
                var library = new SameGame.Library(games);
                var copies = new Dictionary<string, string>();
                foreach (var file in found.Select(f => f.File))
                    if (file.System is GameSystem system && library.Find(new Game { Title = Game.CleanTitle(file.Name), System = system, Path = file.Name }) is { } here)
                        copies[file.Id] = here.DisplayTitle;
                return copies;
            });
            foreach (var game in found.Where(f => !have.Contains(f.File.Name) && !_copies.ContainsKey(f.File.Id))) _pickedGames.Add(game.File.Id);
            ShowFound();
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            _busy.IsVisible = false;
            _state.Text = error is GoogleDrive.DriveException ? error.Message : "The scan stopped: couldn't reach Google Drive.";
            Log.Write("google drive scan: " + error.Message);
        }
    }

    private void ShowFound()
    {
        var found = _found!;
        _actions.Children.Clear();
        _body.Children.Clear();
        var picked = found.Where(f => _pickedGames.Contains(f.File.Id)).ToList();
        _actions.Children.Add(Button("Back to Drive", Icons.LoadState, () => { _found = null; Show(); }));
        if (found.Count > 0)
        {
            _actions.Children.Add(Button(picked.Count == found.Count ? "Untick all" : "Tick all", Icons.Check, () =>
            {
                if (picked.Count == found.Count) _pickedGames.Clear(); else foreach (var f in found) _pickedGames.Add(f.File.Id);
                ShowFound();
            }));
            if (picked.Count > 0)
                _actions.Children.Add(Button($"Download {picked.Count} game{(picked.Count == 1 ? "" : "s")} ({Game.FormatBytes(picked.Sum(p => p.TotalSize))})", Icons.LoadState, () => _ = DownloadAsync(picked)));
        }
        _state.Text = found.Count == 0 ? "No games in what you chose. Kestrel Lab looks for files it plays (zipped ones too), in every subfolder."
            : $"{found.Count} game{(found.Count == 1 ? "" : "s")} found. Ticked ones download into {Path.Combine(AppPaths.Root, "Games", "Google Drive")} and join your library; games already there start unticked.";
        foreach (var game in found)
        {
            var box = new CheckBox { IsChecked = _pickedGames.Contains(game.File.Id), VerticalAlignment = VerticalAlignment.Center };
            box.IsCheckedChanged += (_, _) =>
            {
                if (box.IsChecked == true) _pickedGames.Add(game.File.Id); else _pickedGames.Remove(game.File.Id);
                ShowFound();
            };
            var system = game.File.System is { } s ? s.Name() + " · " : "";
            _body.Children.Add(Line(box, Game.CleanTitle(game.File.Name), $"{system}{Game.FormatBytes(game.TotalSize)} · {game.FolderName}{(_copies.TryGetValue(game.File.Id, out var mine) ? $" · you already have {mine}" : "")}", null));
        }
    }

    /// Found games that are copies of one in the library: the Drive file's ID, and the library game's title.
    private Dictionary<string, string> _copies = new();

    private async Task DownloadAsync(List<GoogleDrive.Found> games)
    {
        if (_downloading) return;
        _downloading = true;
        _work?.Cancel();
        var cancel = (_work = new CancellationTokenSource()).Token;
        _actions.Children.Clear();
        _actions.Children.Add(Button("Stop", Icons.Close, () => _work?.Cancel()));
        _body.Children.Clear();
        _busy.IsIndeterminate = false;
        _busy.IsVisible = true;
        var paths = new List<string>();
        var failed = new List<string>();
        try
        {
            for (var i = 0; i < games.Count && !cancel.IsCancellationRequested; i++)
            {
                var game = games[i];
                var title = Game.CleanTitle(game.File.Name);
                var count = games.Count > 1 ? $" ({i + 1} of {games.Count})" : "";
                try
                {
                    paths.Add(await GoogleDrive.DownloadAsync(game, (done, total) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        _busy.Value = total > 0 ? (double)done / total : 0;
                        _state.Text = $"Downloading {title}{count}: {Game.FormatBytes(done)} of {Game.FormatBytes(total)}";
                    }), cancel));
                }
                catch (OperationCanceledException) { break; }
                catch (Exception error)
                {
                    failed.Add(title);
                    Log.Write("google drive download: " + error.Message);
                    if (error is GoogleDrive.DriveException { Message: var message } && message.Contains("signing in")) break;
                }
            }
        }
        finally { _downloading = false; }
        var before = _app.Library.Games.Select(g => g.Id).ToHashSet();
        var (added, _) = _app.Library.AddFiles(paths);
        // Copies the list showed as such were ticked on purpose; any found out only now are asked about.
        var told = games.Where(g => _copies.ContainsKey(g.File.Id)).Select(g => g.File.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        added = Math.Max(0, added - await _app.AskAboutCopiesAsync(before, paths.Where(p => told.Contains(Path.GetFileName(p))).ToList()));
        _app.Library.NotifyChanged();
        _ = _app.Library.HashMissingAsync();
        _app.FetchCovers();
        _busy.IsVisible = false;
        _app.Window.ShowToast(cancel.IsCancellationRequested ? $"Stopped. Added {added} game{(added == 1 ? "" : "s")}; a part-done download carries on next time."
            : failed.Count == 0 ? $"Added {added} game{(added == 1 ? "" : "s")} from Google Drive"
            : $"Added {added}. Couldn't download {string.Join(", ", failed)}.");
        foreach (var game in games.Where(g => paths.Any(p => Path.GetFileName(p) == g.File.Name))) _pickedGames.Remove(game.File.Id);
        ShowFound();
    }
}
