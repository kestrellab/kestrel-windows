using System.Diagnostics;
using Kestrel.Controller;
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
    /// Wii U games through Cemu (MPL-2.0), its data in Kestrel Lab's folder (Kestrel Lab's patch: KESTREL_CEMU_DATA).
    public static readonly ExternalEmulator Cemu = new(GameSystem.wiiu, "Cemu", "cemu", "Cemu.exe");
    /// PS Vita games through Vita3K's SDL window (GPL-2.0), its data in Kestrel Lab's folder (KESTREL_VITA3K_DATA).
    public static readonly ExternalEmulator Vita3K = new(GameSystem.vita, "Vita3K", "vita3k", "Vita3K.exe");
    /// Original Xbox games through xemu (QEMU-based, GPL-2.0), with the player's own BIOS, MCPX boot ROM and hard disk
    /// image (XboxFiles); its settings file, EEPROM and logs in Kestrel Lab's data folder (Emulators\xemu).
    public static readonly ExternalEmulator Xemu = new(GameSystem.xbox, "xemu", "xemu", "xemu.exe");
    /// Old iPhone and iPod touch games through touchHLE (MPL-2.0), as iDared 32bit v1.6.0 ships it, in its SDL window;
    /// each game's documents and its settings in Kestrel Lab's data folder (Emulators\touchHLE\Saves\<bundle ID>).
    public static readonly ExternalEmulator TouchHle = new(GameSystem.iphoneOS, "touchHLE", "touchhle", "touchHLE.exe");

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
        GameSystem.wiiu => Cemu,
        GameSystem.vita => Vita3K,
        GameSystem.xbox => Xemu,
        GameSystem.iphoneOS => TouchHle,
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
            GameSystem.xbox when game != null && game.Path.EndsWith(".xbe", StringComparison.OrdinalIgnoreCase) =>
                "xemu plays Xbox disc images (.iso or .xiso), not a game's files in a folder. Make an XISO of this game's folder (extract-xiso does it) and add that.",
            GameSystem.xbox when XboxMissing() is string missing =>
                $"Needs {missing} from your own Xbox: add {(missing.Contains(" and ") ? "them" : "it")} in Settings › System files › Xbox.",
            GameSystem.wiiu when game != null && IsWiiUDisc(game) && !File.Exists(WiiUKeysFile) =>
                "Needs keys: Wii U disc images (WUD, WUX) need keys.txt with your own discs' keys, in Settings › System files › Wii U. Installed games (WUA, RPX) don't.",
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
            if (HostedControls.LichiiPadMap(ControlProfiles.Load(), System, game.Id) is string padmap) info.Environment["KESTREL_PADMAP"] = padmap;
            // The game's Game settings, as a config file of its own (written fresh each start; Lichii fills in the rest).
            info.ArgumentList.Add("-c");
            info.ArgumentList.Add(GameConfig(game, "ini", EmulatorOptions.LichiiConfig(game)));
            info.ArgumentList.Add("-g");
            info.ArgumentList.Add(game.Path);
        }
        else if (System == GameSystem.wiiu)
        {
            // Cemu keeps settings, the emulated storage (mlc01), shader caches and keys.txt in the data folder; player 1
            // is the first controller unless the player made a profile in Cemu (Kestrel Lab's patches).
            // A settings file from the start: without one Cemu opens its "Getting started" window first.
            var settings = Path.Combine(DataFolder, "settings.xml");
            if (!File.Exists(settings)) File.WriteAllText(settings, "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<content>\n</content>\n");
            try { EmulatorOptions.ApplyCemu(game, settings); }
            catch (Exception error) { Log.Write("cemu settings: " + error.Message); }
            info.Environment["KESTREL_CEMU_DATA"] = DataFolder;
            // The game's Screens and Swap screens (cemu-0004-kestrel-screens.patch).
            if (EmulatorOptions.CemuScreens(game) is string screens) info.Environment["KESTREL_CEMU_SCREENS"] = screens;
            info.Environment["KESTREL_AUTOMAP"] = "1";
            info.ArgumentList.Add("-g");
            info.ArgumentList.Add(game.Path);
        }
        else if (System == GameSystem.xbox)
        {
            // xemu reads everything from the settings file it is given (written fresh each start, so a run never
            // carries another's paths); without -config_path it would use %APPDATA%\xemu or a file beside the exe.
            info.ArgumentList.Add("-config_path");
            info.ArgumentList.Add(WriteXemuConfig());
            info.ArgumentList.Add("-dvd_path");
            info.ArgumentList.Add(game.Path);
        }
        else if (System == GameSystem.iphoneOS)
        {
            // touchHLE keeps Saves\, Options.txt and Log.txt in its working folder, and finds dylibs\ and fonts\
            // beside its exe (Kestrel Lab's patch). An .app folder is opened as the folder.
            info.WorkingDirectory = DataFolder;
            info.ArgumentList.Add(ConsoleFolders.IsIphoneApp(game.Path) ? Path.GetDirectoryName(game.Path)! : game.Path);
            // A PC screen is big: a game made for the iPad too runs as one (768 x 1024; touchHLE ignores this for a game
            // that isn't). No --scale-hack: games that size their scene by the screen draw it zoomed in (Flappy Bird
            // showed only its ground).
            info.ArgumentList.Add("--device-family=ipad");
            // Scaled to fit the window Kestrel Lab gives it, like full screen, while staying an ordinary window
            // (touchhle-0005-kestrel-fit-window.patch); without it the game sat at its own size in a corner.
            info.ArgumentList.Add("--fullscreen");
            info.Environment["KESTREL_FIT_WINDOW"] = "1";
        }
        else if (System == GameSystem.vita)
        {
            // Vita3K keeps its config, the emulated drives (fs\ux0...) and caches in the data folder. A VPK is installed
            // the first time; after that the installed game starts by its title ID. -w: Kestrel Lab's settings, not
            // whatever the last run saved.
            info.Environment["KESTREL_VITA3K_DATA"] = DataFolder;
            // The game's touch input and language (Game settings, Game language).
            try { EmulatorOptions.ApplyVita3K(game, DataFolder, info.Environment); }
            catch (Exception error) { Log.Write("vita3k settings: " + error.Message); }
            info.ArgumentList.Add("--frontend");
            info.ArgumentList.Add("sdl");
            info.ArgumentList.Add("-w");
            if (VitaTitleId(game.Path) is string title && Directory.Exists(Path.Combine(DataFolder, "fs", "ux0", "app", title)))
            {
                info.ArgumentList.Add("-r");
                info.ArgumentList.Add(title);
            }
            else info.ArgumentList.Add(game.Path);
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

    /// The player's Xbox files that are still missing, in words ("the BIOS and the MCPX boot ROM"); null when none is.
    private static string? XboxMissing()
    {
        var missing = new[] { ("xboxBIOS", "the BIOS"), ("xboxMCPX", "the MCPX boot ROM"), ("xboxHDD", "a hard disk image") }
            .Where(f => !XboxFiles.Installed(f.Item1)).Select(f => f.Item2).ToList();
        return missing.Count switch
        {
            0 => null,
            1 => missing[0],
            _ => string.Join(", ", missing.Take(missing.Count - 1)) + " and " + missing[^1],
        };
    }

    /// xemu.toml in its data folder: the player's files, its EEPROM (xemu makes one there if there is none), no update
    /// check (on by default, it asks GitHub), no welcome window or menu bar (Kestrel Lab has the pause card), and its
    /// window not full screen (Kestrel Lab takes it in). xemu fills in every other setting with its default.
    private static string WriteXemuConfig()
    {
        static string Toml(string text) => text.Contains('\'') || text.Any(char.IsControl)
            ? "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""
            : "'" + text + "'";
        var folder = AppPaths.Ensure(XboxFiles.Folder);
        var config = new global::System.Text.StringBuilder()
            .AppendLine("[general]")
            .AppendLine("show_welcome = false")
            .AppendLine("updates.check = false")
            .AppendLine()
            .AppendLine("[display.window]")
            .AppendLine("fullscreen_on_startup = false")
            .AppendLine()
            .AppendLine("[display.ui]")
            .AppendLine("show_menubar = false")
            .AppendLine("show_notifications = false")
            .AppendLine()
            .AppendLine("[sys.files]")
            .AppendLine($"flashrom_path = {Toml(XboxFiles.FileFor("xboxBIOS")!)}")
            .AppendLine($"bootrom_path = {Toml(XboxFiles.FileFor("xboxMCPX")!)}")
            .AppendLine($"hdd_path = {Toml(XboxFiles.FileFor("xboxHDD")!)}")
            .AppendLine($"eeprom_path = {Toml(Path.Combine(folder, "eeprom.bin"))}")
            .ToString();
        var file = Path.Combine(folder, "xemu.toml");
        File.WriteAllText(file, config);
        return file;
    }

    /// Where Cemu reads the disc keys (keys.txt in its portable folder).
    public static string WiiUKeysFile => Path.Combine(AppPaths.Root, "Emulators", Cemu.Name, "keys.txt");

    private static bool IsWiiUDisc(Game game) =>
        Path.GetExtension(game.Path).ToLowerInvariant() is ".wud" or ".wux";

    /// A VPK's title ID (PCSE00000...), from sce_sys/param.sfo; for a game installed from a package (VitaPackages), the
    /// folder of its ux0\app\<title ID>\eboot.bin; null when it can't be read.
    public static string? VitaTitleId(string vpk)
    {
        if (Path.GetFileName(vpk).Equals("eboot.bin", StringComparison.OrdinalIgnoreCase)
            && Path.GetDirectoryName(vpk) is string installed
            && Path.GetFileName(Path.GetDirectoryName(installed) ?? "").Equals("app", StringComparison.OrdinalIgnoreCase))
            return Path.GetFileName(installed);
        try
        {
            using var zip = global::System.IO.Compression.ZipFile.OpenRead(vpk);
            var entry = zip.GetEntry("sce_sys/param.sfo");
            if (entry == null || entry.Length > 1 << 20) return null;
            using var stream = entry.Open();
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return SfoValue(memory.ToArray(), "TITLE_ID");
        }
        catch (Exception) { return null; }
    }

    /// A string value of a PSF (param.sfo): its header, then 16-byte entries pointing into a key table and a data table.
    private static string? SfoValue(byte[] sfo, string key)
    {
        if (sfo.Length < 20 || sfo[0] != 0 || sfo[1] != (byte)'P' || sfo[2] != (byte)'S' || sfo[3] != (byte)'F') return null;
        var keys = BitConverter.ToInt32(sfo, 8);
        var data = BitConverter.ToInt32(sfo, 12);
        var count = BitConverter.ToInt32(sfo, 16);
        for (var i = 0; i < count && 20 + i * 16 + 16 <= sfo.Length; i++)
        {
            var at = 20 + i * 16;
            var keyStart = keys + BitConverter.ToUInt16(sfo, at);
            var keyEnd = Array.IndexOf(sfo, (byte)0, keyStart);
            if (keyStart >= sfo.Length || keyEnd < 0 || global::System.Text.Encoding.ASCII.GetString(sfo, keyStart, keyEnd - keyStart) != key) continue;
            var length = BitConverter.ToInt32(sfo, at + 4);
            var offset = data + BitConverter.ToInt32(sfo, at + 12);
            if (offset < 0 || length <= 0 || offset + length > sfo.Length) return null;
            var value = global::System.Text.Encoding.UTF8.GetString(sfo, offset, length).TrimEnd('\0');
            return value.Length is >= 4 and <= 16 && value.All(char.IsLetterOrDigit) ? value : null;
        }
        return null;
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

    /// The PS Vita system software Vita3K installed (its vs0 drive), so Kestrel Lab can tell whether there is one.
    public static bool VitaFirmwareInstalled
    {
        get
        {
            var vs0 = Path.Combine(AppPaths.Root, "Emulators", Vita3K.Name, "fs", "vs0");
            return Directory.Exists(vs0) && Directory.EnumerateFiles(vs0, "*", SearchOption.AllDirectories).Take(20).Count() >= 20;
        }
    }

    /// Installs the player's PS Vita system software (PSVUPDAT.PUP, or the font package PSP2UPDAT.PUP) with Vita3K's own
    /// installer, without its window. Blocks until done, so call it off the window's thread.
    public static void InstallVitaFirmware(string pup)
    {
        if (!Vita3K.Available) throw new InvalidOperationException(Vita3K.NotReady());
        var info = new ProcessStartInfo(Vita3K.ExePath) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(Vita3K.ExePath)! };
        info.Environment["KESTREL_VITA3K_DATA"] = Vita3K.DataFolder;
        info.ArgumentList.Add("--firmware");
        info.ArgumentList.Add(pup);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Vita3K didn't start.");
        if (!process.WaitForExit(TimeSpan.FromMinutes(10))) { try { process.Kill(entireProcessTree: true); } catch (Exception) { } }
        Log.Write($"Vita3K firmware install: exit {(process.HasExited ? process.ExitCode : -1)}");
        if (!VitaFirmwareInstalled) throw new InvalidDataException("Vita3K couldn't install that file. Add PSVUPDAT.PUP, the PS Vita system update file from your own console.");
    }

    /// Installs the player's Wii U disc keys (keys.txt) where Cemu reads them.
    public static void InstallWiiUKeys(string file)
    {
        var text = File.ReadAllText(file);
        if (!global::System.Text.RegularExpressions.Regex.IsMatch(text, "(?im)^\\s*[0-9a-f]{32}\\b"))
            throw new InvalidDataException("That isn't a Wii U keys.txt: each line starts with a 32-digit key.");
        Directory.CreateDirectory(Path.GetDirectoryName(WiiUKeysFile)!);
        File.Copy(file, WiiUKeysFile, overwrite: true);
    }

    /// Installs the player's Switch firmware (a ZIP or folder of its .nca files, or a game card's update) with Ryujinx's
    /// own installer, inside Kestrel Lab. Blocks until done, so call it off the window's thread.
    public static void InstallSwitchFirmware(string source) => SwitchHost.InstallFirmware(source);

    public static void RemoveSwitchFirmware() => SwitchHost.RemoveFirmware();
}
