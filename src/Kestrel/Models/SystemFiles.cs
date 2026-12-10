namespace Kestrel.Models;

/// Files a core can use that Kestrel Lab can't ship: BIOS and firmware dumped from the player's own consoles
/// (the iPhone's SystemFile, for the cores and emulators this build has).
public sealed record SystemFile(string Id, GameSystem System, string Title, string Detail, bool Required = false)
{
    public static readonly SystemFile DsBios = new("dsBIOS", GameSystem.nds, "BIOS and firmware",
        "Not needed: Kestrel Lab includes a free replacement. The originals (bios7.bin 16 KB, bios9.bin 4 KB, firmware.bin 128–512 KB) improve compatibility with a few games.");
    public static readonly SystemFile Ps1Bios = new("ps1BIOS", GameSystem.ps1, "BIOS",
        "Not needed: Kestrel Lab includes a replacement. The original (a 512 KB file such as scph5501.bin) improves compatibility with a few games.");
    public static readonly SystemFile GbaBios = new("gbaBIOS", GameSystem.gba, "BIOS (gba_bios.bin)",
        "Not needed: Kestrel Lab includes a replacement. The original (16 KB) shows the boot logo and helps a few games.");
    public static readonly SystemFile DreamcastBios = new("dcBIOS", GameSystem.dreamcast, "BIOS (dc_boot.bin, dc_flash.bin)",
        "Not needed: Kestrel Lab includes a replacement. The originals (dc_boot.bin 2 MB, dc_flash.bin 128 KB) show the boot screen and help a few games.");

    public static readonly SystemFile LynxBios = new("lynxBIOS", GameSystem.lynx, "Boot ROM (lynxboot.img)",
        "Not needed: Kestrel Lab includes a replacement. The original (512 bytes) is closer to the real console.");

    public static readonly SystemFile PceSystemCard = new("pceCD", GameSystem.pcEngine, "System Card (syscard3.pce)",
        "Needed for PC Engine CD (TurboGrafx-CD) games: the System Card 3.0 dump (256 KB, syscard3.pce). HuCard games need nothing.", Required: true);
    public static readonly SystemFile SaturnBios = new("saturnBIOS", GameSystem.saturn, "BIOS (sega_101.bin, mpr-17933.bin)",
        "Needed for Saturn games: a 512 KB BIOS dump. sega_101.bin is the Japanese one, mpr-17933.bin the North American and European one; with only one, it is used for every game.", Required: true);

    public static readonly SystemFile Ps2Bios = new("ps2BIOS", GameSystem.ps2, "BIOS",
        "Recommended: with a BIOS dumped from your own PS2 (a 4 MB .bin file), PS2 games run on PCSX2, which plays more of them and faster. Without one they run on Play!.");

    public static readonly SystemFile N3dsKeys = new("n3dsKeys", GameSystem.n3ds, "Keys (aes_keys.txt)",
        "Only for encrypted games. Kestrel Lab makes a decrypted copy of each once, in its data folder, with these keys dumped from your own 3DS. Decrypted games run without it.");
    public static readonly SystemFile N3dsSeeds = new("n3dsSeeds", GameSystem.n3ds, "Seeds (seeddb.bin or .dat)",
        "Only for encrypted games that use a seed (some downloaded games): a seeddb.bin, or a game's own seed file named after its title ID (00040000001BEF00.dat). Seeds you add are kept together.");

    public static readonly SystemFile Ps3Firmware = new("ps3Firmware", GameSystem.ps3, "System software (PS3UPDAT.PUP)",
        "Needed for every PS3 game: the update file from your own console (or Sony's PS3 system update you downloaded yourself). Kestrel Lab installs it into RPCS3 once.", Required: true);

    public static readonly SystemFile SwitchKeys = new("switchKeys", GameSystem.nintendoSwitch, "Keys (prod.keys)",
        "Needed for Switch games (NSP and XCI), dumped from your own Switch. Homebrew NRO files run without it.", Required: true);
    public static readonly SystemFile SwitchTitleKeys = new("switchTitleKeys", GameSystem.nintendoSwitch, "Title keys (title.keys)",
        "Only for games whose ticket isn't inside the NSP.");
    public static readonly SystemFile SwitchFirmware = new("switchFirmware", GameSystem.nintendoSwitch, "Firmware",
        "Recommended: system fonts and applets some games need. A ZIP or folder of your Switch's firmware (.nca files); Kestrel Lab installs it into Ryujinx once.");

    public static readonly SystemFile[] All = { Ps2Bios, Ps3Firmware, SwitchKeys, SwitchTitleKeys, SwitchFirmware, N3dsKeys, N3dsSeeds, DsBios, Ps1Bios, GbaBios, DreamcastBios, LynxBios, PceSystemCard, SaturnBios };

    /// Consoles that need nothing, with the sentence that says so (shown so nobody goes looking for files).
    public static readonly (GameSystem system, string note)[] NothingNeeded =
    {
        (GameSystem.gamecube, "No files needed for GameCube or Wii games."),
        (GameSystem.xbox360, "No files needed for Xbox 360 games."),
        (GameSystem.psp, "No files needed: the PSP's system files come with Kestrel Lab."),
        (GameSystem.segaCD, "No BIOS needed: the Mega CD core starts games without one."),
        (GameSystem.masterSystem, "No files needed for Master System, Game Gear or SG-1000 games."),
        (GameSystem.atari2600, "No files needed for Atari 2600 games."),
        (GameSystem.virtualBoy, "No files needed for Virtual Boy games."),
        (GameSystem.ngp, "No files needed for Neo Geo Pocket games."),
        (GameSystem.wonderSwan, "No files needed for WonderSwan games."),
        (GameSystem.jaguar, "No BIOS needed: the Jaguar core starts games without one."),
    };

    private static string Root => AppPaths.SystemFiles;
    private static string Ps2Folder => Path.Combine(Root, "pcsx2", "bios");
    private static string DreamcastFolder => Path.Combine(Root, "dc");

    private static readonly Dictionary<long, string> DsBySize = new()
    {
        [16_384] = "bios7.bin", [4_096] = "bios9.bin", [131_072] = "firmware.bin", [262_144] = "firmware.bin", [524_288] = "firmware.bin",
    };
    private static readonly string[] PceCards = { "syscard3.pce", "syscard2.pce", "syscard1.pce", "gexpress.pce" };
    private static readonly string[] SaturnNames = { "sega_101.bin", "mpr-17933.bin" };

    private static readonly string[] Ps1Names =
    {
        "scph5500.bin", "scph5501.bin", "scph5502.bin", "scph1001.bin", "scph7001.bin", "scph101.bin",
        "scph7003.bin", "scph7502.bin", "scph1000.bin", "scph3500.bin",
    };

    /// What is installed now, by name. Empty when nothing is.
    public IReadOnlyList<string> Installed
    {
        get
        {
            IEnumerable<string> In(string folder, Func<string, bool> keep) => Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder).Select(Path.GetFileName).OfType<string>().Where(keep).OrderBy(n => n)
                : Enumerable.Empty<string>();
            return (Id switch
            {
                "n3dsKeys" => File.Exists(Emulation.N3dsDecryption.KeysFile) ? new[] { "aes_keys.txt" } : Enumerable.Empty<string>(),
                "n3dsSeeds" => File.Exists(Emulation.N3dsDecryption.SeedsFile) ? new[] { SeedCount() } : Enumerable.Empty<string>(),
                "ps3Firmware" => Emulation.ExternalEmulator.Ps3FirmwareInstalled ? new[] { "Installed" } : Enumerable.Empty<string>(),
                "switchKeys" => File.Exists(Emulation.ExternalEmulator.SwitchKeysFile) ? new[] { "prod.keys" } : Enumerable.Empty<string>(),
                "switchTitleKeys" => File.Exists(Emulation.ExternalEmulator.SwitchTitleKeysFile) ? new[] { "title.keys" } : Enumerable.Empty<string>(),
                "switchFirmware" => Emulation.ExternalEmulator.SwitchFirmwareInstalled ? new[] { "Installed" } : Enumerable.Empty<string>(),
                "ps2BIOS" => In(Ps2Folder, n => n.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)),
                "dsBIOS" => In(Root, n => n is "bios7.bin" or "bios9.bin" or "firmware.bin"),
                "ps1BIOS" => In(Root, n => Ps1Names.Contains(n.ToLowerInvariant())),
                "gbaBIOS" => In(Root, n => n.Equals("gba_bios.bin", StringComparison.OrdinalIgnoreCase)),
                "dcBIOS" => In(DreamcastFolder, n => n is "dc_boot.bin" or "dc_flash.bin"),
                "lynxBIOS" => In(Root, n => n.Equals("lynxboot.img", StringComparison.OrdinalIgnoreCase)),
                "pceCD" => In(Root, n => PceCards.Contains(n.ToLowerInvariant())),
                "saturnBIOS" => In(Root, n => SaturnNames.Contains(n.ToLowerInvariant())),
                _ => Enumerable.Empty<string>(),
            }).ToList();
        }
    }

    /// Checks and copies one file. Returns the name it was installed as; throws with a sentence for the player when
    /// the file isn't the right kind.
    public string Install(string path)
    {
        var size = File.Exists(path) ? new FileInfo(path).Length : 0; // the Switch firmware can be a folder
        var name = Path.GetFileName(path.TrimEnd('\\', '/'));
        var lower = name.ToLowerInvariant();
        switch (Id)
        {
            case "n3dsKeys":
            {
                if (size > 1 << 20) throw new InvalidDataException($"{name} isn't an aes_keys.txt.");
                var text = File.ReadAllText(path);
                var missing = Emulation.N3dsDecryption.MissingKeys(text);
                Directory.CreateDirectory(Path.GetDirectoryName(Emulation.N3dsDecryption.KeysFile)!);
                AtomicFile.Write(Emulation.N3dsDecryption.KeysFile, global::System.Text.Encoding.UTF8.GetBytes(text));
                if (missing.Length > 0) Log.Write("aes_keys.txt lacks " + string.Join(", ", missing));
                return "aes_keys.txt";
            }
            case "ps3Firmware":
                if (!lower.EndsWith(".pup") || size < 100L << 20) throw new InvalidDataException($"{name} isn't the PS3 system software. Add PS3UPDAT.PUP (about 200 MB).");
                Emulation.ExternalEmulator.InstallPs3Firmware(path);
                return "Installed";
            case "switchKeys":
            {
                // A text file of "name = hex" lines with header_key among them (the iPhone's check).
                var text = size < 1 << 20 ? File.ReadAllText(path) : "";
                if (!KeyLines(text).Any(k => k.name == "header_key" && k.value.Length == 64))
                    throw new InvalidDataException($"{name} isn't a prod.keys file. It's a text file with a header_key line, dumped from your Switch.");
                Directory.CreateDirectory(Path.GetDirectoryName(Emulation.ExternalEmulator.SwitchKeysFile)!);
                AtomicFile.Write(Emulation.ExternalEmulator.SwitchKeysFile, global::System.Text.Encoding.UTF8.GetBytes(text));
                return "prod.keys";
            }
            case "switchTitleKeys":
            {
                var text = size < 4 << 20 ? File.ReadAllText(path) : "";
                if (!KeyLines(text).Any(k => k.name.Length == 32 && k.value.Length == 32))
                    throw new InvalidDataException($"{name} isn't a title.keys file. Each line is a 32-character rights ID, =, and a 32-character key.");
                Directory.CreateDirectory(Path.GetDirectoryName(Emulation.ExternalEmulator.SwitchTitleKeysFile)!);
                AtomicFile.Write(Emulation.ExternalEmulator.SwitchTitleKeysFile, global::System.Text.Encoding.UTF8.GetBytes(text));
                return "title.keys";
            }
            case "switchFirmware":
                if (!Directory.Exists(path) && !lower.EndsWith(".zip") && !lower.EndsWith(".xci"))
                    throw new InvalidDataException($"{name} isn't Switch firmware. Add a ZIP or folder of your Switch's firmware (.nca files).");
                Emulation.ExternalEmulator.InstallSwitchFirmware(path);
                return "Installed";
            case "n3dsSeeds":
            {
                var added = Emulation.N3dsDecryption.AddSeeds(path);
                return added == 1 ? "1 seed" : $"{added} seeds";
            }
            case "ps2BIOS":
                if (size != 4 * 1024 * 1024) throw new InvalidDataException($"{name} isn't a PS2 BIOS. A PS2 BIOS dump is exactly 4 MB.");
                return Copy(path, Ps2Folder, lower.EndsWith(".bin") ? name : name + ".bin");
            case "dsBIOS":
                if (!DsBySize.TryGetValue(size, out var ds))
                    throw new InvalidDataException($"{name} isn't a DS BIOS or firmware dump (bios7.bin is 16 KB, bios9.bin 4 KB, firmware.bin 128–512 KB).");
                // 16 KB is also the GBA BIOS's size: a file named for the GBA isn't the DS's bios7.
                if (ds == "bios7.bin" && lower.Contains("gba")) throw new InvalidDataException($"{name} looks like a GBA BIOS. Add it under Game Boy Advance.");
                return Copy(path, Root, ds);
            case "ps1BIOS":
                if (size != 512 * 1024) throw new InvalidDataException($"{name} isn't a PlayStation BIOS. Those dumps are exactly 512 KB.");
                return Copy(path, Root, Ps1Names.Contains(lower) ? lower : "scph5501.bin");
            case "gbaBIOS":
                if (size != 16 * 1024) throw new InvalidDataException($"{name} isn't a GBA BIOS. That dump is exactly 16 KB.");
                return Copy(path, Root, "gba_bios.bin");
            case "dcBIOS":
                if (size == 2 * 1024 * 1024) return Copy(path, DreamcastFolder, "dc_boot.bin");
                if (size == 128 * 1024) return Copy(path, DreamcastFolder, "dc_flash.bin");
                throw new InvalidDataException($"{name} isn't a Dreamcast BIOS (dc_boot.bin is 2 MB, dc_flash.bin 128 KB).");
            case "lynxBIOS":
                if (size != 512) throw new InvalidDataException($"{name} isn't a Lynx boot ROM. That dump is exactly 512 bytes.");
                return Copy(path, Root, "lynxboot.img");
            case "pceCD":
                if (size is not (256 * 1024 or 256 * 1024 + 512))
                    throw new InvalidDataException($"{name} isn't a PC Engine System Card. That dump is 256 KB.");
                return Copy(path, Root, PceCards.Contains(lower) ? lower : "syscard3.pce");
            case "saturnBIOS":
            {
                if (size != 512 * 1024) throw new InvalidDataException($"{name} isn't a Saturn BIOS. That dump is exactly 512 KB.");
                if (RomIdentifier.IsSystemFile(path) && !IsSaturnName(lower))
                    throw new InvalidDataException($"{name} looks like a PlayStation BIOS. Add it under PlayStation.");
                // The core picks the file by the game's region. The name says which this is; with only one installed,
                // it stands in for the other region too (the two run each other's games).
                var japan = lower.Contains("101") || lower.Contains("jp") || lower.Contains("japan");
                var own = japan ? "sega_101.bin" : "mpr-17933.bin";
                var other = japan ? "mpr-17933.bin" : "sega_101.bin";
                Copy(path, Root, own);
                var otherPath = Path.Combine(Root, other);
                if (!File.Exists(otherPath) || File.Exists(otherPath + ".standin")) { Copy(path, Root, other); File.WriteAllText(otherPath + ".standin", own); }
                File.Delete(Path.Combine(Root, own + ".standin"));
                return own;
            }
            default:
                throw new InvalidDataException($"{name} isn't a system file Kestrel Lab uses.");
        }
    }

    public void Remove()
    {
        if (Id == "ps3Firmware")
        {
            try { Directory.Delete(Path.Combine(Emulation.ExternalEmulator.Rpcs3.DataFolder, "dev_flash"), recursive: true); } catch (IOException) { }
            return;
        }
        if (Id == "switchFirmware") { Emulation.ExternalEmulator.RemoveSwitchFirmware(); return; }
        if (Id == "switchKeys") { try { File.Delete(Emulation.ExternalEmulator.SwitchKeysFile); } catch (IOException) { } return; }
        if (Id == "switchTitleKeys") { try { File.Delete(Emulation.ExternalEmulator.SwitchTitleKeysFile); } catch (IOException) { } return; }
        if (Id == "n3dsKeys") { try { File.Delete(Emulation.N3dsDecryption.KeysFile); } catch (IOException) { } return; }
        if (Id == "n3dsSeeds") { try { File.Delete(Emulation.N3dsDecryption.SeedsFile); } catch (IOException) { } return; }
        var folder = Id switch { "dcBIOS" => DreamcastFolder, "ps2BIOS" => Ps2Folder, _ => Root };
        foreach (var name in Installed)
            try { File.Delete(Path.Combine(folder, name)); File.Delete(Path.Combine(folder, name + ".standin")); } catch (IOException) { }
    }

    /// A System Card dump's usual names ("syscard3", "[BIOS] Super CD-ROM System (Japan) (v3.0)", "Games Express").
    public static bool IsPceCardName(string lower) => lower.StartsWith("syscard", StringComparison.Ordinal) || lower.StartsWith("gexpress", StringComparison.Ordinal)
        || lower.Contains("[bios]") && (lower.Contains("cd-rom system") || lower.Contains("games express") || lower.Contains("system card"));

    /// A Saturn BIOS dump's usual names ("sega_101", "mpr-17933", "Sega Saturn BIOS v1.01 (JAP)").
    public static bool IsSaturnName(string lower) => lower.StartsWith("sega_10", StringComparison.Ordinal) || lower.StartsWith("mpr-1793", StringComparison.Ordinal)
        || lower.Contains("saturn") && lower.Contains("bios");

    /// A keys file's "name = value" lines (value hexadecimal), for checking prod.keys and title.keys.
    private static IEnumerable<(string name, string value)> KeyLines(string text) =>
        text.Split('\n').Select(line => line.Split('=', 2)).Where(parts => parts.Length == 2)
            .Select(parts => (name: parts[0].Trim().ToLowerInvariant(), value: parts[1].Trim()))
            .Where(k => k.value.Length > 0 && k.value.All(Uri.IsHexDigit));

    /// "12 seeds", from seeddb.bin's count.
    private static string SeedCount()
    {
        try
        {
            using var file = File.OpenRead(Emulation.N3dsDecryption.SeedsFile);
            var head = new byte[4];
            var count = file.Read(head, 0, 4) == 4 ? BitConverter.ToInt32(head, 0) : 0;
            return count == 1 ? "1 seed" : $"{count} seeds";
        }
        catch (IOException) { return "seeddb.bin"; }
    }

    private static string Copy(string source, string folder, string name)
    {
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, name);
        var staged = target + ".adding";
        File.Copy(source, staged, overwrite: true);
        File.Move(staged, target, overwrite: true);
        return name;
    }

    /// Which system file a file dropped in with games is, by its name and size; null when it doesn't look like one.
    /// Only clear cases: a BIOS-like name and the right size.
    public static SystemFile? Recognise(string path)
    {
        try
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            var lower = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            var size = new FileInfo(path).Length;
            if (ext == ".img" && lower == "lynxboot") return size == 512 ? LynxBios : null;
            if (ext == ".txt" && lower == "aes_keys" && size < 1 << 20) return N3dsKeys;
            if (ext == ".pup" && size > 100L << 20) return Ps3Firmware;
            if (ext == ".keys" && size < 4 << 20) return lower == "title" ? SwitchTitleKeys : lower is "prod" or "keys" ? SwitchKeys : null;
            if (lower == "seeddb" && ext == ".bin" || Emulation.N3dsDecryption.SingleSeedTitleId(path) != null) return N3dsSeeds;
            if (ext == ".pce" && IsPceCardName(lower)) return size is 256 * 1024 or 256 * 1024 + 512 ? PceSystemCard : null;
            if (ext is ".bin" && size == 512 * 1024 && IsSaturnName(lower)) return SaturnBios;
            if (ext is not (".bin" or ".rom" or ".bios")) return null;
            if (size == 16 * 1024 && (lower.Contains("gba") || lower == "gba_bios")) return GbaBios;
            if (lower is "bios7" or "bios9" or "firmware" || lower.StartsWith("nds", StringComparison.Ordinal) && lower.Contains("bios"))
                return DsBySize.ContainsKey(size) ? DsBios : null;
            if (size == 512 * 1024 && (lower.StartsWith("scph", StringComparison.Ordinal) || RomIdentifier.IsSystemFile(path))) return Ps1Bios;
            if (size == 4 * 1024 * 1024 && ext == ".bin" && RomIdentifier.IsSystemFile(path)) return Ps2Bios;
            if (lower is "dc_boot" or "dc_flash" || lower.StartsWith("dc_bios", StringComparison.Ordinal)) return size is 2 * 1024 * 1024 or 128 * 1024 ? DreamcastBios : null;
            return null;
        }
        catch (Exception) { return null; }
    }
}
