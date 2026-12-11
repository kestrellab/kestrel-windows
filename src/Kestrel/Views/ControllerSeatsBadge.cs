using Kestrel.Controller;
using Kestrel.Design;

namespace Kestrel.Views;

/// The connected controllers, one piece each in player order (iOS ControllerSeatsBadge). One controller shows its name
/// and charge; with more, each piece shrinks (2: player number and charge, 3-4: number and a battery icon) so four fit
/// where one did. Clicking it lists the controllers and makes any of them Player 1 without unplugging the others.
public sealed class ControllerSeatsBadge : Border
{
    public static readonly Color[] PlayerColors =
    {
        Color.FromRgb(92, 158, 255), Color.FromRgb(255, 97, 97), Color.FromRgb(92, 214, 128), Color.FromRgb(255, 204, 77),
    };

    private readonly ControllerManager _pad;
    private readonly bool _capsules;
    private bool _narrow;

    /// `capsules`: each piece on its own faint capsule (the home bar); off inside cards that have their own background.
    public ControllerSeatsBadge(ControllerManager pad, bool capsules = true)
    {
        _pad = pad;
        _capsules = capsules;
        Cursor = new Cursor(StandardCursorType.Hand);
        VerticalAlignment = VerticalAlignment.Center;
        AttachedToVisualTree += (_, _) => { _pad.ConnectionChanged += Update; Update(); };
        DetachedFromVisualTree += (_, _) => _pad.ConnectionChanged -= Update;
        Tapped += (_, e) => { e.Handled = true; ShowMenu(); };
        ToolTip.SetTip(this, "Choose which controller is Player 1");
    }

    /// Leaves the single controller's name out where the bar is tight.
    public bool Narrow
    {
        get => _narrow;
        set { if (_narrow != value) { _narrow = value; Update(); } }
    }

    private void Update()
    {
        var seats = _pad.Seats;
        IsVisible = seats.Count > 0;
        if (seats.Count == 0) { Child = null; return; }
        if (seats.Count == 1)
        {
            var seat = seats[0];
            var row = UI.HStack(6, KTheme.Icon(Icons.Controller, 13));
            if (!_narrow) row.Children.Add(Text(seat.Name, 12));
            if (Charge(seat) is string charge) row.Children.Add(BatteryIcon(seat, 12));
            if (Charge(seat) is string words) row.Children.Add(KTheme.Mono(words, 11).With(t => t.VerticalAlignment = VerticalAlignment.Center));
            row.VerticalAlignment = VerticalAlignment.Center;
            Child = _capsules ? KTheme.Capsule(row, KTheme.Tint(0.1), 30, 10).Glass() : row;
            return;
        }
        var small = seats.Count > 2;
        var pieces = UI.HStack(small ? 4 : 6);
        foreach (var seat in seats) pieces.Children.Add(Piece(seat, small));
        Child = pieces;
    }

    private Control Piece(ControllerManager.Seat seat, bool small)
    {
        var color = PlayerColors[(seat.Player - 1) % PlayerColors.Length];
        var number = new Border
        {
            Background = new SolidColorBrush(color), CornerRadius = new CornerRadius(5), Padding = new Thickness(4, 0),
            Height = small ? 16 : 18, VerticalAlignment = VerticalAlignment.Center,
            Child = KTheme.Mono("P" + seat.Player, small ? 10 : 11, FontWeight.Bold).With(t =>
            {
                t.Foreground = Brushes.Black;
                t.VerticalAlignment = VerticalAlignment.Center;
            }),
        };
        var row = UI.HStack(4, number);
        if (seat.Power >= 0)
        {
            row.Children.Add(BatteryIcon(seat, 11));
            if (!small && Charge(seat) is string words) row.Children.Add(KTheme.Mono(words, 11).With(t => t.VerticalAlignment = VerticalAlignment.Center));
        }
        else if (!small) row.Children.Add(KTheme.Icon(Icons.Controller, 11));
        row.VerticalAlignment = VerticalAlignment.Center;
        var capsule = new Border
        {
            Child = row, Height = small ? 24 : 28, CornerRadius = new CornerRadius(14), Padding = new Thickness(small ? 5 : 7, 0),
            Background = KTheme.Tint(_capsules ? 0.1 : 0.06),
            BorderBrush = seat.Player == 1 ? new SolidColorBrush(color.Opacity(0.7)) : null,
            BorderThickness = new Thickness(seat.Player == 1 ? 1 : 0),
        };
        ToolTip.SetTip(capsule, $"Player {seat.Player}: {seat.Name}" + (Charge(seat) is string c ? $" · {c}" : ""));
        return capsule;
    }

    private static TextBlock Text(string text, double size) => KTheme.Body(text, size, FontWeight.SemiBold).With(t =>
    {
        t.TextWrapping = TextWrapping.NoWrap;
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        t.MaxWidth = 180;
        t.VerticalAlignment = VerticalAlignment.Center;
    });

    /// SDL reports charge in steps, not percent.
    private static string? Charge(ControllerManager.Seat seat) => seat.Power switch
    {
        0 => "Empty",
        1 => "Low",
        2 => "Half",
        3 or 5 => "Full",
        4 => "Wired",
        _ => null,
    };

    private static TextBlock BatteryIcon(ControllerManager.Seat seat, double size) =>
        KTheme.Icon(seat.Power == 4 ? Icons.Charging : Icons.Battery, size,
            seat.Power is 0 or 1 ? new SolidColorBrush(KTheme.Rose) : null).With(t => t.VerticalAlignment = VerticalAlignment.Center);

    private void ShowMenu()
    {
        var seats = _pad.Seats;
        if (seats.Count == 0) return;
        var menu = new MenuFlyout();
        menu.Items.Add(new MenuItem { Header = "Player 1 drives the menus", IsEnabled = false });
        foreach (var seat in seats)
        {
            var player = seat.Player;
            menu.Items.Add(new MenuItem
            {
                Header = player == 1 ? $"{seat.Name} · Player 1" : $"Make {seat.Name} Player 1 (now Player {player})",
                IsEnabled = player != 1,
                Command = new Command(() => _pad.MakePlayerOne(player)),
            });
        }
        menu.ShowAt(this);
    }

    private sealed class Command : System.Windows.Input.ICommand
    {
        private readonly Action _run;
        public Command(Action run) => _run = run;
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => _run();
    }
}
