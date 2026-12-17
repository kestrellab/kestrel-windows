using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using Kestrel.Design;
using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Views;

/// The game page's notices that something is missing, each with a button to add it there (the iPhone's BIOS notices on
/// its game page), the arcade notes (a light gun game, MAME's marks for an unfinished driver), and "Play online with a
/// friend".
public sealed partial class GameDetailView
{
    /// The BIOS and device sets an arcade game still needs, found off the window's thread once per page.
    private List<string>? _arcadeSupport;
    private bool _arcadeSupportAsked;

    /// What the game still needs from the player's own console, its words and the file to add; null when nothing.
    private static (string headline, string detail, SystemFile file, string button)? MissingFor(Game game)
    {
        var ext = Path.GetExtension(game.Path).TrimStart('.').ToLowerInvariant();
        switch (game.System)
        {
            case GameSystem.nes when ext == "fds" && SystemFile.FdsBios.Installed.Count == 0:
                return ("Famicom Disk System games need the BIOS from your own Disk System.", SystemFile.FdsBios.Detail, SystemFile.FdsBios, "Add BIOS…");
            case GameSystem.pcEngine when ext is "cue" or "chd" or "ccd" or "m3u" or "iso" && SystemFile.PceSystemCard.Installed.Count == 0:
                return ("PC Engine CD games need a System Card from your own console.",
                    "Dump it from your own System Card (version 3, syscard3.pce, runs nearly every CD game), then add it here or in Settings › System files. HuCard games don't need it.",
                    SystemFile.PceSystemCard, "Add System Card…");
            case GameSystem.ps2 when SystemFile.Ps2Bios.Installed.Count == 0:
                // Optional on the PC: without one, PS2 games run on Play!.
                return ("PlayStation 2 games run best with a BIOS from your own console.", SystemFile.Ps2Bios.Detail, SystemFile.Ps2Bios, "Add PS2 BIOS…");
            case GameSystem.neoGeo when SystemFile.NeoGeoBios.Installed.Count == 0:
                return ("Neo Geo games need a BIOS from your own system.",
                    "Add aes.zip (home console) or neogeo.zip (arcade), MAME's BIOS sets from your own system, here or in Settings › System files.",
                    SystemFile.NeoGeoBios, "Add BIOS…");
            case GameSystem.neoGeoCD when SystemFile.NeoGeoCdBios.Installed.Count == 0:
                return ("Neo Geo CD games need the BIOS from your own console.",
                    "Add neocdz.zip (MAME's Neo Geo CDZ BIOS set, from your own console) here or in Settings › System files.",
                    SystemFile.NeoGeoCdBios, "Add BIOS…");
            case GameSystem.arcade or GameSystem.neoGeo or GameSystem.neoGeoCD or GameSystem.pcEngine or GameSystem.ps2 or GameSystem.nes:
                return null;
        }
        string? missing;
        try { missing = EmulatorSession.MissingSystemFile(game); }
        catch (Exception) { missing = null; }
        if (missing == null) return null;
        var files = SystemFile.All.Where(file => file.System == game.System).ToList();
        if ((files.FirstOrDefault(file => file.Required && file.Installed.Count == 0) ?? files.FirstOrDefault(file => file.Installed.Count == 0) ?? files.FirstOrDefault()) is not SystemFile needed)
            return null;
        var name = game.System.Name();
        if (game.System == GameSystem.c64) return ("Commodore 64 games need the ROMs from your own C64.", missing, needed, "Add C64 ROMs…");
        if (game.System.IsComputer()) return ($"{name} games need the ROMs from your own computer.", missing, needed, "Add ROMs…");
        return ($"{name} games need the BIOS from your own console.", needed.Detail, needed, "Add BIOS…");
    }

    /// The notices under Play: what the game still needs, with its button, and an arcade game's notes.
    private Control? SetupNotice(Game game, bool playable)
    {
        if (!playable) return null;
        var stack = new StackPanel { Spacing = 6 };
        TextBlock Line(string text, double opacity, FontWeight weight = FontWeight.Normal) =>
            KTheme.Body(text, 13, weight, opacity: opacity).With(t => t.TextWrapping = TextWrapping.Wrap);

        if (!_app.Locked && MissingFor(game) is { } need)
        {
            stack.Children.Add(Line(need.headline, 0.9, FontWeight.SemiBold));
            stack.Children.Add(Line(need.detail, 0.65));
            stack.Children.Add(Focusable(Cell(need.button, Icons.Plus), () => _ = AddSystemFileAsync(need.file), 18, 1.03).With(c => c.HorizontalAlignment = HorizontalAlignment.Left));
        }

        if (game.System is GameSystem.arcade or GameSystem.naomi or GameSystem.atomiswave)
            foreach (var note in ArcadeSets.Notes(game)) stack.Children.Add(Line(note, 0.75));
        if (game.System == GameSystem.arcade)
        {
            if (!_arcadeSupportAsked)
            {
                _arcadeSupportAsked = true;
                _ = Task.Run(() => ArcadeSets.MissingSupport(game)).ContinueWith(task => Dispatcher.UIThread.Post(() =>
                {
                    if (task.Status != TaskStatus.RanToCompletion || task.Result.Count == 0) return;
                    _arcadeSupport = task.Result;
                    Rebuild();
                }));
            }
            else if (!_app.Locked && _arcadeSupport is { Count: > 0 } sets)
            {
                stack.Children.Add(Line($"Needs {string.Join(", ", sets.Select(set => set + ".zip"))}", 0.9, FontWeight.SemiBold));
                stack.Children.Add(Line("MAME BIOS or device sets from your own system. Add them here, in Settings › System files, or with your games.", 0.65));
                stack.Children.Add(Focusable(Cell("Add BIOS…", Icons.Plus), () => _ = AddSystemFileAsync(SystemFile.ArcadeBios), 18, 1.03).With(c => c.HorizontalAlignment = HorizontalAlignment.Left));
            }
        }
        return stack.Children.Count == 0 ? null : stack;
    }

    /// Picks the file from the player's own console and puts it where its core looks, as Settings › System files does.
    private async Task AddSystemFileAsync(SystemFile file)
    {
        var picked = await Pick.FilesAsync(_app.Window, new FilePickerOpenOptions
        {
            Title = $"Add the {file.System.Name()} {file.Title}",
            AllowMultiple = file.AllowsMultiple || file == SystemFile.ArcadeBios,
        });
        var paths = picked.Select(p => p.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count == 0) return;
        try
        {
            foreach (var path in paths) await Task.Run(() => file.Install(path));
            _app.Window.ShowToast($"{file.System.Name()} {file.Title.Split(' ')[0]} added");
            _arcadeSupportAsked = false;
            _arcadeSupport = null;
        }
        catch (Exception error) { _app.Window.ShowToast(error.Message); }
        Rebuild();
    }

    /// "Play online with a friend" (the iPhone's game page button): starts the game and opens a room for it, for the
    /// consoles whose cores play online.
    private void AddPlayOnlineCell(UniformGrid cells, Game game)
    {
        if (_app.Locked || !Netplay.LobbyClient.Available) return;
        // The consoles the player window can take online (EmulatorSession.CanPlayOnline): run-ahead's, plus Nintendo 64,
        // Saturn, GameCube and Arcade.
        if (!EmulatorSession.CanPlayOnline(game.System, CoreCatalog.CoreName(game))) return;
        cells.Children.Add(Focusable(Cell("Play online with a friend", Icons.Wifi), () => _ = _app.PlayOnlineAsync(game), 18, 1.03).Pad(5, 5, 5, 5));
    }
}

/// The game page's "Year, genre, developer" form (the iPhone's GameFactsEditor): TextPrompt's fields, with "Genres in
/// your library" under Genre to pick one the library already uses.
internal static class FactsPrompt
{
    public static async Task<string[]?> AskAsync(Window owner, string title, (string label, string initial)[] fields, int genreField, IReadOnlyList<string> genres)
    {
        string[]? result = null;
        var boxes = fields.Select(f => new TextBox { Text = f.initial, MinWidth = 320, Tag = "field" }).ToArray();
        var form = new StackPanel { Spacing = 10, Margin = new Thickness(22) };
        form.Children.Add(KTheme.Display(title, 18, FontWeight.SemiBold));
        var dialog = Dialogs.Make(title);
        for (var i = 0; i < fields.Length; i++)
        {
            form.Children.Add(KTheme.Body(fields[i].label, 13, opacity: 0.7));
            form.Children.Add(boxes[i]);
            if (i != genreField || genres.Count == 0) continue;
            var box = boxes[i];
            var pick = new Button { Content = "Genres in your library…", HorizontalAlignment = HorizontalAlignment.Left };
            pick.Click += async (_, _) =>
            {
                var current = genres.ToList().FindIndex(g => string.Equals(g, box.Text?.Trim(), StringComparison.CurrentCultureIgnoreCase));
                var picked = await PadList.ChooseAsync(dialog, "Genres in your library", genres, current);
                if (picked >= 0) box.Text = genres[picked];
            };
            form.Children.Add(pick);
        }
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 90 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90 };
        ok.Click += (_, _) => { result = boxes.Select(b => b.Text ?? "").ToArray(); dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();
        form.Children.Add(Dialogs.Buttons(cancel, ok));
        Dialogs.Wire(dialog, form, owner, "facts", () => boxes[0]);
        dialog.Opened += (_, _) => { boxes[0].SelectAll(); boxes[0].Focus(); };
        await dialog.ShowDialog(owner);
        return result;
    }
}
