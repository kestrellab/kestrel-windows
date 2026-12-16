using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Kestrel.Design;
using Kestrel.Models;

namespace Kestrel.Views;

/// Settings › Display › Skins (the iPhone's SkinPickerView, its imported skins): for each console, Default (the game as
/// it always looks) or one of the player's own Delta skins, with a preview of each; Add a skin… takes `.deltaskin` and
/// `.manicskin` files, as Add files and dropping them on the window do. Kestrel Lab doesn't include or download any.
public sealed partial class SettingsView
{
    public const string SkinsPage = "Skins";

    private GameSystem? _skinSystem;
    private string? _skinNote;
    /// The skin whose Delete was chosen once; choosing it again deletes it.
    private string? _skinDeleting;

    /// The main page's row: how many consoles play in a skin.
    private static string SkinSummary()
    {
        var chosen = DeltaSkin.SkinSystems.Count(system => SkinStore.Chosen(system) != null);
        return chosen == 0 ? "Default" : chosen == 1 ? "1 console" : $"{chosen} consoles";
    }

    private void BuildSkins(StackPanel form)
    {
        var systems = DeltaSkin.SkinSystems;
        // First the console of a chosen skin, else one that has skins, else the GBA.
        _skinSystem ??= systems.Where(s => SkinStore.Chosen(s) != null).Concat(systems.Where(s => SkinStore.SkinsFor(s).Count > 0))
            .Select(s => (GameSystem?)s).FirstOrDefault() ?? GameSystem.gba;
        var system = _skinSystem.Value;

        string Label(GameSystem s) => SkinStore.SkinsFor(s).Count is var n && n > 0 ? $"{s.Name()} ({n})" : s.Name();
        var console = new ComboBox { ItemsSource = systems.Select(Label).ToArray(), MinWidth = 200, SelectedIndex = Math.Max(0, Array.IndexOf(systems, system)) };
        console.SelectionChanged += (_, _) =>
        {
            if (console.SelectedIndex < 0 || systems[console.SelectedIndex] == _skinSystem) return;
            _skinSystem = systems[console.SelectedIndex];
            _skinDeleting = null;
            Dispatcher.UIThread.Post(Build);
        };
        form.Children.Add(Section(null,
            "A skin is a frame round the game: its artwork fills the window and the game plays in its screen. Clicking one of its buttons presses that button; the keyboard and controllers work as always. Skins are made for phones, so a skin's landscape layout is used when it has one.",
            Row("Console", console, () => console.SelectedIndex = (console.SelectedIndex + 1) % systems.Length, Icons.Controller)));

        Control Tick(bool on) => KTheme.Icon(Icons.Check, 14, new SolidColorBrush(KTheme.V)).With(i => i.Opacity = on ? 1 : 0);
        var skins = SkinStore.SkinsFor(system);
        var selection = SkinStore.Selection(system);
        var rows = new List<Control>
        {
            Row("Default", Tick(SkinStore.Chosen(system) == null), () => { SkinStore.Select(system, null); Build(); }),
        };
        foreach (var skin in skins)
        {
            var on = selection == "import:" + skin.Id;
            rows.Add(Row(skin.Name, UI.HStack(12, Preview(skin), Tick(on)), () => { SkinStore.Select(system, skin.Id); Build(); }, Icons.Photo));
        }
        form.Children.Add(Section($"{system.Name()} skins",
            skins.Count == 0
                ? $"Add a .deltaskin or .manicskin file made for {system.Name()}. Skins made by the community belong to their authors, so Kestrel Lab doesn't include any."
                : "Default shows the game as it always looks.",
            rows.ToArray()));

        form.Children.Add(Section(null, _skinNote,
            Row("Add a skin…", null, () => _ = AddSkinsAsync(), Icons.Plus),
            Row("Open the Skins folder", KTheme.Icon(Icons.Folder, 14), () => OpenFolder(AppPaths.Ensure(SkinStore.Folder)))));

        if (skins.Count > 0)
            form.Children.Add(Section(null, _skinDeleting != null ? "Choose Delete again to delete the skin. It can't be undone." : null,
                skins.Select(skin => Row(_skinDeleting == skin.Id ? $"Delete {skin.Name}? Choose again to delete" : $"Delete {skin.Name}", null, () =>
                {
                    if (_skinDeleting != skin.Id) { _skinDeleting = skin.Id; Build(); return; }
                    _skinDeleting = null;
                    SkinStore.Delete(skin);
                    _skinNote = $"Deleted {skin.Name}.";
                    Build();
                }, Icons.Trash)).ToArray()));
    }

    /// The skin's picture as the PC shows it (its landscape layout when it has one), small.
    private static Control Preview(DeltaSkin skin)
    {
        var image = new Image { Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
        if (skin.PlayLayout is { } layout) _ = ShowPreviewAsync(image, layout.Image);
        return new Border
        {
            Width = 120, Height = 68, Margin = new Thickness(0, 6), CornerRadius = new CornerRadius(8), ClipToBounds = true,
            Background = Brushes.Black, Child = image, IsHitTestVisible = false,
        };
    }

    private static async Task ShowPreviewAsync(Image image, string path)
    {
        var bitmap = await SkinImages.PreviewAsync(path, 360);
        Dispatcher.UIThread.Post(() => image.Source = bitmap);
    }

    private async Task AddSkinsAsync()
    {
        var picked = await Pick.FilesAsync(_app.Window, new FilePickerOpenOptions
        {
            Title = "Add a skin",
            AllowMultiple = true,
            FileTypeFilter = new[] { new FilePickerFileType("Delta skins") { Patterns = SkinStore.Extensions.Select(ext => "*." + ext).ToArray() } },
        });
        var paths = picked.Select(p => p.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count == 0) return;
        var names = new List<string>();
        var problems = new List<string>();
        DeltaSkin? last = null;
        foreach (var path in paths)
        {
            try
            {
                var skin = await Task.Run(() => SkinStore.Import(path));
                names.Add(skin.Name);
                last = skin;
            }
            catch (Exception error)
            {
                Log.Write($"skins: {Path.GetFileName(path)}: {error.Message}");
                problems.Add(error is SkinStore.ImportException ? error.Message : "That file isn't a skin Kestrel Lab can read.");
            }
        }
        _skinNote = string.Join(" ", (names.Count > 0 ? new[] { $"Added {string.Join(", ", names)}." } : Array.Empty<string>()).Concat(problems));
        // The page turns to the console of the skin just added.
        if (last != null && _skinSystem is GameSystem shown && !last.Systems.Contains(shown)) _skinSystem = last.Systems[0];
        Build();
    }
}
