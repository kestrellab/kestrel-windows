namespace Kestrel.Models;

/// Which console a file belongs to: by its extension (the iOS app's RomIdentifier), and by the disc header when the
/// extension is shared. .iso, .rvz and .wia are read the way the iOS importer reads them (Texel/Import/RomIdentifier.swift
/// sniffDisc and sniffWIA), plus PlayStation 1, Sega CD and Saturn discs, which name themselves too. A disc that names
/// no console (a Windows or Linux installer, a backup) is not a game and is left out.
/// A .zip or .7z holding a cartridge game counts as that game (Archives). Still to come: .elf.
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
        // NUP ("NX Package"): a Switch 2 game with its updates and DLC in one file, which Lichii opens.
        ["nup"] = GameSystem.nintendoSwitch2,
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
        [GameSystem.genesis] = new[] { "md", "gen", "smd", "bin" },
        [GameSystem.segaCD] = new[] { "cue", "chd", "iso" },
        [GameSystem.ps1] = new[] { "cue", "bin", "chd", "pbp", "m3u", "img", "iso", "exe" },
        [GameSystem.nds] = new[] { "nds", "dsi" },
    };

    /// A NUP container starts "NUP" 0x01 (Lichii's file_sys/nup_container.h).
    private static bool IsNup(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var magic = new byte[4];
            return stream.Read(magic, 0, 4) == 4 && magic[0] == 'N' && magic[1] == 'U' && magic[2] == 'P' && magic[3] == 1;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    public static GameSystem? Classify(string path, bool strict = false)
    {
        var ext = System.IO.Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        // PS3 and Xbox 360 games kept as folders (ConsoleFolders): EBOOT.BIN beside PARAM.SFO, default.xex, packages.
        if (ext == "bin" && System.IO.Path.GetFileName(path).Equals("EBOOT.BIN", StringComparison.OrdinalIgnoreCase) && ConsoleFolders.Ps3Root(path) != null)
            return GameSystem.ps3;
        if (ext == "xex") return !strict || System.IO.Path.GetFileName(path).Equals("default.xex", StringComparison.OrdinalIgnoreCase) ? GameSystem.xbox360 : null;
        if (ext.Length == 0) return ConsoleFolders.IsXboxPackage(path) ? GameSystem.xbox360 : null;
        if (strict && Ambiguous.Contains(ext)) return null;
        // Switch updates and DLC go with their game rather than being listed (SwitchContent).
        if (ext == "nsp" && SwitchContent.IsAddOn(path)) return null;
        if (ext == "nup") return IsNup(path) ? GameSystem.nintendoSwitch2 : null;
        // Switch 2 games carry a program ID starting 04 (Switch games 01); the name tells when it has the ID in it.
        if (ext is "nsp" or "xci" && SwitchContent.IsSwitch2(path)) return GameSystem.nintendoSwitch2;
        switch (ext)
        {
            case "md": return IsMegaDriveImage(path) ? GameSystem.genesis : null;
            case "iso": return SniffDisc(path);
            case "rvz": case "wia": return SniffWia(path);
            case "cue": return SniffCue(path, strict);
            case "chd": return SniffChd(path);
            case "m3u": return SniffPlaylist(path, strict);
            case "bin": return SniffBin(path, strict);
            case "zip" or "7z": return Archives.GameInside(path) is { } inside && !(strict && Ambiguous.Contains(inside.ext)) ? inside.system : null;
        }
        if (!ByExtension.TryGetValue(ext, out var system)) return null;
        if (ext == "pce" && SystemFile.IsPceCardName(System.IO.Path.GetFileNameWithoutExtension(path).ToLowerInvariant())) return null;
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
    /// The console an extension always means, without reading the file (null for disc images and other shared ones).
    public static GameSystem? FromExtension(string ext) => ByExtension.TryGetValue(ext.TrimStart('.'), out var system) ? system : null;

    public static IEnumerable<string> KnownExtensions => ByExtension.Keys.Concat(new[] { "md", "iso", "rvz", "wia", "cue", "chd", "m3u", "bin", "zip", "7z", "xex" });

    /// The console a cartridge file inside an archive belongs to, by its name (headers are checked once unpacked).
    public static GameSystem? CartridgeSystem(string ext) => ext switch
    {
        "md" => GameSystem.genesis,
        _ => ByExtension.TryGetValue(ext, out var system) && system is not (GameSystem.ps1 or GameSystem.psp or GameSystem.gamecube
            or GameSystem.wii or GameSystem.wiiu or GameSystem.dreamcast or GameSystem.nintendoSwitch or GameSystem.nintendoSwitch2 or GameSystem.n3ds) ? system : null,
    };

    // MARK: CD images (the iPhone importer's rules, plus a look at the disc itself)

    /// The files a .cue or .m3u names, beside it.
    public static List<string> Companions(string sheet)
    {
        var folder = System.IO.Path.GetDirectoryName(sheet) ?? "";
        var files = new List<string>();
        foreach (var raw in File.ReadLines(sheet).Take(400))
        {
            var line = raw.Trim();
            string? name = null;
            if (System.IO.Path.GetExtension(sheet).Equals(".cue", StringComparison.OrdinalIgnoreCase))
            {
                if (!line.StartsWith("FILE ", StringComparison.OrdinalIgnoreCase)) continue;
                var rest = line[5..].Trim();
                if (rest.StartsWith('"')) { var end = rest.IndexOf('"', 1); name = end > 0 ? rest[1..end] : null; }
                else name = rest.Split(' ')[0];
            }
            else if (line.Length > 0 && !line.StartsWith('#')) name = line;
            if (name == null) continue;
            var full = System.IO.Path.Combine(folder, name);
            if (File.Exists(full)) files.Add(full);
        }
        return files;
    }

    /// A cue sheet: the first track's data says the console; a PlayStation CD is the default, as on iPhone.
    private static GameSystem? SniffCue(string path, bool strict)
    {
        try
        {
            var tracks = Companions(path);
            if (tracks.Count == 0) return null;
            if (IsPcEngineCd(path)) return GameSystem.pcEngine;
            var found = SniffDisc(tracks[0]);
            if (found is GameSystem.segaCD or GameSystem.dreamcast or GameSystem.saturn or GameSystem.ps1 or GameSystem.ps2) return found;
            if (found == null && strict) return null;
            return GameSystem.ps1;
        }
        catch (Exception) { return null; }
    }

    /// A PC Engine CD: its first data track's second sector starts its boot program with "PC Engine CD-ROM SYSTEM"
    /// at 0x20 (the check Mednafen makes). The data track is found from the cue sheet (its own file, or an INDEX 01
    /// time into a single .bin).
    private static bool IsPcEngineCd(string cue)
    {
        var folder = System.IO.Path.GetDirectoryName(cue) ?? "";
        string? file = null;
        foreach (var raw in File.ReadLines(cue).Take(400))
        {
            var line = raw.Trim();
            if (line.StartsWith("FILE ", StringComparison.OrdinalIgnoreCase))
            {
                var rest = line[5..].Trim();
                file = rest.StartsWith('"') && rest.IndexOf('"', 1) is var end && end > 0 ? rest[1..end] : rest.Split(' ')[0];
                continue;
            }
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3 && parts[0].Equals("TRACK", StringComparison.OrdinalIgnoreCase))
            {
                if (!parts[2].StartsWith("MODE1", StringComparison.OrdinalIgnoreCase)) continue;
                var sectorSize = parts[2].EndsWith("2048") ? 2048 : 2352;
                var dataOffset = sectorSize == 2048 ? 0 : 16;
                // The INDEX 01 that follows gives where the track starts in its file.
                long start = 0;
                foreach (var next in File.ReadLines(cue).SkipWhile(l => l.Trim() != line).Skip(1).Take(4))
                {
                    var index = next.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (index.Length == 3 && index[0].Equals("INDEX", StringComparison.OrdinalIgnoreCase) && index[1] == "01")
                    {
                        var time = index[2].Split(':');
                        if (time.Length == 3) start = (long.Parse(time[0]) * 60 * 75 + long.Parse(time[1]) * 75 + long.Parse(time[2])) * sectorSize;
                        break;
                    }
                }
                if (file == null) return false;
                var full = System.IO.Path.Combine(folder, file);
                if (!File.Exists(full)) return false;
                var sector = Read(full, start + sectorSize + dataOffset, 0x40);
                return sector.Length == 0x40 && System.Text.Encoding.ASCII.GetString(sector, 0x20, 23) == "PC Engine CD-ROM SYSTEM";
            }
        }
        return false;
    }

    /// CHD: Dreamcast when its metadata has a GD-ROM track. A disc whose first track is music and which has a MODE1
    /// data track is a PC Engine CD (every one starts with a warning track; PlayStation, Sega CD and Saturn discs
    /// start with data). A first track of MODE1 data is a Sega CD or Saturn disc: which one can only be read from
    /// the compressed sectors, so the folder's name decides ("Saturn" in it), and Sega CD otherwise. The rest are
    /// PlayStation (iPhone rule).
    private static GameSystem? SniffChd(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var header = Read(file, 0, 56);
            if (header == null || System.Text.Encoding.ASCII.GetString(header, 0, 8) != "MComprHD") return null;
            var version = (uint)(header[12] << 24 | header[13] << 16 | header[14] << 8 | header[15]);
            if (version is < 3 or > 5) return GameSystem.ps1;
            var field = version == 5 ? 48 : 36;
            ulong offset = 0;
            for (var i = 0; i < 8; i++) offset = offset << 8 | header[field + i];
            var visited = new HashSet<ulong>();
            var types = new SortedDictionary<int, string>();
            while (offset != 0 && visited.Count < 128 && visited.Add(offset))
            {
                var record = Read(file, (long)offset, 16);
                if (record == null) break;
                var tag = System.Text.Encoding.ASCII.GetString(record, 0, 4);
                if (tag is "CHGD" or "CHGT") return GameSystem.dreamcast;
                var length = record[5] << 16 | record[6] << 8 | record[7];
                if (tag is "CHT2" or "CHTR" && length is > 0 and < 512 && Read(file, (long)offset + 16, length) is { } text)
                {
                    // "TRACK:1 TYPE:AUDIO SUBTYPE:NONE FRAMES:..."
                    var fields = System.Text.Encoding.ASCII.GetString(text).TrimEnd('\0').Split(' ')
                        .Select(field => field.Split(':')).Where(pair => pair.Length == 2).ToDictionary(pair => pair[0], pair => pair[1]);
                    if (fields.TryGetValue("TRACK", out var number) && int.TryParse(number, out var track) && fields.TryGetValue("TYPE", out var type))
                        types[track] = type;
                }
                offset = 0;
                for (var i = 8; i < 16; i++) offset = offset << 8 | record[i];
            }
            if (types.Count > 0)
            {
                var first = types.First().Value;
                if (first == "AUDIO" && types.Values.Any(type => type.StartsWith("MODE1", StringComparison.Ordinal))) return GameSystem.pcEngine;
                if (first.StartsWith("MODE1", StringComparison.Ordinal))
                    return path.Contains("saturn", StringComparison.OrdinalIgnoreCase) ? GameSystem.saturn : GameSystem.segaCD;
            }
            return GameSystem.ps1;
        }
        catch (Exception) { return null; }
    }

    /// A multi-disc playlist: the first disc's console.
    private static GameSystem? SniffPlaylist(string path, bool strict)
    {
        try
        {
            var discs = Companions(path);
            if (discs.Count == 0) return null;
            var ext = System.IO.Path.GetExtension(discs[0]).TrimStart('.').ToLowerInvariant();
            if (ext == "m3u") return null;
            return Classify(discs[0], strict) ?? (strict ? null : GameSystem.ps1);
        }
        catch (Exception) { return null; }
    }

    /// .bin: a track a .cue beside it names belongs to that cue. Otherwise a small file is a Mega Drive cartridge
    /// (checked for its SEGA header) and a large one a disc track.
    private static GameSystem? SniffBin(string path, bool strict)
    {
        try
        {
            var folder = System.IO.Path.GetDirectoryName(path) ?? "";
            foreach (var cue in Directory.EnumerateFiles(folder, "*.cue").Take(200))
                if (Companions(cue).Any(track => System.IO.Path.GetFullPath(track).Equals(System.IO.Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))) return null;
            if (IsSystemFile(path)) return null;
            var size = new FileInfo(path).Length;
            if (size <= 8 * 1024 * 1024)
                return IsMegaDriveImage(path) ? GameSystem.genesis : strict ? null : GameSystem.genesis;
            return SniffDisc(path) ?? (strict ? null : GameSystem.ps1);
        }
        catch (Exception) { return null; }
    }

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
            if (ConsoleFolders.IsXbox360Disc(file)) return GameSystem.xbox360;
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
                if (system.Contains("PS3VOLUME") || FindRootFile(file, descriptor, size, data, "PS3_DISC.SFB") != null) return GameSystem.ps3;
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
    /// A console's BIOS dump kept as .bin (PlayStation SCPH files, PS2 BIOS): not a game. Told by its size (512 KiB or
    /// 4 MiB) with no Mega Drive header, and either a BIOS-like name or Sony's copyright near the start.
    public static bool IsSystemFile(string path)
    {
        try
        {
            if (!path.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)) return false;
            var size = new FileInfo(path).Length;
            if (size is not (512 * 1024 or 4 * 1024 * 1024)) return false;
            var head = Read(path, 0, 0x10000);
            if (head.Length > 0x104 && head[0x100] == 'S' && head[0x101] == 'E' && head[0x102] == 'G' && head[0x103] == 'A') return false;
            var name = System.IO.Path.GetFileNameWithoutExtension(path);
            if (System.Text.RegularExpressions.Regex.IsMatch(name, @"scph|bios|ps1_rom|psxonpsp|sega_10|mpr-1793", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return true;
            return System.Text.Encoding.ASCII.GetString(head).Contains("Sony Computer Entertainment", StringComparison.Ordinal);
        }
        catch (Exception) { return false; }
    }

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
