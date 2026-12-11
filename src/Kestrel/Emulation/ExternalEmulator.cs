using System.Diagnostics;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// A console played by a whole emulator rather than a libretro core, because none exists for it: Xbox 360 (Xenia
/// Canary), PlayStation 3 (RPCS3) and Nintendo Switch (Ryujinx), each built from source in CI at a pinned revision and shipped in
/// emulators\<name>. Kestrel Lab lists the games, keeps their box art and play time, and starts the emulator full screen
/// on the game; the emulator's own menus, saves and controller settings do the rest. Each keeps its data (settings,
/// saves, caches, firmware and keys) in Kestrel Lab's data folder, under Emulators\<name>.
public sealed class ExternalEmulator
{
    public static readonly ExternalEmulator Xenia = new(GameSystem.xbox360, "Xenia", "xenia", "xenia_canary.exe");
    public static readonly ExternalEmulator Rpcs3 = new(GameSystem.ps3, "RPCS3", "rpcs3", "rpcs3.exe");
    public static readonly ExternalEmulator Ryujinx = new(GameSystem.nintendoSwitch, "Ryujinx", "ryujinx", "Ryujinx.exe");
    /// Experimental: Switch 2 games through Lichii's command-line build (no Qt window), GPL-3.0.
    public static readonly ExternalEmulator Lichii = new(GameSystem.nintendoSwitch2, "Lichii", "lichii", "lichii-cmd.exe");

    public GameSystem System { get; }
    public string Name { get; }
    private readonly string _folder;
    private readonly string _exe;

    private ExternalEmulator(GameSystem system, string name, string folder, string exe)
    {
        System = system;
        Name = name;
        _folder = folder;
        _exe = exe;
    }

    public static ExternalEmulator? For(GameSystem system) => system switch
    {
        GameSystem.xbox360 => Xenia,
        GameSystem.ps3 => Rpcs3,
        GameSystem.nintendoSwitch => Ryujinx,
        GameSystem.nintendoSwitch2 => Lichii,
        _ => null,
    };

    public string ExePath => Path.Combine(AppContext.BaseDirectory, "emulators", _folder, _exe);
    public bool Available => File.Exists(ExePath);
    public string DataFolder => AppPaths.Ensure(Path.Combine(AppPaths.Root, "Emulators", Name));

    /// Where RPCS3 keeps the firmware it installed (dev_flash), so Kestrel Lab can tell whether there is one.
    public static bool Ps3FirmwareInstalled => File.Exists(Path.Combine(AppPaths.Root, "Emulators", Rpcs3.Name, "dev_flash", "vsh", "module", "vsh.self"));

    /// Ryujinx's own folders in Kestrel Lab's data folder (its -r root), without creating them.
    private static string RyujinxRoot => Path.Combine(AppPaths.Root, "Emulators", "Ryujinx");
    /// The player's Switch keys, where Ryujinx reads them.
    public static string SwitchKeysFile => Path.Combine(RyujinxRoot, "system", "prod.keys");
    public static string SwitchTitleKeysFile => Path.Combine(RyujinxRoot, "system", "title.keys");
    private static string SwitchFirmwareFolder => Path.Combine(RyujinxRoot, "bis", "system", "Contents", "registered");
    /// Whether Ryujinx has firmware installed (it keeps one folder per .nca there).
    public static bool SwitchFirmwareInstalled => Directory.Exists(SwitchFirmwareFolder) && Directory.EnumerateFileSystemEntries(SwitchFirmwareFolder).Any();

    /// Why a game can't start yet, in words for the player; null when it can. (Game is null: why none can.)
    public string? NotReady(Game? game = null) => !Available
        ? $"{System.Name()} games need {Name}, which is in the full Kestrel Lab download (the emulators folder next to KestrelLab.exe)."
        : System == GameSystem.ps3 && !Ps3FirmwareInstalled
            ? "PS3 games need the PS3 system software from your own console's update file (PS3UPDAT.PUP). Add it in Settings › System files › PlayStation 3."
            // Homebrew (.nro) runs without keys, as on the iPhone.
            : System is GameSystem.nintendoSwitch or GameSystem.nintendoSwitch2 && !File.Exists(SwitchKeysFile) && !(game?.Path.EndsWith(".nro", StringComparison.OrdinalIgnoreCase) ?? false)
                && !(game?.Path.EndsWith(".nup", StringComparison.OrdinalIgnoreCase) ?? false) // NUP holds its programs decrypted
                ? "Switch games need the keys from your own Switch (prod.keys). Add them in Settings › System files › Nintendo Switch."
                : null;

    /// Starts the game full screen. The emulator gets no network services from Kestrel Lab (Xenia's Discord
    /// presence is off; RPCS3 is built without it).
    public Process Start(Game game)
    {
        var info = new ProcessStartInfo(ExePath) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(ExePath)! };
        if (System == GameSystem.xbox360)
        {
            info.ArgumentList.Add($"--storage_root={DataFolder}");
            info.ArgumentList.Add("--discord=false");
            info.ArgumentList.Add("--fullscreen=true");
            info.ArgumentList.Add(game.Path);
        }
        else if (System == GameSystem.nintendoSwitch)
        {
            OfferSwitchUpdate(game);
            OfferSwitchDlc(game);
            info.ArgumentList.Add("-r");
            info.ArgumentList.Add(DataFolder);
            info.ArgumentList.Add("--fullscreen");
            info.ArgumentList.Add(game.Path);
        }
        else if (System == GameSystem.nintendoSwitch2)
        {
            // Lichii keeps everything under %APPDATA%\lichii unless told otherwise; here it's Kestrel Lab's data
            // folder. It reads the same prod.keys and title.keys the player added for the Switch. Airplane mode and
            // the Nextendo redirect keep their safe defaults (on and off): Kestrel Lab writes no network settings.
            info.Environment["EDEN_APPDATA_ROAMING"] = DataFolder;
            var keys = AppPaths.Ensure(Path.Combine(DataFolder, "lichii", "keys"));
            foreach (var file in new[] { SwitchKeysFile, SwitchTitleKeysFile })
                if (File.Exists(file)) File.Copy(file, Path.Combine(keys, Path.GetFileName(file)), overwrite: true);
            info.Environment["KESTREL_AUTOMAP"] = "1"; // player 1 on the first controller (Kestrel Lab's patch)
            info.ArgumentList.Add("--fullscreen");
            info.ArgumentList.Add("-g");
            info.ArgumentList.Add(game.Path);
        }
        else
        {
            PrepareRpcs3();
            info.Environment["RPCS3_CONFIG_DIR"] = DataFolder + Path.DirectorySeparatorChar;
            info.ArgumentList.Add("--no-gui");
            info.ArgumentList.Add("--fullscreen");
            info.ArgumentList.Add("--allow-any-location");
            info.ArgumentList.Add(game.Path);
        }
        Log.Write($"start {Name}: {info.FileName} {string.Join(' ', info.ArgumentList)}");
        return Process.Start(info) ?? throw new InvalidOperationException($"{Name} didn't start.");
    }

    /// The first time: player 1 on the first XInput controller (RPCS3 otherwise starts on the keyboard).
    private void PrepareRpcs3()
    {
        var input = Path.Combine(DataFolder, "config", "input_configs", "global", "Default.yml");
        if (File.Exists(input)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(input)!);
        File.WriteAllText(input, "Player 1 Input:\n  Handler: XInput\n  Device: XInput Pad #1\n");
    }

    /// Installs the player's PS3 system software (PS3UPDAT.PUP) with RPCS3's own installer, without its window.
    /// Blocks until done, so call it off the window's thread.
    public static void InstallPs3Firmware(string pup)
    {
        if (!Rpcs3.Available) throw new InvalidOperationException(Rpcs3.NotReady());
        var info = new ProcessStartInfo(Rpcs3.ExePath) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(Rpcs3.ExePath)! };
        info.Environment["RPCS3_CONFIG_DIR"] = Rpcs3.DataFolder + Path.DirectorySeparatorChar;
        info.ArgumentList.Add("--headless");
        info.ArgumentList.Add("--installfw");
        info.ArgumentList.Add(pup);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("RPCS3 didn't start.");
        if (!process.WaitForExit(TimeSpan.FromMinutes(10))) { try { process.Kill(); } catch (Exception) { } }
        Log.Write($"RPCS3 firmware install: exit {(process.HasExited ? process.ExitCode : -1)}");
        if (!Ps3FirmwareInstalled) throw new InvalidDataException("RPCS3 couldn't install that file. Add PS3UPDAT.PUP, the PS3 system update file from your own console.");
    }

    /// Hands Ryujinx the newest update file found beside the game (games\<title id>\updates.json, as its own Manage
    /// Updates writes it), unless the player already chose one there.
    /// DLC beside the game or added by hand, for Ryujinx (games\<id>\dlc.json, as its DLC manager writes it). Each DLC
    /// file is listed with its content NCA and the DLC's ID from its ticket; a file of several DLC can't be split without
    /// decrypting it, so it is left for Ryujinx's own DLC manager. Entries the player already has are kept.
    private void OfferSwitchDlc(Game game)
    {
        try
        {
            var files = SwitchContent.DlcFor(game.Path);
            if (files.Count == 0 || SwitchContent.TitleId(game.Path) is not ulong id) return;
            var file = Path.Combine(DataFolder, "games", id.ToString("x16"), "dlc.json");
            var list = File.Exists(file)
                ? global::System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file)) as global::System.Text.Json.Nodes.JsonArray ?? new()
                : new global::System.Text.Json.Nodes.JsonArray();
            var known = list.Select(entry => entry?["path"]?.GetValue<string>()).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            var added = 0;
            foreach (var dlc in files.Where(f => !known.Contains(f)))
            {
                var ids = SwitchContent.TitleIds(dlc);
                var ncas = SwitchContent.Entries(dlc).Where(n => n.EndsWith(".nca", StringComparison.OrdinalIgnoreCase) && !n.EndsWith(".cnmt.nca", StringComparison.OrdinalIgnoreCase)).ToList();
                if (ids.Count != 1 || ncas.Count != 1) { Log.Write($"Switch DLC: {Path.GetFileName(dlc)} holds {ids.Count} DLC in {ncas.Count} files; add it in Ryujinx's DLC manager"); continue; }
                list.Add(new global::System.Text.Json.Nodes.JsonObject
                {
                    ["path"] = dlc,
                    ["dlc_nca_list"] = new global::System.Text.Json.Nodes.JsonArray(new global::System.Text.Json.Nodes.JsonObject
                    {
                        ["path"] = "/" + ncas[0], ["title_id"] = ids[0], ["is_enabled"] = true,
                    }),
                });
                added++;
            }
            if (added == 0) return;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, list.ToJsonString());
            Log.Write($"Ryujinx DLC for {game.Title}: {added} added");
        }
        catch (Exception error) { Log.Write("Switch DLC: " + error.Message); }
    }

    private void OfferSwitchUpdate(Game game)
    {
        try
        {
            var updates = SwitchContent.UpdatesFor(game.Path);
            if (updates.Count == 0 || SwitchContent.TitleId(game.Path) is not ulong id) return;
            var file = Path.Combine(DataFolder, "games", id.ToString("x16"), "updates.json");
            if (File.Exists(file))
            {
                using var existing = global::System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
                if (existing.RootElement.TryGetProperty("selected", out var chosen) && chosen.GetString() is { Length: > 0 } path && File.Exists(path)) return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var json = global::System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object> { ["selected"] = updates[0], ["paths"] = updates });
            File.WriteAllText(file, json);
            Log.Write($"Ryujinx update for {game.Title}: {Path.GetFileName(updates[0])}");
        }
        catch (Exception error) { Log.Write("Switch update: " + error.Message); }
    }

    /// Installs the player's Switch firmware (a ZIP or folder of its .nca files, or a game card's update) with
    /// Ryujinx's own installer, without its window: the patched build's --kestrel-install-firmware, which checks it
    /// with the keys first. Blocks until done, so call it off the window's thread.
    public static void InstallSwitchFirmware(string source)
    {
        if (!Ryujinx.Available) throw new InvalidOperationException(Ryujinx.NotReady());
        if (!File.Exists(SwitchKeysFile)) throw new InvalidDataException("Add your prod.keys first. Ryujinx needs them to read the firmware.");
        var info = new ProcessStartInfo(Ryujinx.ExePath)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true,
            WorkingDirectory = Path.GetDirectoryName(Ryujinx.ExePath)!,
        };
        info.ArgumentList.Add("--kestrel-install-firmware");
        info.ArgumentList.Add(source);
        info.ArgumentList.Add("-r");
        info.ArgumentList.Add(Ryujinx.DataFolder);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Ryujinx didn't start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(10))) { try { process.Kill(); } catch (Exception) { } }
        var code = process.HasExited ? process.ExitCode : -1;
        Log.Write($"Ryujinx firmware install: exit {code} {output.Result.Trim()} {error.Result.Trim()}");
        if (code == 0 && SwitchFirmwareInstalled) return;
        throw new InvalidDataException(code == 2
            ? "That isn't Switch firmware these keys can read. Add a ZIP or folder of your Switch's firmware (.nca files), dumped with the prod.keys you added."
            : "Ryujinx couldn't install that firmware" + (error.Result.Trim() is { Length: > 0 } why ? ": " + why : "."));
    }

    public static void RemoveSwitchFirmware()
    {
        try { Directory.Delete(SwitchFirmwareFolder, recursive: true); } catch (IOException) { }
    }

    /// Asks the emulator to close (as its window's close button does), then ends it if it hasn't after a few seconds.
    public static void Close(Process process)
    {
        try
        {
            if (process.HasExited) return;
            process.CloseMainWindow();
            if (!process.WaitForExit(5000)) process.Kill(entireProcessTree: true);
        }
        catch (Exception error) { Log.Write($"closing an emulator: {error.Message}"); }
    }
}
