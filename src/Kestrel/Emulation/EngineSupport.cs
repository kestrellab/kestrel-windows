using System.Runtime.InteropServices;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// What the game-engine cores need around them (the iPhone's EngineSupport.swift, EngineGames.swift and the engines of
/// ExtrasBatch.swift): the folders they keep their files in, the support files Kestrel Lab ships for them, the file each
/// one is handed and why a game can't start. The options they start with are in CoreOptions.
///
/// Kestrel Lab ships only the engines and their own free support files, all built from source with the cores (cores\):
/// ScummVM's themes and engine data (scummvm_assets), PrBoom's prboom.wad, Jump 'n Bump's game data (jumpbump.dat) and
/// DICE's launchers for its ROM-less games (dice_launchers). The games' data always comes from the player.
public static class Engines
{
    private static string SystemRoot => AppPaths.SystemFiles;

    /// Engines whose games each keep their saves in a folder of their own (Engines.saveFolder), and the free games and
    /// DICE, which write their own files beside the game (LibretroCore.Kind.extrasSaveFolder). EasyRPG Player saves
    /// beside the game in its own folder, as RPG Maker games always have.
    public static readonly HashSet<string> Cores = new()
    {
        "scummvm_libretro", "prboom_libretro", "tyrquake_libretro", "ecwolf_libretro", "nxengine_libretro", "boom3_libretro",
        "dice_libretro", "mrboom_libretro", "jumpnbump_libretro", "craft_libretro", "2048_libretro",
        "vitaquake2_libretro", "vitaquake2_rogue_libretro", "vitaquake2_xatrix_libretro", "vitaquake2_zaero_libretro",
    };

    /// ScummVM keeps its settings (scummvm.ini) in the system directory, so it gets a folder of its own there. Craft
    /// keeps its world (craft.db) in the system directory: there it is the game's own save folder, as the iPhone keeps
    /// it with the game's other files.
    public static string? SystemFolder(string core, string saveFolder) => core switch
    {
        "scummvm_libretro" => Path.Combine(SystemRoot, "ScummVM"),
        "craft_libretro" => saveFolder,
        _ => null,
    };

    /// ScummVM's themes and engine data, shipped beside the core (cores\scummvm_assets, from ScummVM's own source).
    private static string ScummVMAssets => Path.Combine(AppPaths.Cores, "scummvm_assets");

    // MARK: Before a game starts

    /// Puts the engine's support files where it looks (Engines.prepare).
    public static void Prepare(string core)
    {
        try
        {
            switch (core)
            {
                case "scummvm_libretro": PrepareScummVM(); break;
                case "prboom_libretro": PreparePrBoom(); break;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Write($"{core}: {error.Message}");
        }
    }

    /// The iPhone unpacks ScummVM's themes and engine data into System\ScummVM\scummvm, where the core looks. Here they
    /// stay beside the core (64 MB, never copied): scummvm.ini points the core's themepath and extrapath at them, which
    /// it keeps when the folders exist. ScummVM also writes the save folder it used into scummvm.ini and keeps it from
    /// then on; taking it out before each game makes ScummVM use this game's own save folder, as it does the first time
    /// (Engines.forgetScummVMSavePath).
    private static void PrepareScummVM()
    {
        var folder = AppPaths.Ensure(Path.Combine(SystemRoot, "ScummVM"));
        var ini = Path.Combine(folder, "scummvm.ini");
        var lines = File.Exists(ini) ? File.ReadAllLines(ini).ToList() : new List<string>();
        var ours = new List<string>();
        static string Forward(string path) => path.Replace('\\', '/');
        var theme = Path.Combine(ScummVMAssets, "theme");
        var extra = Path.Combine(ScummVMAssets, "extra");
        if (Directory.Exists(theme)) ours.Add("themepath=" + Forward(theme));
        if (Directory.Exists(extra))
        {
            ours.Add("extrapath=" + Forward(extra));
            if (Directory.EnumerateFiles(extra, "*.sf2").FirstOrDefault() is string soundfont) ours.Add("soundfont=" + Forward(soundfont));
        }
        var header = lines.FindIndex(line => line.Trim().Equals("[scummvm]", StringComparison.OrdinalIgnoreCase));
        if (header < 0)
        {
            lines.Insert(0, "[scummvm]");
            header = 0;
        }
        // The [scummvm] section's own lines, up to the next section.
        var end = lines.FindIndex(header + 1, line => line.TrimStart().StartsWith('['));
        if (end < 0) end = lines.Count;
        var managed = new[] { "savepath", "themepath", "extrapath", "soundfont" };
        for (var index = end - 1; index > header; index--)
        {
            var key = lines[index].Split('=', 2)[0].Trim();
            if (managed.Contains(key, StringComparer.OrdinalIgnoreCase)) lines.RemoveAt(index);
        }
        lines.InsertRange(header + 1, ours);
        var text = string.Join("\n", lines) + "\n";
        if (!File.Exists(ini) || File.ReadAllText(ini) != text) File.WriteAllText(ini, text);
    }

    /// PrBoom needs its own prboom.wad beside any Doom WAD; it looks beside the game, then in System\prboom and
    /// System. The shipped one (a few hundred KB) is put in System\prboom when it isn't there or is older.
    private static void PreparePrBoom()
    {
        var shipped = new FileInfo(Path.Combine(AppPaths.Cores, "prboom.wad"));
        if (!shipped.Exists) return;
        var target = new FileInfo(Path.Combine(AppPaths.Ensure(Path.Combine(SystemRoot, "prboom")), "prboom.wad"));
        if (target.Exists && target.Length == shipped.Length && target.LastWriteTimeUtc >= shipped.LastWriteTimeUtc) return;
        shipped.CopyTo(target.FullName, overwrite: true);
    }

    // MARK: The file the engine opens

    /// The file handed to the core (Engines.launchURL): TyrQuake opens a game folder only when the .pak sits in a folder
    /// named after the game (id1, or a mission pack's hipnotic or rogue); a Quake folder imported without its id1 level
    /// is opened through an id1 folder of links in the data folder. vitaQuake II likewise opens Quake II from baseq2 (or a
    /// mission pack's folder beside it). Jump 'n Bump's game is its data file.
    public static string LaunchFile(string core, string file)
    {
        switch (core)
        {
            case "tyrquake_libretro": return QuakeLayout(file);
            case "vitaquake2_libretro" or "vitaquake2_rogue_libretro" or "vitaquake2_xatrix_libretro" or "vitaquake2_zaero_libretro":
                return GameFolderLayout(file, "vitaquake2_libretro", Quake2Folders, "baseq2");
            // The library's launcher for Jump 'n Bump is a copy of jumpbump.dat; a placeholder opens the shipped one.
            case "jumpnbump_libretro" when new FileInfo(file) is { Exists: true, Length: < 1024 }:
                var data = Path.Combine(AppPaths.Cores, "jumpbump.dat");
                return File.Exists(data) ? data : file;
            default: return file;
        }
    }

    private static readonly HashSet<string> QuakeGameFolders = new(StringComparer.OrdinalIgnoreCase) { "id1", "hipnotic", "rogue", "quoth" };

    private static string QuakeLayout(string file) => GameFolderLayout(file, "tyrquake_libretro", QuakeGameFolders, "id1");

    /// Quake II's game folder and its mission packs' (Quake2.packFolders), each beside baseq2.
    private static readonly HashSet<string> Quake2Folders = new(StringComparer.OrdinalIgnoreCase) { "baseq2", "xatrix", "rogue", "zaero" };

    /// The game's file where its engine finds it: as it is when its folder is one of the engine's game folders,
    /// otherwise in a folder named `gameFolder` of links to the files beside it (Quake2.launchURL's hidden baseq2).
    private static string GameFolderLayout(string file, string core, HashSet<string> gameFolders, string gameFolder)
    {
        var parent = Path.GetDirectoryName(file);
        if (parent == null || gameFolders.Contains(Path.GetFileName(parent))) return file;
        // In Kestrel Lab's data folder, never in the player's own game folder (on PC games stay where they were added):
        // one folder per game folder, named by its path. Its saves and config end up there too.
        var key = Convert.ToHexString(global::System.Security.Cryptography.SHA1.HashData(
            global::System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(parent).ToUpperInvariant())))[..12];
        var hidden = Path.Combine(AppPaths.Saves, core, key);
        var games = Path.Combine(hidden, gameFolder);
        try
        {
            Directory.CreateDirectory(games);
            Mirror(parent, games, skip: hidden);
            return Path.Combine(games, Path.GetFileName(file));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Write($"couldn't lay out the {gameFolder} folder: {error.Message}");
            return file;
        }
    }

    /// Quake II or the mission pack whose folder the game's pack is in (the iPhone's LibretroCore.Kind.quake2Pack, which
    /// the player picks in Game settings there): each is a build of its own that opens its folder beside baseq2.
    public static string Quake2Core(string file) => Path.GetFileName(Path.GetDirectoryName(file) ?? "").ToLowerInvariant() switch
    {
        "xatrix" => "vitaquake2_xatrix_libretro",
        "rogue" => "vitaquake2_rogue_libretro",
        "zaero" => "vitaquake2_zaero_libretro",
        _ => "vitaquake2_libretro",
    };

    /// The folder's files in `target` as hard links (the same drive, no copy), or copies where the drive has none;
    /// subfolders likewise. Windows links need no rights of their own, unlike the iPhone's symbolic links.
    private static void Mirror(string source, string target, string skip)
    {
        Directory.CreateDirectory(target);
        foreach (var item in new DirectoryInfo(source).EnumerateFileSystemInfos())
        {
            if (item.FullName.Equals(skip, StringComparison.OrdinalIgnoreCase) || item.Attributes.HasFlag(FileAttributes.Hidden)) continue;
            var destination = Path.Combine(target, item.Name);
            if (item is DirectoryInfo folder)
            {
                if (!folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) Mirror(folder.FullName, destination, skip);
                continue;
            }
            if (File.Exists(destination)) continue;
            if (!CreateHardLinkW(destination, item.FullName, IntPtr.Zero)) File.Copy(item.FullName, destination);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern bool CreateHardLinkW(string newFileName, string existingFileName, IntPtr securityAttributes);

    // MARK: Load problems

    /// Why an engine game can't start, when it is something the player can fix (Engines.loadProblem and
    /// extrasLoadProblem).
    public static string? LoadProblem(string core, string file)
    {
        var folder = Path.GetDirectoryName(file) ?? "";
        switch (core)
        {
            case "prboom_libretro" when WadKind(file) == "PWAD" && !HasGameWad(folder) && !HasGameWad(Path.Combine(SystemRoot, "prboom")):
                return "This WAD is an add-on: it needs the game it was made for (DOOM.WAD, DOOM2.WAD, or Freedoom's freedoom1.wad or freedoom2.wad). Import the add-on and the game's WAD together in one folder or ZIP.";
            case "nxengine_libretro" when !Directory.Exists(Path.Combine(folder, "data")):
                return "Cave Story needs its whole folder: Doukutsu.exe and the data folder beside it. Import the folder (or a ZIP of it).";
            case "boom3_libretro" when Path.GetFileName(folder).ToLowerInvariant() is not ("base" or "d3xp"):
                return "Doom 3 needs its folder: the base folder with pak000.pk4 to pak004.pk4 (and d3xp beside it for Resurrection of Evil). Import the whole Doom 3 folder.";
            case "numero_libretro" when SystemFile.Ti83Rom.Installed.Count == 0:
                return "Add the ROM from your own TI-83 or TI-83 Plus in Settings › System files to run its programs.";
            // A mission pack runs on Quake II's own data, in baseq2 beside the pack's folder.
            case "vitaquake2_rogue_libretro" or "vitaquake2_xatrix_libretro" or "vitaquake2_zaero_libretro"
                when !Directory.Exists(Path.Combine(Path.GetDirectoryName(folder) ?? "", "baseq2")):
                return $"This mission pack needs Quake II beside it: the baseq2 folder next to its {Path.GetFileName(folder)} folder. Import the whole Quake II folder.";
            default:
                return null;
        }
    }

    /// Doom's WADs open with "IWAD" (a whole game) or "PWAD" (an add-on).
    private static string? WadKind(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            var head = new byte[4];
            return stream.Read(head, 0, 4) == 4 ? global::System.Text.Encoding.ASCII.GetString(head) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    /// A game WAD in the folder, which PrBoom looks in for an add-on's game.
    private static bool HasGameWad(string folder)
    {
        if (!Directory.Exists(folder)) return false;
        return Directory.EnumerateFiles(folder).Any(path => Path.GetExtension(path).ToLowerInvariant() is ".wad" or ".iwad" && WadKind(path) == "IWAD");
    }

    // MARK: Controller ports

    /// PrBoom's and TyrQuake's "modern" pad (an analog subclass): the left stick moves, the right stick turns and looks.
    /// TyrQuake reads no pad at all until one is plugged in (LibretroCore.Kind.controllerDevice).
    public static (uint Port, uint Device)[] PortDevices(string core) =>
        core is "prboom_libretro" or "tyrquake_libretro" ? new[] { (0u, 3u << 8 | LibretroCore.DeviceAnalog) } : Array.Empty<(uint, uint)>();
}
