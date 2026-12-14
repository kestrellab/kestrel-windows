namespace Kestrel.Sync;

/// The BIOS files Cloud Sync carries between the player's own devices ("bios" in a catalog's extras; iOS
/// SyncExtraKind.bios). Paths are the iPhone's: BIOS at the top of the System folder by name, pcsx2/bios/*, the 3DS
/// keys and seeds under Azahar/sysdata, and the Switch's keys and installed firmware under "Switch/" in the layout
/// Ryujinx and the iPhone share (system/prod.keys, system/title.keys, bis/system/Contents/registered/<id>.nca/00).
/// The PC also carries RPCS3's installed PS3 system software under "PS3/dev_flash/" (only PCs install it). Only the
/// player's own installed files: no caches, saves, shaders or logs. Nothing is ever downloaded from anywhere else.
public static class SyncBios
{
    public const string SwitchPrefix = "Switch/";
    public const string FirmwarePrefix = "Switch/bis/system/Contents/registered/";
    public const string Ps3Prefix = "PS3/dev_flash/";
    /// The Wii U disc keys, which Cemu reads from its own folder.
    public const string WiiUKeys = "Cemu/keys.txt";
    private static readonly string[] SwitchKeys = { "Switch/system/prod.keys", "Switch/system/title.keys" };
    private static readonly string[] Nested = { "Azahar/sysdata/aes_keys.txt", "Azahar/sysdata/seeddb.bin", "vita/vita_keys.txt" };
    /// The folders the later consoles' cores open their ROMs from (Settings › System files installs them there), and
    /// where NAOMI disc images go ("NAOMI/disks/", beside the System folder). A file directly inside one is the player's.
    private static readonly string[] NestedFolders =
    {
        "bluemsx/Machines/Shared Roms/", "vice/C64/", "vice/VIC20/", "vice/C128/", "vice/PLUS4/", "vice/PET/", "vice/DRIVES/",
        "atari800/", "hatari/", "minivmac/", "xmil/", "np2kai/", "applewin/", "geartowns/", "b2/", "x16/", "m2000/", "bk/",
        "ep128emu/roms/", "dc/", NaomiDisks,
    };
    private const string NaomiDisks = "NAOMI/disks/";

    private static string? InNestedFolder(string path) => NestedFolders.FirstOrDefault(folder =>
        path.StartsWith(folder, StringComparison.Ordinal) && path.Length > folder.Length && !path[folder.Length..].Contains('/'));

    private static string SystemRoot => Models.AppPaths.SystemFiles;
    private static string RyujinxRoot => Path.Combine(Models.AppPaths.Root, "Emulators", "Ryujinx");
    private static string Rpcs3Root => Path.Combine(Models.AppPaths.Root, "Emulators", "RPCS3");

    /// A relative path with plain segments only: nothing that could leave its folder.
    public static bool SafePath(string path) =>
        path.Length is > 0 and < 400 && !path.Contains('\\') && !path.Contains(':')
        && path.Split('/').All(part => part.Length is > 0 and <= 255 && part != "." && part != ".." && part.Trim() == part
            && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);

    public static bool IsSwitchFirmware(string path)
    {
        if (!path.StartsWith(FirmwarePrefix, StringComparison.Ordinal)) return false;
        var parts = path[FirmwarePrefix.Length..].Split('/');
        return parts[0].EndsWith(".nca", StringComparison.Ordinal) && parts[0].Length > 4 && (parts.Length == 1 || (parts.Length == 2 && parts[1] == "00"));
    }

    public static bool IsPs3Firmware(string path) => path.StartsWith(Ps3Prefix, StringComparison.Ordinal);

    /// Whether a path from another device's catalog is one this PC takes, and where it goes.
    public static string? LocalPath(string path)
    {
        if (!SafePath(path)) return null;
        var native = path.Replace('/', Path.DirectorySeparatorChar);
        if (SwitchKeys.Contains(path) || IsSwitchFirmware(path)) return Path.Combine(RyujinxRoot, native[SwitchPrefix.Length..]);
        if (IsPs3Firmware(path)) return Path.Combine(Rpcs3Root, native["PS3/".Length..]);
        if (path == WiiUKeys) return Emulation.ExternalEmulator.WiiUKeysFile;
        if (InNestedFolder(path) == NaomiDisks) return Path.Combine(Models.AppPaths.Root, native);
        if (!path.Contains('/') || Nested.Contains(path) || InNestedFolder(path) != null
            || (path.StartsWith("pcsx2/bios/", StringComparison.Ordinal) && !path["pcsx2/bios/".Length..].Contains('/')))
            return Path.Combine(SystemRoot, native);
        return null;
    }

    // MARK: Removed here

    /// System files the player removed on this PC (catalog paths): another device's copy doesn't come back by itself.
    /// "Download all system files" brings them back, as does adding the file again.
    private static string RemovedFile => Path.Combine(Models.AppPaths.Root, "CloudSync", "removed-system-files.json");
    private static readonly object RemovedLock = new();

    public static HashSet<string> Removed()
    {
        lock (RemovedLock)
        {
            try { return File.Exists(RemovedFile) ? System.Text.Json.JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(RemovedFile)) ?? new() : new(); }
            catch (Exception) { return new(); }
        }
    }

    private static void SaveRemoved(HashSet<string> removed)
    {
        lock (RemovedLock)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(RemovedFile)!);
                if (removed.Count == 0) File.Delete(RemovedFile);
                else File.WriteAllText(RemovedFile, System.Text.Json.JsonSerializer.Serialize(removed.OrderBy(p => p, StringComparer.Ordinal)));
            }
            catch (Exception error) { Models.Log.Write("sync: removed system files: " + error.Message); }
        }
    }

    /// Runs a removal and remembers the catalog paths it took away.
    public static void RememberRemoval(Action remove)
    {
        var before = Local().Keys.ToHashSet(StringComparer.Ordinal);
        remove();
        var gone = before.Except(Local().Keys).ToList();
        if (gone.Count == 0) return;
        var removed = Removed();
        removed.UnionWith(gone);
        SaveRemoved(removed);
    }

    /// Paths here again (added by the player, or brought back on purpose) are no longer removed.
    public static void Forget(IEnumerable<string> paths)
    {
        var removed = Removed();
        if (removed.Count == 0) return;
        var before = removed.Count;
        removed.ExceptWith(paths);
        if (removed.Count != before) SaveRemoved(removed);
    }

    /// This PC's BIOS files: path in the catalog -> file on disk.
    public static Dictionary<string, string> Local()
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(string path, string file) { if (File.Exists(file)) files[path] = file; }
        // BIOS at the top of the System folder: the names Settings › System files shows as installed.
        foreach (var name in Models.SystemFile.All.SelectMany(f => f.Installed))
            if (!name.Contains('/') && File.Exists(Path.Combine(SystemRoot, name))) files[name] = Path.Combine(SystemRoot, name);
        var ps2 = Path.Combine(SystemRoot, "pcsx2", "bios");
        if (Directory.Exists(ps2))
            foreach (var file in Directory.EnumerateFiles(ps2, "*.bin")) Add("pcsx2/bios/" + Path.GetFileName(file), file);
        foreach (var path in Nested) Add(path, Path.Combine(SystemRoot, path.Replace('/', Path.DirectorySeparatorChar)));
        // The later consoles' ROMs in their cores' folders, and the NAOMI disc images.
        foreach (var file in Models.SystemFile.NestedInstalled())
        {
            var inSystem = Path.GetRelativePath(SystemRoot, file);
            var relative = inSystem.StartsWith("..", StringComparison.Ordinal) ? Path.GetRelativePath(Models.AppPaths.Root, file) : inSystem;
            var path = relative.Replace(Path.DirectorySeparatorChar, '/');
            if (InNestedFolder(path) != null) Add(path, file);
        }
        Add(WiiUKeys, Emulation.ExternalEmulator.WiiUKeysFile);
        foreach (var path in SwitchKeys) Add(path, Path.Combine(RyujinxRoot, path[SwitchPrefix.Length..].Replace('/', Path.DirectorySeparatorChar)));
        var registered = Path.Combine(RyujinxRoot, "bis", "system", "Contents", "registered");
        if (Directory.Exists(registered))
            foreach (var entry in Directory.EnumerateFileSystemEntries(registered, "*.nca"))
            {
                var name = Path.GetFileName(entry);
                if (Directory.Exists(entry)) Add(FirmwarePrefix + name + "/00", Path.Combine(entry, "00"));
                else Add(FirmwarePrefix + name, entry);
            }
        // RPCS3's installed system software, when it has one (vsh.self is there once installed).
        var flash = Path.Combine(Rpcs3Root, "dev_flash");
        if (Emulation.ExternalEmulator.Ps3FirmwareInstalled)
            foreach (var file in Directory.EnumerateFiles(flash, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(flash, file).Replace(Path.DirectorySeparatorChar, '/');
                if (SafePath(relative)) files[Ps3Prefix + relative] = file;
            }
        return files;
    }

    public static bool SwitchFirmwareInstalled => Emulation.ExternalEmulator.SwitchFirmwareInstalled;
    public static bool Ps3FirmwareInstalled => Emulation.ExternalEmulator.Ps3FirmwareInstalled;
    public static string SwitchFirmwareFolder => Path.Combine(RyujinxRoot, "bis", "system", "Contents", "registered");
    public static string Ps3FirmwareFolder => Path.Combine(Rpcs3Root, "dev_flash");
}
