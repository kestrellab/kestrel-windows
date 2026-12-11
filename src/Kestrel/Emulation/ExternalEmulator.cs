using System.Diagnostics;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// A console played by a whole emulator rather than a libretro core, because none exists for it. Nintendo Switch is
/// Ryujinx, run inside Kestrel Lab's own process (SwitchHost). Xbox 360 (Xenia Canary), PlayStation 3 (RPCS3) and
/// Switch 2 (Lichii) are C++ programs, each built from source in CI at a pinned revision and shipped in
/// emulators\<name>; until they can run in-process too, Kestrel Lab starts them hidden and puts their game window inside
/// its own (HostedWindowGame), with its pause card over them. Each keeps its data (settings, saves, caches, firmware and
/// keys) in Kestrel Lab's data folder, under Emulators\<name>.
public sealed class ExternalEmulator
{
    public static readonly ExternalEmulator Xenia = new(GameSystem.xbox360, "Xenia", "xenia", "xenia_canary.exe");
    public static readonly ExternalEmulator Rpcs3 = new(GameSystem.ps3, "RPCS3", "rpcs3", "rpcs3.exe");
    /// In-process: SwitchHost and SwitchGame. Listed here for its data folder and what it needs.
    public static readonly ExternalEmulator Ryujinx = new(GameSystem.nintendoSwitch, "Ryujinx", "ryujinx", "Kestrel.RyujinxHost.dll") { InProcess = true };
    /// Experimental: Switch 2 games through Lichii's command-line build (no Qt window), GPL-3.0.
    public static readonly ExternalEmulator Lichii = new(GameSystem.nintendoSwitch2, "Lichii", "lichii", "lichii-cmd.exe");

    public GameSystem System { get; }
    public string Name { get; }
    /// Runs inside Kestrel Lab (Ryujinx): Kestrel Lab's controller settings, seats and pause card.
    public bool InProcess { get; private init; }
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

    /// The player's Switch keys and firmware, where Ryujinx reads them (Lichii gets a copy of the keys).
    public static string SwitchKeysFile => SwitchHost.SwitchKeysFile;
    public static string SwitchTitleKeysFile => SwitchHost.SwitchTitleKeysFile;
    public static bool SwitchFirmwareInstalled => SwitchHost.FirmwareInstalled;

    private static bool Decrypted(Game? game) =>
        game != null && (SwitchHost.IsHomebrew(game.Path) || game.Path.EndsWith(".nup", StringComparison.OrdinalIgnoreCase)); // NUP holds its programs decrypted

    /// What's missing before a game can start (keys, firmware, the emulator itself), in words for the player; null
    /// when nothing is. Checked before anything starts, so no emulator ever sits on an error of its own. (Game is null:
    /// why none can.)
    public string? NotReady(Game? game = null)
    {
        if (InProcess) return SwitchHost.Missing(game);
        if (!Available) return $"{System.Name()} games need {Name}, which is in the full Kestrel Lab download (the emulators folder next to KestrelLab.exe).";
        return System switch
        {
            GameSystem.ps3 when !Ps3FirmwareInstalled =>
                "Needs firmware: add the PS3 system software from your own console's update file (PS3UPDAT.PUP) in Settings › System files › PlayStation 3.",
            GameSystem.nintendoSwitch2 when !File.Exists(SwitchKeysFile) && !Decrypted(game) =>
                "Needs keys: add prod.keys from your own Switch in Settings › System files › Nintendo Switch.",
            _ => null,
        };
    }

    /// Starts the game hidden and windowed (Kestrel Lab adopts its window), with no network services from Kestrel Lab
    /// (Xenia's Discord presence is off; RPCS3 is built without it; Lichii keeps airplane mode on).
    public Process Start(Game game)
    {
        if (InProcess) throw new InvalidOperationException("Ryujinx runs inside Kestrel Lab.");
        var info = new ProcessStartInfo(ExePath)
        {
            UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(ExePath)!, WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = false, RedirectStandardError = false,
        };
        if (System == GameSystem.xbox360)
        {
            info.ArgumentList.Add($"--storage_root={DataFolder}");
            info.ArgumentList.Add("--discord=false");
            info.ArgumentList.Add("--fullscreen=false");
            info.ArgumentList.Add("--show_profiler=false");
            foreach (var argument in EmulatorOptions.XeniaArguments(game)) info.ArgumentList.Add(argument);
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
            // The game's Game settings, as a config file of its own (written fresh each start; Lichii fills in the rest).
            info.ArgumentList.Add("-c");
            info.ArgumentList.Add(GameConfig(game, "ini", EmulatorOptions.LichiiConfig(game)));
            info.ArgumentList.Add("-g");
            info.ArgumentList.Add(game.Path);
        }
        else
        {
            PrepareRpcs3();
            info.Environment["RPCS3_CONFIG_DIR"] = DataFolder + Path.DirectorySeparatorChar;
            info.ArgumentList.Add("--no-gui");
            info.ArgumentList.Add("--allow-any-location");
            // The game's Game settings, which RPCS3 applies over its own config.
            info.ArgumentList.Add("--config");
            info.ArgumentList.Add(GameConfig(game, "yml", EmulatorOptions.Rpcs3Config(game)));
            info.ArgumentList.Add(game.Path);
        }
        Log.Write($"start {Name}: {info.FileName} {string.Join(' ', info.ArgumentList)}");
        return Process.Start(info) ?? throw new InvalidOperationException($"{Name} didn't start.");
    }

    /// Writes one game's settings file in the emulator's data folder and returns its path.
    private string GameConfig(Game game, string extension, string text)
    {
        var file = Path.Combine(AppPaths.Ensure(Path.Combine(DataFolder, "kestrel-games")), $"{game.Id}.{extension}");
        File.WriteAllText(file, text);
        return file;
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
        if (!process.WaitForExit(TimeSpan.FromMinutes(10))) { try { process.Kill(entireProcessTree: true); } catch (Exception) { } }
        Log.Write($"RPCS3 firmware install: exit {(process.HasExited ? process.ExitCode : -1)}");
        if (!Ps3FirmwareInstalled) throw new InvalidDataException("RPCS3 couldn't install that file. Add PS3UPDAT.PUP, the PS3 system update file from your own console.");
    }

    /// Installs the player's Switch firmware (a ZIP or folder of its .nca files, or a game card's update) with Ryujinx's
    /// own installer, inside Kestrel Lab. Blocks until done, so call it off the window's thread.
    public static void InstallSwitchFirmware(string source) => SwitchHost.InstallFirmware(source);

    public static void RemoveSwitchFirmware() => SwitchHost.RemoveFirmware();
}
