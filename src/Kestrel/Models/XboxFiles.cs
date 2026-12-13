namespace Kestrel.Models;

/// The original Xbox's files from the player's own console, which xemu needs for every game: the flash BIOS, the MCPX
/// boot ROM and the hard disk image (saves and dashboard data). Kept in Emulators\xemu, where xemu's settings file
/// (written by ExternalEmulator each launch) points. Nothing here comes with Kestrel Lab.
public static class XboxFiles
{
    public static string Folder => Path.Combine(AppPaths.Root, "Emulators", "xemu");

    /// Where an installed file of this kind is; for the disk image, whichever of qcow2 and raw was added.
    public static string? FileFor(string id) => id switch
    {
        "xboxBIOS" => Path.Combine(Folder, "bios.bin"),
        "xboxMCPX" => Path.Combine(Folder, "mcpx.bin"),
        "xboxHDD" => File.Exists(Path.Combine(Folder, "xbox_hdd.img")) ? Path.Combine(Folder, "xbox_hdd.img") : Path.Combine(Folder, "xbox_hdd.qcow2"),
        _ => null,
    };

    public static bool Installed(string id) => FileFor(id) is string path && File.Exists(path);

    /// Takes a file out. The disk image holds the games' saves, so it is set aside (renamed with the date), not deleted.
    public static void Remove(string id)
    {
        if (FileFor(id) is not string path || !File.Exists(path)) return;
        try
        {
            if (id == "xboxHDD") File.Move(path, path + ".removed-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            else File.Delete(path);
        }
        catch (IOException error) { Log.Write("xbox files: " + error.Message); }
    }

    /// Checks one file and copies it in; returns the name it was installed as, or throws with a sentence for the player.
    public static string Install(string id, string path)
    {
        var name = Path.GetFileName(path);
        var size = new FileInfo(path).Length;
        string target;
        switch (id)
        {
            case "xboxBIOS":
                if (size is not (256 * 1024 or 1024 * 1024))
                    throw new InvalidDataException($"{name} isn't an Xbox BIOS. A dump from the console's flash is 256 KB or 1 MB.");
                target = Path.Combine(Folder, "bios.bin");
                break;
            case "xboxMCPX":
                if (size != 512) throw new InvalidDataException($"{name} isn't the MCPX boot ROM. That dump is exactly 512 bytes.");
                target = Path.Combine(Folder, "mcpx.bin");
                break;
            case "xboxHDD":
            {
                var head = new byte[4];
                using (var file = File.OpenRead(path)) _ = file.Read(head, 0, 4);
                var qcow = head is [(byte)'Q', (byte)'F', (byte)'I', 0xFB];
                // A raw image is the whole 8 GB disk (or larger, for upgraded consoles).
                if (!qcow && size < 8L * 1000 * 1000 * 1000)
                    throw new InvalidDataException($"{name} isn't an Xbox hard disk image. Add a .qcow2 image or a raw image of the whole disk (8 GB or more).");
                target = Path.Combine(Folder, qcow ? "xbox_hdd.qcow2" : "xbox_hdd.img");
                // One image at a time: the other kind is set aside, so xemu can't start with the wrong one.
                var other = Path.Combine(Folder, qcow ? "xbox_hdd.img" : "xbox_hdd.qcow2");
                Directory.CreateDirectory(Folder);
                var copy = target + ".copying";
                File.Copy(path, copy, overwrite: true);
                File.Move(copy, target, overwrite: true);
                // It holds saves too, so it is set aside like a removed image, not deleted.
                if (File.Exists(other)) File.Move(other, other + ".removed-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                return Path.GetFileName(target);
            }
            default: throw new InvalidDataException("Not an Xbox file.");
        }
        Directory.CreateDirectory(Folder);
        File.Copy(path, target, overwrite: true);
        return Path.GetFileName(target);
    }
}
