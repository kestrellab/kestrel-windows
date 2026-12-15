using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Kestrel.Design;
using Kestrel.Models;

namespace Kestrel.Views;

/// What a game's screen shows while its core boots (iOS GameLoadingView): the game's cover far out of focus, the
/// Kestrel mark hopping (the loading indicator), then the console and title. It fades in after a moment, so a game
/// that starts at once never flashes it, and fades out at the game's first picture. Some games draw nothing for a
/// long while (a PS2 game can load for half a minute before its first frame); this is what shows meanwhile.
public sealed class GameLoadingView : Grid
{
    /// One hop of the mark, in seconds.
    private const double Cycle = 1.4;

    private readonly Image _mark;
    private readonly TranslateTransform _lift = new();
    private readonly Border _glow;
    private readonly DateTime _start = DateTime.UtcNow;
    private bool _finished;

    /// immediate: shown at once, with no fade in (the launch window, and the game window that takes over from it).
    public GameLoadingView(Game game, string status = "Starting game", bool immediate = false)
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Opacity = immediate ? 1 : 0;
        Transitions = new Transitions { new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromSeconds(0.35), Easing = new Avalonia.Animation.Easings.CubicEaseOut() } };

        // Backdrop: graphite, the cover blurred and enlarged (or the console's gradient), a brand tint, a dark vignette.
        Children.Add(new Border { Background = KTheme.Solid(KTheme.Graphite) });
        // As on iPhone, the game's artwork view itself (its box art, or the generated cover: gradient, pattern) is blurred,
        // so every game gets the blurred backdrop, not only those with box art.
        Children.Add(new GameArtwork(game, showsTitle: false, showsSystemTag: false)
        {
            Opacity = 0.75, Effect = new BlurEffect { Radius = 22 }, RenderTransform = new ScaleTransform(1.2, 1.2),
        });
        Children.Add(new Border
        {
            Background = KTheme.Linear(new RelativePoint(0, 0, RelativeUnit.Relative), new RelativePoint(1, 1, RelativeUnit.Relative),
                (KTheme.Violet.Opacity(0.22), 0), (KTheme.U.Opacity(0.10), 0.5), (KTheme.V.Opacity(0.16), 1)),
        });
        Children.Add(new Border
        {
            Background = new RadialGradientBrush
            {
                GradientStops = { new GradientStop(KTheme.Graphite.Opacity(0.35), 0), new GradientStop(KTheme.Graphite.Opacity(0.7), 1) },
#pragma warning disable CS0618 // Radius: one relative radius, as on every Avalonia 11 version
                Radius = 0.7,
#pragma warning restore CS0618
            },
        });

        _glow = new Border
        {
            Width = 70, Height = 22, CornerRadius = new CornerRadius(35), Background = KTheme.Solid(KTheme.V.Opacity(0.4)),
            Effect = new BlurEffect { Radius = 12 }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
        };
        _mark = new Image { Source = MainWindow.Mark, Width = 120, Height = 120, RenderTransform = _lift };
        var markBox = new Grid { Width = 140, Height = 150, Children = { _glow, _mark } };
        _mark.VerticalAlignment = VerticalAlignment.Top;
        _mark.Margin = new Thickness(0, 14, 0, 0);

        var system = KTheme.Body(game.System.Name().ToUpperInvariant(), 12, FontWeight.Bold);
        system.Foreground = KTheme.Solid(KTheme.V);
        system.LetterSpacing = 1.6;
        system.HorizontalAlignment = HorizontalAlignment.Center;
        var title = KTheme.Display(game.DisplayTitle, 24);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.MaxWidth = 700;
        var line = KTheme.Body(status, 13, FontWeight.Medium, 0.65);
        line.HorizontalAlignment = HorizontalAlignment.Center;

        Children.Add(new StackPanel
        {
            Spacing = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0),
            Children = { markBox, new StackPanel { Spacing = 5, Children = { system, title } }, line },
        });

        AttachedToVisualTree += (_, _) =>
        {
            DispatcherTimer.RunOnce(() => { if (!_finished) Opacity = 1; }, TimeSpan.FromSeconds(0.3));
            TopLevel.GetTopLevel(this)?.RequestAnimationFrame(Animate);
        };
    }

    /// The first picture is up: fade out, then leave the tree's rendering.
    public void Finish()
    {
        if (_finished) return;
        _finished = true;
        Opacity = 0;
        DispatcherTimer.RunOnce(() => IsVisible = false, TimeSpan.FromSeconds(0.4));
    }

    private void Animate(TimeSpan _)
    {
        if (!IsVisible) return;
        // Windows' Animation effects off: the mark rests.
        if (Access.ReduceMotion) { _lift.Y = 0; _glow.Opacity = 1; return; }
        var position = (DateTime.UtcNow - _start).TotalSeconds / Cycle % 1;
        // A hop in the first 60% of each cycle, then a rest; the glow under the mark fades as it rises.
        var hop = position < 0.6 ? Math.Sin(Math.PI * position / 0.6) : 0;
        _lift.Y = -22 * hop;
        _glow.Opacity = 1 - hop * 0.6;
        TopLevel.GetTopLevel(this)?.RequestAnimationFrame(Animate);
    }
}
