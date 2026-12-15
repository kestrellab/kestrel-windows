using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Views;

/// A game played by a whole emulator (Switch through Ryujinx in-process; Xbox 360, PS3 and Switch 2 through their own
/// window, taken inside this one), full screen like PlayerWindow, with the same loading screen and Kestrel Lab's pause
/// card: Escape, Guide, holding Plus (Switch) or Start + Back held (the others). The emulator draws into a native child
/// window, which Avalonia can't draw over, so while the card or a message is up the child is hidden and a picture of
/// the last frame stands in for it. Errors (missing keys or firmware, the emulator stopping) show here with a way back
/// to the library; nothing of the emulator's own is ever left on screen.
public sealed class HostedPlayerWindow : Window
{
    private enum Item { resume, restart, exit, confirmRestart, cancelRestart, back, ok, settings, screenshot, manual }

    // Game settings: this emulator's options for this game (EmulatorOptions). Row 0 resets them; the last row, once
    // something that needs it changed, restarts the game with them.
    private bool _settings, _needsRestart;
    private int _settingIndex;
    private Vector _settingScroll;

    private readonly AppModel _app;
    private readonly Func<IHostedGame> _make;
    private IHostedGame _game;
    private readonly NativeGameView _view = new() { IsVisible = false };
    private readonly Image _backdrop = new() { Stretch = Stretch.Uniform, IsVisible = false };
    private readonly Grid _root = new();
    private GameLoadingView? _loading;
    private readonly Grid _layer = new() { IsVisible = false };
    private readonly Border _toast;
    private readonly TextBlock _toastText;
    private DispatcherTimer? _toastTimer;
    private readonly Dictionary<Item, Border> _items = new();
    private List<Item> _order = new();
    private Item _selected;
    private bool _started, _paused, _closing, _stopped, _busy, _confirmRestart;
    /// The message on the card, if any (fatal: the only way on is back to the library).
    private (string text, bool fatal)? _message;
    /// The game's manual while it's open from the card (it takes the card's place and the controller).
    private ManualReaderView? _manualReader;
    private TaskCompletionSource<string?>? _textEntry;
    private TextBox? _textBox;
    /// A controller's way around the text card (its box, OK and Cancel).
    private PadWalk? _textWalk;
    private (string header, string sub)? _textPrompt;
    private Dictionary<Key, int>? _keys;

    public Game Game => _game.Game;

    public HostedPlayerWindow(AppModel app, Func<IHostedGame> make)
    {
        _app = app;
        _make = make;
        _game = make();
        Title = $"{Game.DisplayTitle} - Kestrel Lab";
        Icon = app.Window.Icon;
        Background = Brushes.Black;
        WindowState = TestScripts.Script == null ? WindowState.FullScreen : WindowState.Normal;
        if (TestScripts.Script != null) { Width = 1280; Height = 800; }

        _toastText = KTheme.Body("", 14, FontWeight.SemiBold);
        _toast = new Border
        {
            Child = _toastText, Padding = new Thickness(18, 10), CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(KTheme.Substrate.Opacity(0.92)), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 24, 0, 0), Opacity = 0, IsHitTestVisible = false,
            Transitions = new Transitions { new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromSeconds(0.2) } },
        };
        _root.Children.Add(_backdrop);
        _root.Children.Add(_view);
        _root.Children.Add(_loading = new GameLoadingView(Game, immediate: true));
        _root.Children.Add(new TvScale(_layer));
        _root.Children.Add(new TvScale(_toast));
        Content = _root;

        _view.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty && _started && !_closing) { var (w, h) = _view.PixelSize; _game.Resize(w, h); }
        };
        AddHandler(KeyDownEvent, OnKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnKeyUp, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Deactivated += (_, _) => _app.Pad.ClearKeyboard();
        // On top of the controller handlers whenever it's in front (the library may push one while the game starts).
        Activated += (_, _) => { if (!_closing) _app.Pad.Push("player", HandlePad, capturesMenu: true); };
        _app.Pad.OnGuide = () => { if (_paused) Resume(); else _ = PauseAsync(); };
        _app.Pad.ActiveSystem = Game.System;
        _app.Pad.Push("player", HandlePad, capturesMenu: true);
        if (_app.Settings.KeepAwake) KeepAwake.Set(true);
        Cursor = new Cursor(StandardCursorType.None);
        PointerMoved += (_, e) =>
        {
            // The arrow stays for a game the mouse can touch, so a player can see where they'll tap.
            Cursor = _paused || _game is SwitchGame ? Cursor.Default : new Cursor(StandardCursorType.None);
            if (_touching) Touch(e, true);
        };
        // The mouse as the touch screen (games with one): held left button touches, in the game picture only.
        PointerPressed += (_, e) =>
        {
            if (_game is not SwitchGame || _paused || !_started || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            _touching = true;
            Touch(e, true);
        };
        PointerReleased += (_, e) => { if (_touching) { _touching = false; Touch(e, false); } };
        Opened += async (_, _) => await StartGameAsync();
        if (TestScripts.Script is string script) Opened += (_, _) => TestScripts.Run(this, script, OnKeyDown, OnKeyUp);
        Closing += OnClosing;
    }

    private bool _touching;

    /// Sends the pointer, in the game view's physical pixels, to a game that takes touches.
    private void Touch(PointerEventArgs e, bool down)
    {
        if (_game is not SwitchGame game) return;
        var point = e.GetPosition(_view);
        var scale = RenderScaling;
        game.Touch(down && !_paused, (int)Math.Round(point.X * scale), (int)Math.Round(point.Y * scale));
    }

    // MARK: Game

    private void Wire(IHostedGame game)
    {
        game.Volume = () => (float)_app.Settings.GameLevel;
        game.FirstFrame += () => Dispatcher.UIThread.Post(() =>
        {
            if (_closing || game != _game) return;
            _loading?.Finish();
            if (!_paused) _view.IsVisible = true;
            // The emulator's window showed by itself before it was taken in, and took the keyboard with it: Escape (the
            // pause card) and F12 come back to this window, which has them.
            Activate();
            Focus();
        });
        game.MenuRequested += () => Dispatcher.UIThread.Post(() => { if (!_paused && game == _game) _ = PauseAsync(); });
        game.Message += (text, fatal) => Dispatcher.UIThread.Post(() => { if (game == _game && !_closing && !_busy) _ = ShowMessageAsync(text, fatal); });
        game.Ended += why => Dispatcher.UIThread.Post(() =>
        {
            if (_closing || game != _game) return;
            _stopped = true;
            if (why == null) Close();
            else _ = ShowMessageAsync(why, true);
        });
        game.AskText = AskText;
    }

    private async Task StartGameAsync()
    {
        Wire(_game);
        // The native window exists once this window is open; wait a moment if Avalonia is still making it.
        for (var i = 0; i < 50 && _view.Handle == IntPtr.Zero; i++) await Task.Delay(20);
        if (_view.Handle == IntPtr.Zero) { await ShowMessageAsync("Kestrel Lab couldn't make the game's window.", true); return; }
        var (width, height) = _view.PixelSize;
        try
        {
            await _game.StartAsync(_view.Handle, width, height);
            _started = true;
            _app.Pad.GameHasInput = true;
        }
        catch (Exception error)
        {
            _stopped = true;
            await ShowMessageAsync(error.Message, true);
        }
    }

    // MARK: Pause card

    private async Task PauseAsync()
    {
        if (_paused || _closing || !_started) return;
        _paused = true;
        _app.Pad.GameHasInput = false;
        _app.Pad.ClearKeyboard();
        _confirmRestart = false;
        _settings = false;
        await ShowPictureAsync();
        _game.Pause();
        _selected = Item.resume;
        Cursor = Cursor.Default;
        BuildCard();
    }

    /// Hides the emulator's window behind a picture of its last frame (or the game's blurred artwork).
    private async Task ShowPictureAsync()
    {
        if (_view.IsVisible && !_stopped)
        {
            try
            {
                var (width, height, rgba) = await _game.CaptureAsync();
                _backdrop.Source = rgba != null ? ToBitmap(width, height, rgba) : null;
            }
            catch (Exception error) { Log.Write("game picture: " + error.Message); }
        }
        _view.IsVisible = false;
        _backdrop.IsVisible = _backdrop.Source != null;
        if (_backdrop.Source == null && _loading == null) _root.Children.Insert(0, new GameLoadingView(Game, "Paused", immediate: true) { Tag = "backdrop" });
    }

    private static unsafe WriteableBitmap ToBitmap(int width, int height, byte[] rgba)
    {
        var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
        using var buffer = bitmap.Lock();
        fixed (byte* source = rgba)
            for (var y = 0; y < height; y++)
                Buffer.MemoryCopy(source + y * width * 4, (byte*)buffer.Address + y * buffer.RowBytes, buffer.RowBytes, width * 4);
        return bitmap;
    }

    /// Not time spent playing: the pause menu, or a game that hasn't started.
    public bool NotPlaying => _paused || !_started;

    private void Resume()
    {
        if (_closing || _stopped || _message is { fatal: true } || _textEntry != null) return;
        _paused = false;
        _message = null;
        _layer.IsVisible = false;
        _backdrop.IsVisible = false;
        _root.Children.RemoveAll(_root.Children.Where(c => c.Tag as string == "backdrop").ToList());
        if (_loading == null || _started) _view.IsVisible = _started;
        _app.Pad.ResetKeys();
        _app.Pad.GameHasInput = true;
        Cursor = new Cursor(StandardCursorType.None);
        _game.Resume();
    }

    private async Task ShowMessageAsync(string text, bool fatal)
    {
        Log.Write($"{_game.EmulatorName} message{(fatal ? " (fatal)" : "")}: {text}");
        if (!_paused)
        {
            _paused = true;
            _app.Pad.GameHasInput = false;
            if (_started && !_stopped) { await ShowPictureAsync(); _game.Pause(); }
            else _view.IsVisible = false;
        }
        _loading?.Finish();
        _message = (text, fatal);
        _selected = fatal ? Item.back : Item.ok;
        Cursor = Cursor.Default;
        BuildCard();
        if (TestScripts.Script != null) Log.Write("card: " + text);
    }

    /// The software keyboard (a game asks for a name): a text box on the card. Blocks the asking thread.
    private string? AskText(string header, string sub, string initial)
    {
        var done = Dispatcher.UIThread.InvokeAsync(async () =>
        {
            if (_closing) return (string?)null;
            if (!_paused)
            {
                _paused = true;
                _app.Pad.GameHasInput = false;
                await ShowPictureAsync();
            }
            _textEntry = new TaskCompletionSource<string?>();
            _textPrompt = (string.IsNullOrWhiteSpace(header) ? "Type here" : header, sub);
            _textBox = new TextBox { Text = initial, Watermark = sub };
            Cursor = Cursor.Default;
            BuildCard();
            Dispatcher.UIThread.Post(() => _textBox?.Focus(), DispatcherPriority.Loaded);
            var text = await _textEntry.Task;
            _textEntry = null;
            _textBox = null;
            _textPrompt = null;
            _paused = true;
            Resume();
            return text;
        });
        return done.GetAwaiter().GetResult();
    }

    private void FinishText(bool ok)
    {
        _textWalk?.Clear();
        _textEntry?.TrySetResult(ok ? _textBox?.Text ?? "" : null);
    }

    private void BuildCard()
    {
        _items.Clear();
        _order = new List<Item>();
        if (_manualReader != null)
        {
            _layer.Children.Clear();
            _layer.Children.Add(new Border { Background = KTheme.Black(0.7) });
            _layer.Children.Add(_manualReader.View);
            _layer.IsVisible = true;
            return;
        }
        var game = Game;
        var header = new DockPanel();
        var status = new StatusCluster();
        DockPanel.SetDock(status, Dock.Right);
        header.Children.Add(status);
        var heading = _message is { fatal: true } ? "Can't play" : _message != null ? "Message" : _textPrompt != null ? "Keyboard" : "Paused";
        header.Children.Add(UI.HStack(6, MainWindow.MarkImage(22), KTheme.Display(heading, 16, FontWeight.SemiBold).With(t => t.VerticalAlignment = VerticalAlignment.Center)));

        var system = KTheme.Mono(game.System.Name(), 12, FontWeight.Bold);
        system.Foreground = new SolidColorBrush(KTheme.V);
        var title = KTheme.Display(game.DisplayTitle, 20);
        title.TextWrapping = TextWrapping.Wrap;
        var cover = new Border { Width = 50, Height = 64, CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = new GameArtwork(game, showsTitle: false) };
        var identity = UI.HStack(12, cover, UI.VStack(3, system, title).With(s => s.VerticalAlignment = VerticalAlignment.Center));

        Control actions;
        if (_textPrompt is { } prompt && _textBox != null)
        {
            var ask = KTheme.Display(prompt.header, 17, FontWeight.SemiBold);
            ask.TextWrapping = TextWrapping.Wrap;
            var ok = new Button { Content = "OK", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
            ok.Click += (_, _) => FinishText(true);
            var cancel = new Button { Content = "Cancel", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
            cancel.Click += (_, _) => FinishText(false);
            var buttons = new UniformGrid { Columns = 2 };
            buttons.Children.Add(ok.Pad(0, 0, 3, 0));
            buttons.Children.Add(cancel.Pad(3, 0, 0, 0));
            actions = UI.VStack(8, ask, _textBox, buttons, KTheme.Body("Enter types it in · Esc cancels", 11.5, opacity: 0.5));
        }
        else if (_message is { } message)
        {
            var text = KTheme.Body(message.text, 14, FontWeight.SemiBold);
            text.TextWrapping = TextWrapping.Wrap;
            var row = new UniformGrid { Columns = message.fatal ? 1 : 2 };
            if (!message.fatal) row.Children.Add(Tile(Item.ok, "Continue", Icons.Play).Pad(0, 0, 3, 0));
            row.Children.Add(Tile(Item.back, message.fatal ? "Back to library" : "Exit game", Icons.Close, destructive: !message.fatal).Pad(message.fatal ? 0 : 3, 0, 0, 0));
            _order = message.fatal ? new List<Item> { Item.back } : new List<Item> { Item.ok, Item.back };
            actions = UI.VStack(12, text, row);
        }
        else if (_settings)
        {
            actions = SettingsList();
        }
        else if (_confirmRestart)
        {
            var row = new UniformGrid { Columns = 2 };
            row.Children.Add(Tile(Item.confirmRestart, "Restart", Icons.Restart, destructive: true).Pad(0, 0, 3, 0));
            row.Children.Add(Tile(Item.cancelRestart, "Cancel", Icons.Close).Pad(3, 0, 0, 0));
            _order = new List<Item> { Item.confirmRestart, Item.cancelRestart };
            actions = UI.VStack(10, KTheme.Display("Restart this game?", 17, FontWeight.SemiBold), row);
        }
        else
        {
            var resume = Row(Item.resume, "Resume", Icons.Play);
            var hasSettings = !_app.Locked && EmulatorOptions.Supports(Game.System);
            // The same game controls as every other console's pause card, less what the emulator can't do (save states).
            var tiles = new List<(Item item, string title, string glyph, bool destructive)>();
            if (hasSettings) tiles.Add((Item.settings, "Game settings", Icons.Sliders, false));
            tiles.Add((Item.screenshot, "Screenshot", Icons.Photo, false));
            if (Manuals.Find(Game) != null) tiles.Add((Item.manual, "Manual", Icons.Document, false));
            tiles.Add((Item.restart, "Restart", Icons.Restart, false));
            tiles.Add((Item.exit, "Exit game", Icons.Close, true));
            var top = new UniformGrid { Columns = tiles.Count };
            for (var i = 0; i < tiles.Count; i++)
                top.Children.Add(Tile(tiles[i].item, tiles[i].title, tiles[i].glyph, tiles[i].destructive).Pad(i == 0 ? 0 : 3, 0, i == tiles.Count - 1 ? 0 : 3, 0));
            _order = new List<Item> { Item.resume };
            _order.AddRange(tiles.Select(t => t.item));
            var note = Game.System == GameSystem.nintendoSwitch
                ? "Switch games save as they do on a Switch; Ryujinx has no save states. Hold Plus or press Guide or Esc for this card. F12 saves a screenshot."
                : $"{_game.EmulatorName} is paused. The game saves as on its console; {_game.EmulatorName} has no save states. Hold Start + Back or press Guide or Esc for this card. F12 saves a screenshot.";
            var hint = KTheme.Body(note, 11.5, opacity: 0.5);
            hint.TextWrapping = TextWrapping.Wrap;
            actions = UI.VStack(6, resume, KTheme.Body("Game controls", 13, FontWeight.SemiBold, 0.6), top, hint);
        }
        if (!_order.Contains(_selected) && _order.Count > 0) _selected = _order[0];

        var card = new Border
        {
            Child = UI.VStack(12, header, new Border { Height = 1, Background = KTheme.Tint(0.09) }, identity, actions),
            Padding = new Thickness(16), Width = 480, CornerRadius = new CornerRadius(24),
            Background = KTheme.Linear(new RelativePoint(0, 0, RelativeUnit.Relative), new RelativePoint(1, 1, RelativeUnit.Relative),
                (Blend(KTheme.Violet, 0.18), 0), (KTheme.Substrate, 0.5), (Blend(KTheme.U, 0.09), 1)),
            BorderBrush = KTheme.Tint(0.16), BorderThickness = new Thickness(1),
            BoxShadow = KTheme.SheetShadow,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        _layer.Children.Clear();
        _layer.Children.Add(new Border { Background = KTheme.Black(0.45) });
        _layer.Children.Add(card);
        _layer.IsVisible = true;
        UpdateSelection();
    }

    private static Color Blend(Color color, double opacity)
    {
        var g = KTheme.Graphite;
        byte Mix(byte c, byte b) => (byte)Math.Round(c * opacity + b * (1 - opacity));
        return Color.FromRgb(Mix(color.R, g.R), Mix(color.G, g.G), Mix(color.B, g.B));
    }

    private Border Row(Item item, string title, string glyph)
    {
        var label = UI.HStack(9, KTheme.Icon(glyph, 14), KTheme.Display(title, 15, FontWeight.SemiBold).With(t => t.VerticalAlignment = VerticalAlignment.Center));
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Center;
        var border = new Border { Child = label, MinHeight = 44, CornerRadius = new CornerRadius(11), Background = KTheme.PrimaryAction, Tag = "primary" }.Glowing();
        border.Tap(() => Run(item));
        _items[item] = border;
        return border;
    }

    private Border Tile(Item item, string title, string glyph, bool destructive = false)
    {
        var icon = KTheme.Icon(glyph, 16, new SolidColorBrush(destructive ? KTheme.Rose : KTheme.V));
        var text = KTheme.Body(title, 11.5, FontWeight.SemiBold).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.TextWrapping = TextWrapping.NoWrap; });
        var stack = UI.VStack(4, icon, text);
        stack.VerticalAlignment = VerticalAlignment.Center;
        var border = new Border { Child = stack, MinHeight = 54, CornerRadius = new CornerRadius(11), Padding = new Thickness(4, 6), Tag = destructive ? "destructive" : "plain" };
        border.Tap(() => Run(item));
        _items[item] = border;
        return border;
    }

    private void UpdateSelection()
    {
        foreach (var (item, view) in _items)
        {
            var focused = item == _selected;
            var kind = view.Tag as string;
            if (kind != "primary")
                view.Background = kind == "destructive" ? new SolidColorBrush(KTheme.Rose.Opacity(focused ? 0.22 : 0.12)) : KTheme.Tint(focused ? 0.12 : 0.045);
            view.BorderBrush = focused ? new SolidColorBrush(KTheme.V) : KTheme.Tint(kind == "primary" ? 0.22 : 0.075);
            view.BorderThickness = new Thickness(focused ? 2 : 1);
        }
    }

    private void HandlePad(PadCommand command)
    {
        if (!_paused || _textEntry != null) { if (_textEntry != null && command is PadCommand.back) FinishText(false); else if (_textEntry != null) (_textWalk ??= new PadWalk(() => _layer)).Handle(command); return; }
        if (_manualReader != null) { _manualReader.Handle(command); return; }
        if (_settings && _message == null) { HandleSettingsPad(command); return; }
        var at = Math.Max(0, _order.IndexOf(_selected));
        switch (command)
        {
            case PadCommand.up or PadCommand.left: if (at > 0) _selected = _order[at - 1]; break;
            case PadCommand.down or PadCommand.right: if (at < _order.Count - 1) _selected = _order[at + 1]; break;
            case PadCommand.confirm: Run(_selected); return;
            case PadCommand.back or PadCommand.menu:
                if (_confirmRestart) { _confirmRestart = false; BuildCard(); }
                else if (_message is { fatal: true }) Close();
                else Resume();
                return;
        }
        UpdateSelection();
    }

    private async void Run(Item item)
    {
        if (_busy) return;
        switch (item)
        {
            case Item.resume or Item.ok: Resume(); break;
            case Item.settings: _settings = true; _settingIndex = 0; _settingScroll = default; BuildCard(); break;
            case Item.restart: _confirmRestart = true; _selected = Item.cancelRestart; BuildCard(); break;
            case Item.cancelRestart: _confirmRestart = false; _selected = Item.restart; BuildCard(); break;
            case Item.confirmRestart: await RestartAsync(); break;
            case Item.exit or Item.back: Close(); break;
            case Item.screenshot: await ScreenshotAsync(); break;
            case Item.manual:
                if (Manuals.Find(Game) is not string manual) break;
                if (!Manuals.ReadsInApp(manual)) { Manuals.Open(Game); break; }
                _manualReader = new ManualReaderView(Game, manual, () => { _manualReader = null; _selected = Item.manual; BuildCard(); });
                BuildCard();
                break;
        }
    }

    // MARK: Game settings

    private IReadOnlyList<EmulatorOptions.Option> SettingOptions => EmulatorOptions.For(Game.System);

    /// Rows: Reset, each option, and Restart to apply once a change needs it.
    private int SettingRowCount => 1 + SettingOptions.Count + (_needsRestart ? 1 : 0);

    private Control SettingsList()
    {
        var prefs = GamePreferences.For(Game.Id);
        var options = SettingOptions;
        var rows = new List<Control>();
        Border? focusedRow = null;
        var category = "";
        _settingIndex = Math.Clamp(_settingIndex, 0, SettingRowCount - 1);
        for (var i = 0; i < SettingRowCount; i++)
        {
            var index = i;
            var focused = i == _settingIndex;
            Control content;
            if (i == 0 || i > options.Count)
            {
                var restart = i > options.Count;
                var changed = EmulatorOptions.Changed(prefs, Game.System);
                var text = restart ? "Restart the game with these settings"
                    : changed > 0 ? $"Reset to {_game.EmulatorName}'s defaults ({changed} changed)" : $"All at {_game.EmulatorName}'s defaults";
                content = UI.HStack(8, KTheme.Icon(Icons.Restart, 13, new SolidColorBrush(restart ? KTheme.V : KTheme.Rose)),
                    KTheme.Body(text, 13.5, FontWeight.SemiBold).With(t => t.VerticalAlignment = VerticalAlignment.Center));
            }
            else
            {
                var option = options[i - 1];
                if (option.Category != category)
                {
                    category = option.Category;
                    rows.Add(KTheme.Body(category, 12, FontWeight.SemiBold, 0.55).Pad(4, 8, 0, 0));
                }
                var changed = EmulatorOptions.Value(prefs, option) != option.Default;
                var value = KTheme.Body((focused ? "‹ " : "") + EmulatorOptions.Label(prefs, option) + (focused ? " ›" : ""), 13, FontWeight.SemiBold).With(t =>
                    t.Foreground = changed ? new SolidColorBrush(KTheme.V) : KTheme.Tint(0.7));
                DockPanel.SetDock(value, Dock.Right);
                var name = KTheme.Body(option.Title, 13.5).With(t => { t.TextTrimming = TextTrimming.CharacterEllipsis; t.Margin = new Thickness(0, 0, 10, 0); });
                var line = new DockPanel();
                line.Children.Add(value);
                line.Children.Add(name);
                content = line;
            }
            var border = new Border
            {
                Child = content, Padding = new Thickness(12, 8), CornerRadius = new CornerRadius(10),
                Background = KTheme.Tint(focused ? 0.12 : 0.045), BorderThickness = new Thickness(focused ? 2 : 1),
                BorderBrush = focused ? new SolidColorBrush(KTheme.V) : KTheme.Tint(0.075),
            };
            border.Tap(() => { _settingIndex = index; ActivateSetting(1); });
            rows.Add(border);
            if (focused) focusedRow = border;
        }
        var list = new ScrollViewer { MaxHeight = 360, Content = UI.VStack(5, rows.ToArray()) };
        var saved = _settingScroll;
        Dispatcher.UIThread.Post(() =>
        {
            list.Offset = saved;
            list.ScrollChanged += (_, _) => _settingScroll = list.Offset;
            focusedRow?.BringIntoView();
        }, DispatcherPriority.Loaded);
        var info = _settingIndex >= 1 && _settingIndex <= options.Count ? options[_settingIndex - 1].Info
            : $"{_game.EmulatorName}'s options for this game only. Left and right or a click change one; Back, Esc or B returns. "
              + "Language follows Kestrel Lab's Game language, and volume and controllers Kestrel Lab's own settings.";
        if (_settingIndex >= 1 && _settingIndex <= options.Count && !options[_settingIndex - 1].Live) info += " Takes effect when the game restarts.";
        var help = KTheme.Body(info, 11.5, opacity: 0.5);
        help.TextWrapping = TextWrapping.Wrap;
        help.MaxHeight = 60;
        var heading = KTheme.Display("Game settings", 17, FontWeight.SemiBold);
        return UI.VStack(8, heading, list, help);
    }

    private void HandleSettingsPad(PadCommand command)
    {
        switch (command)
        {
            case PadCommand.up: if (_settingIndex > 0) _settingIndex--; break;
            case PadCommand.down: if (_settingIndex < SettingRowCount - 1) _settingIndex++; break;
            case PadCommand.left: ChangeSetting(-1); return;
            case PadCommand.right: ChangeSetting(1); return;
            case PadCommand.confirm: ActivateSetting(1); return;
            case PadCommand.back or PadCommand.menu:
                _settings = false;
                _selected = Item.settings;
                break;
            default: return;
        }
        BuildCard();
    }

    private void ActivateSetting(int step)
    {
        var options = SettingOptions;
        if (_settingIndex == 0)
        {
            var prefs = GamePreferences.For(Game.Id);
            var before = options.Where(o => EmulatorOptions.Value(prefs, o) != o.Default).ToList();
            foreach (var option in options) prefs.OwnCoreOptions.Remove(option.Key);
            prefs.Save(Game.Id);
            foreach (var option in before) Applied(option, option.Default);
            BuildCard();
        }
        else if (_settingIndex > options.Count) _ = RestartAsync();
        else ChangeSetting(step);
    }

    private void ChangeSetting(int step)
    {
        var options = SettingOptions;
        if (_settingIndex < 1 || _settingIndex > options.Count) return;
        var option = options[_settingIndex - 1];
        var prefs = GamePreferences.For(Game.Id);
        var values = option.Values;
        var at = Array.FindIndex(values, v => v.Value == EmulatorOptions.Value(prefs, option));
        var next = values[((at < 0 ? 0 : at) + step + values.Length) % values.Length].Value;
        if (next == option.Default) prefs.OwnCoreOptions.Remove(option.Key);
        else prefs.OwnCoreOptions[option.Key] = next;
        prefs.Save(Game.Id);
        Applied(option, next);
        BuildCard();
    }

    /// Applies a changed option at once where the emulator can; otherwise the game needs a restart for it.
    private void Applied(EmulatorOptions.Option option, string value)
    {
        if (option.Live && option.Key == "ryujinx_docked" && _game is SwitchGame switchGame)
        {
            try { switchGame.SetDocked(value != "handheld"); }
            catch (Exception error) { Log.Write($"Switch docked: {error.Message}"); _needsRestart = true; }
        }
        else _needsRestart = true;
    }

    /// Ends the emulator and starts the game again in the same window.
    private async Task RestartAsync()
    {
        _busy = true;
        _layer.IsVisible = false;
        _confirmRestart = false;
        _settings = false;
        _needsRestart = false;
        _root.Children.Remove(_loading!);
        _loading = new GameLoadingView(Game, "Restarting", immediate: true);
        PutLoading();
        var old = _game;
        _started = false;
        var ending = Task.Run(old.Dispose);
        if (await Task.WhenAny(ending, Task.Delay(TimeSpan.FromSeconds(15))) != ending) { _busy = false; Close(); return; }
        _game = _make();
        _stopped = false;
        _paused = false;
        _message = null;
        _backdrop.IsVisible = false;
        _busy = false;
        Cursor = new Cursor(StandardCursorType.None);
        await StartGameAsync();
    }

    // MARK: Keyboard

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_textEntry != null)
        {
            if (e.Key == Key.Enter) { FinishText(true); e.Handled = true; }
            else if (e.Key == Key.Escape) { FinishText(false); e.Handled = true; }
            return;
        }
        e.Handled = true;
        if (_paused)
        {
            // The card takes the keyboard itself (not through the controller handler stack, which a page of the hidden
            // library can sit on top of when a game starts with the app).
            if (e.Key == Key.Escape && _message == null && !_confirmRestart && !_settings && _manualReader == null) { Resume(); return; }
            PadCommand? command = e.Key switch
            {
                Key.Up => PadCommand.up, Key.Down => PadCommand.down, Key.Left => PadCommand.left, Key.Right => PadCommand.right,
                Key.Enter or Key.Space => PadCommand.confirm, Key.Escape or Key.Back => PadCommand.back, _ => null,
            };
            if (command is PadCommand pressed) HandlePad(pressed);
            return;
        }
        if (e.Key == Key.Escape) { _ = PauseAsync(); return; }
        if (e.Key == Key.F12) { _ = ScreenshotAsync(); return; }
        if (Game.System != GameSystem.nintendoSwitch) return;
        _keys ??= _app.Controls.Keys(Game.System);
        if (_keys.TryGetValue(e.Key, out var id)) _app.Pad.SetKeyboardButton(id, true);
    }

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        _app.Pad.KeyUp(e.Key);
        if (_keys != null && _keys.TryGetValue(e.Key, out var id)) _app.Pad.SetKeyboardButton(id, false);
    }

    /// F12: the game's picture as PNG in Pictures\Kestrel Lab, as for every other game.
    private async Task ScreenshotAsync()
    {
        try
        {
            var folder = AppPaths.Ensure(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Kestrel Lab"));
            var name = string.Concat(Game.DisplayTitle.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            var file = Path.Combine(folder, $"{name} {DateTime.Now:yyyy-MM-dd HH.mm.ss}.png");
            if (_paused)
            {
                // Paused, the emulator's process is suspended and its window can't draw: the picture taken as it
                // paused (the card's backdrop) is the game's last frame.
                if (_backdrop.Source is not Bitmap shown) { ShowToast("A game picture isn't available"); return; }
                shown.Save(file);
            }
            else
            {
                var (width, height, rgba) = await _game.CaptureAsync();
                if (rgba == null) { ShowToast("A game picture isn't available yet"); return; }
                using var bitmap = ToBitmap(width, height, rgba);
                bitmap.Save(file);
            }
            ShowToast("Screenshot saved to Pictures\\Kestrel Lab");
        }
        catch (Exception error) { ShowToast("Couldn't save the screenshot"); Log.Write("screenshot: " + error.Message); }
    }

    /// Toasts show only while the card is up or before the game draws (the game's window covers this one otherwise).
    internal void ShowToast(string message)
    {
        if (TestScripts.Script != null) Log.Write("toast: " + message);
        _toastText.Text = message;
        _toast.Opacity = 1;
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
        _toastTimer.Tick += (_, _) => { _toast.Opacity = 0; _toastTimer?.Stop(); };
        _toastTimer.Start();
    }

    /// The loading screen under the game's layer when it's there (it isn't if the game never got a window), else on top.
    private void PutLoading()
    {
        var under = _root.Children.IndexOf(_layer);
        if (under >= 0) _root.Children.Insert(under, _loading!);
        else _root.Children.Add(_loading!);
    }

    // MARK: Closing

    /// The emulator ends first (its window must outlive it), behind the loading screen; then the window closes.
    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closing) { if (!_stopped) e.Cancel = true; return; }
        _closing = true;
        e.Cancel = true;
        _textEntry?.TrySetResult(null);
        _app.Pad.GameHasInput = false;
        _app.Pad.ActiveSystem = null;
        _app.Pad.OnGuide = null;
        _app.Pad.Pop("player");
        _app.Pad.ClearKeyboard();
        _app.Pad.ResetKeys();
        KeepAwake.Set(false);
        _layer.IsVisible = false;
        _view.IsVisible = false;
        if (_loading != null) _root.Children.Remove(_loading);
        _loading = new GameLoadingView(Game, "Closing", immediate: true);
        PutLoading();
        var game = _game;
        var ending = Task.Run(() =>
        {
            try { game.Dispose(); }
            catch (Exception error) { Log.Write("closing a game: " + error); }
        });
        // Never a stuck window: an emulator that doesn't end within 15 s is left behind (external ones are killed by then).
        if (await Task.WhenAny(ending, Task.Delay(TimeSpan.FromSeconds(15))) != ending)
            Log.Write($"{game.EmulatorName} didn't finish closing within 15 s; returning to the library anyway");
        _stopped = true;
        Close();
    }
}
