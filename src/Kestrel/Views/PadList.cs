using System.Threading.Tasks;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Kestrel.Controller;
using Kestrel.Design;

namespace Kestrel.Views;

/// A list to choose from with a controller, in its own window over the page or game: a menu's items, a long list of
/// choices, or the folders and files of a drive. Only the rows on screen are made, so a folder of thousands is quick.
public sealed class PadList : Window
{
    public sealed record Line(string Text, string? Detail, string? Glyph, Action Run);

    private const int Rows = 9;
    private readonly TextBlock _heading = KTheme.Display("", 19, FontWeight.SemiBold);
    private readonly TextBlock _note = KTheme.Body("", 12.5, opacity: 0.65);
    private readonly StackPanel _rows = new() { Spacing = 4, Height = Rows * 48 };
    private readonly TextBlock _count = KTheme.Body("", 12, opacity: 0.55);
    private IReadOnlyList<Line> _lines = Array.Empty<Line>();
    private int _at, _first;
    /// The line chosen now (to keep it when the lines are shown again).
    public int At => _at;
    private Action? _back;

    public PadList(Window owner)
    {
        SystemDecorations = SystemDecorations.None;
        ShowInTaskbar = false;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(KTheme.Substrate);
        _heading.TextTrimming = TextTrimming.CharacterEllipsis;
        _heading.MaxLines = 1;
        _note.TextTrimming = TextTrimming.PrefixCharacterEllipsis;
        _note.TextWrapping = TextWrapping.NoWrap;
        _count.HorizontalAlignment = HorizontalAlignment.Right;
        _count.VerticalAlignment = VerticalAlignment.Center;
        var foot = new Grid();
        if (!ControllerManager.UsingPad) foot.Children.Add(KTheme.Body("Click or Enter to choose · a letter to jump · Esc to go back", 12, opacity: 0.55));
        else foot.Children.Add(PadKeyboard.Hints((PadAction.confirm, "Choose"), (PadAction.back, "Back"), (PadAction.tabs, "Page"), (PadAction.menu, "Cancel")));
        foot.Children.Add(_count);
        Content = TvScale.Dialog(new Border
        {
            Width = 640, Padding = new Thickness(20), BorderBrush = KTheme.Rim, BorderThickness = new Thickness(1),
            Child = UI.VStack(12, UI.VStack(3, _heading, _note), _rows, foot),
        }, owner);
        ControllerManager.Current?.Push("list", Handle, capturesMenu: true, modal: true);
        Closed += (_, _) => { ControllerManager.Current?.Pop("list"); PadKeyboard.DialogClosed(); };
        KeyDown += (_, e) =>
        {
            // In a long list a letter goes to the next line that starts with it.
            if (e.Key is >= Key.A and <= Key.Z && _lines.Count > Rows)
            {
                for (var i = 1; i <= _lines.Count; i++)
                    if (_lines[(_at + i) % _lines.Count].Text.StartsWith(e.Key.ToString(), StringComparison.OrdinalIgnoreCase)) { _at = (_at + i) % _lines.Count; Draw(); break; }
                e.Handled = true;
            }
            else if (ControllerManager.Current?.KeyDown(e.Key) == true) e.Handled = true;
        };
        KeyUp += (_, e) => ControllerManager.Current?.KeyUp(e.Key);
        PointerWheelChanged += (_, e) => Move(e.Delta.Y > 0 ? -1 : 1);
    }

    public void ShowLines(string title, string note, IReadOnlyList<Line> lines, Action? back, int at = 0)
    {
        _heading.Text = title;
        _note.Text = note;
        _note.IsVisible = note.Length > 0;
        _lines = lines;
        _back = back;
        _at = Math.Clamp(at, 0, Math.Max(0, lines.Count - 1));
        _first = 0;
        Draw();
    }

    private void Draw()
    {
        _first = Math.Clamp(_first, Math.Max(0, _at - Rows + 1), Math.Max(0, _at));
        _rows.Children.Clear();
        for (var i = _first; i < Math.Min(_lines.Count, _first + Rows); i++)
        {
            var index = i;
            var line = _lines[i];
            var row = new DockPanel();
            if (line.Glyph != null)
            {
                var icon = KTheme.Icon(line.Glyph, 16);
                icon.Margin = new Thickness(0, 0, 12, 0);
                DockPanel.SetDock(icon, Dock.Left);
                row.Children.Add(icon);
            }
            if (line.Detail != null)
            {
                var detail = KTheme.Body(line.Detail, 12.5, opacity: 0.6);
                detail.VerticalAlignment = VerticalAlignment.Center;
                detail.Margin = new Thickness(12, 0, 0, 0);
                DockPanel.SetDock(detail, Dock.Right);
                row.Children.Add(detail);
            }
            var text = KTheme.Body(line.Text, 15, FontWeight.SemiBold);
            text.VerticalAlignment = VerticalAlignment.Center;
            text.TextWrapping = TextWrapping.NoWrap;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            row.Children.Add(text);
            _rows.Children.Add(new Border
            {
                Child = row, Height = 44, Padding = new Thickness(12, 0), CornerRadius = new CornerRadius(12), BorderBrush = KTheme.Brand,
                Background = KTheme.Tint(i == _at ? 0.18 : 0.05), BorderThickness = new Thickness(i == _at ? 2.5 : 0),
            }.Tap(() => { _at = index; Draw(); line.Run(); }));
        }
        _count.Text = _lines.Count > Rows ? $"{_at + 1} of {_lines.Count}" : "";
    }

    private void Move(int step)
    {
        _at = Math.Clamp(_at + step, 0, Math.Max(0, _lines.Count - 1));
        Draw();
    }

    private void Handle(PadCommand command)
    {
        switch (command)
        {
            case PadCommand.up: Move(-1); break;
            case PadCommand.down: Move(1); break;
            case PadCommand.left or PadCommand.previousTab: Move(-Rows); break;
            case PadCommand.right or PadCommand.nextTab: Move(Rows); break;
            case PadCommand.confirm: if (_at < _lines.Count) _lines[_at].Run(); break;
            case PadCommand.back: if (_back != null) _back(); else Close(); break;
            case PadCommand.menu: Close(); break;
        }
    }

    // MARK: Choices and menus

    /// One of `choices`, or -1.
    public static async Task<int> ChooseAsync(Window owner, string title, IReadOnlyList<string> choices, int selected = -1, string note = "", Action<PadList>? opened = null)
    {
        var picked = -1;
        var list = new PadList(owner);
        opened?.Invoke(list);
        list.ShowLines(title, note, choices.Select((text, i) => new Line(text, null, i == selected ? Icons.Check : null, () => { picked = i; list.Close(); })).ToList(),
            null, Math.Max(0, selected));
        await list.ShowDialog(owner);
        return picked;
    }

    /// A right-click menu, for a controller: its items as a list, a submenu as a further one.
    public static async Task MenuAsync(Window owner, string title, ItemsControl menu)
    {
        MenuItem? picked = null;
        var list = new PadList(owner);
        void Open(string heading, ItemsControl level, Action? back) =>
            list.ShowLines(heading, "", level.Items.OfType<MenuItem>().Where(i => i.IsEnabled && i.IsVisible).Select(item => new Line(
                item.Header?.ToString()?.Trim() ?? "", item.Items.Count > 0 ? "›" : null,
                item.ToggleType != MenuItemToggleType.None && item.IsChecked ? Icons.Check : null, () =>
                {
                    if (item.Items.Count > 0) { Open(item.Header?.ToString() ?? "", item, () => Open(heading, level, back)); return; }
                    picked = item;
                    list.Close();
                })).ToList(), back);
        Open(title, menu, null);
        await list.ShowDialog(owner);
        picked?.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }
}

/// Choosing files and folders: Windows' own dialogs with a mouse or keyboard, Kestrel Lab's list with a controller,
/// which Windows' dialogs don't answer.
public static class Pick
{
    public static async Task<IReadOnlyList<IStorageFile>> FilesAsync(Window owner, FilePickerOpenOptions options)
    {
        if (!ControllerManager.UsingPad) return await owner.StorageProvider.OpenFilePickerAsync(options);
        // With "all files" among the filters, everything is listed.
        var patterns = (options.FileTypeFilter ?? Array.Empty<FilePickerFileType>()).SelectMany(f => f.Patterns ?? Array.Empty<string>()).ToList();
        if (patterns.Any(p => p is "*" or "*.*")) patterns.Clear();
        var files = new List<IStorageFile>();
        foreach (var path in await BrowseAsync(owner, options.Title ?? "Choose a file", folders: false, patterns, options.AllowMultiple, Start(options)))
            if (await owner.StorageProvider.TryGetFileFromPathAsync(path) is { } file) files.Add(file);
        return files;
    }

    public static async Task<IReadOnlyList<IStorageFolder>> FoldersAsync(Window owner, FolderPickerOpenOptions options)
    {
        if (!ControllerManager.UsingPad) return await owner.StorageProvider.OpenFolderPickerAsync(options);
        var folders = new List<IStorageFolder>();
        foreach (var path in await BrowseAsync(owner, options.Title ?? "Choose a folder", folders: true, new(), false, Start(options)))
            if (await owner.StorageProvider.TryGetFolderFromPathAsync(path) is { } folder) folders.Add(folder);
        return folders;
    }

    /// Where to save a file. With a controller a folder is chosen, and the file gets the suggested name there (numbered
    /// when that name is taken, so nothing is written over).
    public static async Task<string?> SaveAsync(Window owner, FilePickerSaveOptions options)
    {
        if (!ControllerManager.UsingPad) return (await owner.StorageProvider.SaveFilePickerAsync(options))?.TryGetLocalPath();
        var folder = (await BrowseAsync(owner, (options.Title ?? "Save") + ": choose a folder", folders: true, new(), false, Start(options))).FirstOrDefault();
        if (folder == null) return null;
        var name = options.SuggestedFileName ?? "file";
        var path = Path.Combine(folder, name);
        for (var i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}");
        return path;
    }

    private static string? Start(PickerOptions options) => options.SuggestedStartLocation?.TryGetLocalPath();

    private static bool Matches(string name, List<string> patterns) => patterns.Count == 0
        || patterns.Any(p => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(p, name, ignoreCase: true));

    private static async Task<List<string>> BrowseAsync(Window owner, string title, bool folders, List<string> patterns, bool multiple, string? start)
    {
        var picked = new List<string>();
        var list = new PadList(owner);
        // Counts the places opened, so a slow folder that was left again doesn't show over the next one.
        var turn = 0;

        void Choose(IEnumerable<string> paths) { picked.AddRange(paths); list.Close(); }

        void Places()
        {
            turn++;
            var lines = new List<PadList.Line>();
            foreach (var (name, path) in new[]
            {
                ("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
                ("Downloads", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")),
                ("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
            })
                if (path.Length > 0 && Directory.Exists(path)) lines.Add(new(name, null, Icons.Folder, () => _ = OpenFolder(path)));
            foreach (var drive in DriveInfo.GetDrives())
            {
                string label;
                try { if (!drive.IsReady) continue; label = drive.VolumeLabel; } catch (Exception) { continue; }
                var root = drive.RootDirectory.FullName;
                lines.Add(new(string.IsNullOrWhiteSpace(label) ? root : $"{label} ({root.TrimEnd('\\')})", null, Icons.Drive, () => _ = OpenFolder(root)));
            }
            list.ShowLines(title, "Choose where to look", lines, null);
        }

        async Task OpenFolder(string path, string? from = null)
        {
            var mine = ++turn;
            void Up() { if (Path.GetDirectoryName(path) is string parent) _ = OpenFolder(parent, path); else Places(); }
            list.ShowLines(title, path, Array.Empty<PadList.Line>(), Up);
            var inside = new List<DirectoryInfo>();
            var files = new List<FileInfo>();
            string? problem = null;
            await Task.Run(() =>
            {
                try
                {
                    var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
                    var info = new DirectoryInfo(path);
                    inside = info.EnumerateDirectories("*", options).OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                    if (!folders) files = info.EnumerateFiles("*", options).Where(f => Matches(f.Name, patterns)).OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                }
                catch (Exception error) { problem = error.Message; }
            });
            if (mine != turn) return;
            var lines = new List<PadList.Line>();
            if (folders && problem == null) lines.Add(new("Use this folder", null, Icons.Check, () => Choose(new[] { path })));
            if (multiple && files.Count > 1) lines.Add(new($"Add all {files.Count} files here", null, Icons.Plus, () => Choose(files.Select(f => f.FullName))));
            lines.AddRange(inside.Select(d => new PadList.Line(d.Name, "›", Icons.Folder, () => _ = OpenFolder(d.FullName))));
            lines.AddRange(files.Select(f => new PadList.Line(f.Name, Models.Game.FormatBytes(f.Length), Icons.Document, () => Choose(new[] { f.FullName }))));
            // Going up lands on the folder just left.
            var left = from == null ? -1 : lines.FindIndex(l => l.Text == Path.GetFileName(from));
            list.ShowLines(title, problem ?? (lines.Count == 0 ? "Nothing to choose here: " + path : path), lines, Up, Math.Max(0, left));
        }

        if (start != null && Directory.Exists(start)) _ = OpenFolder(start); else Places();
        await list.ShowDialog(owner);
        turn++;
        return picked;
    }
}
