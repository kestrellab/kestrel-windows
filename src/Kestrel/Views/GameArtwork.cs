using System.Runtime.InteropServices;
using Kestrel.Design;
using Kestrel.Models;

namespace Kestrel.Views;

/// A game's cover (iOS GameArtwork): its box art when it has some (CoverArt), else a generated cover: the system's
/// gradient, a texel pattern seeded by the title, and the title itself.
public sealed class GameArtwork : Grid
{
    /// `wide`: wide art is asked for, else box art. The space's own shape then decides (CoverArt.LoadFor): landscape art
    /// in a landscape space, upright art in an upright one, when the game has it. `exact`: the kind asked for whatever
    /// the space (the game page, whose frame is made for the picture). `standsLeft`: a cover that doesn't fill the space
    /// stands at its left instead of the middle.
    /// `tall`: upright art (the game page's Tall art): its portrait picture, else its box art.
    public GameArtwork(Game game, bool showsTitle = true, bool showsSystemTag = true, bool wide = false, bool exact = false, bool standsLeft = false, bool tall = false)
    {
        ClipToBounds = true;
        // Narrator: a tile showing only the cover is named by its game (Access.TextOf).
        Avalonia.Automation.AutomationProperties.SetName(this, game.DisplayTitle);
        var picture = (tall ? CoverArt.LoadTall(game) : null) ?? (wide ? CoverArt.LoadWide(game) : null) ?? CoverArt.Load(game) ?? (exact || CoverArt.Declined(game) ? null : CoverArt.LoadWide(game));
        // Behind a picture: dark, so any margin isn't tinted by the console's colour (Switch's red showed as bands).
        Children.Add(new Border { Background = picture != null ? new SolidColorBrush(KTheme.Graphite) : game.System.Gradient() });
        if (picture != null)
        {
            // A cover close to the tile's shape (within 15%) fills it, trimming a little from its edges; one that
            // isn't sits whole over a blurred copy of itself.
            var blurred = new Image { Source = picture, Stretch = Stretch.UniformToFill, Opacity = 0.8, Effect = new BlurEffect { Radius = 18 } };
            var cover = new Image { Source = picture, Stretch = Stretch.Uniform };
            Children.Add(blurred);
            Children.Add(cover);
            var pictureAspect = picture.PixelSize.Width / (double)Math.Max(1, picture.PixelSize.Height);
            int? shape = null;
            SizeChanged += (_, e) =>
            {
                if (e.NewSize.Height <= 0 || e.NewSize.Width <= 0) return;
                var space = e.NewSize.Width / e.NewSize.Height;
                var now = space >= 1.15 ? 1 : space <= 0.87 ? -1 : 0;
                if (!exact && shape != now)
                {
                    shape = now;
                    if (CoverArt.LoadFor(game, space, wide) is { } better && better != cover.Source)
                    {
                        cover.Source = blurred.Source = better;
                        pictureAspect = better.PixelSize.Width / (double)Math.Max(1, better.PixelSize.Height);
                    }
                }
                var ratio = pictureAspect / (e.NewSize.Width / e.NewSize.Height);
                var fill = ratio is > 0.85 and < 1.15;
                cover.Stretch = fill ? Stretch.UniformToFill : Stretch.Uniform;
                cover.HorizontalAlignment = standsLeft && !fill ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
                blurred.IsVisible = !fill;
            };
            showsTitle = false;
        }
        else Children.Add(new TexelPattern(Seed(game.Title)));
        if (showsTitle) Children.Add(new Border
        {
            Background = KTheme.Vertical((Colors.Transparent, 0.5), (Colors.Black.Opacity(0.55), 1)),
            IsHitTestVisible = false,
        });
        if (showsTitle)
        {
            var title = KTheme.Display(game.DisplayTitle, 16);
            title.MaxLines = 2;
            title.TextWrapping = TextWrapping.Wrap;
            var stack = UI.VStack(6, showsSystemTag ? SystemTag(game.System) : null, title);
            stack.Margin = new Thickness(12);
            stack.VerticalAlignment = VerticalAlignment.Bottom;
            stack.HorizontalAlignment = HorizontalAlignment.Left;
            Children.Add(stack);
        }
        if (game.IsFavorite)
        {
            Children.Add(new Border
            {
                Child = KTheme.Icon(Icons.StarFill, 12),
                Width = 26, Height = 26,
                CornerRadius = new CornerRadius(13),
                Background = KTheme.Black(0.45),
                Margin = new Thickness(8),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
            });
        }
    }

    public static Border SystemTag(GameSystem system) => new()
    {
        Child = KTheme.Mono(system.Tag(), 10, FontWeight.SemiBold),
        Padding = new Thickness(6, 3),
        Background = KTheme.Black(0.55),
        CornerRadius = new CornerRadius(5),
        HorizontalAlignment = HorizontalAlignment.Left,
    };

    /// FNV-1a over the title's Unicode scalars, as the Swift view seeds it.
    private static ulong Seed(string title)
    {
        var seed = 1469598103934665603UL;
        foreach (var rune in title.EnumerateRunes()) seed = unchecked((seed ^ (ulong)rune.Value) * 1099511628211UL);
        return seed;
    }

    private sealed class TexelPattern : Control
    {
        private readonly ulong _seed;

        public TexelPattern(ulong seed)
        {
            _seed = seed;
            IsHitTestVisible = false;
        }

        public override void Render(DrawingContext context)
        {
            var state = _seed;
            double Next()
            {
                state = unchecked(state * 6364136223846793005UL + 1442695040888963407UL);
                return ((state >> 33) & 0xFFFF) / 65535.0;
            }
            const int columns = 6;
            var size = Bounds.Size;
            if (size.Width <= 0) return;
            var cell = size.Width / columns;
            var rows = (int)Math.Ceiling(size.Height / cell);
            for (var row = 0; row < rows; row++)
            {
                for (var column = 0; column < columns; column++)
                {
                    var value = Next();
                    if (value <= 0.52) continue;
                    // SwiftUI blends these with .overlay; a plain white at the same strength is the closest here.
                    context.FillRectangle(new SolidColorBrush(Colors.White.Opacity((value - 0.5) * 0.42)),
                        new Rect(column * cell, row * cell, cell, cell));
                }
            }
        }
    }
}

/// Time, network and battery in one row (iOS StatusCluster). Used in the quick menu and the grid's top bar.
public sealed class StatusCluster : StackPanel
{
    private readonly TextBlock _time;
    private readonly TextBlock _network;
    private readonly TextBlock _battery;
    private readonly TextBlock _percent;
    private readonly DispatcherTimer _timer;

    public StatusCluster(bool large = false)
    {
        Orientation = Orientation.Horizontal;
        Spacing = 12;
        VerticalAlignment = VerticalAlignment.Center;
        _time = KTheme.Mono("", large ? 18 : 15, FontWeight.SemiBold);
        _network = KTheme.Icon(Icons.Wifi, large ? 16 : 15);
        _battery = KTheme.Icon(Icons.Battery, large ? 16 : 15);
        _percent = KTheme.Mono("", large ? 14 : 12);
        _percent.VerticalAlignment = VerticalAlignment.Center;
        _time.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(_time);
        Children.Add(_network);
        Children.Add(UI.HStack(5, _battery, _percent));
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(15), DispatcherPriority.Background, (_, _) => Refresh());
        AttachedToVisualTree += (_, _) => { Refresh(); _timer.Start(); };
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }

    private void Refresh()
    {
        _time.Text = DateTime.Now.ToString("t");
        var online = System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable();
        var wireless = online && System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().Any(n =>
            n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up &&
            n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211);
        _network.Text = !online ? Icons.NoNetwork : wireless ? Icons.Wifi : Icons.Ethernet;
        if (GetSystemPowerStatus(out var power) && power.BatteryFlag != 128 && power.BatteryLifePercent <= 100)
        {
            _battery.IsVisible = _percent.IsVisible = true;
            _battery.Text = power.ACLineStatus == 1 ? Icons.Charging : Icons.Battery;
            _percent.Text = $"{power.BatteryLifePercent}%";
        }
        else
        {
            // A desktop without a battery.
            _battery.IsVisible = _percent.IsVisible = false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out PowerStatus status);
}
