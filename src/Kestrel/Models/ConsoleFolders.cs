using System.Text;

namespace Kestrel.Models;

/// Xbox 360 and PlayStation 3 games, which are often folders rather than one file:
/// - PS3: a disc copied to a folder (GAME/PS3_GAME/PARAM.SFO and PS3_GAME/USRDIR/EBOOT.BIN) or an installed game
///   (GAME/PARAM.SFO and GAME/USRDIR/EBOOT.BIN). The library keeps EBOOT.BIN; the title comes from PARAM.SFO.
/// - Xbox 360: an extracted disc (a folder with default.xex), or a Games on Demand / Arcade package (an STFS file with no
///   extension in a 00007000 or 000D0000 folder). Disc images (.iso) are recognised by RomIdentifier.
/// A folder holding a game is one game: a scan adds it and doesn't look inside (its data files aren't games).
public static class ConsoleFolders
{
    /// The game a folder holds, if it is one of these game folders.
    public static (string path, GameSystem system, string title)? GameIn(string folder)
    {
        try
        {
            var disc = Path.Combine(folder, "PS3_GAME");
            var eboot = Path.Combine(disc, "USRDIR", "EBOOT.BIN");
            if (File.Exists(eboot)) return (eboot, GameSystem.ps3, Ps3Title(disc) ?? Game.CleanTitle(folder));
            eboot = Path.Combine(folder, "USRDIR", "EBOOT.BIN");
            if (File.Exists(eboot) && File.Exists(Path.Combine(folder, "PARAM.SFO")))
                return (eboot, GameSystem.ps3, Ps3Title(folder) ?? Game.CleanTitle(Path.GetFileName(folder) == "PS3_GAME" ? Path.GetDirectoryName(folder)! : folder));
            var xex = Path.Combine(folder, "default.xex");
            if (File.Exists(xex)) return (xex, GameSystem.xbox360, Game.CleanTitle(folder));
            var plist = Path.Combine(folder, "Info.plist");
            if (IsIphoneApp(plist)) return (plist, GameSystem.iphoneOS, Game.CleanTitle(folder));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    /// An old iPhone game kept as a folder: Info.plist at the top of a folder named <name>.app (touchHLE opens the folder).
    public static bool IsIphoneApp(string plist) =>
        Path.GetFileName(plist).Equals("Info.plist", StringComparison.OrdinalIgnoreCase) && File.Exists(plist)
        && Path.GetDirectoryName(plist) is string app && app.EndsWith(".app", StringComparison.OrdinalIgnoreCase);

    /// The folder with PARAM.SFO for a PS3 EBOOT.BIN (…/USRDIR/EBOOT.BIN), or null when it isn't one.
    public static string? Ps3Root(string eboot)
    {
        var usrdir = Path.GetDirectoryName(eboot);
        if (usrdir == null || !Path.GetFileName(usrdir).Equals("USRDIR", StringComparison.OrdinalIgnoreCase)) return null;
        var root = Path.GetDirectoryName(usrdir);
        return root != null && File.Exists(Path.Combine(root, "PARAM.SFO")) ? root : null;
    }

    /// The name a game is listed under: PARAM.SFO's TITLE, an Xbox package's own name, a game folder's name, or the
    /// cleaned file name.
    public static string TitleFor(string path, GameSystem system)
    {
        if (system == GameSystem.ps3 && Ps3Root(path) is string root)
            return Ps3Title(root) ?? Game.CleanTitle(Path.GetFileName(root) == "PS3_GAME" ? Path.GetDirectoryName(root)! : root);
        // A PS Vita game installed from a package: ux0\app\<title ID>\eboot.bin, named by its sce_sys\param.sfo.
        if (system == GameSystem.vita && Path.GetFileName(path).Equals("eboot.bin", StringComparison.OrdinalIgnoreCase)
            && Path.GetDirectoryName(path) is string vitaApp)
            return Ps3Title(Path.Combine(vitaApp, "sce_sys")) is string vitaTitle ? vitaTitle : Path.GetFileName(vitaApp);
        if (system == GameSystem.xbox360)
        {
            if (Path.GetFileName(path).Equals("default.xex", StringComparison.OrdinalIgnoreCase))
                return Game.CleanTitle(Path.GetDirectoryName(path)!);
            if (Path.GetExtension(path).Length == 0 && XboxPackageTitle(path) is string name) return name;
        }
        if (system == GameSystem.iphoneOS && IsIphoneApp(path)) return Game.CleanTitle(Path.GetDirectoryName(path)!);
        if (ArcadeSets.Title(path, system) is string arcade) return arcade;
        if (EngineFolder(path, system) is string folder) return Game.CleanTitle(folder);
        return Game.CleanTitle(path);
    }

    /// An engine game kept as a folder is named after its folder (the iPhone's cleanTitle(fromFolder:)), not after the
    /// file its engine opens (RPG_RT.ldb, Doukutsu.exe, VSWAP.WL6, 000.LFL). Doom 3's base, Quake's id1 and Quake II's baseq2 are skipped
    /// up to the game's own folder. A .scummvm file and Doom's WADs keep their names.
    internal static string? EngineFolder(string path, GameSystem system)
    {
        var name = Path.GetFileName(path).ToLowerInvariant();
        var folder = Path.GetDirectoryName(path);
        if (folder == null) return null;
        var opens = system switch
        {
            GameSystem.rpgMaker => name == "rpg_rt.ldb",
            GameSystem.caveStory => name == "doukutsu.exe",
            GameSystem.wolf3d => name.StartsWith("vswap.", StringComparison.Ordinal),
            GameSystem.doom3 => name == "pak000.pk4",
            GameSystem.quake or GameSystem.quake2 => name == "pak0.pak",
            GameSystem.scummvm => Path.GetExtension(name) != ".scummvm",
            _ => false,
        };
        if (!opens) return null;
        if ((system == GameSystem.doom3 && Path.GetFileName(folder).Equals("base", StringComparison.OrdinalIgnoreCase))
            || (system == GameSystem.quake && Path.GetFileName(folder).Equals("id1", StringComparison.OrdinalIgnoreCase))
            || (system == GameSystem.quake2 && Path.GetFileName(folder).Equals("baseq2", StringComparison.OrdinalIgnoreCase)))
            folder = Path.GetDirectoryName(folder) ?? folder;
        // Game.CleanTitle drops an extension, so a folder named "Monkey Island 1.0" keeps its whole name.
        return folder + ".x";
    }

    // MARK: PS3

    /// TITLE from PARAM.SFO in `folder`.
    public static string? Ps3Title(string folder) => SfoValue(Path.Combine(folder, "PARAM.SFO"), "TITLE") is string title
        ? string.Join(' ', title.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries).Select(part => part.Trim())) : null;

    /// A text value from a PARAM.SFO ("\0PSF": a key table and a data table of UTF-8 values).
    public static string? SfoValue(string sfo, string key)
    {
        try
        {
            var info = new FileInfo(sfo);
            if (!info.Exists || info.Length > 64 * 1024) return null;
            var bytes = File.ReadAllBytes(sfo);
            if (bytes.Length < 20 || bytes[0] != 0 || bytes[1] != 'P' || bytes[2] != 'S' || bytes[3] != 'F') return null;
            var keys = BitConverter.ToInt32(bytes, 8);
            var data = BitConverter.ToInt32(bytes, 12);
            var count = BitConverter.ToInt32(bytes, 16);
            for (var i = 0; i < count && 20 + i * 16 + 16 <= bytes.Length; i++)
            {
                var entry = 20 + i * 16;
                var nameAt = keys + BitConverter.ToUInt16(bytes, entry);
                var end = nameAt;
                while (end < bytes.Length && bytes[end] != 0) end++;
                if (nameAt >= bytes.Length || Encoding.ASCII.GetString(bytes, nameAt, end - nameAt) != key) continue;
                var length = BitConverter.ToInt32(bytes, entry + 4);
                var at = data + BitConverter.ToInt32(bytes, entry + 12);
                if (at < 0 || length <= 0 || at + length > bytes.Length) return null;
                var value = Encoding.UTF8.GetString(bytes, at, length).TrimEnd('\0').Trim();
                return value.Length > 0 ? value : null;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    // MARK: Xbox 360

    /// An Xbox 360 Games on Demand (00007000) or Arcade (000D0000) package: an STFS file ("LIVE", "PIRS" or "CON ")
    /// with no extension.
    public static bool IsXboxPackage(string path)
    {
        if (Path.GetExtension(path).Length != 0) return false;
        var parent = Path.GetFileName(Path.GetDirectoryName(path) ?? "");
        if (parent is not ("00007000" or "000D0000")) return false;
        try
        {
            using var file = File.OpenRead(path);
            var magic = new byte[4];
            return file.Read(magic, 0, 4) == 4 && Encoding.ASCII.GetString(magic) is "LIVE" or "PIRS" or "CON ";
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// The display name in an STFS package's header (UTF-16 big-endian at 0x411).
    private static string? XboxPackageTitle(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var name = new byte[0x80];
            file.Position = 0x411;
            if (file.Read(name, 0, name.Length) != name.Length) return null;
            var text = Encoding.BigEndianUnicode.GetString(name);
            var end = text.IndexOf('\0');
            text = (end >= 0 ? text[..end] : text).Trim();
            return text.Length > 0 ? text : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// An original Xbox disc image: the XDVDFS volume ("MICROSOFT*XBOX*MEDIA" at 0x10000 into the game partition) of a
    /// full Redump image (partition at 0x18300000) or of an XISO (partition at 0, with default.xbe in its root). Xbox 360
    /// images put their partition elsewhere (IsXbox360Disc).
    public static bool IsXboxDisc(string path)
    {
        try { using var file = File.OpenRead(path); return IsXboxDisc(file); }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public static bool IsXboxDisc(FileStream file)
    {
        foreach (var partition in new[] { 0x18300000L, 0L })
        {
            var at = partition + 0x10000;
            if (file.Length < at + 0x20) continue;
            var head = new byte[0x20];
            file.Position = at;
            if (file.Read(head, 0, head.Length) != head.Length || Encoding.ASCII.GetString(head, 0, 20) != "MICROSOFT*XBOX*MEDIA") continue;
            if (partition != 0) return true;
            var sector = BitConverter.ToUInt32(head, 20);
            var size = Math.Min(BitConverter.ToUInt32(head, 24), 64u * 1024);
            if (size == 0 || (long)sector * 2048 + size > file.Length) return false;
            var directory = new byte[size];
            file.Position = (long)sector * 2048;
            var read = file.Read(directory, 0, directory.Length);
            return Encoding.ASCII.GetString(directory, 0, read).Contains("default.xbe", StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    /// Whether an .iso is an Xbox 360 disc: the XDVDFS volume ("MICROSOFT*XBOX*MEDIA", 32 sectors into the game
    /// partition) at the offsets XGD2 and XGD3 discs use, or at 0 for a trimmed image with default.xex in its root.
    /// Original Xbox (XGD1) discs are left out.
    public static bool IsXbox360Disc(FileStream file)
    {
        foreach (var partition in new[] { 0xFD90000L, 0x2080000L, 0L })
        {
            var at = partition + 0x10000;
            if (file.Length < at + 0x20) continue;
            var head = new byte[0x20];
            file.Position = at;
            if (file.Read(head, 0, head.Length) != head.Length || Encoding.ASCII.GetString(head, 0, 20) != "MICROSOFT*XBOX*MEDIA") continue;
            if (partition != 0) return true;
            // A trimmed image: look for default.xex (not the original Xbox's default.xbe) in the root directory.
            var sector = BitConverter.ToUInt32(head, 20);
            var size = Math.Min(BitConverter.ToUInt32(head, 24), 64u * 1024);
            if (size == 0 || (long)sector * 2048 + size > file.Length) return false;
            var directory = new byte[size];
            file.Position = (long)sector * 2048;
            var read = file.Read(directory, 0, directory.Length);
            return Encoding.ASCII.GetString(directory, 0, read).Contains("default.xex", StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }
}
