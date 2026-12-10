namespace Kestrel.Models;

/// Which console a file belongs to: by its extension (the iOS app's RomIdentifier), and by the disc header when the
/// extension is shared. .iso, .rvz and .wia are read the way the iOS importer reads them (Texel/Import/RomIdentifier.swift
/// sniffDisc and sniffWIA), plus PlayStation 1, Sega CD and Saturn discs, which name themselves too. A disc that names
/// no console (a Windows or Linux installer, a backup) is not a game and is left out.
/// Still to come with their cores: .bin/.cue, .chd, .m3u, .zip/.7z and .elf, which need their companion files read.
public static class RomIdentifier
{
    private static readonly Dictionary<string, GameSystem> ByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        ["nes"] = GameSystem.nes, ["fds"] = GameSystem.nes, ["unf"] = GameSystem.nes, ["unif"] = GameSystem.nes,
        ["sfc"] = GameSystem.snes, ["smc"] = GameSystem.snes, ["fig"] = GameSystem.snes, ["swc"] = GameSystem.snes, ["bs"] = GameSystem.snes,
        ["n64"] = GameSystem.n64, ["z64"] = GameSystem.n64, ["v64"] = GameSystem.n64,
        ["gb"] = GameSystem.gb, ["sgb"] = GameSystem.gb,
        ["gbc"] = GameSystem.gbc,
        ["gba"] = GameSystem.gba,
        ["nds"] = GameSystem.nds, ["dsi"] = GameSystem.nds, ["ids"] = GameSystem.nds,
        ["gen"] = GameSystem.genesis, ["smd"] = GameSystem.genesis,
        ["sms"] = GameSystem.masterSystem,
        ["gg"] = GameSystem.gameGear,
        ["sg"] = GameSystem.sg1000, ["mv"] = GameSystem.sg1000,
        ["pce"] = GameSystem.pcEngine,
        ["a26"] = GameSystem.atari2600,
        ["lnx"] = GameSystem.lynx, ["lyx"] = GameSystem.lynx,
        ["ngp"] = GameSystem.ngp, ["ngc"] = GameSystem.ngp, ["ngpc"] = GameSystem.ngp, ["npc"] = GameSystem.ngp,
        ["ws"] = GameSystem.wonderSwan, ["wsc"] = GameSystem.wonderSwan, ["pc2"] = GameSystem.wonderSwan,
        ["vb"] = GameSystem.virtualBoy, ["vboy"] = GameSystem.virtualBoy,
        ["j64"] = GameSystem.jaguar, ["jag"] = GameSystem.jaguar, ["abs"] = GameSystem.jaguar, ["cof"] = GameSystem.jaguar,
        ["neo"] = GameSystem.neoGeo,
        ["3ds"] = GameSystem.n3ds, ["3dsx"] = GameSystem.n3ds, ["z3dsx"] = GameSystem.n3ds, ["cci"] = GameSystem.n3ds, ["zcci"] = GameSystem.n3ds,
        ["cxi"] = GameSystem.n3ds, ["zcxi"] = GameSystem.n3ds, ["cia"] = GameSystem.n3ds, ["axf"] = GameSystem.n3ds, ["bcci"] = GameSystem.n3ds, ["bcxi"] = GameSystem.n3ds,
        ["gcm"] = GameSystem.gamecube, ["gcz"] = GameSystem.gamecube, ["tgc"] = GameSystem.gamecube,
        ["wbfs"] = GameSystem.wii,
        ["cdi"] = GameSystem.dreamcast, ["gdi"] = GameSystem.dreamcast,
        ["wud"] = GameSystem.wiiu, ["wux"] = GameSystem.wiiu, ["wua"] = GameSystem.wiiu, ["rpx"] = GameSystem.wiiu, ["tmd"] = GameSystem.wiiu,
        ["nsp"] = GameSystem.nintendoSwitch, ["nro"] = GameSystem.nintendoSwitch, ["xci"] = GameSystem.nintendoSwitch,
        ["cbn"] = GameSystem.ps1, ["pbp"] = GameSystem.ps1,
        ["cso"] = GameSystem.psp,
        ["wad"] = GameSystem.wii,
    };

    /// Extensions that only mean a game in a folder the player chose. A whole-drive scan skips them: other programs use
    /// them too (.abs, .cof and .axf for object files, .tmd for tool metadata, .mv for video, .bs for scripts...).
    private static readonly HashSet<string> Ambiguous = new(StringComparer.OrdinalIgnoreCase)
    {
        "abs", "cof", "axf", "tmd", "rpx", "mv", "bs", "fig", "swc", "ids", "sg", "neo", "j64", "jag", "ngc", "pc2", "unf", "unif",
    };

    /// The extensions each console's engine opens (RomIdentifier.coreExtensions), for the cores this build has.
    public static readonly Dictionary<GameSystem, string[]> CoreExtensions = new()
    {
        [GameSystem.nes] = new[] { "nes", "fds", "unf", "unif" },
        [GameSystem.snes] = new[] { "sfc", "smc", "fig", "swc", "bs" },
        [GameSystem.gb] = new[] { "gb", "sgb" },
        [GameSystem.gbc] = new[] { "gbc" },
        [GameSystem.gba] = new[] { "gba" },
    };

    public static GameSystem? Classify(string path, bool strict = false)
    {
        var ext = System.IO.Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        if (strict && Ambiguous.Contains(ext)) return null;
        switch (ext)
        {
            case "md": return IsMegaDriveImage(path) ? GameSystem.genesis : null;
            case "iso": return SniffDisc(path);
            case "rvz": case "wia": return SniffWia(path);
        }
        if (!ByExtension.TryGetValue(ext, out var system)) return null;
        // A whole-drive scan believes a cartridge extension only with the console's header behind it: other programs
        // use the same names (Unity's Burst cache writes thousands of .gbc files).
        return strict && !HeaderMatches(system, ext, path) ? null : system;
    }

    /// Checks the header each console's own hardware checks, where it has one.
    public static bool HeaderMatches(GameSystem system, string ext, string path)
    {
        try
        {
            switch (system)
            {
                case GameSystem.gb or GameSystem.gbc:
                {
                    // The boot ROM refuses a cartridge whose header checksum (0x14D, over 0x134-0x14C) is wrong.
                    var header = Read(path, 0x134, 0x1A);
                    if (header.Length < 0x1A) return false;
                    byte sum = 0;
                    for (var i = 0; i < 0x19; i++) sum = (byte)(sum - header[i] - 1);
                    return sum == header[0x19];
                }
                case GameSystem.nes:
                {
                    var magic = Read(path, 0, 16);
                    if (magic.Length < 4) return false;
                    if (ext is "nes") return magic[0] == 'N' && magic[1] == 'E' && magic[2] == 'S' && magic[3] == 0x1A;
                    if (ext is "fds") return (magic[0] == 'F' && magic[1] == 'D' && magic[2] == 'S' && magic[3] == 0x1A)
                        || System.Text.Encoding.ASCII.GetString(magic, 1, Math.Min(14, magic.Length - 1)) == "*NINTENDO-HVC*";
                    return true;
                }
                case GameSystem.gba:
                {
                    var fixedByte = Read(path, 0xB2, 1);
                    return fixedByte.Length == 1 && fixedByte[0] == 0x96;
                }
                case GameSystem.n64:
                {
                    var magic = Read(path, 0, 4);
                    if (magic.Length < 4) return false;
                    var word = (uint)(magic[0] << 24 | magic[1] << 16 | magic[2] << 8 | magic[3]);
                    return word is 0x80371240 or 0x37804012 or 0x40123780;
                }
                case GameSystem.masterSystem or GameSystem.gameGear:
                    foreach (var at in new[] { 0x7FF0, 0x3FF0, 0x1FF0 })
                        if (System.Text.Encoding.ASCII.GetString(Read(path, at, 8)) == "TMR SEGA") return true;
                    return false;
                case GameSystem.lynx:
                    return ext != "lnx" || System.Text.Encoding.ASCII.GetString(Read(path, 0, 4)) == "LYNX";
                case GameSystem.nds:
                {
                    // CRC of the Nintendo logo, the same in every cartridge.
                    var crc = Read(path, 0x15C, 2);
                    return crc.Length == 2 && crc[0] == 0x56 && crc[1] == 0xCF;
                }
                default:
                    return true;
            }
        }
        catch (Exception) { return false; }
    }

    /// Extensions the add-files picker offers.
    public static IEnumerable<string> KnownExtensions => ByExtension.Keys.Concat(new[] { "md", "iso", "rvz", "wia" });

    // MARK: Discs

    /// GameCube and Wii discs carry magic words in their first 32 bytes. ISO 9660 discs name their console in the
    /// primary volume descriptor's system field (sector 16): "PSP GAME", "PLAYSTATION" (PS1 and PS2, told apart by
    /// SYSTEM.CNF's BOOT2 or BOOT line, as the iOS GameIdentifier does). Sega discs start with their own header.
    /// Images of 2048-byte sectors and of raw 2352-byte sectors (MODE1 and MODE2) are both read.
    private static GameSystem? SniffDisc(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var head = Read(file, 0, 0x30);
            if (head == null) return null;
            if (head[0x1C] == 0xC2 && head[0x1D] == 0x33 && head[0x1E] == 0x9F && head[0x1F] == 0x3D) return GameSystem.gamecube;
            if (head[0x18] == 0x5D && head[0x19] == 0x1C && head[0x1A] == 0x9E && head[0x1B] == 0xA3) return GameSystem.wii;
            foreach (var start in new[] { 0, 0x10 })
            {
                var text = System.Text.Encoding.ASCII.GetString(head, start, 0x30 - start);
                if (text.StartsWith("SEGADISCSYSTEM", StringComparison.Ordinal)) return GameSystem.segaCD;
                if (text.StartsWith("SEGA SEGASATURN", StringComparison.Ordinal)) return GameSystem.saturn;
                if (text.StartsWith("SEGA SEGAKATANA", StringComparison.Ordinal)) return GameSystem.dreamcast;
            }
            // Sector layouts: plain 2048-byte sectors, raw MODE1 (data at 16), raw MODE2 form 1 (data at 24).
            foreach (var (size, data) in new[] { (2048, 0), (2352, 24), (2352, 16) })
            {
                var descriptor = Read(file, 16L * size + data, 2048);
                if (descriptor == null || descriptor[0] != 1 || System.Text.Encoding.ASCII.GetString(descriptor, 1, 5) != "CD001") continue;
                var system = System.Text.Encoding.ASCII.GetString(descriptor, 8, 32);
                if (system.Contains("PSP GAME")) return GameSystem.psp;
                if (!system.Contains("PLAYSTATION")) return null;
                var config = FindRootFile(file, descriptor, size, data, "SYSTEM.CNF");
                if (config == null) return GameSystem.ps2;
                var lines = System.Text.Encoding.ASCII.GetString(config).Split('\n').Select(line => line.TrimStart());
                if (lines.Any(line => line.StartsWith("BOOT2", StringComparison.OrdinalIgnoreCase))) return GameSystem.ps2;
                if (lines.Any(line => line.StartsWith("BOOT", StringComparison.OrdinalIgnoreCase))) return GameSystem.ps1;
                return GameSystem.ps2;
            }
            return null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// A file in the root directory of an ISO 9660 image, read whole (small files only).
    private static byte[]? FindRootFile(FileStream file, byte[] descriptor, int sectorSize, int dataOffset, string name)
    {
        var root = BitConverter.ToUInt32(descriptor, 156 + 2);
        var length = Math.Min(BitConverter.ToUInt32(descriptor, 156 + 10), 64u * 2048);
        var directory = ReadExtent(file, root, (int)length, sectorSize, dataOffset);
        if (directory == null) return null;
        var position = 0;
        while (position < directory.Length)
        {
            int recordLength = directory[position];
            if (recordLength == 0)
            {
                position = (position / 2048 + 1) * 2048; // records don't cross sectors; the rest of this one is padding
                continue;
            }
            if (position + 33 > directory.Length) break;
            int nameLength = directory[position + 32];
            if (position + 33 + nameLength > directory.Length) break;
            var entry = System.Text.Encoding.ASCII.GetString(directory, position + 33, nameLength).Split(';')[0];
            if (entry.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                var extent = BitConverter.ToUInt32(directory, position + 2);
                var size = BitConverter.ToUInt32(directory, position + 10);
                return size > 16384 ? null : ReadExtent(file, extent, (int)size, sectorSize, dataOffset);
            }
            position += recordLength;
        }
        return null;
    }

    private static byte[]? ReadExtent(FileStream file, uint sector, int length, int sectorSize, int dataOffset)
    {
        var result = new byte[length];
        for (var done = 0; done < length; done += 2048)
        {
            var chunk = Read(file, (long)(sector + done / 2048) * sectorSize + dataOffset, Math.Min(2048, length - done));
            if (chunk == null) return null;
            chunk.CopyTo(result, done);
        }
        return result;
    }

    /// RVZ and WIA keep the disc type as a big-endian word at 0x48: 1 is GameCube, 2 is Wii.
    private static GameSystem? SniffWia(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var word = Read(file, 0x48, 4);
            if (word == null || word[0] != 0 || word[1] != 0 || word[2] != 0) return null;
            return word[3] == 1 ? GameSystem.gamecube : word[3] == 2 ? GameSystem.wii : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// Reads `count` bytes at `offset` of a file by path; fewer (or none) when the file is shorter.
    private static byte[] Read(string path, long offset, int count)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return Read(file, offset, count) ?? Array.Empty<byte>();
    }

    private static byte[]? Read(FileStream file, long offset, int count)
    {
        if (offset + count > file.Length) return null;
        file.Position = offset;
        var buffer = new byte[count];
        var done = 0;
        while (done < count)
        {
            var read = file.Read(buffer, done, count - done);
            if (read <= 0) return null;
            done += read;
        }
        return buffer;
    }

    /// A .md file is a Mega Drive image unless it reads as text (a Markdown document beside a game).
    private static bool IsMegaDriveImage(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var prefix = new byte[512];
            var read = file.Read(prefix, 0, prefix.Length);
            if (read == 0) return false;
            if (read >= 0x104 && prefix[0x100] == 'S' && prefix[0x101] == 'E' && prefix[0x102] == 'G' && prefix[0x103] == 'A') return true;
            if (read >= 2 && ((prefix[0] == 0xff && prefix[1] == 0xfe) || (prefix[0] == 0xfe && prefix[1] == 0xff))) return false;
            return prefix.Take(read).Any(b => b == 0x7f || (b < 0x20 && b != 0x09 && b != 0x0a && b != 0x0d));
        }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }
}
