using System.Threading.Tasks;
using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Models;

namespace Kestrel.Views;

/// A game's save history (SaveVault): each version kept when the game was closed, to put back, name or delete.
public sealed class SaveHistoryView : IPage
{
    private readonly AppModel _app;
    private readonly Game _game;
    private readonly Border _root;
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    private readonly List<(FocusRing ring, Action action)[]> _rows = new();
    private int _row, _column;
    private bool _busy;

    private Border? _frame;
    public Control View => _frame ??= KTheme.Lifted(_root);

    public SaveHistoryView(AppModel app, Game game)
    {
        _app = app;
        _game = game;
        var title = KTheme.Display("Save history · " + game.DisplayTitle, 18, FontWeight.SemiBold)
            .With(t => { t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(14, 0, 0, 0); t.TextTrimming = TextTrimming.CharacterEllipsis; });
        var back = UI.GlassIconButton(Icons.Close, Back);
        var header = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(back, Dock.Left);
        header.Children.Add(back);
        header.Children.Add(title);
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
        Build();
    }

    public void Activate() => _app.Pad.Push("saveHistory", Handle);
    public void Deactivate() => _app.Pad.Pop("saveHistory");
    public void Refresh() { }

    private void Back() => _app.Window.ShowSheet(new GameDetailView(_app, _game));

    private void Build()
    {
        _rows.Clear();
        var versions = SaveVault.Versions(_game.Id);
        var list = new StackPanel { Spacing = 10, Margin = new Thickness(4, 2, 10, 4) };
        var kept = _app.Settings.SaveVersionsKept;
        list.Children.Add(KTheme.Body((kept > 0
                ? $"The game's own save is copied here each time you close it. The newest {kept} are kept, and any you name."
                : "New versions aren't being kept. Turn Save history on in Settings › Playing.")
            + " Restoring one keeps your current save here first. Save states aren't part of this.", 13, opacity: 0.65).With(t => t.TextWrapping = TextWrapping.Wrap));
        if (versions.Any(SaveVault.IsShared))
            list.Children.Add(KTheme.Body("This game saves to a memory card it shares with other games. Restoring a version takes all of them back to that day.", 13, FontWeight.SemiBold, 0.85).With(t => t.TextWrapping = TextWrapping.Wrap));
        if (versions.Count == 0)
            list.Children.Add(KTheme.Body("Nothing here yet. Save in the game, then close it.", 14, opacity: 0.8).Pad(0, 12, 0, 0));
        foreach (var version in versions) list.Children.Add(Row(version));
        _scroll.Content = list;
        _row = Math.Clamp(_row, 0, Math.Max(0, _rows.Count - 1));
        Focus(_app.Pad.IsConnected);
    }

    private static string When(SaveVault.Version version)
    {
        var date = version.Date.ToLocalTime();
        return date.Date == DateTime.Today ? $"Today, {date:t}" : date.Date == DateTime.Today.AddDays(-1) ? $"Yesterday, {date:t}" : $"{date:MMM d, yyyy}, {date:t}";
    }

    private static string SizeText(long bytes) => bytes < 1L << 20 ? $"{Math.Max(1, bytes >> 10)} KB" : $"{bytes / 1048576.0:0.#} MB";

    private Control Row(SaveVault.Version version)
    {
        var detail = string.Join(" · ", new[] { version.Name != null ? When(version) : null, version.Reason, SizeText(version.Size) }.OfType<string>());
        var text = UI.VStack(2, KTheme.Body(version.Name ?? When(version), 14.5, FontWeight.SemiBold).With(t => t.TextTrimming = TextTrimming.CharacterEllipsis),
            KTheme.Body(detail, 12.5, opacity: 0.6));
        text.VerticalAlignment = VerticalAlignment.Center;
        var index = _rows.Count;
        var buttons = new List<(FocusRing ring, Action action)>();
        Control Button(string title, string glyph, Func<Task> action)
        {
            var label = UI.HStack(7, KTheme.Icon(glyph, 13), KTheme.Body(title, 13, FontWeight.SemiBold).With(t => t.TextWrapping = TextWrapping.NoWrap));
            var ring = new FocusRing(KTheme.GlassCard(label.Pad(13, 9, 13, 9), 13), 13, 1.04, 3);
            var column = buttons.Count;
            void Run() => _ = RunAsync(action);
            ring.Tap(() => { _row = index; _column = column; Run(); });
            buttons.Add((ring, Run));
            return ring;
        }
        var actions = UI.HStack(8,
            Button("Restore", Icons.History, () => RestoreAsync(version)),
            Button(version.Name == null ? "Name" : "Rename", Icons.Pencil, () => RenameAsync(version)),
            Button("Delete", Icons.Trash, () => DeleteAsync(version)));
        _rows.Add(buttons.ToArray());
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(actions, Dock.Right);
        row.Children.Add(actions);
        row.Children.Add(text);
        return KTheme.GlassCard(row.Pad(16, 10, 10, 10), 16);
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        try { await action(); }
        catch (Exception error) { Log.Write("save history: " + error); _app.Window.ShowToast("That didn't work: " + error.Message); }
        finally { _busy = false; Build(); }
    }

    private async Task RestoreAsync(SaveVault.Version version)
    {
        if (_app.Playing != null) { _app.Window.ShowToast("Close the game first: it writes its save when it closes"); return; }
        var shared = SaveVault.IsShared(version) ? " Other games on the same memory card go back too." : "";
        if (!await TextPrompt.ConfirmAsync(_app.Window, "Restore this save?", $"{_game.DisplayTitle} goes back to its save from {When(version)}. Your current save is kept in this list first.{shared}", "Restore", "Cancel")) return;
        if (_app.Playing != null) return;
        await Task.Run(() => SaveVault.Restore(_game.Id, version));
        var resumes = _app.Settings.ResumeGames && Emulation.SaveStateStore.Slots(_game.Id).Count > 0;
        _app.Window.ShowToast(resumes ? "Restored. Resume is on, so choose Restart when the game opens to use it." : "Restored. The game uses it the next time it starts.");
        _row = 0;
    }

    private async Task RenameAsync(SaveVault.Version version)
    {
        var name = await TextPrompt.AskAsync(_app.Window, "Name this save", "A named save is never removed by itself. Leave it empty to take the name off.", version.Name ?? "");
        if (name != null) SaveVault.Rename(_game.Id, version, name);
    }

    private async Task DeleteAsync(SaveVault.Version version)
    {
        if (!await TextPrompt.ConfirmAsync(_app.Window, "Delete this copy?", $"The copy from {When(version)} is deleted for good. The game's current save isn't touched.", "Delete", "Cancel")) return;
        SaveVault.Remove(_game.Id, version);
    }

    private void Focus(bool shown)
    {
        for (var r = 0; r < _rows.Count; r++)
            for (var c = 0; c < _rows[r].Length; c++)
                _rows[r][c].ring.Focused = shown && r == _row && c == _column;
        if (shown && _row < _rows.Count) _rows[_row][_column].ring.BringIntoView();
    }

    private void Handle(PadCommand command)
    {
        if (command is PadCommand.back or PadCommand.menu) { Back(); return; }
        if (_rows.Count == 0 || _busy) return;
        switch (command)
        {
            case PadCommand.up: _row = Math.Max(0, _row - 1); if (_row == 0) _scroll.Offset = default; break;
            case PadCommand.down: _row = Math.Min(_rows.Count - 1, _row + 1); break;
            case PadCommand.left: _column = Math.Max(0, _column - 1); break;
            case PadCommand.right: _column = Math.Min(2, _column + 1); break;
            case PadCommand.confirm: _rows[_row][_column].action(); return;
            default: return;
        }
        Focus(true);
    }
}
