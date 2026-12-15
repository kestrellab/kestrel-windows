using System.Net.Http;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Models;
using Achievements = Kestrel.Emulation.Achievements;

namespace Kestrel.Views;

/// RetroAchievements badges from media.retroachievements.org, kept in the data folder (RetroAchievements\Badges) so
/// each is fetched once.
public static class AchievementBadges
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly Dictionary<string, Task<Bitmap?>> Loading = new();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("KestrelLab");
        return client;
    }

    public static Task<Bitmap?> LoadAsync(string? url)
    {
        if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https") return Task.FromResult<Bitmap?>(null);
        lock (Loading)
        {
            if (!Loading.TryGetValue(url, out var task)) Loading[url] = task = Fetch(uri);
            return task;
        }
    }

    private static async Task<Bitmap?> Fetch(Uri uri)
    {
        try
        {
            var folder = AppPaths.Ensure(Path.Combine(AppPaths.Root, "RetroAchievements", "Badges"));
            var name = string.Concat(Path.GetFileName(uri.AbsolutePath).Where(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-'));
            var file = Path.Combine(folder, name.Length > 0 ? name : uri.GetHashCode().ToString("x"));
            if (!File.Exists(file))
            {
                var bytes = await Http.GetByteArrayAsync(uri);
                await File.WriteAllBytesAsync(file, bytes);
            }
            return await Task.Run(() => new Bitmap(file));
        }
        catch (Exception error)
        {
            Log.Write("retroachievements badge: " + error.Message);
            return null;
        }
    }

    /// A square badge that fills in when its picture arrives.
    public static Control Badge(string? url, double size, bool dim = false)
    {
        var image = new Image { Width = size, Height = size, Stretch = Stretch.UniformToFill };
        var frame = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 6), ClipToBounds = true,
            Background = KTheme.Tint(0.08), Child = image, Opacity = dim ? 0.55 : 1,
        };
        _ = Set();
        return frame;

        async Task Set()
        {
            var bitmap = await LoadAsync(url);
            if (bitmap != null) image.Source = bitmap;
        }
    }
}

/// A game's achievements and leaderboards (the iPhone's achievement list): what's unlocked, what's left, progress
/// towards each, and each leaderboard's top scores. On the game page (as it was the last time the game was played
/// signed in) and in the pause card (as it stands).
public sealed class AchievementsView : IPage
{
    private readonly AppModel? _app;
    private readonly Action _close;
    private readonly Game _game;
    private readonly Border _root;
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    private readonly TextBlock _title;
    private Achievements.Leaderboard? _board;
    private readonly bool _live;

    private Border? _frame;
    public Control View => _frame ??= KTheme.Lifted(_root);

    /// `live`: the running game's list (the pause card); otherwise the saved record.
    public AchievementsView(Game game, Action close, AppModel? app = null, bool live = false)
    {
        _app = app;
        _game = game;
        _close = close;
        _live = live;
        _title = KTheme.Display("Achievements", 18, FontWeight.SemiBold)
            .With(t => { t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(14, 0, 0, 0); t.TextTrimming = TextTrimming.CharacterEllipsis; });
        var back = UI.GlassIconButton(Icons.Close, Back);
        var header = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(back, Dock.Left);
        header.Children.Add(back);
        header.Children.Add(_title);
        var layout = new DockPanel { Margin = new Thickness(24) };
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        layout.Children.Add(_scroll);
        _root = new Border
        {
            CornerRadius = new CornerRadius(28), ClipToBounds = true, MaxWidth = 860, MaxHeight = 760, Margin = new Thickness(32),
            Background = new SolidColorBrush(KTheme.Graphite),
            BorderBrush = KTheme.Tint(0.16), BorderThickness = new Thickness(1),
            BoxShadow = KTheme.SheetShadow,
            Child = layout,
        };
        ShowList();
    }

    public void Activate() => _app?.Pad.Push("achievements", Handle);
    public void Deactivate() => _app?.Pad.Pop("achievements");
    public void Refresh() { }

    /// Up and down scroll, B goes back (from a leaderboard to the list, then closes).
    public void Handle(PadCommand command)
    {
        switch (command)
        {
            case PadCommand.up: _scroll.Offset = _scroll.Offset.WithY(Math.Max(0, _scroll.Offset.Y - 90)); break;
            case PadCommand.down: _scroll.Offset = _scroll.Offset.WithY(_scroll.Offset.Y + 90); break;
            // On a leaderboard: Top 50 or Around you.
            case PadCommand.left or PadCommand.previousTab when _board is { } left && _aroundYou: _ = ShowBoardAsync(left, aroundYou: false); break;
            case PadCommand.right or PadCommand.nextTab when _board is { } right && !_aroundYou && Achievements.SignedIn: _ = ShowBoardAsync(right, aroundYou: true); break;
            case PadCommand.back or PadCommand.menu: Back(); break;
        }
    }

    private void Back()
    {
        if (_board != null) { _board = null; ShowList(); }
        else _close();
    }

    private void ShowList()
    {
        _title.Text = "Achievements · " + _game.DisplayTitle;
        var record = _live ? Achievements.CurrentGame : Achievements.Record(_game.Id);
        var list = new StackPanel { Spacing = 8 };
        if (record == null)
        {
            var why = !Achievements.Available ? "This copy of Kestrel Lab was built without RetroAchievements."
                : Achievements.ConsoleId(_game.System) == null ? $"RetroAchievements has no achievements for {_game.System.Name()} games."
                : !Achievements.SignedIn ? "Sign in to RetroAchievements in Settings › Playing, then play this game to see its achievements."
                : _live ? "RetroAchievements doesn't know this game (or this version of it), so it has no achievements here."
                : "Play this game while signed in to see its achievements here.";
            list.Children.Add(KTheme.Body(why, 14, opacity: 0.7).With(t => t.TextWrapping = TextWrapping.Wrap));
            _scroll.Content = list;
            return;
        }
        var unlocked = record.Achievements.Count(a => a.Unlocked);
        var points = record.Achievements.Where(a => a.Unlocked).Sum(a => (long)a.Points);
        var total = record.Achievements.Sum(a => (long)a.Points);
        list.Children.Add(KTheme.Body($"{unlocked} of {record.Achievements.Count} unlocked · {points} of {total} points"
            + (Achievements.IsHardcore ? " · hardcore" : ""), 14, FontWeight.SemiBold, 0.8));
        if (record.Achievements.Count == 0)
            list.Children.Add(KTheme.Body("RetroAchievements knows this game but has no achievements for it yet.", 13, opacity: 0.6));
        // Unlocked first (newest first), then the rest with the closest to done first.
        foreach (var achievement in record.Achievements
                     .OrderByDescending(a => a.Unlocked)
                     .ThenByDescending(a => a.UnlockedAt ?? DateTimeOffset.MinValue)
                     .ThenByDescending(a => a.ProgressPercent ?? 0))
            list.Children.Add(Row(achievement));
        if (record.Leaderboards.Count > 0)
        {
            list.Children.Add(KTheme.Body("Leaderboards", 15, FontWeight.SemiBold, 0.8).Pad(0, 14, 0, 2));
            foreach (var board in record.Leaderboards)
            {
                var text = UI.VStack(2, KTheme.Body(board.Title, 14, FontWeight.SemiBold),
                    KTheme.Body(board.Description, 12.5, opacity: 0.6).With(t => t.TextWrapping = TextWrapping.Wrap));
                var row = KTheme.GlassCard(UI.HStack(12, KTheme.Icon(Icons.List, 18), text).Pad(14, 10, 14, 10), 16);
                list.Children.Add(row.Tap(() => _ = ShowBoardAsync(board)));
            }
        }
        if (!_live) list.Children.Add(KTheme.Body($"As of {record.Updated.LocalDateTime:g}, the last time you played it signed in.", 11.5, opacity: 0.45).Pad(0, 8, 0, 0));
        _scroll.Content = list;
        _scroll.Offset = default;
    }

    private static Control Row(Achievements.Achievement a)
    {
        var details = new StackPanel { Spacing = 2 };
        details.Children.Add(KTheme.Body(a.Title, 14.5, FontWeight.SemiBold).With(t => t.TextWrapping = TextWrapping.Wrap));
        details.Children.Add(KTheme.Body(a.Description, 12.5, opacity: 0.65).With(t => t.TextWrapping = TextWrapping.Wrap));
        var note = a.Unlocked ? (a.UnlockedAt is { } at ? $"Unlocked {at.LocalDateTime:d}" : "Unlocked")
            : a.Progress is { Length: > 0 } progress ? progress : null;
        if (note != null) details.Children.Add(KTheme.Body(note, 11.5, FontWeight.SemiBold, 0.55));
        if (!a.Unlocked && a.ProgressPercent is double percent and > 0)
            details.Children.Add(new ProgressBar { Minimum = 0, Maximum = 100, Value = percent, Height = 4, MinHeight = 4, Margin = new Thickness(0, 3, 0, 0) });
        var badge = AchievementBadges.Badge(a.Unlocked ? a.BadgeUrl : a.LockedBadgeUrl ?? a.BadgeUrl, 52, dim: !a.Unlocked);
        var points = KTheme.Body($"{a.Points}", 15, FontWeight.Bold, a.Unlocked ? 0.95 : 0.5)
            .With(t => { t.VerticalAlignment = VerticalAlignment.Center; t.MinWidth = 34; t.TextAlignment = TextAlignment.Right; });
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(badge, Dock.Left);
        DockPanel.SetDock(points, Dock.Right);
        row.Children.Add(badge);
        row.Children.Add(points);
        row.Children.Add(details.With(d => { d.Margin = new Thickness(12, 0, 8, 0); d.VerticalAlignment = VerticalAlignment.Center; }));
        return KTheme.GlassCard(row.Pad(10, 8, 12, 8), 16).With(c => c.Opacity = a.Unlocked ? 1 : 0.82);
    }

    private bool _aroundYou;

    /// One leaderboard's rankings (the iPhone's LeaderboardView): the top 50, or the entries around you.
    private async Task ShowBoardAsync(Achievements.Leaderboard board, bool aroundYou = false)
    {
        _board = board;
        _aroundYou = aroundYou;
        _title.Text = board.Title;
        var list = new StackPanel { Spacing = 6 };
        list.Children.Add(KTheme.Body(board.Description, 13, opacity: 0.65).With(t => t.TextWrapping = TextWrapping.Wrap));
        if (Achievements.SignedIn)
        {
            Control Choice(string text, bool around)
            {
                var chosen = around == aroundYou;
                return new Border
                {
                    Child = KTheme.Body(text, 13, FontWeight.SemiBold).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }),
                    MinWidth = 110, MinHeight = 32, Padding = new Thickness(12, 0), CornerRadius = new CornerRadius(9),
                    Background = chosen ? KTheme.Brand : KTheme.Tint(0.08),
                    BorderBrush = KTheme.Tint(chosen ? 0.3 : 0.12), BorderThickness = new Thickness(1),
                }.Tap(() => { if (!chosen) _ = ShowBoardAsync(board, around); });
            }
            list.Children.Add(UI.HStack(8, Choice("Top 50", false), Choice("Around you", true)).Pad(0, 4, 0, 4));
        }
        var state = KTheme.Body(Achievements.SignedIn ? "Loading the scores…" : "Sign in to RetroAchievements to see its scores.", 13, opacity: 0.6);
        list.Children.Add(state);
        _scroll.Content = list;
        _scroll.Offset = default;
        if (!Achievements.SignedIn) return;
        var top = await Achievements.FetchLeaderboardAsync(board.Id, aroundYou, 50);
        if (_board != board || _aroundYou != aroundYou) return;
        if (top.Problem != null) { state.Text = "Couldn't load the scores: " + top.Problem; return; }
        state.Text = aroundYou
            ? (top.Entries.Count > 0 ? $"Around you · {top.Total:N0} players" : "You have no score on this leaderboard.")
            : top.Total > 0 ? $"Top {top.Entries.Count} of {top.Total:N0}" : "No scores yet.";
        foreach (var entry in top.Entries)
        {
            var line = new DockPanel { LastChildFill = true };
            var rank = KTheme.Body($"#{entry.Rank}", 13.5, FontWeight.Bold, 0.7).With(t => t.MinWidth = 56);
            var score = KTheme.Body(entry.Score, 13.5, FontWeight.SemiBold);
            DockPanel.SetDock(rank, Dock.Left);
            DockPanel.SetDock(score, Dock.Right);
            line.Children.Add(rank);
            line.Children.Add(score);
            line.Children.Add(KTheme.Body(entry.User, 13.5, entry.IsYou ? FontWeight.Bold : FontWeight.Normal));
            var card = KTheme.GlassCard(line.Pad(14, 8, 14, 8), 12);
            if (entry.IsYou) card.BorderBrush = new SolidColorBrush(KTheme.V);
            list.Children.Add(card);
        }
    }
}
