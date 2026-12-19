using System.Threading;
using System.Threading.Tasks;
using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Models;

namespace Kestrel.Views;

/// A dialog window of Kestrel Lab's own, reached with a controller as TextPrompt's are: the d-pad walks its buttons
/// and boxes, B closes it.
internal static class Dialogs
{
    public static Window Make(string title) => new()
    {
        Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, ShowInTaskbar = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = new SolidColorBrush(KTheme.Graphite),
    };

    /// `name`: the controller handler's own name, so dialogs opened over each other each keep theirs.
    public static void Wire(Window dialog, Control form, Window owner, string name, Func<Control?> first, Action? back = null)
    {
        dialog.Content = TvScale.Dialog(form, owner);
        var walk = new PadWalk(() => form);
        ControllerManager.Current?.Push(name, command =>
        {
            if (command is PadCommand.back or PadCommand.menu) { if (back != null) back(); else dialog.Close(); }
            else walk.Handle(command);
        }, capturesMenu: true, modal: true);
        dialog.Opened += (_, _) => walk.Start(first());
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (back != null) back(); else dialog.Close();
        };
        dialog.Closed += (_, _) =>
        {
            walk.Clear();
            ControllerManager.Current?.Pop(name);
            PadKeyboard.DialogClosed();
        };
    }

    public static StackPanel Buttons(params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        foreach (var button in buttons) row.Children.Add(button);
        return row;
    }
}

/// The password an archive needs (the iPhone's "Archive password" alert): Open tries it, Skip leaves the archive out.
public static class ArchivePassword
{
    /// The password typed, or null for Skip.
    public static async Task<string?> AskAsync(Window owner, string archive, bool again)
    {
        string? answer = null;
        var dialog = Dialogs.Make("Archive password");
        var form = new StackPanel { Spacing = 10, Margin = new Thickness(22), MaxWidth = 440 };
        form.Children.Add(KTheme.Display("Archive password", 18, FontWeight.SemiBold));
        form.Children.Add(KTheme.Body(again ? $"Try another password for {archive}" : archive, 13.5, opacity: 0.8).With(t => t.TextWrapping = TextWrapping.Wrap));
        var box = new TextBox { PasswordChar = '•', Watermark = "Password", MinWidth = 320 };
        form.Children.Add(box);
        var open = new Button { Content = "Open", IsDefault = true, MinWidth = 90, IsEnabled = false };
        var skip = new Button { Content = "Skip", MinWidth = 90 };
        box.TextChanged += (_, _) => open.IsEnabled = !string.IsNullOrEmpty(box.Text);
        open.Click += (_, _) => { answer = box.Text; dialog.Close(); };
        skip.Click += (_, _) => dialog.Close();
        form.Children.Add(Dialogs.Buttons(skip, open));
        Dialogs.Wire(dialog, form, owner, "password", () => box);
        dialog.Opened += (_, _) => box.Focus();
        await dialog.ShowDialog(owner);
        return string.IsNullOrEmpty(answer) ? null : answer;
    }
}

/// Choosing a game's system (the iPhone's SystemPickerSheet): a search box that also finds systems by their other
/// names and makers ("genesis", "famicom", "sega"), the suggested systems first, then every system A–Z, each with its
/// maker and year.
public static class SystemPicker
{
    public static async Task<GameSystem?> ChooseAsync(Window owner, GameSystem? current, IReadOnlyList<GameSystem> suggested, string note)
    {
        GameSystem? picked = null;
        var dialog = Dialogs.Make("Choose a system");
        var form = new StackPanel { Spacing = 10, Margin = new Thickness(22), Width = 520 };
        form.Children.Add(KTheme.Display("Choose a system", 18, FontWeight.SemiBold));
        if (note.Length > 0)
            form.Children.Add(KTheme.Body(note, 12.5, opacity: 0.65).With(t => { t.TextTrimming = TextTrimming.CharacterEllipsis; t.TextWrapping = TextWrapping.NoWrap; }));
        var search = new TextBox { Watermark = "Search by name, other name or maker" };
        form.Children.Add(search);
        var list = new StackPanel { Spacing = 2 };
        var scroller = new ScrollViewer { Content = list, Height = 440, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        form.Children.Add(scroller);
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90 };
        cancel.Click += (_, _) => dialog.Close();
        form.Children.Add(Dialogs.Buttons(cancel));

        Control Row(GameSystem system)
        {
            var name = KTheme.Body(system.Name(), 14.5, FontWeight.SemiBold);
            var line = KTheme.Body(SystemFacts.Subtitle(system), 12, opacity: 0.6);
            var text = UI.VStack(1, name, line.Text is { Length: > 0 } ? line : null);
            text.VerticalAlignment = VerticalAlignment.Center;
            var row = new DockPanel { LastChildFill = true };
            if (system == current)
            {
                var tick = KTheme.Icon(Icons.Check, 15);
                tick.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(tick, Dock.Right);
                row.Children.Add(tick);
            }
            row.Children.Add(text);
            return new Border
            {
                Child = row, Padding = new Thickness(12, 7), CornerRadius = new CornerRadius(10),
                Background = KTheme.Tint(system == current ? 0.14 : 0.05),
            }.Tap(() => { picked = system; dialog.Close(); });
        }

        Control Header(string text) => KTheme.Body(text, 12, FontWeight.SemiBold, opacity: 0.55).With(t => t.Margin = new Thickness(4, 10, 0, 2));

        void Fill()
        {
            list.Children.Clear();
            var query = search.Text ?? "";
            if (SystemFacts.IsSearch(query))
            {
                var found = SystemFacts.Results(query);
                if (found.Count == 0) list.Children.Add(KTheme.Body($"No system matches \"{query.Trim()}\"", 13, opacity: 0.6).With(t => t.Margin = new Thickness(4, 10)));
                foreach (var system in found) list.Children.Add(Row(system));
                return;
            }
            var first = new List<GameSystem>();
            if (current is GameSystem now) first.Add(now);
            first.AddRange(suggested.Where(s => !first.Contains(s)));
            if (first.Count > 0)
            {
                list.Children.Add(Header("Suggested"));
                foreach (var system in first) list.Children.Add(Row(system));
            }
            // A–Z, the systems whose names don't start with a letter last.
            foreach (var group in SystemFacts.Alphabetical.GroupBy(SystemFacts.Letter).OrderBy(g => g.Key == "#" ? 1 : 0).ThenBy(g => g.Key, StringComparer.Ordinal))
            {
                list.Children.Add(Header(group.Key));
                foreach (var system in group) list.Children.Add(Row(system));
            }
        }

        search.TextChanged += (_, _) => { Fill(); scroller.Offset = default; };
        Fill();
        Dialogs.Wire(dialog, form, owner, "systempicker", () => list.Children.OfType<Border>().FirstOrDefault());
        // Typing goes to the search box straight away (not with a controller: its d-pad walks the list).
        dialog.Opened += (_, _) => { if (!ControllerManager.UsingPad) search.Focus(); };
        await dialog.ShowDialog(owner);
        return picked;
    }
}

/// The list of new games to check before they join the library (the iPhone's AddGamesView): each with its cover, a
/// title to edit, what was read from the file ("Identified from the file's contents") or guessed ("Check the console"),
/// its system (a click changes it) and a switch to leave it out.
public sealed class AddGamesReview
{
    private sealed class Row
    {
        public required Game Game;
        public required TextBox Title;
        public required CheckBox Include;
        public required Border Cover;
        public required TextBlock Marks;
        public required Button System;
        public bool Guessed;
        public string Original = "";
        /// The game this one is a copy of (SameGame), if any, and whether the player has set the tick themselves.
        public Game? CopyOf;
        public bool Chosen;
    }

    private readonly AppModel _app;
    private readonly List<Row> _rows = new();
    private readonly Window _dialog = Dialogs.Make("Add games");
    private readonly Button _add = new() { IsDefault = true, MinWidth = 140 };
    private readonly CancellationTokenSource _closing = new();
    private bool _confirmed;
    private readonly SameGame.Library _library;
    private readonly IReadOnlyDictionary<Guid, Game> _copies;
    private readonly TextBlock _copiesNote = KTheme.Body("", 13, opacity: 0.8).With(t => t.TextWrapping = TextWrapping.Wrap);
    /// The ticks are being set here, not by the player.
    private bool _setting;

    /// Covers looked up while the list is open, for the first rows; the rest come after, as every new game's do.
    private const int CoversWhileOpen = 60;
    /// Cartridges up to this size are checked against No-Intro while the list is open (a read of the whole file).
    private const long CheckedWhileOpen = 64L << 20;

    private AddGamesReview(AppModel app, SameGame.Library library, IReadOnlyDictionary<Guid, Game> copies) => (_app, _library, _copies) = (app, library, copies);

    /// Shows the games and returns those the player left out (every one of them when the list is cancelled). Titles and
    /// systems changed in the list are already on the games.
    public static async Task<List<Game>> ShowAsync(AppModel app, IReadOnlyList<Game> games, int already, SameGame.Library library, IReadOnlyDictionary<Guid, Game> copies)
    {
        var review = new AddGamesReview(app, library, copies);
        return await review.RunAsync(games, already);
    }

    private async Task<List<Game>> RunAsync(IReadOnlyList<Game> games, int already)
    {
        var form = new StackPanel { Spacing = 10, Margin = new Thickness(22), Width = 720 };
        form.Children.Add(KTheme.Display("Add games", 19, FontWeight.SemiBold));
        form.Children.Add(KTheme.Body(already > 0 ? $"{games.Count} found · {already} already in library" : games.Count == 1 ? "1 found" : $"{games.Count} found", 13, opacity: 0.65));
        form.Children.Add(_copiesNote);
        var list = new StackPanel { Spacing = 6 };
        foreach (var game in games) list.Children.Add(Build(game));
        form.Children.Add(new ScrollViewer { Content = list, MaxHeight = 520, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        var cancel = new Button { Content = "Cancel", MinWidth = 90 };
        cancel.Click += (_, _) => _dialog.Close();
        _add.Click += (_, _) => { if (_rows.Any(r => r.Include.IsChecked == true)) { _confirmed = true; _dialog.Close(); } };
        form.Children.Add(Dialogs.Buttons(cancel, _add));
        UpdateCount();
        Dialogs.Wire(_dialog, form, _app.Window, "review", () => _add.IsEnabled ? _add : cancel);
        _dialog.Opened += (_, _) => { _ = CheckFilesAsync(); _ = FetchCoversAsync(); };
        _dialog.Closed += (_, _) => _closing.Cancel();
        await _dialog.ShowDialog(_app.Window);

        if (!_confirmed) return games.ToList();
        foreach (var row in _rows)
        {
            var typed = (row.Title.Text ?? "").Trim();
            if (typed.Length > 0 && typed != row.Original && typed != row.Game.Title) row.Game.CustomTitle = typed[..Math.Min(typed.Length, 120)];
        }
        // A copy added anyway stays a game of its own.
        foreach (var row in _rows.Where(r => r.CopyOf != null && r.Include.IsChecked == true)) row.Game.KeepApart = true;
        return _rows.Where(r => r.Include.IsChecked != true).Select(r => r.Game).ToList();
    }

    private void UpdateCount()
    {
        var count = _rows.Count(r => r.Include.IsChecked == true);
        _add.Content = count == 0 ? "Nothing selected" : count == 1 ? "Add 1 game" : $"Add {count} games";
        _add.IsEnabled = count > 0;
        var copies = _rows.Count(r => r.CopyOf != null);
        _copiesNote.IsVisible = copies > 0;
        _copiesNote.Text = copies == 1 ? "1 is a game you already have, so it isn't ticked. Tick it to add it anyway." : $"{copies} are games you already have, so they aren't ticked. Tick one to add it anyway.";
    }

    private Control Build(Game game)
    {
        var cover = new Border { Width = 50, Height = 63, CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = new GameArtwork(game, showsTitle: false, showsSystemTag: false) };
        var title = new TextBox { Text = game.DisplayTitle, MinWidth = 300 };
        var marks = KTheme.Body("", 12, opacity: 0.75).With(t => t.TextWrapping = TextWrapping.Wrap);
        var size = game.SizeBytes > 0 ? " · " + Game.FormatBytes(game.SizeBytes) : "";
        var source = KTheme.Body(Path.GetFileName(game.Path) + size, 11.5, opacity: 0.55).With(t => { t.TextTrimming = TextTrimming.CharacterEllipsis; t.TextWrapping = TextWrapping.NoWrap; });
        var system = new Button { MinWidth = 150, HorizontalContentAlignment = HorizontalAlignment.Center };
        var include = new CheckBox { IsChecked = true, Content = "Add", VerticalAlignment = VerticalAlignment.Center };
        var row = new Row { Game = game, Title = title, Include = include, Cover = cover, Marks = marks, System = system, Original = game.DisplayTitle };
        // A file whose console isn't certain from its contents: the console its type is most often for.
        try { row.Guessed = File.Exists(game.Path) && RomIdentifier.Classify(game.Path, strict: true) != game.System; }
        catch (Exception) { row.Guessed = false; }
        row.CopyOf = _copies.GetValueOrDefault(game.Id);
        include.IsChecked = row.CopyOf == null;
        _rows.Add(row);
        system.Click += (_, _) => _ = ChooseSystemAsync(row);
        include.PropertyChanged += (_, e) => { if (e.Property != ToggleButton.IsCheckedProperty) return; if (!_setting) row.Chosen = true; UpdateCount(); };
        ShowSystem(row);
        ShowMarks(row);

        var text = UI.VStack(4, title, marks, source);
        text.VerticalAlignment = VerticalAlignment.Center;
        var right = UI.HStack(12, system, include);
        right.VerticalAlignment = VerticalAlignment.Center;
        var line = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(cover, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        cover.Margin = new Thickness(0, 0, 12, 0);
        right.Margin = new Thickness(12, 0, 0, 0);
        line.Children.Add(cover);
        line.Children.Add(right);
        line.Children.Add(text);
        return new Border { Child = line, Padding = new Thickness(10), CornerRadius = new CornerRadius(12), Background = KTheme.Tint(0.05) };
    }

    private static void ShowSystem(Row row) => row.System.Content = row.Game.System.Name();

    private static void ShowMarks(Row row)
    {
        var parts = new List<string>();
        if (row.CopyOf is { } here) parts.Add($"⚠ You already have this game: {here.DisplayTitle} ({Path.GetFileName(here.Path)})");
        if (GameVerification.For(row.Game) is { Status: VerifyStatus.verified, DatabaseName: not null }) parts.Add("✓ Identified from the file's contents");
        else if (row.Guessed) parts.Add("⚠ Check the console: Kestrel Lab guessed it. Click the system to change it.");
        row.Marks.Text = string.Join("  ", parts);
        row.Marks.IsVisible = parts.Count > 0;
        row.Marks.Foreground = parts.Count > 0 && parts[0].StartsWith('⚠') ? new SolidColorBrush(Color.FromRgb(0xFF, 0xB3, 0x40)) : new SolidColorBrush(Colors.White);
    }

    /// Looks for copies again: a game has turned out to have another name or console. A tick the player set stays.
    private async Task FindCopiesAsync()
    {
        var games = _rows.Select(r => r.Game).ToList();
        var copies = await Task.Run(() => SameGame.Copies(_library, games));
        _setting = true;
        foreach (var row in _rows)
        {
            var here = copies.GetValueOrDefault(row.Game.Id);
            if (here == row.CopyOf) continue;
            row.CopyOf = here;
            if (!row.Chosen) row.Include.IsChecked = here == null;
            ShowMarks(row);
        }
        _setting = false;
        UpdateCount();
    }

    private async Task ChooseSystemAsync(Row row)
    {
        var game = row.Game;
        var suggested = await Task.Run(() => { try { return RomIdentifier.PossibleSystems(game.Path).ToList(); } catch (Exception) { return new List<GameSystem>(); } });
        if (await SystemPicker.ChooseAsync(_dialog, game.System, suggested, Path.GetFileName(game.Path)) is not GameSystem picked || picked == game.System) return;
        game.System = picked;
        game.FactsChecked = false;
        row.Guessed = false;
        if (game.CustomTitle == null && ConsoleFolders.TitleFor(game.Path, picked) is { Length: > 0 } title && (row.Title.Text ?? "") == row.Original)
        {
            game.Title = title;
            row.Title.Text = row.Original = title;
        }
        ShowSystem(row);
        ShowMarks(row);
        await FindCopiesAsync();
    }

    /// Checks the cartridges in the list against No-Intro, one at a time, while it is open: a match gives the
    /// database's name for the title and the "Identified" mark.
    private async Task CheckFilesAsync()
    {
        foreach (var row in _rows.ToList())
        {
            if (_closing.IsCancellationRequested) return;
            var game = row.Game;
            try
            {
                if (game.SizeBytes > CheckedWhileOpen || !GameVerification.Covers(game.System) || !File.Exists(game.Path)) continue;
                var result = GameVerification.For(game) ?? await GameVerification.VerifyAsync(game, _closing.Token);
                if (result is not { Status: VerifyStatus.verified, DatabaseName: string name }) continue;
                if (AppModel.CanonicalTitle(name) is { Length: > 0 } title && (row.Title.Text ?? "") == row.Original && game.CustomTitle == null)
                {
                    game.Title = title;
                    row.Title.Text = row.Original = title;
                }
                row.Guessed = false;
                ShowMarks(row);
                await FindCopiesAsync();
            }
            catch (OperationCanceledException) { return; }
            catch (Exception error) { Log.Write($"review: {Path.GetFileName(game.Path)}: {error.Message}"); }
        }
    }

    /// The covers of the first rows, fetched while the list is open (as the iPhone's list shows them).
    private async Task FetchCoversAsync()
    {
        if (!_app.Settings.FetchCovers) return;
        foreach (var row in _rows.Take(CoversWhileOpen).ToList())
        {
            if (_closing.IsCancellationRequested) return;
            var game = row.Game;
            if (CoverArt.PathFor(game) != null || CoverArt.Declined(game)) continue;
            try
            {
                if (await CoverArt.FetchAsync(game, _closing.Token) == CoverArt.Outcome.Found)
                    row.Cover.Child = new GameArtwork(game, showsTitle: false, showsSystemTag: false);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception error) { Log.Write($"review cover: {error.Message}"); }
        }
    }
}
