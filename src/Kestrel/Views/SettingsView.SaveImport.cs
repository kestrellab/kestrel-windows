using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using Kestrel.Design;
using Kestrel.Models;

namespace Kestrel.Views;

/// Settings › Data › Import saves (the iPhone's SaveImportView): saves from other emulators, from files, a folder or a
/// .zip, matched to the library's games (SaveImport.Scan), checked by the player, and put in place after a question
/// when they would replace saves, which go to Save Backups first.
public sealed partial class SettingsView
{
    public const string ImportSavesPage = "Import saves";

    private SaveImport.ScanResult? _importScan;
    private bool _importWorking;
    private string? _importReport;

    private void BuildImportSaves(StackPanel form)
    {
        form.Children.Add(Section(null,
            "Kestrel Lab looks for saves in what you choose and matches each one to a game in your library by its file name, or by the game's ID for GameCube, PSP, 3DS and Switch saves. Quit any game that is running first.",
            Row(_importWorking ? "Looking…" : "Choose files or a .zip…", null, () => _ = PickSavesAsync(folder: false), Icons.Tray),
            Row("Choose a folder…", null, () => _ = PickSavesAsync(folder: true), Icons.Folder)));

        if (_importReport != null) form.Children.Add(Section("Last import", _importReport));

        if (_importScan is { } scan)
        {
            var rows = scan.Candidates.Select(ImportRow).ToList();
            if (rows.Count == 0) rows.Add(Labeled("No saves Kestrel Lab can import were found.", ""));
            form.Children.Add(Section("Saves found", scan.Ignored == 1 ? "1 other file was left out." : scan.Ignored > 1 ? $"{scan.Ignored} other files were left out." : null, rows.ToArray()));
            if (scan.Candidates.Count > 0)
            {
                var chosen = scan.Candidates.Count(c => c.Chosen);
                form.Children.Add(Section(null,
                    "A save matched by its name for certain is chosen for you. Check the others and choose their game. Saves that would be replaced are copied to Save Backups first, and you're asked before anything is replaced.",
                    Row(_importWorking ? "Importing…" : chosen == 1 ? "Import 1 save" : $"Import {chosen} saves", null, () => _ = ImportChosenAsync(), Icons.Check)));
            }
        }

        form.Children.Add(Section("What can be imported", string.Join("\n\n", new[]
        {
            "Cartridge saves (.sav, .srm, .sa1) from RetroArch, Delta, mGBA, VBA, Snes9x and others, for Game Boy, Game Boy Advance, NES, Super NES, Genesis, PC Engine and the other cartridge consoles.",
            "Nintendo DS: .sav from melonDS and others, and DeSmuME's .dsv, whose footer is removed. A save of an odd size is trimmed or padded to the size melonDS expects.",
            "Nintendo 64: RetroArch's combined .srm, or Mupen64Plus' .eep, .mpk, .sra and .fla, which are put into the game's combined save. For .sra and .fla, play the game once in Kestrel Lab first.",
            "PlayStation: memory cards from DuckStation, ePSXe, RetroArch and others (.mcr, .mcd, .mc, .srm), DexDrive .gme, Connectix .vgs and PSP .vmp. The card becomes the game's memory card 1.",
            "PS2: .ps2 memory cards from AetherSX2, NetherSX2 and PCSX2, as PCSX2's slot 1 card, which every PS2 game shares.",
            "GameCube: Dolphin .gci saves, into the memory card folder for the game's region (card A).",
            "PSP: PPSSPP save folders from SAVEDATA. 3DS: Citra and Azahar save folders (title/00040000/…/data).",
            "Switch: Ryujinx and yuzu save folders, copied into the game's own save. Start the game on this PC and save in it once first.",
            "Not imported: save states (drop those on a game instead), whole GameCube memory card images (.raw, .gcp), and Saturn and Sega CD saves.",
        })));
    }

    private Control ImportRow(SaveImport.Candidate candidate)
    {
        TextBlock Line(string text, double size, double opacity = 1) =>
            KTheme.Body(text, size, opacity: opacity).With(t => { t.TextWrapping = TextWrapping.Wrap; t.MaxWidth = 440; });
        TextBlock Warning(string text) => Line(text, 12).With(t => t.Foreground = new SolidColorBrush(Colors.Orange));
        var lines = new List<Control?> { Line(candidate.Name, 14), Line(candidate.Kind.Summary, 12, 0.55) };
        var suggested = candidate.Suggestion is Guid id ? _app.Library.Games.FirstOrDefault(g => g.Id == id) : null;
        Control? accessory;
        Action action;
        if (candidate.Problem != null)
        {
            lines.Add(Warning(candidate.Problem));
            accessory = null;
            action = () => { };
        }
        else if (candidate.Kind.MatchesById)
        {
            lines.Add(Line(suggested != null ? "→ " + suggested.DisplayTitle : "No matching game in your library: it goes to the console's storage.", 12, 0.8));
            if (candidate.Confidence == SaveImport.MatchConfidence.Unsure && suggested != null)
                lines.Add(Warning("More than one game has this ID. Check it's the right one."));
            var toggle = new ToggleSwitch { IsChecked = candidate.Include, OnContent = null, OffContent = null };
            toggle.IsCheckedChanged += (_, _) =>
            {
                if (candidate.Include == (toggle.IsChecked == true)) return;
                candidate.Include = toggle.IsChecked == true;
                Build();
            };
            accessory = toggle;
            action = () => toggle.IsChecked = !(toggle.IsChecked == true);
        }
        else
        {
            if (candidate.Confidence == SaveImport.MatchConfidence.Unsure && candidate.GameId == null && suggested != null)
                lines.Add(Warning($"Probably {suggested.DisplayTitle}. Choose it from the list to use it."));
            var game = candidate.GameId is Guid chosen ? _app.Library.Games.FirstOrDefault(g => g.Id == chosen) : null;
            accessory = Chevron(game?.DisplayTitle ?? "Don't import");
            action = () => _ = ChooseImportGameAsync(candidate);
        }
        var content = UI.VStack(2, lines.ToArray());
        content.Margin = new Thickness(0, 8, 12, 8);
        return Row(candidate.Name, accessory, action, null, content);
    }

    private async Task ChooseImportGameAsync(SaveImport.Candidate candidate)
    {
        var options = _app.Library.Games.Where(g => candidate.Systems.Contains(g.System))
            .OrderBy(g => g.DisplayTitle, StringComparer.CurrentCultureIgnoreCase).ToList();
        var suggested = candidate.Suggestion is Guid id ? options.FirstOrDefault(g => g.Id == id) : null;
        if (suggested != null) { options.Remove(suggested); options.Insert(0, suggested); }
        var choices = new List<string> { "Don't import" };
        choices.AddRange(options.Select(g => g.DisplayTitle + " · " + g.System.Name() + (g == suggested && candidate.GameId == null ? " (probably)" : "")));
        var selected = candidate.GameId is Guid chosen ? options.FindIndex(g => g.Id == chosen) + 1 : 0;
        var picked = await PadList.ChooseAsync(_app.Window, "Game for " + Path.GetFileName(candidate.Name), choices, selected);
        if (picked < 0) return;
        candidate.GameId = picked == 0 ? null : options[picked - 1].Id;
        Build();
    }

    private void DiscardImportScan()
    {
        if (_importScan != null) SaveImport.Discard(_importScan);
        _importScan = null;
    }

    private async Task PickSavesAsync(bool folder)
    {
        if (_importWorking) return;
        var paths = new List<string>();
        if (folder)
        {
            var folders = await Pick.FoldersAsync(_app.Window, new FolderPickerOpenOptions { Title = "Import saves from a folder" });
            paths.AddRange(folders.Select(f => f.TryGetLocalPath()).OfType<string>());
        }
        else
        {
            var files = await Pick.FilesAsync(_app.Window, new FilePickerOpenOptions { Title = "Import saves", AllowMultiple = true });
            paths.AddRange(files.Select(f => f.TryGetLocalPath()).OfType<string>());
        }
        if (paths.Count == 0) return;
        DiscardImportScan();
        _importWorking = true;
        _importReport = null;
        Build();
        try
        {
            var games = _app.Library.Games.ToList();
            _importScan = await Task.Run(() => SaveImport.Scan(paths, games));
        }
        catch (Exception error)
        {
            Log.Write("save import: " + error);
            _app.Window.ShowToast("The saves couldn't be read: " + error.Message);
        }
        finally
        {
            _importWorking = false;
            Build();
        }
    }

    private async Task ImportChosenAsync()
    {
        if (_importScan is not { } scan || _importWorking) return;
        if (_app.Playing != null) { _app.Window.ShowToast("Close the game first: it writes its save when it closes"); return; }
        var games = _app.Library.Games.ToList();
        var selections = scan.Candidates.Where(c => c.Chosen)
            .Select(c => new SaveImport.Selection(c, games.FirstOrDefault(g => g.Id == (c.Kind.MatchesById ? c.Suggestion : c.GameId)))).ToList();
        if (selections.Count == 0) { _app.Window.ShowToast("Choose a game for at least one save"); return; }
        _importWorking = true;
        Build();
        try
        {
            var prepared = await Task.Run(() => SaveImport.Prepare(selections));
            if (prepared.Items.Count == 0)
            {
                _importReport = SaveImport.Describe(new SaveImport.Report { Skipped = prepared.Skipped });
                return;
            }
            var replacing = prepared.Replacing;
            if (replacing.Count > 0)
            {
                var names = replacing.Take(6).Select(r => r.Game).ToList();
                var text = (replacing.Count == 1 ? "1 save already exists and will be replaced: " : $"{replacing.Count} saves already exist and will be replaced: ")
                    + string.Join(", ", names) + (replacing.Count > names.Count ? " …" : ".") + " Copies of them go to Save Backups first.";
                if (!await TextPrompt.ConfirmAsync(_app.Window, "Replace existing saves?", text, "Replace", "Cancel")) return;
            }
            var report = await Task.Run(() => SaveImport.Commit(prepared));
            _importReport = SaveImport.Describe(report);
            // What went in is done; the list starts again with the next pick.
            DiscardImportScan();
            _app.Window.ShowToast(report.Imported.Count == 1 ? "Imported 1 save" : $"Imported {report.Imported.Count} saves");
        }
        catch (Exception error)
        {
            Log.Write("save import: " + error);
            _importReport = error.Message + "\n\nNothing was replaced.";
        }
        finally
        {
            _importWorking = false;
            Build();
        }
    }
}
