using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Kestrel.Design;
using Kestrel.Models;

namespace Kestrel.Views;

/// A screen that takes controller input while it is in front.
public interface IPage
{
    Control View { get; }
    void Activate();
    void Deactivate();
    void Refresh();
}

/// The library window: the aurora, the home screen (controller grid or touch layout), and sheets over it.
public sealed class MainWindow : Window
{
    public AppModel Model { get; }
    public AuroraBackground Aurora { get; } = new();
    private readonly ContentControl _page = new();
    private readonly Grid _sheetLayer = new() { IsVisible = false };
    private readonly Grid _panelLayer = new() { IsVisible = false };
    private readonly Border _toast;
    private readonly TextBlock _toastText;
    private DispatcherTimer? _toastTimer;
    private IPage? _home;
    private ConsoleGridView? _grid;
    private HomeView? _touch;
    private IPage? _sheet;
    public bool HasSheet => _sheet != null || _panel != null;
    private QuickPanel? _panel;

    public static Bitmap Mark { get; } = new(AssetLoader.Open(new Uri("avares://KestrelLab/Assets/KestrelMark.png")));

    public MainWindow()
    {
        Title = "Kestrel Lab " + AppVersion.Display;
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://KestrelLab/Assets/kestrel.ico")));
        Width = 1280;
        Height = 800;
        MinWidth = 640;
        MinHeight = 420;
        Background = new SolidColorBrush(KTheme.Graphite);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Model = new AppModel(this);
        KTheme.Palette = Enum.TryParse<ThemePalette>(Model.Settings.ColorTheme, out var palette) ? palette : ThemePalette.neon;
        Background = new SolidColorBrush(KTheme.Graphite);
        Icon = AppIcon();
        ApplyAccent();

        _toastText = KTheme.Body("", 14, FontWeight.SemiBold);
        _toast = new Border
        {
            Child = _toastText,
            Padding = new Thickness(18, 10),
            CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(KTheme.Substrate.Opacity(0.94)),
            BorderBrush = KTheme.Tint(0.16),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 24, 0, 0),
            Opacity = 0,
            IsHitTestVisible = false,
            Transitions = new Transitions { new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromSeconds(0.2) } },
        };

        var root = new Grid();
        root.Children.Add(Aurora);
        // Everything but the background is drawn larger in TV mode.
        root.Children.Add(new TvScale(new Grid { Children = { _page, _sheetLayer, _panelLayer, _toast } }));
        Content = root;

        // Files and folders dropped anywhere on the window are read the way the Add files page reads them.
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (e.Handled) return;
            e.Handled = true;
            if (DroppedPaths(e) is { Count: > 0 } paths) _ = Model.ImportAsync(paths);
        });

        AddHandler(KeyDownEvent, OnKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) => Model.Pad.KeyUp(e.Key), Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Deactivated += (_, _) => Model.Pad.ResetKeys();
        Model.Library.Changed += () =>
        {
            _home?.Refresh();
        };
        var started = false;
        Opened += async (_, _) =>
        {
            // Opened comes again each time the window is shown after a game; the start-up steps run once.
            if (started) return;
            started = true;
            ShowHome();
            // A report on the last run may be found a little after this.
            Emulation.CrashReports.Added += _ => Dispatcher.UIThread.Post(Model.OfferCrashReport);
            Model.OfferCrashReport();
            if (Model.Locked) Model.ApplyKidMode(); else Model.ApplyWindowMode();
            // The welcome tour for a first start, What's New after an update (it records the version silently on a
            // fresh install, so it is asked either way).
            var whatsNew = WhatsNewView.ShouldShow(Model);
            if (OnboardingView.ShouldShow(Model)) ShowSheet(new OnboardingView(Model));
            else if (whatsNew) ShowSheet(new WhatsNewView(Model));
            if (Program.OpenOnStart is string pages)
            {
                // "A>B>C" walks through the pages in turn, as clicking rows does, and stays on the last.
                var steps = pages.Split('>');
                var settings = new SettingsView(Model, steps.Length == 1 ? steps[0] : null);
                ShowSheet(settings);
                foreach (var step in steps.Skip(steps.Length == 1 ? 1 : 0)) settings.Navigate(step);
            }
            if (Program.PlayOnStart is string file)
            {
                // A game already in the library is played as itself, with its covers, saves, settings and cheats (whatever
                // its console: a file alone doesn't always say).
                var known = Model.Library.Games.FirstOrDefault(g => string.Equals(Path.GetFullPath(g.Path), file, StringComparison.OrdinalIgnoreCase));
                if (!File.Exists(file) && !Directory.Exists(file)) ShowToast("That game's file isn't there. Is its drive connected?");
                else if (known != null) await Model.PlayAsync(known);
                else if (RomIdentifier.Classify(file) is GameSystem system)
                    await Model.PlayAsync(new Game { Title = ConsoleFolders.TitleFor(file, system), System = system, Path = file });
                else ShowToast("Kestrel Lab can't tell which console that file is for. Add it to the library first.");
            }
            await Model.RescanAsync();
            Model.TidyDriveScanOnce();
            // The test script drives the main window unless a game was started (the player runs it then).
            if (TestScripts.Script is string script && Program.PlayOnStart == null)
                TestScripts.Run(this, script, OnKeyDown, (_, e) => Model.Pad.KeyUp(e.Key), title =>
                {
                    if (Model.Library.Games.FirstOrDefault(g => g.DisplayTitle.Contains(title, StringComparison.OrdinalIgnoreCase)) is Game game)
                        ShowDetail(game);
                }, async (step, argument) =>
                {
                    if (step == "join") await Model.JoinOnlineAsync(argument);
                    else if (step == "search") (_sheet as SettingsView)?.FocusSearch(argument);
                    else if (step == "add") await Model.ImportAsync(argument.Split('|'));
                    // Update now, as the button does, without the question.
                    else if (step == "update" && await Models.UpdateCheck.CheckAsync() is { } release) await Model.InstallUpdateAsync(release);
                });
        };
        Closing += (_, e) =>
        {
            Model.Library.Save();
            // Kid mode set to stay open: closing the window asks for the PIN. Windows shutting down, or an update, doesn't.
            if (Model.Locked && Model.Settings.KidKiosk && e.CloseReason == WindowCloseReason.WindowClosing)
            {
                e.Cancel = true;
                Dispatcher.UIThread.Post(() => Model.Unlock(Close));
                return;
            }
            // A disc image being shrunk is stopped first, so its tool doesn't go on alone; then the window closes.
            if (Model.Shrinking == null || _closingAfterShrink) return;
            e.Cancel = true;
            _closingAfterShrink = true;
            Model.ShrinkChanged += () => { if (Model.Shrinking == null) Dispatcher.UIThread.Post(Close); };
            Model.StopShrinking();
        };
    }

    private bool _closingAfterShrink;

    /// While set, the next key goes here instead of the menus (Settings > Controls, choosing a key).
    public Func<Key, bool>? KeyCapture;

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (KeyCapture is { } capture && capture(e.Key)) { e.Handled = true; return; }
        // Typing in a text field (search, rename) keeps its keys, except Escape.
        if (FocusManager?.GetFocusedElement() is TextBox && e.Key != Key.Escape) return;
        if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control) && _sheet is SettingsView open) { open.FocusSearch(); e.Handled = true; return; }
        if (Model.Pad.KeyDown(e.Key)) e.Handled = true;
    }

    /// The window's icon: the theme's, or the one picked in Settings › Display › App icon.
    private WindowIcon AppIcon()
    {
        var name = Model.Settings.IconFollowsTheme ? KTheme.Palette.IconName() : Model.Settings.AppIcon;
        return name == "Classic" || !AppIconNames.Contains(name)
            ? new WindowIcon(AssetLoader.Open(new Uri("avares://KestrelLab/Assets/kestrel.ico")))
            : new WindowIcon(AssetLoader.Open(new Uri($"avares://KestrelLab/Assets/Icons/{name}.png")));
    }

    private static readonly string[] AppIconNames = { "Neon", "Dusk", "Crimson", "Sakura", "Emerald", "Arctic", "Onyx", "Daybreak" };

    /// A picture of an app icon for the picker (Classic is the mark on the app's own ground).
    public static Bitmap IconBitmap(string name) => new(AssetLoader.Open(new Uri(name == "Classic" || !AppIconNames.Contains(name)
        ? "avares://KestrelLab/Assets/KestrelMark.png" : $"avares://KestrelLab/Assets/Icons/{name}.png")));

    /// A new colour theme or icon: the window, the toast and the home page take it now; a page opened later is built
    /// in it, and the open settings page rebuilds itself.
    public void ApplyTheme()
    {
        KTheme.Palette = Enum.TryParse<ThemePalette>(Model.Settings.ColorTheme, out var palette) ? palette : ThemePalette.neon;
        Background = new SolidColorBrush(KTheme.Graphite);
        _toast.Background = new SolidColorBrush(KTheme.Substrate.Opacity(0.94));
        Icon = AppIcon();
        ApplyAccent();
        if (_home == null) return;
        _home.Deactivate();
        _home = null;
        _grid = null;
        _touch = null;
        var sheetOpen = _sheet != null || _panel != null;
        ShowHome();
        if (sheetOpen) _home?.Deactivate();
    }

    /// Switches, check boxes, sliders and selected text take the theme's accent (V), as the iPhone's controls do.
    private static void ApplyAccent()
    {
        if (Application.Current is not { } app) return;
        var accent = KTheme.V;
        Color Shade(double by) => by >= 0
            ? Color.FromRgb((byte)(accent.R + (255 - accent.R) * by), (byte)(accent.G + (255 - accent.G) * by), (byte)(accent.B + (255 - accent.B) * by))
            : Color.FromRgb((byte)(accent.R * (1 + by)), (byte)(accent.G * (1 + by)), (byte)(accent.B * (1 + by)));
        app.Resources["SystemAccentColor"] = accent;
        app.Resources["SystemAccentColorLight1"] = Shade(0.15);
        app.Resources["SystemAccentColorLight2"] = Shade(0.3);
        app.Resources["SystemAccentColorLight3"] = Shade(0.45);
        app.Resources["SystemAccentColorDark1"] = Shade(-0.15);
        app.Resources["SystemAccentColorDark2"] = Shade(-0.3);
        app.Resources["SystemAccentColorDark3"] = Shade(-0.45);
    }

    /// The controller grid or the touch layout, as the layout setting says.
    public void ShowHome()
    {
        IPage page = Model.UsesGrid ? (_grid ??= new ConsoleGridView(Model)) : (_touch ??= new HomeView(Model));
        if (_home != page)
        {
            _home?.Deactivate();
            _home = page;
            _page.Content = page.View;
        }
        page.Refresh();
        // Not while a game is open: the player's pad handler stays on top (a controller connecting mid-game rebuilds
        // the home behind it); the game's end shows home again.
        if (_sheet == null && _panel == null && Model.Playing == null) page.Activate();
    }

    // MARK: Sheets

    public void ShowDetail(Game game) => ShowSheet(new GameDetailView(Model, game));

    public void ShowSettings() => ShowSheet(new SettingsView(Model));

    public void ShowSheet(IPage sheet)
    {
        // Kid mode: the pages that change things come after the PIN.
        if (Model.Locked && sheet is SettingsView or CoverPickerView or SaveHistoryView or GoogleDriveView)
        {
            Model.Unlock(() => ShowSheet(sheet));
            return;
        }
        ClosePanel();
        _sheet?.Deactivate();
        _home?.Deactivate();
        // From one sheet to the next (a game's page to its cover picker) the backdrop stays; the new sheet pops in.
        var dim = _sheetLayer.IsVisible && _sheetLayer.Children.Count > 0 && _sheetLayer.Children[0] is Border kept && kept.Tag as string == "dim" ? kept : null;
        _sheet = sheet;
        _sheetGeneration++;
        _sheetLayer.Children.Clear();
        if (dim == null)
        {
            dim = new Border { Background = KTheme.Black(0.35), Tag = "dim", Opacity = 0 };
            dim.Tapped += (_, _) => CloseSheet();
            UI.Fade(dim, 1);
        }
        else UI.Fade(dim, 1);
        _sheetLayer.Children.Add(dim);
        _sheetLayer.Children.Add(sheet.View);
        _sheetLayer.IsVisible = true;
        _sheetLayer.IsHitTestVisible = true;
        UI.PopIn(sheet.View);
        sheet.Activate();
    }

    private int _sheetGeneration;

    public void CloseSheet()
    {
        if (_sheet == null) return;
        var closing = _sheet;
        closing.Deactivate();
        _sheet = null;
        var generation = ++_sheetGeneration;
        _sheetLayer.IsHitTestVisible = false;
        if (_sheetLayer.Children.Count > 0) UI.Fade(_sheetLayer.Children[0], 0, 0.15);
        _home?.Refresh();
        _home?.Activate();
        // Removed once it has shrunk away, unless another sheet opened meanwhile.
        UI.PopOut(closing.View, () =>
        {
            if (generation != _sheetGeneration) return;
            _sheetLayer.Children.Clear();
            _sheetLayer.IsVisible = false;
        });
    }

    // MARK: Quick menu

    private int _panelGeneration;

    public void TogglePanel()
    {
        if (_panel != null) { ClosePanel(); return; }
        _panelGeneration++;
        _home?.Deactivate();
        _sheet?.Deactivate();
        _panel = new QuickPanel(Model);
        _panelLayer.Children.Clear();
        var outside = new Border { Background = Brushes.Transparent };
        outside.Tapped += (_, _) => ClosePanel();
        _panelLayer.Children.Add(outside);
        _panelLayer.Children.Add(_panel.View);
        _panelLayer.IsVisible = true;
        _panelLayer.IsHitTestVisible = true;
        UI.PopIn(_panel.View, 0.94, _panel.View.HorizontalAlignment == HorizontalAlignment.Right ? new RelativePoint(1, 0, RelativeUnit.Relative) : RelativePoint.Center);
        _panel.Activate();
    }

    public void ClosePanel()
    {
        if (_panel == null) return;
        var closing = _panel;
        closing.Deactivate();
        _panel = null;
        var generation = ++_panelGeneration;
        _panelLayer.IsHitTestVisible = false;
        UI.PopOut(closing.View, () =>
        {
            if (generation != _panelGeneration) return;
            _panelLayer.Children.Clear();
            _panelLayer.IsVisible = false;
        });
        if (_sheet != null) _sheet.Activate(); else _home?.Activate();
    }

    /// The local files and folders in a drop.
    public static List<string> DroppedPaths(DragEventArgs e) =>
        (e.Data.GetFiles() ?? Enumerable.Empty<Avalonia.Platform.Storage.IStorageItem>())
            .Select(item => item.TryGetLocalPath()).OfType<string>().ToList();

    public void ShowToast(string message)
    {
        if (TestScripts.Script != null) Log.Write("toast: " + message);
        _toastText.Text = message;
        _toast.Opacity = 1;
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.4) };
        _toastTimer.Tick += (_, _) =>
        {
            _toast.Opacity = 0;
            _toastTimer?.Stop();
        };
        _toastTimer.Start();
    }

    /// The Kestrel Lab mark (the app icon's foreground).
    public static Image MarkImage(double size) => new() { Source = Mark, Width = size, Height = size };
}
