using System.Diagnostics;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// A console played by a whole emulator rather than a libretro core, because none exists for it: Xbox 360 (Xenia
/// Canary) and PlayStation 3 (RPCS3), each built from source in CI at a pinned revision and shipped in
/// emulators\<name>. Kestrel Lab lists the games, keeps their box art and play time, and starts the emulator full screen
/// on the game; the emulator's own menus, saves and controller settings do the rest. Each keeps its data (settings,
/// saves, caches, the PS3 firmware) in Kestrel Lab's data folder, under Emulators\<name>.
public sealed class ExternalEmulator
{
    public static readonly ExternalEmulator Xenia = new(GameSystem.xbox360, "Xenia", "xenia", "xenia_canary.exe");
    public static readonly ExternalEmulator Rpcs3 = new(GameSystem.ps3, "RPCS3", "rpcs3", "rpcs3.exe");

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
        _ => null,
    };

    public string ExePath => Path.Combine(AppContext.BaseDirectory, "emulators", _folder, _exe);
    public bool Available => File.Exists(ExePath);
    public string DataFolder => AppPaths.Ensure(Path.Combine(AppPaths.Root, "Emulators", Name));

    /// Where RPCS3 keeps the firmware it installed (dev_flash), so Kestrel Lab can tell whether there is one.
    public static bool Ps3FirmwareInstalled => File.Exists(Path.Combine(AppPaths.Root, "Emulators", Rpcs3.Name, "dev_flash", "vsh", "module", "vsh.self"));

    /// Why a game can't start yet, in words for the player; null when it can.
    public string? NotReady() => !Available
        ? $"{System.Name()} games need {Name}, which is in the full Kestrel Lab download (the emulators folder next to KestrelLab.exe)."
        : System == GameSystem.ps3 && !Ps3FirmwareInstalled
            ? "PS3 games need the PS3 system software from your own console's update file (PS3UPDAT.PUP). Add it in Settings › System files › PlayStation 3."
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
