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
    private string? _genre;
    private string _query = "";
    private int _quickIndex;
    private bool _active;

    public Control View => _root;

    public HomeView(AppModel app)
    {
        _app = app;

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
        _app.Pad.Pop("home");
    }

    private void Handle(PadCommand command)
    {
        if (!_active) return;
        var picks = _app.Library.QuickPlayGames(_system);
        switch (command)
        {
            case PadCommand.left: if (_quickIndex > 0) { _quickIndex--; Refresh(); } break;
            case PadCommand.right: if (_quickIndex < picks.Count - 1) { _quickIndex++; Refresh(); } break;
            case PadCommand.confirm: if (_quickIndex < picks.Count) _app.OpenGame(picks[_quickIndex]); break;
        }
    }

    public void Refresh()
    {
        var collection = _collection is Guid id ? _app.Library.Collections.FirstOrDefault(c => c.Id == id) : null;
        if (collection == null) _collection = null;
        var games = (_newly ? _app.Library.NewlyAdded : collection != null ? _app.Library.GamesInCollection(collection) : _app.Library.GamesIn(_system))
            .Where(game => !_favorites || game.IsFavorite)
            .Where(game => _genre == null || string.Equals(game.Genre, _genre, StringComparison.CurrentCultureIgnoreCase))
            .Where(game => _query.Length == 0 || game.DisplayTitle.Contains(_query, StringComparison.CurrentCultureIgnoreCase)).ToList();
        var page = new StackPanel { Spacing = 26, Margin = new Thickness(0, 0, 0, 40) };
        page.Children.Add(KTheme.Display("Library", 34).With(t => t.Margin = new Thickness(20, 0, 20, -12)));
        if (_app.Library.Games.Count == 0)
        {
            page.Children.Add(EmptyLibrary());
        }
        else
        {
            if (_query.Length == 0 && QuickPlayShelf() is Control shelf) page.Children.Add(shelf);
            page.Children.Add(Emulated(games));
        }
        var offset = _scroll.Offset;
        _scroll.Content = page;
        _scroll.Offset = offset;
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
    private Control? QuickPlayShelf()
    {
        var picks = _app.Library.QuickPlayGames(_system);
        if (picks.Count == 0) return null;
        _quickIndex = Math.Clamp(_quickIndex, 0, picks.Count - 1);
        var aspect = ArtKind.wide.AspectRatio();
        var width = Math.Max(160, Math.Min(_root.Bounds.Width - 20 - 56, 174 * 1.7 * aspect));
        if (width <= 160 && _root.Bounds.Width <= 0) width = 560;
        var height = width / aspect;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(20, 14, 20, 14) };
        var cards = new List<Control>();
        for (var i = 0; i < picks.Count; i++)
        {
            var index = i;
            var game = picks[i];
            var current = i == _quickIndex;
            var art = new Border
            {
                Width = width, Height = height,
                CornerRadius = new CornerRadius(12),
                ClipToBounds = true,
                Child = new GameArtwork(game, showsTitle: false),
                BorderBrush = current ? KTheme.Brand : KTheme.Tint(0.16),
                BorderThickness = new Thickness(current ? 3 : 0.5),
                BoxShadow = current ? KTheme.Shadow(KTheme.U.Opacity(0.6), 18, 6) : default,
            };
            var play = KTheme.Icon(Icons.Play, 10, KTheme.Brand);
            play.Opacity = current ? 1 : 0;
            var name = KTheme.Display(game.DisplayTitle, 12);
            var tag = KTheme.Body(game.System.Tag(), 11, FontWeight.SemiBold, 0.6);
            tag.TextWrapping = TextWrapping.NoWrap;
            var caption = UI.HStack(5, play, name, tag);
            caption.Margin = new Thickness(2, 0);
            var card = UI.VStack(6, art, caption);
            card.Width = width;
            card.RenderTransform = TransformOperations.Parse(current ? "scale(1)" : "scale(0.88)");
            card.Opacity = current ? 1 : 0.55;
            card.Tap(() =>
            {
                if (_quickIndex == index) _app.OpenGame(game);
                else { _quickIndex = index; Refresh(); }
            });
            row.Children.Add(card);
            cards.Add(card);
        }
        var scroll = new ScrollViewer
        {
            Content = row,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        var front = cards[_quickIndex];
        Dispatcher.UIThread.Post(() =>
        {
            var origin = front.TranslatePoint(new Point(0, 0), row);
            if (origin != null) UI.ScrollTo(scroll, new Vector(origin.Value.X - 20, 0), TimeSpan.FromSeconds(0.3));
        }, DispatcherPriority.Loaded);
        var header = Header(picks[0].LastPlayedAt == null ? "Quick play" : "Jump back in", null);
        header.Margin = new Thickness(20, 0, 20, -14);
        return UI.VStack(10, header, scroll);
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
        // Genre (from the libretro database or the player's own), once any game has one.
        var genres = library.GenresInLibrary;
        if (genres.Count > 0)
        {
            var genreChoices = genres.Prepend("Any genre").ToList();
            var genre = new ComboBox { ItemsSource = genreChoices, MinWidth = 150, SelectedIndex = _genre == null ? 0 : Math.Max(0, genreChoices.IndexOf(_genre)) };
            genre.SelectionChanged += (_, _) =>
            {
                var picked = genre.SelectedIndex <= 0 ? null : genreChoices[genre.SelectedIndex];
                if (picked == _genre) return;
                _genre = picked;
                Refresh();
            };
            tools.Children.Add(genre);
        }
        sort.Margin = new Thickness(0);
        if (!_newly) tools.Children.Add(sort);
        heading.Children.Add(tools);
        section.Children.Add(heading);

        var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(20, 26, 20, 34) };
        var plain = _system == null && !_newly && !_favorites && collection == null;
        chips.Children.Add(Chip("All", plain, () => { Clear(); Refresh(); }));
        chips.Children.Add(Chip("Newly added", _newly, () => { Clear(); _newly = true; Refresh(); }));
        if (library.Games.Any(g => g.IsFavorite)) chips.Children.Add(Chip("\u2605 Favorites", _favorites, () => { Clear(); _favorites = true; Refresh(); }));
        foreach (var list in library.Collections)
        {
            var chosen = list;
            var chip = Chip(list.Name, collection == list, () => { Clear(); _collection = chosen.Id; Refresh(); });
            chip.ContextMenu = CollectionMenu(list);
            chips.Children.Add(chip);
        }
        foreach (var system in library.SystemsInLibrary)
        {
            var value = system;
            chips.Children.Add(Chip(system.Tag(), _system == system && !_newly && !_favorites && collection == null, () => { Clear(); _system = value; Refresh(); }));
        }
        // The strip has room for the chosen chip's glow inside the scroller, taken back by the margin, so it isn't clipped.
        section.Children.Add(new ScrollViewer { Content = chips, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, -26, 0, -34) });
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
        var tileWidth = Math.Min(maxWidth, (available - gap * (columns - 1)) / columns);
        var grid = new WrapPanel { Margin = new Thickness(20, 0), ItemWidth = tileWidth + gap };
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
                tile.Children.Add(TileStyles.Dress(style, art, game, KTheme.V, 10));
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
            tile.ContextMenu = ContextMenuFor(game);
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
        _quickIndex = 0;
    }

    private ContextMenu ContextMenuFor(Game game)
    {
        var favorite = new MenuItem { Header = game.IsFavorite ? "Remove favorite" : "Favorite" };
        favorite.Click += (_, _) => _app.Library.ToggleFavorite(game);
        var remove = new MenuItem { Header = "Remove from library" };
        remove.Click += (_, _) => _app.Library.Remove(game);
        return new ContextMenu { Items = { favorite, CollectionsItem(_app, game), remove } };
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

    private static Control Chip(string title, bool selected, Action action)
    {
        var label = KTheme.Mono(title, 13, FontWeight.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center;
        var capsule = KTheme.Capsule(label, selected ? KTheme.Brand : KTheme.Tint(0.1), 34, 14);
        if (selected) capsule.Glowing(); else capsule.Glass();
        return capsule.Tap(action);
    }
}
