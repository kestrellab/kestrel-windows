using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Models;

namespace Kestrel.Views;

/// The touch layout, for the mouse here (iOS HomeView): the "Jump back in" shelf, then "Your games" with system chips
/// and a cover grid. Wide art in a mixed grid, the console's box shape when one system is chosen.
public sealed class HomeView : IPage
{
    private readonly AppModel _app;
    private readonly Grid _root = new() { RowDefinitions = new RowDefinitions("Auto,*") };
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly TextBox _search;
    private GameSystem? _system;
    /// The Newly added chip: the newest additions, every console.
    private bool _newly;
    /// The Favorites chip, or one of the player's collections (the iPhone's LibraryFilter), and a genre.
    private bool _favorites;
    private Guid? _collection;
    private string? _genre, _year, _developer;
    /// The players filter: a number of players, 4 meaning four or more.
    private int? _players;
    private bool InPlayers(Game game) => _players == null || game.Players is int count && (_players >= 4 ? count >= 4 : count == _players);
    private static string PlayersLabel(int count) => count == 1 ? "1 player" : count >= 4 ? "4 or more players" : $"{count} players";

    private bool InYear(Game game) => _year == null || game.ReleaseYear is int year && (_year == year.ToString() || _year == year / 10 * 10 + "s");
    private string _query = "";
    private bool _active;
    /// Jump back in, kept across refreshes so it holds its place, and the backdrop that takes on its game's colours.
    private readonly JumpBackDeck _deck;
    private readonly SpotlightBackdrop _backdrop = new();

    public Control View => _root;

    public HomeView(AppModel app)
    {
        _app = app;
        _deck = new JumpBackDeck(app);
        _deck.Moved += _backdrop.Follow;
        Grid.SetRowSpan(_backdrop, 2);
        _root.Children.Add(_backdrop);

        // MARK: Toolbar: the logo, then grid layout, quick menu, add and settings.
        var logo = UI.HStack(7, MainWindow.MarkImage(28), KTheme.Display("kestrel lab", 21).With(t => t.VerticalAlignment = VerticalAlignment.Center));
        var buttons = UI.HStack(10,
            UI.GlassIconButton(Icons.Grid, () => _app.SetLayout(AppSettings.LayoutMode.grid)).With(b => ToolTip.SetTip(b, "Switch to grid layout")),
            UI.GlassIconButton(Icons.Sliders, () => _app.Window.TogglePanel()).With(b => ToolTip.SetTip(b, "Quick menu")),
            UI.GlassIconButton(Icons.Plus, () => _ = _app.AddGamesAsync()).With(b => ToolTip.SetTip(b, "Add files")),
            UI.GlassIconButton(Icons.Gear, () => _app.Window.ShowSettings()).With(b => ToolTip.SetTip(b, "Settings")));
        _search = new TextBox
        {
            Watermark = "Search your games",
            Margin = new Thickness(20, 0),
            MaxWidth = 420,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(18),
        };
        _search.TextChanged += (_, _) =>
        {
            _query = _search.Text ?? "";
            Refresh();
        };
        var bar = new DockPanel { Margin = new Thickness(20, 10, 20, 4), LastChildFill = true };
        DockPanel.SetDock(logo, Dock.Left);
        DockPanel.SetDock(buttons, Dock.Right);
        bar.Children.Add(logo);
        bar.Children.Add(buttons);
        bar.Children.Add(_search);
        _root.Children.Add(bar);
        _barWalk = new PadWalk(() => bar);
        _toolsWalk = new PadWalk(() => _tools);

        Grid.SetRow(_scroll, 1);
        _root.Children.Add(_scroll);
        // The grid's columns and the shelf's card size follow the window's width.
        _root.SizeChanged += (_, e) =>
        {
            if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 1) Refresh();
        };
    }

    public void Activate()
    {
        _active = true;
        // The mouse layout still answers a keyboard: left and right move Jump back in, Return opens its front game.
        _app.Pad.Push("home", Handle);
    }

    public void Deactivate()
    {
        _active = false;
        _barWalk.Clear();
        _toolsWalk.Clear();
        _app.Pad.Pop("home");
    }

    public void Refresh()
    {
        _chips.Clear();
        _tiles.Clear();
        _lit = null;
        var collection = _collection is Guid id ? _app.Library.Collections.FirstOrDefault(c => c.Id == id) : null;
        if (collection == null) _collection = null;
        var games = (_newly ? _app.Library.NewlyAdded : collection != null ? _app.Library.GamesInCollection(collection) : _app.Library.GamesIn(_system))
            .Where(game => !_favorites || game.IsFavorite)
            .Where(game => _genre == null || string.Equals(game.Genre, _genre, StringComparison.CurrentCultureIgnoreCase))
            .Where(InYear)
            .Where(InPlayers)
            .Where(game => _developer == null || string.Equals(game.Developer, _developer, StringComparison.CurrentCultureIgnoreCase))
            .Where(game => _query.Length == 0 || game.DisplayTitle.Contains(_query, StringComparison.CurrentCultureIgnoreCase)).ToList();
        if (_app.Settings.GroupVersions) games = DiscSets.OnePerGame(games);
        var page = new StackPanel { Spacing = 26, Margin = new Thickness(0, 0, 0, 40) };
        page.Children.Add(KTheme.Display("Library", 34).With(t => t.Margin = new Thickness(20, 0, 20, -12)));
        if (_app.Library.Games.Count == 0)
        {
            page.Children.Add(EmptyLibrary());
        }
        else
        {
            _backdrop.Cinema = false;
            if (_query.Length == 0 && QuickPlayShelf() is Control shelf) page.Children.Add(shelf);
            page.Children.Add(Emulated(games));
        }
        var offset = _scroll.Offset;
        _scroll.Content = page;
        _scroll.Offset = offset;
        Dispatcher.UIThread.Post(ShowFocus, DispatcherPriority.Loaded);
        // The sort lists were built again: the ring goes to the new one.
        if (_active && _zone == Zone.tools) { _toolsWalk.Clear(); _toolsWalk.Start(); }
    }

    private Control Header(string title, string? subtitle)
    {
        var stack = UI.VStack(2, KTheme.Display(title, 22), subtitle == null ? null : KTheme.Body(subtitle, 13, opacity: 0.6));
        stack.Margin = new Thickness(20, 0);
        return stack;
    }

    private Control EmptyLibrary()
    {
        var button = KTheme.Capsule(UI.HStack(8, KTheme.Icon(Icons.Tray, 17), KTheme.Display("Add files", 17).With(t => t.VerticalAlignment = VerticalAlignment.Center))
            .With(s => s.HorizontalAlignment = HorizontalAlignment.Center), KTheme.Brand, 52, 16);
        button.CornerRadius = new CornerRadius(16);
        button.Glowing();
        button.Tap(() => _ = _app.AddGamesAsync());
        var card = KTheme.GlassCard(UI.VStack(16,
            MainWindow.MarkImage(64).With(i => i.HorizontalAlignment = HorizontalAlignment.Left),
            KTheme.Display("Add your first game", 26),
            KTheme.Body("Pick a folder of your own game files. Kestrel Lab sorts each game by system and keeps it where it is.", 15, opacity: 0.6),
            button), 28);
        card.Padding = new Thickness(22);
        card.MaxWidth = 560;
        card.HorizontalAlignment = HorizontalAlignment.Left;
        card.Margin = new Thickness(20, 8, 20, 0);
        return card;
    }

    /// Jump back in: every game gets a wide card; the one in front wears the focus ring, the others are smaller and dim.
    /// Jump back in: the recent games in the chosen layout (spotlight row, book stacks, cinema or spines), with a menu
    /// on its label to switch layout. The deck keeps its place across refreshes; the backdrop follows it.
    private Control? QuickPlayShelf()
    {
        var picks = _app.Library.QuickPlayGames(_system);
        if (picks.Count == 0) return null;
        var style = DeckStyles.Parse(_app.Settings.DeckStyle);
        _deck.Style = style;
        _backdrop.Cinema = style == DeckStyle.cinema;
        var keep = _deck.Games.Count > 0 && _deck.Current < _deck.Games.Count ? _deck.Games[_deck.Current].Id : (Guid?)null;
        var select = keep is Guid id ? picks.ToList().FindIndex(g => g.Id == id) : -1;
        _backdrop.SetGames(picks);
        _deck.SetGames(picks, select >= 0 ? select : 0);
        var width = Math.Max(_root.Bounds.Width, 700);
        _deck.Height = _deck.HeightFor(width);
        (_deck.Parent as Panel)?.Children.Remove(_deck);
        var label = KTheme.Body(picks[0].LastPlayedAt == null ? "QUICK PLAY" : "JUMP BACK IN", 12.5, FontWeight.Heavy, 0.72);
        var chooser = UI.HStack(6, label, KTheme.Icon(Icons.ChevronUpDown, 10, KTheme.Tint(0.5)));
        chooser.Cursor = new Cursor(StandardCursorType.Hand);
        ToolTip.SetTip(chooser, "Layout");
        var menu = new ContextMenu();
        foreach (var option in Enum.GetValues<DeckStyle>())
        {
            var item = new MenuItem { Header = (option == style ? "✓  " : "     ") + option.Title() };
            item.Click += (_, _) =>
            {
                _app.Settings.DeckStyle = option.ToString();
                _app.Settings.Save();
                Refresh();
            };
            menu.Items.Add(item);
        }
        chooser.ContextMenu = menu;
        chooser.Tap(() => menu.Open(chooser));
        chooser.Margin = new Thickness(20, 0, 20, 6);
        return UI.VStack(4, chooser, _deck);
    }

    private Control Emulated(List<Game> games)
    {
        var library = _app.Library;
        // The games shown and how many consoles they come from (the iPhone's line under "All games").
        var subtitle = Strings.GamesAcrossConsoles(games.Count, games.Select(g => g.System).Distinct().Count());
        var collection = _collection is Guid chosenId ? library.Collections.FirstOrDefault(c => c.Id == chosenId) : null;
        var section = new StackPanel { Spacing = 14 };
        var sort = new ComboBox
        {
            ItemsSource = LibraryStore.Sorts.Select(s => "Sort: " + s.Label).ToList(), MinWidth = 170,
            SelectedIndex = Math.Max(0, Array.FindIndex(LibraryStore.Sorts, s => s.Value == _app.Settings.LibrarySort)),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0),
        };
        sort.SelectionChanged += (_, _) =>
        {
            if (sort.SelectedIndex < 0 || LibraryStore.Sorts[sort.SelectedIndex].Value == _app.Settings.LibrarySort) return;
            _app.Settings.LibrarySort = LibraryStore.Sorts[sort.SelectedIndex].Value;
            _app.Settings.Save();
            _app.ApplyPlaySettings();
            Refresh();
        };
        var heading = new Grid();
        heading.Children.Add(Header("Your games", subtitle));
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0) };
        // Genre, year and developer (from the libretro database or the player's own), each once any game has one.
        void Filter(string any, IReadOnlyList<string> found, string? chosen, Action<string?> choose)
        {
            if (found.Count == 0) return;
            var choices = found.Prepend(any).ToList();
            var box = new ComboBox { ItemsSource = choices, MinWidth = 120, MaxWidth = 180, SelectedIndex = chosen == null ? 0 : Math.Max(0, choices.IndexOf(chosen)) };
            box.SelectionChanged += (_, _) =>
            {
                var picked = box.SelectedIndex <= 0 ? null : choices[box.SelectedIndex];
                if (picked == chosen) return;
                choose(picked);
                Refresh();
            };
            tools.Children.Add(box);
        }
        Filter("Any genre", library.GenresInLibrary, _genre, value => _genre = value);
        Filter("Any year", library.YearsInLibrary, _year, value => _year = value);
        Filter("Any developer", library.DevelopersInLibrary, _developer, value => _developer = value);
        // Players (the iPhone's filter by number of players).
        var playerCounts = library.Shown.Select(g => g.Players).OfType<int>().Where(p => p > 0).Select(p => Math.Min(p, 4)).Distinct().OrderBy(p => p).ToList();
        Filter("Any number of players", playerCounts.Select(PlayersLabel).ToList(), _players is int wanted ? PlayersLabel(wanted) : null,
            value => _players = value == null ? null : playerCounts.First(p => PlayersLabel(p) == value));
        if (_genre != null || _year != null || _developer != null || _players != null)
        {
            var clear = new Button { Content = "Clear filters", VerticalAlignment = VerticalAlignment.Center };
            clear.Click += (_, _) => { _genre = _year = _developer = null; _players = null; Refresh(); };
            tools.Children.Add(clear);
        }
        sort.Margin = new Thickness(0);
        if (!_newly) tools.Children.Add(sort);
        heading.Children.Add(tools);
        _tools = tools;
        section.Children.Add(heading);

        var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(20, 26, 20, 34) };
        var shown = library.GamesIn((GameSystem?)null).ToList();
        var plain = _system == null && !_newly && !_favorites && collection == null;
        chips.Children.Add(Chip("All", plain, () => { Clear(); Refresh(); }, shown.Count));
        chips.Children.Add(Chip("Newly added", _newly, () => { Clear(); _newly = true; Refresh(); }, library.NewlyAdded.Count()));
        if (library.Shown.Any(g => g.IsFavorite)) chips.Children.Add(Chip("\u2605 Favorites", _favorites, () => { Clear(); _favorites = true; Refresh(); }, shown.Count(g => g.IsFavorite)));
        foreach (var list in library.Collections)
        {
            var chosen = list;
            var chip = Chip(list.Name, collection == list, () => { Clear(); _collection = chosen.Id; Refresh(); }, shown.Count(g => list.GameIds.Contains(g.Id)));
            if (!_app.Locked) chip.ContextMenu = CollectionMenu(list).With(m => m.Tag = chosen.Name);
            chips.Children.Add(chip);
        }
        // A new collection from the library (the iPhone's "New collection" chip).
        if (!_app.Locked) chips.Children.Add(Chip("+ New collection", false, () => _ = NewCollectionAsync()));
        var counts = shown.GroupBy(g => g.System).ToDictionary(g => g.Key, g => g.Count());
        foreach (var system in library.SystemsInLibrary)
        {
            var value = system;
            chips.Children.Add(Chip(system.Tag(), _system == system && !_newly && !_favorites && collection == null, () => { Clear(); _system = value; Refresh(); }, counts.GetValueOrDefault(system)));
        }
        // The strip has room for the chosen chip's glow inside the scroller, taken back by the margin, so it isn't clipped.
        section.Children.Add(new ScrollViewer { Content = new Grid { HorizontalAlignment = HorizontalAlignment.Left, Children = { ChipGlow(chips.Children.Count), chips } }, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, -26, 0, -34) });
        // The Wii page: the Mii Channel from the player's imported Wii system storage (Settings › System files › Wii).
        if (_system == GameSystem.wii && Emulation.WiiNand.MiiChannelInstalled)
            section.Children.Add(Chip("Open the Mii Channel", false, () => _ = _app.PlayAsync(Emulation.WiiNand.MiiChannelGame())).With(c => c.Margin = new Thickness(20, 0)));

        if (games.Count == 0)
            section.Children.Add(KTheme.Body(_query.Length > 0 ? $"No games match \"{_query}\"." : "No games for this system yet.", 14, opacity: 0.6)
                .With(t => t.Margin = new Thickness(20, 0)));

        // One system: its box scans' shape; all systems: 3:4 tiles, so box art of any shape fills most of the tile.
        // Sized for a PC screen: at least 200 pixels across (about 9 columns on a 1080p-wide window).
        // Landscape tiles (Settings): the same wide pictures as the controller grid, 340 to 460 pixels across.
        var wide = _app.Settings.LandscapeTiles;
        var mixed = _system == null || wide;
        var aspect = wide ? ArtKind.wide.AspectRatio() : mixed ? 3.0 / 4.0 : ArtKind.box.AspectRatio(_system);
        var minWidth = wide ? 340.0 : 200.0;
        var maxWidth = wide ? 460.0 : 280.0;
        var gap = wide ? 22.0 : 14.0;
        var available = Math.Max(_root.Bounds.Width - 40, 300);
        var columns = Math.Max(1, (int)((available + gap) / (minWidth + gap)));
        while (columns > 1 && (available - gap * (columns - 1)) / columns < minWidth) columns--;
        _columns = columns;
        var tileWidth = Math.Min(maxWidth, (available - gap * (columns - 1)) / columns);
        // Each tile carries its gap on its right, so the row runs one gap past the margin: else the last column wraps.
        var grid = new WrapPanel { Margin = new Thickness(20, 0, 20 - gap - 1, 0), ItemWidth = tileWidth + gap };
        foreach (var game in games)
        {
            var art = new Border
            {
                Width = tileWidth, Height = tileWidth / aspect,
                CornerRadius = new CornerRadius(10), ClipToBounds = true,
                Child = new GameArtwork(game, showsTitle: !mixed && !_app.Settings.HideGameNames, wide: wide),
                BorderBrush = mixed ? KTheme.Tint(0.12) : null,
                BorderThickness = new Thickness(mixed ? 0.5 : 0),
            };
            var tile = new StackPanel { Spacing = 6, Width = tileWidth, Margin = new Thickness(0, 0, gap, gap) };
            var style = TileStyles.Parse(_app.Settings.TileStyle);
            if (style != TileStyle.plain)
            {
                // A styled tile carries its own name and console under it.
                art.Child = new GameArtwork(game, showsTitle: false, wide: wide);
                art.BorderThickness = new Thickness(0);
                tile.Children.Add(TileStyles.Dress(style, art, game, KTheme.V, 10, _app.Settings.HideGameNames));
            }
            else tile.Children.Add(art);
            if (style == TileStyle.plain && mixed && !_app.Settings.HideGameNames)
            {
                var name = KTheme.Display(game.DisplayTitle, 12, FontWeight.SemiBold);
                name.TextWrapping = TextWrapping.Wrap;
                name.MaxLines = 2;
                name.Height = 34;
                var tag = KTheme.Body(game.System.Tag(), 11, FontWeight.SemiBold, 0.6);
                tag.TextWrapping = TextWrapping.NoWrap;
                var line = new DockPanel { Margin = new Thickness(2, 0) };
                DockPanel.SetDock(tag, Dock.Right);
                line.Children.Add(tag);
                line.Children.Add(name);
                tile.Children.Add(line);
            }
            var captured = game;
            tile.Tap(() => _app.OpenGame(captured));
            _tiles.Add((tile, art, game));
            if (!_app.Locked) tile.ContextMenu = ContextMenuFor(game);
            grid.Children.Add(tile);
        }
        section.Children.Add(TileStyles.Shelf(TileStyles.Parse(_app.Settings.TileStyle), grid));
        return section;
    }

    private void Clear()
    {
        _system = null;
        _newly = _favorites = false;
        _collection = null;
    }

    private ContextMenu ContextMenuFor(Game game)
    {
        var favorite = new MenuItem { Header = game.IsFavorite ? "Remove favorite" : "Favorite" };
        favorite.Click += (_, _) => _app.Library.ToggleFavorite(game);
        var remove = new MenuItem { Header = "Remove from library" };
        remove.Click += (_, _) => _app.Library.Remove(game);
        // Rename and Change system, as the iPhone's library menu has them.
        var rename = new MenuItem { Header = "Rename…" };
        rename.Click += (_, _) => _ = _app.RenameAsync(game);
        var change = new MenuItem { Header = "Change system…" };
        change.Click += (_, _) => _ = _app.ChangeConsoleAsync(game);
        return new ContextMenu { Items = { favorite, CollectionsItem(_app, game), rename, change, remove } };
    }

    private async System.Threading.Tasks.Task NewCollectionAsync()
    {
        if (await TextPrompt.AskAsync(_app.Window, "New collection", "A name for the new list") is string name && name.Trim().Length > 0
            && _app.Library.CreateCollection(name.Trim()) is { } list)
        {
            Clear();
            _collection = list.Id;
            Refresh();
        }
    }

    /// "Collections" in a game's menu: a tick for each list the game is in, and a new list (the iPhone's CollectionMenu).
    public static MenuItem CollectionsItem(AppModel app, Game game)
    {
        var item = new MenuItem { Header = "Collections" };
        foreach (var list in app.Library.Collections)
        {
            var chosen = list;
            var entry = new MenuItem { Header = list.Name, ToggleType = MenuItemToggleType.CheckBox, IsChecked = list.GameIds.Contains(game.Id) };
            entry.Click += (_, _) => app.Library.Toggle(game, chosen);
            item.Items.Add(entry);
        }
        if (app.Library.Collections.Count > 0) item.Items.Add(new Separator());
        var create = new MenuItem { Header = "New collection…" };
        create.Click += async (_, _) =>
        {
            if (await TextPrompt.AskAsync(app.Window, "New collection", $"A name for the new list (with {game.DisplayTitle} in it)") is string name)
                app.Library.CreateCollection(name, game);
        };
        item.Items.Add(create);
        return item;
    }

    private ContextMenu CollectionMenu(GameCollection list)
    {
        var rename = new MenuItem { Header = "Rename…" };
        rename.Click += async (_, _) =>
        {
            if (await TextPrompt.AskAsync(_app.Window, "Rename collection", "Name", list.Name) is string name) _app.Library.RenameCollection(list, name);
        };
        var delete = new MenuItem { Header = "Delete collection (the games stay)" };
        delete.Click += (_, _) => { if (_collection == list.Id) _collection = null; _app.Library.DeleteCollection(list); };
        return new ContextMenu { Items = { rename, delete } };
    }

    /// The theme's colours glowing softly behind the console tiles (the iPhone's dockGlow, dimmer: the owner found 0.7
    /// too bright): one layer for the row, faded to nothing before its edges.
    private static Control ChipGlow(int tiles)
    {
        const double peak = 0.42;
        static IBrush Across(params Color[] colors) => new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
            GradientStops = Stops(colors),
        };
        static GradientStops Stops(Color[] colors)
        {
            var stops = new GradientStops();
            for (var i = 0; i < colors.Length; i++) stops.Add(new GradientStop(colors[i], i / (colors.Length - 1.0)));
            return stops;
        }
        // The colours come round again every few tiles, so a long row has all of them on the screen at once.
        var sweep = new[] { KTheme.Violet, KTheme.U, KTheme.V, KTheme.U };
        var row = Enumerable.Range(0, Math.Max(3, tiles / 2 + 1)).Select(i => sweep[i % sweep.Length]).ToArray();
        var ends = new[] { Across(row[0].Opacity(0), row[0]), Across(row), Across(row[^1], row[^1].Opacity(0)) };
        var glow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("34,*,34"), Margin = new Thickness(0, 0, 0, 8), IsHitTestVisible = false,
            // A soft curve, strongest behind the tiles' middles.
            OpacityMask = KTheme.Vertical(new[] { 0, 0.06, 0.21, 0.51, 0.83, 1, 0.83, 0.51, 0.21, 0.06, 0 }
                .Select((strength, i) => (Colors.Black.Opacity(strength * peak), i / 10.0)).ToArray()),
        };
        for (var i = 0; i < 3; i++)
        {
            var part = new Border { Background = ends[i] };
            Grid.SetColumn(part, i);
            glow.Children.Add(part);
        }
        return glow;
    }

    /// A console as a small tile of darkened glass: its tag and how many games it holds (the iPhone's dockTile).
    private Control Chip(string title, bool selected, Action action, int count)
    {
        var name = KTheme.Display(title, 14, FontWeight.Bold).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.TextWrapping = TextWrapping.NoWrap; });
        var number = KTheme.Mono(count.ToString(), 11, FontWeight.Bold).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Opacity = selected ? 0.85 : 0.7; });
        var tile = new Border
        {
            Child = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { name, number } },
            Background = selected ? KTheme.Brand : KTheme.Vertical((Color.FromArgb(0x78, 0x14, 0x12, 0x1A), 0), (Color.FromArgb(0x96, 0x08, 0x07, 0x0C), 1)),
            BorderBrush = new SolidColorBrush(Colors.White.Opacity(selected ? 0.4 : 0.22)), BorderThickness = new Thickness(1),
            Height = 52, MinWidth = 72, Padding = new Thickness(14, 0), CornerRadius = new CornerRadius(15), VerticalAlignment = VerticalAlignment.Center,
        };
        if (selected) tile.BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 3, Blur = 18, Color = KTheme.U.Opacity(0.4) });
        _chips.Add((tile, action, selected));
        return tile.Tap(action);
    }

    private Control Chip(string title, bool selected, Action action)
    {
        var label = KTheme.Mono(title, 13, FontWeight.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center;
        var capsule = KTheme.Capsule(label, selected ? KTheme.Brand : KTheme.Tint(0.1), 34, 14);
        if (selected) capsule.Glowing(); else capsule.Glass();
        _chips.Add((capsule, action, selected));
        return capsule.Tap(action);
    }

    // MARK: Controller and keyboard
    // The Library home answers a pad as the console grid does: Jump back in, then the console chips, then the games.

    private enum Zone { bar, deck, tools, chips, grid }
    private readonly PadWalk _barWalk, _toolsWalk;
    private StackPanel? _tools;

    /// Leaves the top bar or the sort lists for another row.
    private void GoTo(Zone zone)
    {
        _barWalk.Clear();
        _toolsWalk.Clear();
        _zone = zone;
    }

    private static string ChipName(Border chip) => (chip.ContextMenu?.Tag as string) ?? "Collection";
    private Zone _zone = Zone.deck;
    private int _chipAt, _tileAt, _columns = 1;
    /// Set once a pad or key has moved the focus: until then the mouse's page shows no focus ring.
    private bool _padFocus;
    private readonly List<(Border chip, Action act, bool selected)> _chips = new();
    private readonly List<(Control tile, Border art, Game game)> _tiles = new();
    private Control? _lit;

    private void Handle(PadCommand command)
    {
        if (!_active) return;
        _padFocus = true;
        // B clears the search, then goes back to All (as on the iPhone).
        if (command == PadCommand.back)
        {
            if (_query.Length > 0) { _search.Text = ""; return; }
            if (_system != null || _newly || _favorites || _collection != null || _genre != null || _year != null || _developer != null || _players != null) { Clear(); _genre = _year = _developer = null; _players = null; Refresh(); }
            return;
        }
        if (_zone == Zone.deck && (_deck.Games.Count == 0 || _query.Length > 0)) _zone = _chips.Count > 0 ? Zone.chips : Zone.bar;
        switch (_zone)
        {
            case Zone.bar:
                if (_barWalk.Handle(command)) return;
                if (command == PadCommand.down) GoTo(_deck.Games.Count > 0 && _query.Length == 0 ? Zone.deck : _chips.Count > 0 ? Zone.tools : Zone.bar);
                if (_zone == Zone.tools) { _toolsWalk.Start(); return; }
                break;
            case Zone.tools:
                if (command is not (PadCommand.up or PadCommand.down) && _toolsWalk.Handle(command)) return;
                if (command == PadCommand.down) GoTo(Zone.chips);
                else if (command == PadCommand.up) { GoTo(_deck.Games.Count > 0 && _query.Length == 0 ? Zone.deck : Zone.bar); if (_zone == Zone.bar) { _barWalk.Start(); return; } }
                break;
            case Zone.deck:
                switch (command)
                {
                    case PadCommand.up: GoTo(Zone.bar); _barWalk.Start(); return;
                    case PadCommand.left: _deck.StepBy(-1); break;
                    case PadCommand.right: _deck.StepBy(1); break;
                    case PadCommand.down: GoTo(Zone.tools); _toolsWalk.Start(); return;
                    // A plays the front game, as its Play button does; Y (secondary) opens its page.
                    case PadCommand.confirm: _ = _app.PlayAsync(_deck.Games[_deck.Current]); break;
                    case PadCommand.secondary: _app.OpenGame(_deck.Games[_deck.Current]); break;
                    case PadCommand.favorite: _app.Library.ToggleFavorite(_deck.Games[_deck.Current]); break;
                }
                break;
            case Zone.chips:
                switch (command)
                {
                    case PadCommand.left: _chipAt = Math.Max(0, _chipAt - 1); break;
                    case PadCommand.right: _chipAt = Math.Min(_chips.Count - 1, _chipAt + 1); break;
                    case PadCommand.up: GoTo(Zone.tools); ShowFocus(); _toolsWalk.Start(); return;
                    case PadCommand.secondary:
                        if (_chipAt < _chips.Count && _chips[_chipAt].chip is { ContextMenu: { } chipMenu } chip) _ = PadList.MenuAsync(_app.Window, ChipName(chip), chipMenu);
                        return;
                    case PadCommand.down: if (_tiles.Count > 0) { _zone = Zone.grid; _tileAt = 0; } break;
                    case PadCommand.confirm: if (_chipAt < _chips.Count) _chips[_chipAt].act(); return;
                }
                break;
            case Zone.grid:
                switch (command)
                {
                    case PadCommand.left: _tileAt = Math.Max(0, _tileAt - 1); break;
                    case PadCommand.right: _tileAt = Math.Min(_tiles.Count - 1, _tileAt + 1); break;
                    case PadCommand.up:
                        if (_tileAt >= _columns) _tileAt -= _columns;
                        else _zone = _chips.Count > 0 ? Zone.chips : Zone.deck;
                        break;
                    case PadCommand.down: _tileAt = Math.Min(_tiles.Count - 1, _tileAt + _columns); break;
                    case PadCommand.confirm: if (_tileAt < _tiles.Count) _app.OpenGame(_tiles[_tileAt].game); return;
                    case PadCommand.secondary:
                        if (_tileAt < _tiles.Count && _tiles[_tileAt].tile.ContextMenu is { } tileMenu) _ = PadList.MenuAsync(_app.Window, _tiles[_tileAt].game.DisplayTitle, tileMenu);
                        return;
                    case PadCommand.favorite: if (_tileAt < _tiles.Count) _app.Library.ToggleFavorite(_tiles[_tileAt].game); return;
                }
                break;
        }
        // The shoulder buttons step through the console chips from anywhere.
        if (command is PadCommand.previousTab or PadCommand.nextTab && _chips.Count > 0)
        {
            var chosen = Math.Max(0, _chips.FindIndex(c => c.selected));
            var next = (chosen + (command == PadCommand.nextTab ? 1 : -1) + _chips.Count) % _chips.Count;
            _chipAt = next;
            _chips[next].act();
            return;
        }
        ShowFocus();
    }

    /// Rings what the pad is on (a chip or a game), and brings it into view; Jump back in shows its own front card.
    private void ShowFocus()
    {
        if (_lit is Border old) { old.BorderBrush = old.Tag as IBrush; old.BorderThickness = new Thickness(old.Tag is IBrush ? 1 : 0); old.Tag = null; }
        if (_lit != null) _lit.RenderTransform = null;
        _lit = null;
        if (!_padFocus) return;
        _chipAt = Math.Clamp(_chipAt, 0, Math.Max(0, _chips.Count - 1));
        _tileAt = Math.Clamp(_tileAt, 0, Math.Max(0, _tiles.Count - 1));
        Border? ring = null;
        Control? target = null;
        if (_zone == Zone.chips && _chips.Count > 0) { ring = _chips[_chipAt].chip; target = ring; }
        else if (_zone == Zone.grid && _tiles.Count > 0) { ring = _tiles[_tileAt].art; target = _tiles[_tileAt].tile; }
        else if (_zone == Zone.deck) target = _deck;
        if (ring != null)
        {
            ring.Tag = ring.BorderBrush;
            ring.BorderBrush = Brushes.White;
            ring.BorderThickness = new Thickness(2.5);
            _lit = ring;
        }
        if (target != null)
        {
            if (_zone == Zone.grid)
            {
                target.RenderTransformOrigin = RelativePoint.Center;
                target.RenderTransform = TransformOperations.Parse("scale(1.04)");
                _lit ??= target;
            }
            target.BringIntoView();
        }
    }
}
