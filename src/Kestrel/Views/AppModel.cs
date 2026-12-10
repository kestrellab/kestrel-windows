using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using Kestrel.Controller;
using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Views;

/// The app's shared state and its navigation (iOS AppModel): the library, settings, controllers and what is on screen.
public sealed class AppModel
{
    public LibraryStore Library { get; } = LibraryStore.Load();
    public AppSettings Settings { get; } = AppSettings.Load();
    public ControllerManager Pad { get; } = new();
    public MenuAudio Audio { get; }
    public MainWindow Window { get; }

    public AppModel(MainWindow window)
    {
        Window = window;
        Audio = new MenuAudio(() => Settings.SoundLevel);
        Pad.OnCommand = command =>
        {
            if (MenuAudio.CueFor(command) is MenuAudio.Cue cue) Audio.Play(cue);
        };
        Pad.OnMenu = () => Window.TogglePanel();
        Pad.ConnectionChanged += () =>
        {
            if (Settings.Layout == AppSettings.LayoutMode.automatic) Window.ShowHome();
        };
    }

    /// Automatic: the grid while a controller is connected, touch (mouse) otherwise.
    public bool UsesGrid => Settings.Layout == AppSettings.LayoutMode.grid
        || (Settings.Layout == AppSettings.LayoutMode.automatic && Pad.IsConnected);

    public void SetLayout(AppSettings.LayoutMode mode)
    {
        Settings.Layout = mode;
        Settings.Save();
        Window.ShowHome();
    }

    public void CycleLayout() => SetLayout(Settings.Layout switch
    {
        AppSettings.LayoutMode.automatic => AppSettings.LayoutMode.grid,
        AppSettings.LayoutMode.grid => AppSettings.LayoutMode.touch,
        _ => AppSettings.LayoutMode.automatic,
    });

    /// Add games: the player picks a folder of their own games; it is scanned now and on every launch.
    public async Task AddGamesAsync()
    {
        var folders = await Window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Add games",
            AllowMultiple = false,
        });
        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (path == null) return;
        if (!Settings.LibraryFolders.Contains(path, StringComparer.OrdinalIgnoreCase))
        {
            Settings.LibraryFolders.Add(path);
            Settings.Save();
        }
        var added = await Task.Run(() => Library.Scan(path));
        Library.NotifyChanged();
        Window.ShowToast(added == 0 ? "No new games in that folder" : added == 1 ? "Added 1 game" : $"Added {added} games");
        _ = Library.HashMissingAsync();
    }

    /// Rescans every library folder (at launch and from Settings).
    public async Task RescanAsync()
    {
        var folders = Settings.LibraryFolders.ToList();
        var added = await Task.Run(() => folders.Sum(folder => Library.Scan(folder)));
        if (added > 0) Library.NotifyChanged();
        _ = Library.HashMissingAsync();
    }

    public void OpenGame(Game game) => Window.ShowDetail(game);

    public async Task PlayAsync(Game game)
    {
        if (!CoreCatalog.CanPlay(game.System))
        {
            Window.ShowToast($"{game.System.Name()} games can't be played in this build yet");
            return;
        }
        Window.CloseSheet();
        EmulatorSession session;
        try { session = await EmulatorSession.StartAsync(game, Pad); }
        catch (Exception error)
        {
            Window.ShowToast(error.Message);
            return;
        }
        game.LastPlayedAt = DateTime.UtcNow;
        Library.NotifyChanged();
        var started = DateTime.UtcNow;
        var player = new PlayerWindow(this, session);
        player.Closed += (_, _) =>
        {
            game.PlaySeconds += (DateTime.UtcNow - started).TotalSeconds;
            Library.NotifyChanged();
            Window.Aurora.Animating = true;
            Window.Activate();
            Window.ShowHome();
        };
        Window.Aurora.Animating = false;
        player.Show();
    }
}
