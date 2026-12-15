using Kestrel.Models;

namespace Kestrel.Emulation;

/// Cores that write save files of their own beside the game, named after the game's file: Flycast's VMUs, Beetle
/// Saturn's cartridge memory and clock, clownmdemu's Mega CD backup RAM, Beetle NeoPop's flash, Handy's EEPROM,
/// Geolith's backup RAM and memory card, PokeMini's EEPROM. Each game gets a save folder of its own,
/// Saves\<core>\<game ID>, as on the iPhone (MemoryCards\Dreamcast\<id> and the like), so Cloud Sync exchanges the same
/// files (ConsoleStorage's game slots). Files a game wrote to the shared Saves folder before are copied into its own
/// folder on its first start there.
public static class CoreSaveFolders
{
    private static readonly Dictionary<string, string[]> Written = new()
    {
        ["flycast_libretro"] = new[] { "bin" },
        ["mednafen_saturn_libretro"] = new[] { "bcr", "smpc", "bkr" },
        ["clownmdemu_libretro"] = new[] { "brm" },
        ["mednafen_ngp_libretro"] = new[] { "flash" },
        ["handy_libretro"] = new[] { "eeprom" },
        ["geolith_libretro"] = new[] { "nv", "srm", "mcr", "brm" },
        ["pokemini_libretro"] = new[] { "eep" },
    };

    /// clownmdemu also plays the Genesis, whose cartridges keep using the app's battery saves.
    public static bool Uses(string core, GameSystem system) =>
        Written.ContainsKey(core) && (core != "clownmdemu_libretro" || system == GameSystem.segaCD);

    public static string Folder(string core, Guid game) => Path.Combine(AppPaths.Saves, core, game.ToString().ToUpperInvariant());

    /// Before the game starts from `content`: its earlier files from the shared Saves folder, copied (never moved: two
    /// games of the same file name would have shared them) into its own folder while that is still empty.
    public static void Adopt(string core, GameSystem system, string content, string folder)
    {
        if (!Uses(core, system)) return;
        try
        {
            if (!Directory.Exists(folder) || Directory.EnumerateFileSystemEntries(folder).Any() || !Directory.Exists(AppPaths.Saves)) return;
            var stem = Path.GetFileNameWithoutExtension(content);
            if (stem.Length == 0 || stem.IndexOfAny(new[] { '*', '?' }) >= 0) return;
            foreach (var file in Directory.EnumerateFiles(AppPaths.Saves, stem + ".*"))
            {
                var name = Path.GetFileName(file);
                if (name.Length <= stem.Length + 1 || !name.StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase)) continue;
                var ext = Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
                if (!Written[core].Contains(ext)) continue;
                var rest = name[(stem.Length + 1)..];
                var middle = rest.Length > ext.Length ? rest[..^(ext.Length + 1)] : "";
                // Flycast's "<game>.A1.bin" (port and slot), clownmdemu's "<game>.wp.brm" (the RAM cartridge).
                if (middle.Length > 3 || middle.Contains('.') || (ext == "bin" && !(middle.Length == 2 && middle[0] is >= 'A' and <= 'D' && middle[1] is >= '1' and <= '4')))
                    continue;
                File.Copy(file, Path.Combine(folder, name), overwrite: false);
                Log.Write($"saves: {name} copied into the game's own save folder");
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Write("saves: " + error.Message);
        }
    }
}
