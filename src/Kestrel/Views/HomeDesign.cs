using Kestrel.Design;
using Kestrel.Models;

namespace Kestrel.Views;

/// Settings › Display › Home design (the iPhone's page): the colour theme, the game tiles and Jump back in, tried on a
/// small live copy of the home screen. Nothing is kept until Apply; leaving the page drops what wasn't applied.
public sealed partial class SettingsView
{
    public const string HomeDesignPage = "Home design";

    private sealed record Look(string Theme, string Tiles, string Deck, bool Landscape);

    /// What was in use before the page changed anything; null when nothing is being tried.
    private Look? _applied;
    private bool _designChanged;

    private Look CurrentLook => new(_app.Settings.ColorTheme, _app.Settings.TileStyle, _app.Settings.DeckStyle, _app.Settings.LandscapeTiles);

    private void Use(Look look)
    {
        var settings = _app.Settings;
        var recolour = settings.ColorTheme != look.Theme;
        (settings.ColorTheme, settings.TileStyle, settings.DeckStyle, settings.LandscapeTiles) = (look.Theme, look.Tiles, look.Deck, look.Landscape);
        if (recolour) _app.Window.ApplyTheme();
    }

    /// Back to the applied look, when the page is left or Undo is chosen.
    private void DropDraft()
    {
        if (_applied is not { } applied) return;
        _applied = null;
        if (CurrentLook != applied) Use(applied);
    }

    private void ApplyDraft()
    {
        _applied = null;
        _app.Settings.Save();
        _app.Window.ApplyTheme();
        _app.FetchCovers();
        _app.Window.ShowToast("Home design applied");
        Build();
    }

    private void BuildHomeDesign(StackPanel form)
    {
        var settings = _app.Settings;
        if (_applied == null)
        {
            _applied = CurrentLook;
            _designChanged = false;
            // The sheet closed some other way (a click outside it) drops the draft too.
            _root.DetachedFromVisualTree -= OnDesignClosed;
            _root.DetachedFromVisualTree += OnDesignClosed;
        }
        var changed = CurrentLook != _applied;
        // Apply and Undo come and go above the choices: the chosen row stays the chosen row.
        if (changed != _designChanged) _focus = Math.Max(0, _focus + (changed ? 2 : -2));
        _designChanged = changed;

        // The preview: the home page itself at a window's size, drawn small. It takes no clicks and no controller.
        IPage home = _app.UsesGrid ? new ConsoleGridView(_app) : new HomeView(_app);
        home.Refresh();
        var screen = new Border { Width = 1280, Height = 800, ClipToBounds = true, IsHitTestVisible = false, Background = new SolidColorBrush(KTheme.Graphite), Child = home.View };
        form.Children.Add(new Border
        {
            Child = new Viewbox { Child = screen, Stretch = Stretch.Uniform },
            Width = 544, Height = 340, CornerRadius = new CornerRadius(18), ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Center,
            BorderBrush = KTheme.Rim, BorderThickness = new Thickness(1),
        });
        form.Children.Add(KTheme.Body(changed ? "A preview: choose Apply to keep it." : "This is your home screen now.", 13, opacity: 0.6)
            .With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, -12, 0, 0); }));
        if (changed)
            form.Children.Add(Section(null, null,
                Row("Apply", KTheme.Icon(Icons.Check, 14), ApplyDraft, Icons.Check),
                Row("Undo", Chevron(""), () => { DropDraft(); Build(); }, Icons.Close)));

        BuildColourTheme(form);

        void Pick(Action set) { set(); Build(); }
        Control Tick(bool on) => KTheme.Icon(Icons.Check, 14, new SolidColorBrush(KTheme.V)).With(i => i.Opacity = on ? 1 : 0);
        var style = TileStyles.Parse(settings.TileStyle);
        form.Children.Add(Section("Game tiles", settings.HideGameNames ? "Names are hidden: Hide game names is on in Settings › Display." : "Every style but Plain names the game under its tile.",
            Enum.GetValues<TileStyle>().Select(s => Row(s.Title() + ": " + s.Detail().TrimEnd('.'), Tick(s == style), () => Pick(() => settings.TileStyle = s.ToString()))).ToArray()));
        form.Children.Add(Section("Tile shape", "Portrait shows box covers; Landscape shows wide game art (a game without any shows its cover).",
            Row("Portrait", Tick(!settings.LandscapeTiles), () => Pick(() => settings.LandscapeTiles = false)),
            Row("Landscape", Tick(settings.LandscapeTiles), () => Pick(() => settings.LandscapeTiles = true))));
        if (_app.UsesGrid) return;
        var deck = DeckStyles.Parse(settings.DeckStyle);
        form.Children.Add(Section("Jump back in", "How the games you played last are laid out at the top of the Library.",
            Enum.GetValues<DeckStyle>().Select(d => Row(d.Title(), Tick(d == deck), () => Pick(() => settings.DeckStyle = d.ToString()))).ToArray()));
    }

    private void OnDesignClosed(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _root.DetachedFromVisualTree -= OnDesignClosed;
        Dispatcher.UIThread.Post(DropDraft);
    }
}
