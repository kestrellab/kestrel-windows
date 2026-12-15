using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Models;

namespace Kestrel.Views;

/// The controller layout: one full-screen grid where focus moves with the d-pad and everything is reachable from
/// buttons. A port of the iOS ConsoleGridView: tabs All, Recent, then one per system; it opens on Recent; A opens,
/// L/R change tabs, B goes back to the home tab, Y favorites.
public sealed class ConsoleGridView : IPage
{
    private abstract record Tab
    {
        public sealed record All : Tab;
        public sealed record Recent : Tab;
        public sealed record Newly : Tab;
        public sealed record System(GameSystem Value) : Tab;

        public string Title => this switch
        {
            All => "All",
            Recent => "Recent",
            Newly => "Newly added",
            System s => s.Value.Tag(),
            _ => "",
        };
    }

    private abstract record Item
    {
        public sealed record GameItem(Game Game) : Item;
        public sealed record Add : Item;
    }

    private readonly AppModel _app;
    private readonly Grid _root = new();
    // Room above and below inside the scroller (taken back by its margin), so the chosen tab's glow isn't clipped square.
    private readonly StackPanel _tabStrip = new() { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(20, 26, 20, 34) };
    private readonly ScrollViewer _tabScroll;
    private readonly ScrollViewer _scroll;
    private readonly Border _hintBar;
    private readonly TextBlock _focusTitle = KTheme.Display("", 17);
    private readonly TextBlock _focusSubtitle = KTheme.Mono("", 12);
    private readonly StackPanel _hints;
    private readonly TextBlock _brandName = KTheme.Display("kestrel lab", 22);
    /// "385 games across 12 consoles", under the name.
    private readonly TextBlock _summary = KTheme.Body("", 12, opacity: 0.6);
    /// One piece per connected controller, in player order; click to choose Player 1.
    private readonly ControllerSeatsBadge _controllerChip;
    private readonly List<FocusRing> _tiles = new();
    private List<Item> _items = new();
    private List<Tab> _tabs = new();
    private int _focus;
    private int _tabIndex;
    private bool _startedOnHomeTab;
    private int _columns = 4;
    private bool _shelf;
    private bool _landscape;
    private bool _active;
    /// The top bar with a controller: up from the first row reaches it.
    private readonly PadWalk _barWalk;
    private bool _inBar;
    /// Shown in TV mode, where there's no title bar.
    private readonly Border _closeButton;

    public Control View => _root;

    public ConsoleGridView(AppModel app)
    {
        _app = app;
        _root.RowDefinitions = new RowDefinitions("Auto,Auto,*");

        // MARK: Top bar
        _controllerChip = new ControllerSeatsBadge(app.Pad);
        var status = KTheme.GlassCard(new StatusCluster().Pad(12, 0, 12, 0), 18);
        status.Height = 36;
        status.Tap(() => _app.Window.TogglePanel());
        var right = UI.HStack(12, _controllerChip, status,
            UI.GlassIconButton(Icons.Search, () => _ = _app.SearchGamesAsync()).With(b => ToolTip.SetTip(b, "Search your games")),
            UI.GlassIconButton(Icons.List, () => _app.SetLayout(AppSettings.LayoutMode.touch)).With(b => ToolTip.SetTip(b, "Switch to library layout")),
            UI.GlassIconButton(Icons.Gear, () => _app.Window.ShowSettings()).With(b => ToolTip.SetTip(b, "Settings")),
            _closeButton = UI.GlassIconButton(Icons.Close, () => _ = _app.CloseAppAsync()).With(b => { b.IsVisible = false; ToolTip.SetTip(b, "Close Kestrel Lab"); }));
        _barWalk = new PadWalk(() => right);
        var topBar = new DockPanel { Margin = new Thickness(20, 8, 20, 0), LastChildFill = false };
        var brand = UI.HStack(12, MainWindow.MarkImage(30), UI.VStack(0, _brandName, _summary).With(s => s.VerticalAlignment = VerticalAlignment.Center));
        DockPanel.SetDock(brand, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        topBar.Children.Add(brand);
        topBar.Children.Add(right);
        _root.Children.Add(topBar);

        // MARK: Tab bar
        _tabScroll = new ScrollViewer
        {
            Content = _tabStrip,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Margin = new Thickness(0, -12, 0, -34),
        };
        Grid.SetRow(_tabScroll, 1);
        _root.Children.Add(_tabScroll);

        // MARK: Grid
        _scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            // Tiles fade out under the tabs instead of being cut by a hard edge.
            OpacityMask = KTheme.Linear(new RelativePoint(0, 0, RelativeUnit.Absolute), new RelativePoint(0, 26, RelativeUnit.Absolute),
                (Colors.Transparent, 0), (Colors.Black, 1)),
        };
        Grid.SetRow(_scroll, 2);
        _root.Children.Add(_scroll);

        // MARK: Hint bar, floating over the grid
        _focusSubtitle.Foreground = KTheme.Tint(0.65);
        _focusTitle.MaxLines = 1;
        _hints = UI.HStack(16);
        BuildHints();
        _hints.VerticalAlignment = VerticalAlignment.Center;
        var bar = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_hints, Dock.Right);
        bar.Children.Add(_hints);
        var title = UI.VStack(1, _focusTitle, _focusSubtitle);
        title.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(title);
        _hintBar = KTheme.GlassCard(bar, 24);
        _hintBar.Background = new SolidColorBrush(KTheme.Substrate.Opacity(0.82));
        _hintBar.Padding = new Thickness(18, 0);
        _hintBar.Height = 52;
        _hintBar.BoxShadow = KTheme.Shadow(Colors.Black.Opacity(0.4), 18, 8);
        _hintBar.Margin = new Thickness(16, 8, 16, 6);
        _hintBar.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetRow(_hintBar, 2);
        _root.Children.Add(_hintBar);

        _root.SizeChanged += (_, _) => Layout();
        _app.Pad.ConnectionChanged += UpdateChrome;
    }

    /// The hints, drawn as the buttons look on the controller in hand.
    private PadKind? _hintKind;

    private void BuildHints()
    {
        var kind = _app.Pad.Kind;
        if (_hintKind == kind) return;
        _hintKind = kind;
        _hints.Children.Clear();
        foreach (var (action, label) in new[] { (PadAction.confirm, "Open"), (PadAction.favorite, "Favorite"), (PadAction.secondary, "Options"), (PadAction.tabs, "Tabs"), (PadAction.menu, "Menu") })
            if (kind.Has(action)) _hints.Children.Add(Hint(PadGlyphs.Badge(kind, action), label));
    }

    private static Control Hint(Control key, string label)
    {
        var text = KTheme.Body(label, 12, FontWeight.SemiBold);
        text.VerticalAlignment = VerticalAlignment.Center;
        return UI.HStack(6, key, text);
    }

    // MARK: Data

    private IReadOnlyList<Game> RecentGames => _app.Library.RecentGames;

    private List<Tab> BuildTabs()
    {
        var tabs = new List<Tab> { new Tab.All() };
        if (RecentGames.Count > 0) tabs.Add(new Tab.Recent());
        if (_app.Library.Shown.Any()) tabs.Add(new Tab.Newly());
        tabs.AddRange(_app.Library.SystemsInLibrary.Select(system => (Tab)new Tab.System(system)));
        return tabs;
    }

    private Tab CurrentTab => _tabs[Math.Min(_tabIndex, _tabs.Count - 1)];

    /// Recent when there is one, otherwise All. The grid opens here and B returns here.
    private int HomeTabIndex => Math.Max(0, _tabs.FindIndex(tab => tab is Tab.Recent));

    /// The Add files tile at the end; not in kid mode.
    private IEnumerable<Item> AddItem => _app.Locked ? Array.Empty<Item>() : new Item[] { new Item.Add() };

    private List<Item> BuildItems() => CurrentTab switch
    {
        Tab.All => _app.Library.GamesIn(null).Select(game => (Item)new Item.GameItem(game)).Concat(AddItem).ToList(),
        Tab.Recent => RecentGames.Select(game => (Item)new Item.GameItem(game)).ToList(),
        Tab.Newly => _app.Library.NewlyAdded.Select(game => (Item)new Item.GameItem(game)).ToList(),
        Tab.System s => _app.Library.GamesIn(s.Value).Select(game => (Item)new Item.GameItem(game)).Concat(AddItem).ToList(),
        _ => new List<Item>(),
    };

    /// A system tab shows that console's box shape; mixed tabs show portrait art.
    private double TileAspect => _app.Settings.LandscapeTiles ? ArtKind.wide.AspectRatio()
        : CurrentTab is Tab.System s ? ArtKind.box.AspectRatio(s.Value) : ArtKind.portrait.AspectRatio();

    // MARK: Page

    public void Activate()
    {
        _active = true;
        _app.Pad.Push("grid", Handle);
        UpdateChrome();
    }

    public void Deactivate()
    {
        _active = false;
        LeaveBar();
        _app.Pad.Pop("grid");
    }

    public void Refresh()
    {
        if (_landscape != _app.Settings.LandscapeTiles) Dispatcher.UIThread.Post(Layout);
        _tabs = BuildTabs();
        var all = _app.Library.Shown.ToList();
        _summary.Text = Strings.GamesAcrossConsoles(all.Count, all.Select(g => g.System).Distinct().Count());
        if (!_startedOnHomeTab)
        {
            _startedOnHomeTab = true;
            _tabIndex = HomeTabIndex;
            _focus = 0;
        }
        _tabIndex = Math.Min(_tabIndex, _tabs.Count - 1);
        RebuildTabs();
        RebuildItems();
        UpdateChrome();
    }

    private void UpdateChrome()
    {
        var narrow = _root.Bounds.Width is > 0 and < 600;
        _brandName.IsVisible = !narrow;
        _summary.IsVisible = !narrow;
        _controllerChip.Narrow = narrow;
        _closeButton.IsVisible = _app.Settings.TvMode;
        _hints.IsVisible = _app.Pad.IsConnected;
        BuildHints();
        _hintBar.IsVisible = !(_app.Settings.HideGameNames && !_app.Pad.IsConnected);
        _focusTitle.IsVisible = _focusSubtitle.IsVisible = !_app.Settings.HideGameNames;
        UpdateFocusText();
    }

    private void RebuildTabs()
    {
        _tabStrip.Children.Clear();
        for (var i = 0; i < _tabs.Count; i++)
        {
            var index = i;
            var label = KTheme.Mono(_tabs[i].Title, 13, FontWeight.SemiBold);
            label.VerticalAlignment = VerticalAlignment.Center;
            var capsule = KTheme.Capsule(label, index == _tabIndex ? KTheme.Brand : KTheme.Tint(0.1), 36, 16);
            if (index == _tabIndex) capsule.Glowing(); else capsule.Glass();
            capsule.Tap(() =>
            {
                _tabIndex = index;
                _focus = 0;
                RebuildTabs();
                RebuildItems();
            });
            _tabStrip.Children.Add(capsule);
        }
        if (_tabStrip.Children.Count > _tabIndex)
        {
            var selected = _tabStrip.Children[_tabIndex];
            Dispatcher.UIThread.Post(() => UI.ScrollToCenter(_tabScroll, selected, horizontal: true), DispatcherPriority.Loaded);
        }
    }

    private void Layout()
    {
        var size = _root.Bounds.Size;
        // A short, wide window gets the single shelf; taller ones keep the multi-row grid.
        var shelf = size.Height < 480 && size.Width > size.Height;
        // A column per 240 pixels: about 8 across on a 1080p-wide window, so the covers read from the couch.
        // Landscape tiles: a column per 380 pixels (3 across a 1280-wide window, 4 at 1080p), between the two huge columns
        // they had and a portrait cover's size.
        // At most 5 across, so a full-screen window gets larger tiles with room around them rather than more of them.
        var columns = shelf ? 1 : _app.Settings.LandscapeTiles ? Math.Clamp((int)((size.Width - 40) / 380), 2, 5)
            : Math.Max(2, (int)((size.Width - 40) / 240));
        if (shelf != _shelf || columns != _columns || _landscape != _app.Settings.LandscapeTiles)
        {
            _landscape = _app.Settings.LandscapeTiles;
            _shelf = shelf;
            _columns = columns;
            RebuildItems();
        }
        UpdateChrome();
    }

    private void RebuildItems()
    {
        _items = BuildItems();
        _focus = Math.Clamp(_focus, 0, Math.Max(_items.Count - 1, 0));
        _tiles.Clear();
        var aspect = TileAspect;
        Panel panel;
        if (_shelf)
        {
            // One row of covers that scrolls sideways, sized to the space between the tabs and the info strip.
            var height = Math.Max(120, _scroll.Bounds.Height - 14 - 10 - 52 - 14);
            panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new Thickness(24, 14, 24, 10 + 66) };
            foreach (var item in _items) panel.Children.Add(new UI.HeightAspectBox { Aspect = aspect, TileHeight = height, Child = Tile(item) });
            _scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
            _scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        }
        else
        {
            // Top-aligned: the scroll viewer arranges its content at least as tall as itself, and a stretched
            // UniformGrid would spread a few rows over the whole window.
            var grid = new UniformGrid { Columns = _columns, Margin = new Thickness(_landscape ? 20 : 12, 10, _landscape ? 20 : 12, 10 + 66), VerticalAlignment = VerticalAlignment.Top };
            // The tile style (Settings › Display): a card, a glow, a case or a shelf, with names under the tiles.
            var style = TileStyles.Parse(_app.Settings.TileStyle);
            foreach (var item in _items)
            {
                Control cell = new UI.AspectBox { Aspect = aspect, Child = Tile(item) };
                cell = TileStyles.Dress(style, cell, item is Item.GameItem g ? g.Game : null, KTheme.V, hideNames: _app.Settings.HideGameNames);
                cell.Margin = new Thickness(_landscape ? 12 : 8);
                cell.VerticalAlignment = VerticalAlignment.Top;
                grid.Children.Add(cell);
            }
            // UniformGrid fills rows: an empty tab still gets its column widths.
            panel = grid;
            _scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        }
        _scroll.Content = _shelf ? panel : TileStyles.Shelf(TileStyles.Parse(_app.Settings.TileStyle), panel);
        _scroll.Offset = default;
        SetFocus(_focus, scroll: false);
    }

    private Control Tile(Item item)
    {
        var index = _tiles.Count;
        Control content = item switch
        {
            Item.GameItem g => new GameArtwork(g.Game, wide: _app.Settings.LandscapeTiles),
            _ => AddTile(),
        };
        var ring = new FocusRing(content, 12, rim: true);
        ring.Tap(() =>
        {
            if (_focus == index) Activate(_items[index]);
            else SetFocus(index);
        });
        if (item is Item.GameItem gameItem && !_app.Locked) ring.ContextMenu = GameContextMenu(gameItem.Game);
        ring.Invoke = () => Activate(_items[index]);
        _tiles.Add(ring);
        return ring;
    }

    private static Control AddTile()
    {
        var label = KTheme.Display("Add files", 15, FontWeight.SemiBold);
        label.Foreground = KTheme.Tint(0.85);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var plus = KTheme.Icon(Icons.Plus, 34, KTheme.Tint(0.85));
        var stack = UI.VStack(10, plus, label);
        stack.VerticalAlignment = VerticalAlignment.Center;
        stack.HorizontalAlignment = HorizontalAlignment.Center;
        return new Border { Background = KTheme.Tint(0.07), Child = stack };
    }

    /// A game's options (the iPhone's GridGameOptions): Open, Favorite, Collections, Game settings, Core, and Remove after
    /// asking.
    private ContextMenu GameContextMenu(Game game)
    {
        var favorite = new MenuItem { Header = game.IsFavorite ? "Remove favorite" : "Favorite" };
        favorite.Click += (_, _) => _app.Library.ToggleFavorite(game);
        var open = new MenuItem { Header = "Open" };
        open.Click += (_, _) => _app.OpenGame(game);
        var menu = new ContextMenu { Items = { open, favorite, HomeView.CollectionsItem(_app, game) } };
        if (GameSettingsView.Supports(game))
        {
            var settings = new MenuItem { Header = "Game settings" };
            settings.Click += (_, _) => _app.Window.ShowSheet(new GameSettingsView(_app, game));
            menu.Items.Add(settings);
            if (Emulation.CoreChoice.Supports(game.System)) menu.Items.Add(CoreItem(game));
        }
        if (Sync.SyncEngine.CanSend(game))
        {
            var send = new MenuItem { Header = _app.Settings.SyncSendGames.Contains(game.Id) ? "Stop sending to your phone" : "Send to your phone" };
            send.Click += (_, _) => _app.ToggleSend(game);
            menu.Items.Add(send);
        }
        var remove = new MenuItem { Header = "Remove from library" };
        remove.Click += async (_, _) =>
        {
            if (await TextPrompt.ConfirmAsync(_app.Window, $"Remove {game.DisplayTitle}?",
                    "It leaves your library. Its file and saves aren't deleted.", "Remove", "Keep"))
                _app.Library.Remove(game);
        };
        menu.Items.Add(remove);
        return menu;
    }

    /// The game's core (Game settings › Core): Settings' default or one of the console's cores.
    private MenuItem CoreItem(Game game)
    {
        var system = game.System;
        var own = GamePreferences.For(game.Id).Core;
        var options = Emulation.CoreChoice.Options(system);
        if (own != null && !options.Any(o => o.Core == own)) own = null;
        var item = new MenuItem { Header = "Core" };
        void Add(string? core, string title)
        {
            var entry = new MenuItem { Header = title, ToggleType = MenuItemToggleType.CheckBox, IsChecked = own == core };
            entry.Click += (_, _) =>
            {
                var preferences = GamePreferences.For(game.Id);
                preferences.Core = core;
                preferences.Save(game.Id);
                var actual = Emulation.CoreChoice.For(game, preferences);
                _app.Window.ShowToast(core != null && actual != null && actual != core
                    ? $"{Emulation.CoreChoice.Name(core, system)} can't open this game, so it will start on {Emulation.CoreChoice.Name(actual, system)}"
                    : "Save states from the other core won't load.");
            };
            item.Items.Add(entry);
        }
        Add(null, $"Use default ({Emulation.CoreChoice.DefaultTitle(system)})");
        foreach (var option in options) Add(option.Core, option.Name);
        return item;
    }

    private void SetFocus(int index, bool scroll = true)
    {
        if (_items.Count == 0) { _focus = 0; UpdateFocusText(); return; }
        _focus = Math.Clamp(index, 0, _items.Count - 1);
        for (var i = 0; i < _tiles.Count; i++) _tiles[i].Focused = i == _focus;
        UpdateFocusText();
        if (scroll && _focus < _tiles.Count) UI.ScrollToCenter(_scroll, _tiles[_focus], horizontal: _shelf);
    }

    private void UpdateFocusText()
    {
        var focused = _focus < _items.Count ? _items[_focus] : null;
        switch (focused)
        {
            case Item.GameItem g:
                _focusTitle.Text = g.Game.DisplayTitle;
                _focusSubtitle.Text = $"{g.Game.System.Name()} · {g.Game.SizeText}";
                break;
            default:
                _focusTitle.Text = "Add files";
                _focusSubtitle.Text = "Games, BIOS, saves and texture packs; or drop them on the window";
                break;
        }
    }

    // MARK: Input

    private void Activate(Item item)
    {
        switch (item)
        {
            case Item.GameItem g: _app.OpenGame(g.Game); break;
            default: _ = _app.AddGamesAsync(); break;
        }
    }

    private void Handle(PadCommand command)
    {
        if (!_active) return;
        var last = Math.Max(_items.Count - 1, 0);
        if (_inBar)
        {
            if (_barWalk.Handle(command)) return;
            if (command is PadCommand.down or PadCommand.back) LeaveBar();
            return;
        }
        switch (command)
        {
            case PadCommand.secondary:
                if (_focus < _items.Count && _items[_focus] is Item.GameItem chosen && !_app.Locked)
                    _ = PadList.MenuAsync(_app.Window, chosen.Game.DisplayTitle, GameContextMenu(chosen.Game));
                break;
            case PadCommand.left: SetFocus(Math.Max(_focus - 1, 0)); break;
            case PadCommand.right: SetFocus(Math.Min(_focus + 1, last)); break;
            case PadCommand.up:
                if (!_shelf && _focus - _columns >= 0) SetFocus(_focus - _columns);
                else { _inBar = true; if (_focus < _tiles.Count) _tiles[_focus].Focused = false; _barWalk.Start(); }
                break;
            case PadCommand.down: if (!_shelf) SetFocus(Math.Min(_focus + _columns, last)); break;
            case PadCommand.confirm: if (_focus < _items.Count) Activate(_items[_focus]); break;
            case PadCommand.favorite:
                if (_focus < _items.Count && _items[_focus] is Item.GameItem g) _app.Library.ToggleFavorite(g.Game);
                break;
            case PadCommand.previousTab: SwitchTab(-1); break;
            case PadCommand.nextTab: SwitchTab(1); break;
            case PadCommand.back:
                if (_tabIndex != HomeTabIndex)
                {
                    _tabIndex = HomeTabIndex;
                    _focus = 0;
                    RebuildTabs();
                    RebuildItems();
                }
                break;
        }
    }

    private void LeaveBar()
    {
        if (!_inBar) return;
        _inBar = false;
        _barWalk.Clear();
        SetFocus(_focus);
    }

    private void SwitchTab(int step)
    {
        var count = _tabs.Count;
        if (count == 0) return;
        _tabIndex = (_tabIndex + step + count) % count;
        _focus = 0;
        RebuildTabs();
        RebuildItems();
    }
}
