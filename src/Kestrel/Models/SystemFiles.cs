namespace Kestrel.Models;

/// Files a core can use that Kestrel Lab can't ship: BIOS and firmware dumped from the player's own consoles
/// (the iPhone's SystemFile, for the cores and emulators this build has). The later batches' files (the second batch,
/// the home computers' ROMs, the third, fourth and extras batches) keep the iPhone's ids, names and folders: each goes
/// into the System folder (the libretro system directory) under the name and subfolder its core opens.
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

    public static readonly SystemFile MasterSystemBios = new("masterSystemBIOS", GameSystem.masterSystem, "BIOS (bios.sms)",
        "Not needed: games start without it. The boot ROM from your own Master System shows the Sega logo first (turn on the BIOS in the game's core options), and a few consoles had a game built in.");
    public static readonly SystemFile GameGearBios = new("gameGearBIOS", GameSystem.gameGear, "BIOS (bios.gg)",
        "Not needed: games start without it. The boot ROM from your own Game Gear shows the Sega logo first (turn on the BIOS in the game's core options).");
    public static readonly SystemFile FdsBios = new("fdsBIOS", GameSystem.nes, "Disk System BIOS (disksys.rom)",
        "Needed for Famicom Disk System games (FDS): the 8 KB BIOS from your own Disk System. Cartridge games don't need it.");

    public static readonly SystemFile LynxBios = new("lynxBIOS", GameSystem.lynx, "Boot ROM (lynxboot.img)",
        "Not needed: Kestrel Lab includes a replacement. The original (512 bytes) is closer to the real console.");

    public static readonly SystemFile PceSystemCard = new("pceCD", GameSystem.pcEngine, "System Card (syscard3.pce)",
        "Needed for PC Engine CD (TurboGrafx-CD) games: the System Card 3.0 dump (256 KB, syscard3.pce). HuCard games need nothing.", Required: true);
    public static readonly SystemFile SaturnBios = new("saturnBIOS", GameSystem.saturn, "BIOS (sega_101.bin, mpr-17933.bin)",
        "Recommended: with a 512 KB BIOS dump from your own Saturn, Saturn games run on Beetle Saturn, the most accurate. Without one they run on Yabause's built-in stand-in, which plays fewer games correctly. sega_101.bin is the Japanese one, mpr-17933.bin the North American and European one; with only one, it is used for every game.");

    public static readonly SystemFile Ps2Bios = new("ps2BIOS", GameSystem.ps2, "BIOS",
        "Recommended: with a BIOS dumped from your own PS2 (a 4 MB .bin file), PS2 games run on PCSX2, which plays more of them and faster. Without one they run on Play!.");

    public static readonly SystemFile N3dsKeys = new("n3dsKeys", GameSystem.n3ds, "Keys (aes_keys.txt)",
        "Only for encrypted games. Kestrel Lab makes a decrypted copy of each once, in its data folder, with these keys dumped from your own 3DS. Decrypted games run without it.");
    public static readonly SystemFile N3dsSeeds = new("n3dsSeeds", GameSystem.n3ds, "Seeds (seeddb.bin or .dat)",
        "Only for encrypted games that use a seed (some downloaded games): a seeddb.bin, or a game's own seed file named after its title ID (00040000001BEF00.dat). Seeds you add are kept together.");

    public static readonly SystemFile Ps3Firmware = new("ps3Firmware", GameSystem.ps3, "System software (PS3UPDAT.PUP)",
        "Needed for every PS3 game: the update file from your own console (or Sony's PS3 system update you downloaded yourself). Kestrel Lab installs it into RPCS3 once.", Required: true);

    public static readonly SystemFile XboxBios = new("xboxBIOS", GameSystem.xbox, "BIOS (flash ROM)",
        "Needed for every Xbox game: the BIOS dumped from your own Xbox, 256 KB or 1 MB.", Required: true);
    public static readonly SystemFile XboxMcpx = new("xboxMCPX", GameSystem.xbox, "MCPX boot ROM",
        "Needed for every Xbox game: the boot ROM dumped from your own Xbox, exactly 512 bytes.", Required: true);
    public static readonly SystemFile XboxHdd = new("xboxHDD", GameSystem.xbox, "Hard disk image",
        "Needed for every Xbox game: an image of your own Xbox's hard disk (.qcow2, or a raw image of the whole disk). Games keep their saves on it. Kestrel Lab copies it into its data folder once.", Required: true);

    public static readonly SystemFile WiiUKeys = new("wiiuKeys", GameSystem.wiiu, "Keys (keys.txt)",
        "Only for Wii U disc images (.wud and .wux): the disc keys from your own console, one per line. Installed games and .wua files run without it.");
    public static readonly SystemFile VitaFirmware = new("vitaFirmware", GameSystem.vita, "System software (PSVUPDAT.PUP)",
        "Recommended: Vita3K runs some games without it, more with it. The update file from your own PS Vita; the font package PSP2UPDAT.PUP is added the same way. Kestrel Lab installs it into Vita3K once.");

    public static readonly SystemFile SwitchKeys = new("switchKeys", GameSystem.nintendoSwitch, "Keys (prod.keys)",
        "Needed for Switch games (NSP and XCI), dumped from your own Switch. Homebrew NRO files run without it.", Required: true);
    public static readonly SystemFile SwitchTitleKeys = new("switchTitleKeys", GameSystem.nintendoSwitch, "Title keys (title.keys)",
        "Only for games whose ticket isn't inside the NSP.");
    public static readonly SystemFile SwitchFirmware = new("switchFirmware", GameSystem.nintendoSwitch, "Firmware",
        "Recommended: system fonts and applets some games need. A ZIP or folder of your Switch's firmware (.nca files); Kestrel Lab installs it into Ryujinx once.");

    // MARK: The second batch (SystemFilesView.swift)

    public static readonly SystemFile IntellivisionBios = new("intellivisionBIOS", GameSystem.intellivision, "Executive and GROM (exec.bin, grom.bin)",
        "Needed for Intellivision games: the Executive ROM (exec.bin, 8 KB) and the Graphics ROM (grom.bin, 2 KB) from your own console. Add both.", Required: true);
    public static readonly SystemFile ColecoBios = new("colecoBIOS", GameSystem.colecoVision, "BIOS (colecovision.rom)",
        "Needed for ColecoVision games: the 8 KB OS-7 ROM from your own console.", Required: true);
    public static readonly SystemFile Atari5200Bios = new("atari5200BIOS", GameSystem.atari5200, "BIOS (5200.rom)",
        "Recommended: without it Kestrel Lab uses a free replacement (Altirra's 5200 OS), which runs most games. The 2 KB original from your own 5200 runs every game.");
    public static readonly SystemFile Atari7800Bios = new("atari7800BIOS", GameSystem.atari7800, "BIOS (7800 BIOS (U).rom)",
        "Not needed: games start without it. The original from your own 7800 (4 KB, or 16 KB for a PAL console) shows the Atari logo first, but it refuses to start homebrew that Atari's check doesn't accept.");
    public static readonly SystemFile PcfxBios = new("pcfxBIOS", GameSystem.pcfx, "BIOS (pcfx.rom)",
        "Needed for PC-FX games: the 1 MB BIOS from your own PC-FX.", Required: true);
    public static readonly SystemFile PokemonMiniBios = new("pokemonMiniBIOS", GameSystem.pokemonMini, "BIOS (bios.min)",
        "Not needed: Kestrel Lab's engine includes a free replacement. The 4 KB original from your own Pokémon Mini shows the console's own start-up.");

    // MARK: Home computers (SystemFilesView.swift, ComputerSupport.swift, ComputerSupport2.swift, ExtrasBatch.swift)

    public static readonly SystemFile MsxBios = new("msxBIOS", GameSystem.msx, "MSX2+ BIOS",
        "Only for disks and tapes: cartridges run on C-BIOS, a free MSX BIOS included with Kestrel Lab. Three files from your own MSX2+, with blueMSX's names: MSX2P.rom, MSX2PEXT.rom and PANASONICDISK.rom.");
    public static readonly SystemFile AmigaKickstart = new("amigaKickstart", GameSystem.amiga, "Kickstart",
        "Not needed: games start on AROS, a free replacement. Some games only run on the real one, from your own Amiga: Kickstart 1.3 (kick34005.A500) for floppy games, 3.1 (kick40068.A1200) for WHDLoad and hard disk games.");
    public static readonly SystemFile C64Roms = new("c64ROMs", GameSystem.c64, "C64 ROMs (KERNAL, BASIC, character, 1541)",
        "Needed for Commodore 64 games: the KERNAL (8 KB), BASIC (8 KB) and character (4 KB) ROMs from your own C64, and the 16 KB 1541 drive ROM for disks. Kestrel Lab doesn't include them. VICE's names (kernal-901227-03.bin and so on) or any name with kernal, basic or chargen in it work.", Required: true);
    public static readonly SystemFile Vic20Roms = new("vic20ROMs", GameSystem.vic20, "VIC-20 ROMs (KERNAL, BASIC, character, 1541)",
        "Needed for VIC-20 games: the KERNAL (8 KB, the PAL kernal.901486-07), BASIC (8 KB) and character (4 KB) ROMs from your own VIC-20, and the 16 KB 1541 drive ROM for disks. Kestrel Lab doesn't include them. VICE's names or names with the part number work.", Required: true);
    public static readonly SystemFile C128Roms = new("c128ROMs", GameSystem.c128, "C128 ROMs (KERNAL, BASIC, character, C64, 1571)",
        "Needed for Commodore 128 games: the C128's KERNAL, BASIC low and high (16 KB each) and character ROM (8 KB), the C64 BASIC and KERNAL (8 KB each), and the 32 KB 1571 drive ROM for disks. Use VICE's names (kernal-318020-05.bin and so on) or names with the part number.", Required: true);
    public static readonly SystemFile Plus4Roms = new("plus4ROMs", GameSystem.plus4, "Plus/4 ROMs (KERNAL, BASIC, 3-plus-1, 1541)",
        "Needed for Plus/4 games: the KERNAL and BASIC (16 KB each, kernal-318004-05.bin and basic-318006-01.bin) and the two 3-plus-1 ROMs (317053 and 317054), and the 1541 drive ROM for disks. Use VICE's names or names with the part number.", Required: true);
    public static readonly SystemFile PetRoms = new("petROMs", GameSystem.pet, "PET ROMs (KERNAL, BASIC, editor, character)",
        "Needed for PET games, which run on a PET 8032: the BASIC 4 (12 KB), KERNAL 4 (4 KB), 80-column editor and character ROMs (2 KB each), and the 2031 drive ROM for disks. Use VICE's names or names with the part number.", Required: true);
    public static readonly SystemFile SpectrumRoms = new("spectrumROMs", GameSystem.zxSpectrum, "Pentagon and TR-DOS ROMs",
        "Only for TR-DOS disks (.trd, .scl), which run on a Pentagon 128: 128p-0.rom, 128p-1.rom and trdos.rom. Every other Spectrum game runs on the ROMs built in, which Amstrad lets anyone share.");
    public static readonly SystemFile Atari8bitRoms = new("atari8bitROMs", GameSystem.atari8bit, "OS and BASIC ROMs",
        "Not needed: games start on Altirra's free OS and BASIC, included. Atari's own from your computer (ATARIXL.ROM, 16 KB; ATARIOSB.ROM, 10 KB; ATARIBAS.ROM, 8 KB) help the few games that only run on them.");
    // The iPhone starts games on EmuTOS (a free TOS it ships); this build doesn't include it yet, so the player's own is needed.
    public static readonly SystemFile AtariSTTos = new("atariSTTOS", GameSystem.atariST, "TOS",
        "Needed for Atari ST games: a TOS from your own ST (192 KB for TOS 1, 256 KB for TOS 1.62 or 2.06). EmuTOS, the free TOS the iPhone app starts games on, isn't included in this build yet.", Required: true);
    public static readonly SystemFile MacRom = new("macROM", GameSystem.mac, "Mac II ROM (MacII.ROM)",
        "Needed for Macintosh games: the 256 KB ROM of a Macintosh II from your own Mac (MacII.ROM). Kestrel Lab emulates a Mac II, which runs System 6 and 7 and black-and-white and color games.", Required: true);
    public static readonly SystemFile X1Rom = new("x1ROM", GameSystem.x1, "IPL ROM (IPLROM.X1)",
        "Needed for Sharp X1 games: the IPL ROM from your own X1 (IPLROM.X1).", Required: true);
    public static readonly SystemFile Pc98Bios = new("pc98BIOS", GameSystem.pc98, "BIOS and font",
        "Recommended: games can start without them on a simulated BIOS, but text needs the font. From your own PC-98, with Neko Project II's names: font.rom (or font.bmp), bios.rom, itf.rom and sound.rom.");
    public static readonly SystemFile AppleIIRoms = new("appleIIROMs", GameSystem.appleII, "Apple II ROMs",
        "Needed for Apple II games: Apple2e_Enhanced.rom (16 KB) and Apple2e_Enhanced_Video.rom (4 KB) from your own Apple IIe, and DISK2.rom (256 bytes, the Disk II controller) for disks. For an Apple II Plus, Apple2_Plus.rom and Apple2_Video.rom. AppleWin's names work.", Required: true);
    public static readonly SystemFile FmTownsRoms = new("fmTownsROMs", GameSystem.fmTowns, "FM Towns ROMs (FMT_SYS, FMT_DOS, FMT_FNT, FMT_DIC)",
        "Needed for FM Towns games: FMT_SYS.ROM (256 KB), FMT_DOS.ROM (512 KB), FMT_FNT.ROM (256 KB) and FMT_DIC.ROM (512 KB) from your own FM Towns; FMT_F20.ROM (the 20-dot font) helps some games. Kestrel Lab doesn't include them.", Required: true);
    public static readonly SystemFile BbcMicroRoms = new("bbcMicroROMs", GameSystem.bbcMicro, "BBC Micro ROMs (MOS 1.20, BASIC II, DFS)",
        "Needed for BBC Micro games: MOS 1.20 (os12.rom), BASIC II (basic2.rom) and Acorn's 1770 DFS (dfs226.rom), 16 KB each, from your own Model B. Kestrel Lab's engine is built without Acorn's ROMs.", Required: true);
    public static readonly SystemFile X16Rom = new("x16ROM", GameSystem.commanderX16, "KERNAL ROM (rom.bin)",
        "Needed for Commander X16 programs: rom.bin from an x16-rom release you downloaded yourself. It holds parts that aren't free software, so Kestrel Lab doesn't include it.", Required: true);
    public static readonly SystemFile P2000tRoms = new("p2000tROMs", GameSystem.p2000t, "P2000T ROMs (P2000ROM.bin, BASIC.bin)",
        "Needed for P2000T tapes: the 4 KB monitor ROM (P2000ROM.bin) and the 16 KB BASIC cartridge (BASIC.bin) from your own P2000T. Kestrel Lab's engine is built without them.", Required: true);
    public static readonly SystemFile BkRoms = new("bkROMs", GameSystem.bk, "BK ROMs (MONIT10, FOCAL10, BASIC10…)",
        "Needed for BK games: the 8 KB monitor (MONIT10.ROM) with FOCAL (FOCAL10.ROM) for a BK-0010, or BASIC (BASIC10.ROM) for a BK-0010.01. Disk models need DISK_327.ROM; the BK-0011M its own four ROMs. bk-emulator's names.", Required: true);
    public static readonly SystemFile EnterpriseRoms = new("enterpriseROMs", GameSystem.enterprise, "Enterprise ROMs (EXOS, IS-BASIC, EXDOS)",
        "Needed for Enterprise programs: EXOS 2.1 (exos21.rom, 32 KB) and IS-BASIC 2.1 (basic21.rom, 16 KB) from your own Enterprise 128, and EXDOS (exdos13.rom, 32 KB) for disks. Kestrel Lab's engine is built without them.", Required: true);

    // MARK: The third, fourth and extras batches (SystemFilesView.swift, ThirdBatch.swift ThirdBatchBIOS, ExtrasBatch.swift TI83ROM)

    public static readonly SystemFile Odyssey2Bios = new("odyssey2BIOS", GameSystem.odyssey2, "BIOS (o2rom.bin)",
        "Needed for Odyssey² and Videopac games: the 1 KB BIOS from your own console (o2rom.bin). c52.bin (Videopac+ G7000), g7400.bin and jopac.bin (G7400) can be added too.", Required: true);
    public static readonly SystemFile ChannelFBios = new("channelFBIOS", GameSystem.channelF, "BIOS (sl31253.bin, sl31254.bin)",
        "Needed for Channel F games: the two 1 KB ROMs from your own console, sl31253.bin and sl31254.bin (sl90025.bin is the Channel F II's first ROM). Add both.", Required: true);
    public static readonly SystemFile ScvBios = new("scvBIOS", GameSystem.superCassetteVision, "BIOS (upd7801g.s01)",
        "Needed for Super Cassette Vision games: the 4 KB internal ROM of your own console's uPD7801G (upd7801g.s01).", Required: true);
    public static readonly SystemFile Cd32Roms = new("cd32ROMs", GameSystem.cd32, "Kickstart (kick40060.CD32, .ext)",
        "Needed for Amiga CD32 games: the CD32's Kickstart 3.1 (kick40060.CD32) and its extended ROM (kick40060.CD32.ext), each 512 KB, from your own CD32. AROS can't run CD32 games.", Required: true);
    public static readonly SystemFile ArcadeBios = new("arcadeBIOS", GameSystem.arcade, "BIOS, device sets and discs",
        "Only for games that need one: neogeo.zip for Neo Geo games, qsound_hle.zip for CPS2, namco51.zip and others for some classics. MAME 0.289 sets, zipped. Disc images (.chd) for CPS3 and laserdisc games go here too, named as MAME names them.");
    public static readonly SystemFile NeoGeoBios = new("neoGeoBIOS", GameSystem.neoGeo, "BIOS (aes.zip or neogeo.zip)",
        "Needed for Neo Geo games: MAME's BIOS sets, zipped, from your own system. aes.zip runs games as the home console, neogeo.zip as the arcade MVS (Select inserts a coin). A neogeo.zip added for Arcade is used here too.", Required: true);
    public static readonly SystemFile NeoGeoCdBios = new("neoGeoCDBIOS", GameSystem.neoGeoCD, "BIOS (neocdz.zip)",
        "Needed for Neo Geo CD games: neocdz.zip from your own Neo Geo CDZ (MAME's BIOS set). neocd.zip, the front and top loaders' BIOS, can be added too.", Required: true);
    public static readonly SystemFile NaomiBios = new("naomiBIOS", GameSystem.naomi, "BIOS sets and GD-ROM discs",
        "Needed for NAOMI and Atomiswave games: MAME's BIOS sets from your own board, zipped: naomi.zip (naomi2.zip for NAOMI 2 games, hod2bios.zip, f355bios.zip, airlbios.zip for those games) and awbios.zip for the Atomiswave. GD-ROM games also need their disc image, named as MAME names it (gdl-0001.chd).", Required: true);
    public static readonly SystemFile CdiBios = new("cdiBIOS", GameSystem.cdi, "BIOS (cdi200.rom, cdi220b.rom, vmpega.rom)",
        "Needed for CD-i games: the 512 KB system ROM from your own CD-i player, cdi200.rom (a Mono-I NTSC player) or cdi220b.rom (PAL). Films and games that need the Digital Video Cartridge also need its 256 KB ROM (vmpega.rom).", Required: true);
    public static readonly SystemFile CreatiVisionBios = new("creatiVisionBIOS", GameSystem.creatiVision, "BIOS (bioscv.rom)",
        "Needed for CreatiVision games: the 2 KB BIOS from your own console (bioscv.rom). My Vision games need nothing.", Required: true);
    public static readonly SystemFile Ti83Rom = new("ti83ROM", GameSystem.ti83, "ROM (ti83plus.rom or ti83.rom)",
        "Needed for TI-83 programs: the ROM from your own calculator. A TI-83 Plus (512 KB), TI-83 Plus Silver Edition (2 MB) or TI-83 (256 KB) ROM, named by its size.", Required: true);

    /// The later batches' files, in the iPhone's order (SystemFile.allCases).
    private static readonly SystemFile[] Later =
    {
        IntellivisionBios, ColecoBios, Atari5200Bios, Atari7800Bios, PcfxBios, PokemonMiniBios,
        MsxBios, AmigaKickstart, C64Roms, Vic20Roms, C128Roms, Plus4Roms, PetRoms, SpectrumRoms, Atari8bitRoms, AtariSTTos, MacRom, X1Rom,
        Pc98Bios, AppleIIRoms,
        ArcadeBios, NeoGeoBios, NeoGeoCdBios,
        Odyssey2Bios, ChannelFBios, ScvBios, Cd32Roms, NaomiBios, CdiBios, CreatiVisionBios,
        FmTownsRoms, BbcMicroRoms, X16Rom, P2000tRoms, BkRoms, EnterpriseRoms, Ti83Rom,
    };

    public static readonly SystemFile[] All = new[] { Ps2Bios, Ps3Firmware, XboxBios, XboxMcpx, XboxHdd, VitaFirmware, WiiUKeys, SwitchKeys, SwitchTitleKeys, SwitchFirmware, N3dsKeys, N3dsSeeds, DsBios, Ps1Bios, GbaBios, DreamcastBios, MasterSystemBios, GameGearBios, LynxBios, PceSystemCard, SaturnBios, FdsBios }
        .Concat(Later).ToArray();

    /// Recommended rather than needed: games run without it, but better with it (SystemFile.need .recommended).
    public bool Recommended => Id is "ps2BIOS" or "saturnBIOS" or "vitaFirmware" or "switchFirmware" or "atari5200BIOS" or "pc98BIOS";

    /// Kinds the player adds several files of at once (SystemFile.allowsMultiple).
    public bool AllowsMultiple => Id is "dsBIOS" or "dcBIOS" or "ps2BIOS" or "n3dsSeeds" or "ps1BIOS" or "saturnBIOS" or "pceCD"
        or "intellivisionBIOS" or "msxBIOS" or "amigaKickstart" or "c64ROMs" or "odyssey2BIOS" or "channelFBIOS" or "cd32ROMs" or "naomiBIOS" or "cdiBIOS"
        or "arcadeBIOS" or "neoGeoBIOS" or "neoGeoCDBIOS"
        or "vic20ROMs" or "c128ROMs" or "plus4ROMs" or "petROMs" or "spectrumROMs" or "atari8bitROMs" or "pc98BIOS" or "appleIIROMs"
        or "fmTownsROMs" or "bbcMicroROMs" or "p2000tROMs" or "bkROMs" or "enterpriseROMs";

    /// Consoles that need nothing, with the sentence that says so (shown so nobody goes looking for files).
    public static readonly (GameSystem system, string note)[] NothingNeeded =
    {
        (GameSystem.gamecube, "No files needed for GameCube or Wii games."),
        (GameSystem.xbox360, "No files needed for Xbox 360 games."),
        (GameSystem.psp, "No files needed: the PSP's system files come with Kestrel Lab."),
        (GameSystem.segaCD, "No BIOS needed: the Mega CD core starts games without one."),
        (GameSystem.sg1000, "No files needed for SG-1000 games."),
        (GameSystem.atari2600, "No files needed for Atari 2600 games."),
        (GameSystem.virtualBoy, "No files needed for Virtual Boy games."),
        (GameSystem.ngp, "No files needed for Neo Geo Pocket games."),
        (GameSystem.wonderSwan, "No files needed for WonderSwan games."),
        (GameSystem.jaguar, "No BIOS needed: the Jaguar core starts games without one."),
        // The later batches' systems whose engines need nothing of the player's.
        (GameSystem.dos, "No files needed: DOSBox Pure starts DOS games without any."),
        (GameSystem.zx81, "No files needed: the ZX81's ROM is built in."),
        (GameSystem.amstradCPC, "No files needed: the CPC's ROMs are built in, which Amstrad lets anyone share."),
        (GameSystem.gameAndWatch, "No files needed for Game & Watch games."),
        (GameSystem.vectrex, "No files needed for Vectrex games."),
        (GameSystem.superGrafx, "No files needed for SuperGrafx cards. SuperGrafx CD games use the PC Engine's System Card."),
        (GameSystem.supervision, "No files needed for Supervision games."),
        (GameSystem.megaDuck, "No files needed for Mega Duck games."),
        (GameSystem.atomiswave, "Its BIOS set (awbios.zip) is added under NAOMI."),
        (GameSystem.myVision, "No files needed for My Vision games."),
        (GameSystem.vmu, "No files needed for VMU games."),
        (GameSystem.hyperScan, "No files needed for HyperScan games."),
        (GameSystem.playdia, "No files needed for Playdia games."),
        (GameSystem.cassetteVision, "No files needed for Cassette Vision games."),
        (GameSystem.dice, "No files needed: DICE builds each game from its circuit."),
        (GameSystem.pcXT, "No files needed beyond the game's own disk image."),
        (GameSystem.pico8, "No files needed for the fantasy consoles: PICO-8, TIC-80, WASM-4, LowRes NX, Arduboy, Uzebox, Vircon32, Lutro, CHIP-8, MicroW8, GameTank and Uxn."),
        (GameSystem.scummvm, "No system files needed for ScummVM, Doom, Quake, Wolfenstein 3D, Cave Story, RPG Maker, Doom 3 or Quake II: each game's own data files are all they need."),
        (GameSystem.freeGames, "No files needed for the free games or game music."),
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
                "vitaFirmware" => Emulation.ExternalEmulator.VitaFirmwareInstalled ? new[] { "Installed" } : Enumerable.Empty<string>(),
                "xboxBIOS" or "xboxMCPX" or "xboxHDD" => XboxFiles.Installed(Id) ? new[] { Path.GetFileName(XboxFiles.FileFor(Id)!) } : Enumerable.Empty<string>(),
                "wiiuKeys" => File.Exists(Emulation.ExternalEmulator.WiiUKeysFile) ? new[] { "keys.txt" } : Enumerable.Empty<string>(),
                "switchKeys" => File.Exists(Emulation.ExternalEmulator.SwitchKeysFile) ? new[] { "prod.keys" } : Enumerable.Empty<string>(),
                "switchTitleKeys" => File.Exists(Emulation.ExternalEmulator.SwitchTitleKeysFile) ? new[] { "title.keys" } : Enumerable.Empty<string>(),
                "switchFirmware" => Emulation.ExternalEmulator.SwitchFirmwareInstalled ? new[] { "Installed" } : Enumerable.Empty<string>(),
                "ps2BIOS" => In(Ps2Folder, n => n.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)),
                "dsBIOS" => In(Root, n => n is "bios7.bin" or "bios9.bin" or "firmware.bin"),
                "ps1BIOS" => In(Root, n => Ps1Names.Contains(n.ToLowerInvariant())),
                "gbaBIOS" => In(Root, n => n.Equals("gba_bios.bin", StringComparison.OrdinalIgnoreCase)),
                "dcBIOS" => In(DreamcastFolder, n => n is "dc_boot.bin" or "dc_flash.bin"),
                "lynxBIOS" => In(Root, n => n.Equals("lynxboot.img", StringComparison.OrdinalIgnoreCase)),
                "masterSystemBIOS" => In(Root, n => n.Equals("bios.sms", StringComparison.OrdinalIgnoreCase)),
                "gameGearBIOS" => In(Root, n => n.Equals("bios.gg", StringComparison.OrdinalIgnoreCase)),
                "fdsBIOS" => In(Root, n => n.Equals("disksys.rom", StringComparison.OrdinalIgnoreCase)),
                "pceCD" => In(Root, n => PceCards.Contains(n.ToLowerInvariant())),
                "saturnBIOS" => In(Root, n => SaturnNames.Contains(n.ToLowerInvariant())),
                // The arcade's neogeo.zip serves the Neo Geo too.
                "neoGeoBIOS" => LaterInstalled().Select(Path.GetFileName).OfType<string>().Concat(Models.NeoGeoBios.HasShared ? new[] { "neogeo.zip" } : Array.Empty<string>()).Distinct(),
                _ => LaterInstalled().Select(Path.GetFileName).OfType<string>(),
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
            case "xboxBIOS" or "xboxMCPX" or "xboxHDD":
                return XboxFiles.Install(Id, path);
            case "vitaFirmware":
                if (!lower.EndsWith(".pup")) throw new InvalidDataException($"{name} isn't the PS Vita system software. Add PSVUPDAT.PUP (or the font package PSP2UPDAT.PUP).");
                Emulation.ExternalEmulator.InstallVitaFirmware(path);
                return "Installed";
            case "wiiuKeys":
                if (size > 4 << 20) throw new InvalidDataException($"{name} isn't a Wii U keys.txt.");
                Emulation.ExternalEmulator.InstallWiiUKeys(path);
                return "keys.txt";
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
            case "masterSystemBIOS":
                // Master System boot ROMs are 8 KB to 256 KB (the larger ones carry a built-in game).
                if (size is < 8 * 1024 or > 256 * 1024 || size % (8 * 1024) != 0)
                    throw new InvalidDataException($"{name} isn't a Master System BIOS. Those dumps are 8 KB to 256 KB.");
                return Copy(path, Root, "bios.sms");
            case "gameGearBIOS":
                if (size != 1024) throw new InvalidDataException($"{name} isn't a Game Gear BIOS. That dump is exactly 1 KB.");
                return Copy(path, Root, "bios.gg");
            case "fdsBIOS":
                if (size != 8 * 1024) throw new InvalidDataException($"{name} isn't the Disk System BIOS. That dump is exactly 8 KB.");
                return Copy(path, Root, "disksys.rom");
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
                if (Later.Contains(this)) return InstallLater(path, name, lower, size);
                throw new InvalidDataException($"{name} isn't a system file Kestrel Lab uses.");
        }
    }

    /// Removes the files, and Cloud Sync remembers they were removed here, so another device's copy doesn't come back.
    public void Remove() => Sync.SyncBios.RememberRemoval(RemoveFiles);

    private void RemoveFiles()
    {
        if (Id == "ps3Firmware")
        {
            try { Directory.Delete(Path.Combine(Emulation.ExternalEmulator.Rpcs3.DataFolder, "dev_flash"), recursive: true); } catch (IOException) { }
            return;
        }
        if (Id == "switchFirmware") { Emulation.ExternalEmulator.RemoveSwitchFirmware(); return; }
        if (Id == "vitaFirmware")
        {
            // Never ux0, ur0 or uma0: the player's installed games and saves.
            foreach (var drive in new[] { "os0", "vs0", "sa0", "pd0" })
                try { Directory.Delete(Path.Combine(AppPaths.Root, "Emulators", Emulation.ExternalEmulator.Vita3K.Name, "fs", drive), recursive: true); } catch (IOException) { }
            return;
        }
        if (Id is "xboxBIOS" or "xboxMCPX" or "xboxHDD") { XboxFiles.Remove(Id); return; }
        if (Id == "wiiuKeys") { try { File.Delete(Emulation.ExternalEmulator.WiiUKeysFile); } catch (IOException) { } return; }
        if (Id == "switchKeys") { try { File.Delete(Emulation.ExternalEmulator.SwitchKeysFile); } catch (IOException) { } return; }
        if (Id == "switchTitleKeys") { try { File.Delete(Emulation.ExternalEmulator.SwitchTitleKeysFile); } catch (IOException) { } return; }
        if (Id == "n3dsKeys") { try { File.Delete(Emulation.N3dsDecryption.KeysFile); } catch (IOException) { } return; }
        if (Id == "n3dsSeeds") { try { File.Delete(Emulation.N3dsDecryption.SeedsFile); } catch (IOException) { } return; }
        if (Later.Contains(this))
        {
            // Drive ROMs are shared by the Commodore machines: they stay (Computers.removeROMs).
            var drives = Path.Combine(Root, "vice", "DRIVES");
            foreach (var file in LaterInstalled())
                if (!string.Equals(Path.GetDirectoryName(file), drives, StringComparison.OrdinalIgnoreCase) || Id == "c64ROMs")
                    try { File.Delete(file); } catch (IOException) { }
            return;
        }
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

    // MARK: The later batches' files (SystemFilesView.swift, Computers.roms, ThirdBatchBIOS, NaomiSets, TI83ROM)

    /// One file a core opens by name: the folder it sits in (under System), its name, the sizes a good dump has (none:
    /// any size), and words or part numbers in a player's own name for it (Computers.ROM).
    private sealed record LaterRom(string Folder, string Name, long[] Sizes, string[] Hints);

    private static LaterRom Rom(string folder, string name, long size, params string[] hints) => new(folder, name, size > 0 ? new[] { size } : Array.Empty<long>(), hints);

    private const string Vice = "vice";
    private static readonly string Drives = Path.Combine(Vice, "DRIVES");
    private static readonly LaterRom Drive1541II = Rom(Drives, "dos1541ii-251968-03.bin", 16384, "1541ii", "1541-ii", "1541_ii", "251968");
    private static readonly LaterRom Drive1541 = Rom(Drives, "dos1541-325302-01+901229-05.bin", 16384, "325302", "901229", "1541");

    /// The NAOMI and Atomiswave boards' BIOS sets, by MAME's names, which Flycast opens from System/dc (NaomiSets.biosNames).
    private static string[] NaomiBiosNames => ArcadeSets.NaomiBiosNames;
    /// Where the player's GD-ROM disc images go, by MAME's names (NaomiSets.disksFolder).
    private static string NaomiDisks => ArcadeSets.NaomiDiscs;

    /// The Kickstarts PUAE opens from the System folder, with their sizes and CRC-32 (Computers.kickstarts).
    private static readonly (string name, long size, uint crc)[] Kickstarts =
    {
        ("kick34005.A500", 262_144, 0xC4F0F55F), ("kick40068.A1200", 524_288, 0x1483A091),
        ("kick37175.A500", 524_288, 0xC3BDB240), ("kick40063.A600", 524_288, 0xFC24AE0D),
    };

    /// Amiga Forever's names for the same Kickstarts.
    private static readonly Dictionary<string, string> KickstartNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["kick34005.a500"] = "kick34005.A500", ["amiga-os-130.rom"] = "kick34005.A500",
        ["kick40068.a1200"] = "kick40068.A1200", ["amiga-os-310-a1200.rom"] = "kick40068.A1200",
        ["kick37175.a500"] = "kick37175.A500", ["amiga-os-204.rom"] = "kick37175.A500",
        ["kick40063.a600"] = "kick40063.A600", ["amiga-os-310-a600.rom"] = "kick40063.A600",
    };

    /// Every file each later kind installs, where, and how to tell a player's file is it.
    /// The console a file at this path in the System folder is for ("vice/C64/..."), when one of the later cores opens it.
    public static GameSystem? OwnerOf(string path) =>
        Later.FirstOrDefault(file => file.LaterRoms.Any(rom =>
            Path.Combine(rom.Folder, rom.Name).Replace(Path.DirectorySeparatorChar, '/').Equals(path, StringComparison.OrdinalIgnoreCase)))?.System;

    private LaterRom[] LaterRoms => Id switch
    {
        "intellivisionBIOS" => new[] { Rom("", "exec.bin", 8192, "exec"), Rom("", "grom.bin", 2048, "grom") },
        "colecoBIOS" => new[] { Rom("", "colecovision.rom", 8192) },
        "atari5200BIOS" => new[] { Rom("", "5200.rom", 2048) },
        "atari7800BIOS" => new[] { Rom("", "7800 BIOS (U).rom", 4096), Rom("", "7800 BIOS (E).rom", 16384) },
        "pcfxBIOS" => new[] { Rom("", "pcfx.rom", 1 << 20) },
        "pokemonMiniBIOS" => new[] { Rom("", "bios.min", 4096) },
        // blueMSX opens its machines' ROMs from Machines/Shared Roms (Computers.msxROMFolder).
        "msxBIOS" => new[]
        {
            Rom(Path.Combine("bluemsx", "Machines", "Shared Roms"), "MSX2P.rom", 32768),
            Rom(Path.Combine("bluemsx", "Machines", "Shared Roms"), "MSX2PEXT.rom", 16384, "ext"),
            Rom(Path.Combine("bluemsx", "Machines", "Shared Roms"), "PANASONICDISK.rom", 16384, "disk"),
        },
        "amigaKickstart" => Kickstarts.Select(k => Rom("", k.name, k.size)).ToArray(),
        "c64ROMs" => new[]
        {
            Rom(Path.Combine(Vice, "C64"), "kernal-901227-03.bin", 8192, "kernal", "901227"),
            Rom(Path.Combine(Vice, "C64"), "basic-901226-01.bin", 8192, "basic", "901226"),
            Rom(Path.Combine(Vice, "C64"), "chargen-901225-01.bin", 4096, "chargen", "char", "901225"),
            Drive1541II, Drive1541,
        },
        "vic20ROMs" => new[]
        {
            Rom(Path.Combine(Vice, "VIC20"), "kernal.901486-07.bin", 8192, "901486-07", "kernal"),
            Rom(Path.Combine(Vice, "VIC20"), "basic-901486-01.bin", 8192, "901486-01", "basic"),
            Rom(Path.Combine(Vice, "VIC20"), "chargen-901460-03.bin", 4096, "901460", "char"),
            Drive1541II, Drive1541,
        },
        "c128ROMs" => new[]
        {
            Rom(Path.Combine(Vice, "C128"), "kernal-318020-05.bin", 16384, "318020", "kernal128", "kernal-128", "kernal"),
            Rom(Path.Combine(Vice, "C128"), "basiclo-318018-04.bin", 16384, "318018", "basiclo", "basic-lo", "basic_lo"),
            Rom(Path.Combine(Vice, "C128"), "basichi-318019-04.bin", 16384, "318019", "basichi", "basic-hi", "basic_hi"),
            Rom(Path.Combine(Vice, "C128"), "chargen-390059-01.bin", 8192, "390059", "char"),
            Rom(Path.Combine(Vice, "C128"), "basic-901226-01.bin", 8192, "901226", "basic64", "basic"),
            Rom(Path.Combine(Vice, "C128"), "kernal-901227-03.bin", 8192, "901227", "kernal64", "kernal"),
            Rom(Drives, "dos1571-310654-05.bin", 32768, "310654", "1571"),
        },
        "plus4ROMs" => new[]
        {
            Rom(Path.Combine(Vice, "PLUS4"), "kernal-318004-05.bin", 16384, "318004", "kernal"),
            Rom(Path.Combine(Vice, "PLUS4"), "basic-318006-01.bin", 16384, "318006", "basic"),
            Rom(Path.Combine(Vice, "PLUS4"), "3plus1-317053-01.bin", 16384, "317053", "3plus1lo", "3plus1-lo", "3-plus-1-lo", "function_lo", "funclo"),
            Rom(Path.Combine(Vice, "PLUS4"), "3plus1-317054-01.bin", 16384, "317054", "3plus1hi", "3plus1-hi", "3-plus-1-hi", "function_hi", "funchi"),
            Drive1541II, Drive1541,
        },
        "petROMs" => new[]
        {
            Rom(Path.Combine(Vice, "PET"), "kernal-4.901465-22.bin", 4096, "901465-22", "kernal"),
            Rom(Path.Combine(Vice, "PET"), "basic-4.901465-23-20-21.bin", 12288, "901465-23", "basic"),
            Rom(Path.Combine(Vice, "PET"), "edit-4-80-b-50Hz.901474-04_.bin", 2048, "901474-04", "edit"),
            Rom(Path.Combine(Vice, "PET"), "characters-2.901447-10.bin", 2048, "901447-10", "char"),
            Rom(Drives, "dos2031-901484-03+05.bin", 16384, "901484", "2031"),
        },
        // Fuse opens the Pentagon's ROMs from the System folder itself.
        "spectrumROMs" => new[]
        {
            Rom("", "128p-0.rom", 16384, "128p-0", "128p0", "pentagon-0", "pentagon0"),
            Rom("", "128p-1.rom", 16384, "128p-1", "128p1", "pentagon-1", "pentagon1"),
            Rom("", "trdos.rom", 16384, "trdos", "tr-dos"),
        },
        "atari8bitROMs" => new[]
        {
            Rom("atari800", "ATARIXL.ROM", 16384, "atarixl", "xl", "xe"),
            Rom("atari800", "ATARIOSB.ROM", 10240, "atariosb", "osb", "os-b"),
            Rom("atari800", "ATARIBAS.ROM", 8192, "ataribas", "basic"),
        },
        // Hatari opens tos.img; the player's own TOS is kept as tos-own.img and put in place when a game starts.
        "atariSTTOS" => new[] { new LaterRom("hatari", "tos-own.img", new long[] { 196608, 262144, 524288 }, new[] { "tos" }) },
        "macROM" => new[] { Rom("minivmac", "MacII.ROM", 262144, "macii", "mac2", "mac ii", "mac_ii", "mac-ii") },
        "x1ROM" => new[] { new LaterRom("xmil", "IPLROM.X1", new long[] { 4096, 8192, 16384, 32768 }, new[] { "iplrom", "ipl" }) },
        "pc98BIOS" => new[]
        {
            Rom("np2kai", "font.rom", 0, "font"), Rom("np2kai", "bios.rom", 98304, "bios"),
            Rom("np2kai", "itf.rom", 32768, "itf"), Rom("np2kai", "sound.rom", 16384, "sound"),
        },
        "appleIIROMs" => new[]
        {
            Rom("applewin", "Apple2e_Enhanced.rom", 16384, "apple2e_enhanced", "enhanced", "342-0304", "342-0303"),
            Rom("applewin", "Apple2e_Enhanced_Video.rom", 4096, "enhanced_video", "342-0265", "video"),
            Rom("applewin", "DISK2.rom", 256, "disk2", "341-0027"),
            Rom("applewin", "Apple2e.rom", 16384, "apple2e.", "342-0135", "342-0134"),
            Rom("applewin", "Apple2_Plus.rom", 12288, "apple2_plus", "plus", "341-0011"),
            Rom("applewin", "Apple2_Video.rom", 2048, "apple2_video", "341-0036", "video"),
        },
        "odyssey2BIOS" => new[] { Rom("", "o2rom.bin", 1024), Rom("", "c52.bin", 1024), Rom("", "g7400.bin", 1024), Rom("", "jopac.bin", 1024) },
        "channelFBIOS" => new[] { Rom("", "sl31253.bin", 1024), Rom("", "sl31254.bin", 1024), Rom("", "sl90025.bin", 1024) },
        "scvBIOS" => new[] { Rom("", "upd7801g.s01", 4096) },
        "cd32ROMs" => new[] { Rom("", "kick40060.CD32", 524_288), Rom("", "kick40060.CD32.ext", 524_288, "ext") },
        "cdiBIOS" => new[] { Rom("", "cdi200.rom", 524_288), Rom("", "cdi220b.rom", 524_288, "220", "pal"), Rom("", "vmpega.rom", 262_144) },
        "creatiVisionBIOS" => new[] { Rom("", "bioscv.rom", 2048) },
        "fmTownsROMs" => new[]
        {
            Rom("geartowns", "FMT_SYS.ROM", 262_144, "fmt_sys", "_sys", "sys"),
            Rom("geartowns", "FMT_DOS.ROM", 524_288, "fmt_dos", "_dos", "dos"),
            Rom("geartowns", "FMT_FNT.ROM", 262_144, "fmt_fnt", "fnt", "font"),
            Rom("geartowns", "FMT_DIC.ROM", 524_288, "fmt_dic", "dic"),
            Rom("geartowns", "FMT_F20.ROM", 524_288, "fmt_f20", "f20"),
        },
        "bbcMicroROMs" => new[]
        {
            Rom("b2", "os12.rom", 16384, "os12", "os-1.2", "os1.2", "mos12"),
            Rom("b2", "basic2.rom", 16384, "basic2", "basic-2", "basicii"),
            Rom("b2", "dfs226.rom", 16384, "dfs226", "dfs-2.26", "1770"),
            Rom("b2", "bpmos.rom", 16384, "bpmos", "b+mos", "bplus"),
            Rom("b2", "mos320.rom", 16384, "mos320"),
        },
        "x16ROM" => new[] { Rom("x16", "rom.bin", 0, "rom", "x16") },
        "p2000tROMs" => new[] { Rom("m2000", "P2000ROM.bin", 4096, "p2000rom", "monitor"), Rom("m2000", "BASIC.bin", 16384, "basic") },
        "bkROMs" => new[]
        {
            Rom("bk", "MONIT10.ROM", 8192, "monit10", "monit"), Rom("bk", "FOCAL10.ROM", 0, "focal10", "focal"),
            Rom("bk", "BASIC10.ROM", 0, "basic10"), Rom("bk", "DISK_327.ROM", 4096, "disk_327", "disk327", "disk"),
            Rom("bk", "B11M_BOS.ROM", 8192, "b11m_bos", "bos"), Rom("bk", "B11M_EXT.ROM", 8192, "b11m_ext", "ext"),
            Rom("bk", "BAS11M_0.ROM", 16384, "bas11m_0"), Rom("bk", "BAS11M_1.ROM", 8192, "bas11m_1"),
        },
        "enterpriseROMs" => new[]
        {
            Rom(Path.Combine("ep128emu", "roms"), "exos21.rom", 32768, "exos21", "exos"),
            Rom(Path.Combine("ep128emu", "roms"), "basic21.rom", 16384, "basic21", "basic"),
            Rom(Path.Combine("ep128emu", "roms"), "exdos13.rom", 32768, "exdos13", "exdos"),
        },
        "ti83ROM" => new[] { Rom("", "ti83se.rom", 2_097_152), Rom("", "ti83plus.rom", 524_288), Rom("", "ti83.rom", 262_144) },
        _ => Array.Empty<LaterRom>(),
    };

    /// The full paths of this kind's files that are in place.
    /// Every installed file kept in a subfolder of the System folder (Dreamcast and the later kinds), and the NAOMI
    /// disc images, as full paths: what Cloud Sync carries beyond the files at the top of the System folder.
    public static IEnumerable<string> NestedInstalled() =>
        All.Where(file => file.Id == "dcBIOS").SelectMany(file => file.Installed.Select(name => Path.Combine(DreamcastFolder, name)))
            .Concat(Later.SelectMany(file => file.LaterInstalled()))
            .Distinct(StringComparer.OrdinalIgnoreCase);

    private IEnumerable<string> LaterInstalled()
    {
        if (Id == "arcadeBIOS") return ArcadeSets.Installed();
        if (Id is "neoGeoBIOS" or "neoGeoCDBIOS") return Models.NeoGeoBios.Installed(cd: Id == "neoGeoCDBIOS");
        if (Id == "naomiBIOS")
        {
            var bios = NaomiBiosNames.SelectMany(name => new[] { name + ".zip", name + ".7z" }).Select(name => Path.Combine(DreamcastFolder, name));
            var disks = Directory.Exists(NaomiDisks) ? Directory.EnumerateFiles(NaomiDisks, "*.chd").OrderBy(path => path) : Enumerable.Empty<string>();
            return bios.Where(File.Exists).Concat(disks).ToList();
        }
        var roms = LaterRoms.Select(rom => Path.Combine(Root, rom.Folder, rom.Name));
        // The PC-98's font can be Neko Project II's font.bmp instead.
        if (Id == "pc98BIOS") roms = roms.Append(Path.Combine(Root, "np2kai", "font.bmp"));
        return roms.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// Checks and copies one of the later kinds' files under the name and in the folder its core opens (the iPhone's
    /// SystemFile.install for these kinds).
    private string InstallLater(string path, string name, string lower, long size)
    {
        if (!File.Exists(path)) throw new InvalidDataException($"{name} isn't a file.");
        var roms = LaterRoms;
        switch (Id)
        {
            case "arcadeBIOS": return ArcadeSets.Install(path);
            case "neoGeoBIOS" or "neoGeoCDBIOS":
            {
                var cd = Id == "neoGeoCDBIOS";
                if (Models.NeoGeoBios.NameOf(path, cd) is string known) return Copy(path, Root, known);
                throw new InvalidDataException($"{name} isn't a Neo Geo BIOS Kestrel Lab knows. Use MAME's BIOS sets, zipped: "
                    + (cd ? "neocdz.zip (Neo Geo CDZ) or neocd.zip (front or top loader)." : "aes.zip (home console), neogeo.zip (arcade) or irrmaze.zip."));
            }
            case "naomiBIOS":
            {
                // MAME's BIOS set names, zipped; GD-ROM discs by MAME's disc names (NaomiSets.install).
                var ext = Path.GetExtension(lower).TrimStart('.');
                var stem = Path.GetFileNameWithoutExtension(lower);
                if (ext is "zip" or "7z" && NaomiBiosNames.Contains(stem)) return Copy(path, DreamcastFolder, stem + "." + ext);
                if (ext == "chd" && global::System.Text.RegularExpressions.Regex.IsMatch(stem, @"^gd[lst]-\d{4}[a-z]?$")) return Copy(path, NaomiDisks, lower);
                throw new InvalidDataException($"{name} isn't a NAOMI or Atomiswave BIOS set or GD-ROM disc. Use MAME's names: naomi.zip, awbios.zip, gdl-0001.chd.");
            }
            case "amigaKickstart":
            {
                // By its name or checksum; otherwise by size, as the 1.3 (256 KB) or 3.1 A1200 (512 KB) Kickstart.
                var known = KickstartNames.TryGetValue(lower, out var byName) ? byName : KickstartByCrc(path, size);
                known ??= size == 256 << 10 ? "kick34005.A500" : size == 512 << 10 ? "kick40068.A1200" : null;
                if (known == null) throw new InvalidDataException($"{name} isn't a Kickstart ROM. Those dumps are 256 KB or 512 KB; encrypted Amiga Forever ROMs can't be used.");
                return Copy(path, Root, known);
            }
            case "odyssey2BIOS" or "channelFBIOS":
            {
                // By name; a 1 KB file with another name is the first one the console needs (o2rom.bin, sl31253.bin).
                if (size != 1024) throw new InvalidDataException($"{name} isn't a {System.Name()} BIOS. Those dumps are exactly 1 KB.");
                var rom = roms.FirstOrDefault(r => r.Name.Equals(lower, StringComparison.OrdinalIgnoreCase)) ?? roms[0];
                return Copy(path, Root, rom.Name);
            }
            case "cd32ROMs":
                // Both are 512 KB: told apart by name ("ext" in the extended ROM's), as PUAE names them.
                if (size != 512 << 10) throw new InvalidDataException($"{name} isn't a CD32 ROM. The CD32's Kickstart and extended ROM are 512 KB each.");
                return Copy(path, Root, lower.Contains("ext") ? "kick40060.CD32.ext" : "kick40060.CD32");
            case "cdiBIOS":
                // The system ROM is 512 KB, the Digital Video Cartridge's 256 KB. A system ROM is the PAL one when its name
                // says so (cdi220b.rom, "pal"), otherwise the NTSC one.
                return size switch
                {
                    512 << 10 => Copy(path, Root, lower.Contains("220") || lower.Contains("pal") ? "cdi220b.rom" : "cdi200.rom"),
                    256 << 10 => Copy(path, Root, "vmpega.rom"),
                    _ => throw new InvalidDataException($"{name} isn't a CD-i ROM. The system ROM is 512 KB and the Digital Video Cartridge's 256 KB."),
                };
            case "msxBIOS":
            {
                // By blueMSX's name, any case; a 32 KB file can only be the MSX2+ BIOS itself.
                var rom = roms.FirstOrDefault(r => r.Name.Equals(lower, StringComparison.OrdinalIgnoreCase)) ?? (size == 32 << 10 ? roms[0] : null);
                if (rom == null) throw new InvalidDataException($"Kestrel Lab can't tell which MSX2+ ROM {name} is. Name it MSX2P.rom (32 KB), MSX2PEXT.rom (16 KB) or PANASONICDISK.rom (16 KB), then add it again.");
                if (!rom.Sizes.Contains(size)) throw new InvalidDataException($"{name} isn't the right size for {rom.Name}.");
                return Copy(path, Path.Combine(Root, rom.Folder), rom.Name);
            }
            case "c64ROMs":
            {
                // By name, then by size and contents (Computers.c64ROMName).
                var rom = C64Rom(path, lower, size, roms);
                if (rom == null) throw new InvalidDataException($"{name} isn't a Commodore 64 ROM. The KERNAL and BASIC are 8 KB, the character ROM 4 KB and the 1541 drive ROM 16 KB.");
                return InstallRom(path, rom);
            }
            case "pc98BIOS" when lower == "font.bmp":
                return Copy(path, Path.Combine(Root, "np2kai"), "font.bmp");
        }
        // The rest: by the core's own name, then a part number or word in the name among the right size, then the size
        // alone (Computers.romName; the consoles' BIOS by size, as SystemFile.install does).
        var found = roms.FirstOrDefault(r => r.Name.Equals(lower, StringComparison.OrdinalIgnoreCase));
        if (found == null)
        {
            var sized = roms.Where(r => r.Sizes.Length == 0 || r.Sizes.Contains(size)).ToList();
            found = sized.FirstOrDefault(r => r.Hints.Any(hint => lower.Contains(hint, StringComparison.Ordinal)))
                ?? (sized.Count == 1 ? sized[0] : null)
                ?? (size == 8192 && sized.Count > 0 ? CommodoreBasicOrKernal(path, sized) : null);
        }
        if (found == null)
        {
            var names = string.Join(", ", roms.Select(r => r.Name));
            throw new InvalidDataException($"Kestrel Lab can't tell which {System.Name()} file {name} is. Name it as in the list ({names}), then add it again.");
        }
        if (found.Sizes.Length > 0 && !found.Sizes.Contains(size)) throw new InvalidDataException($"{name} isn't the right size for {found.Name}.");
        return InstallRom(path, found);
    }

    /// Copies a ROM into place. A plain 1541 ROM also stands in for the 1541-II VICE emulates for disks, when that one
    /// isn't there (Computers.installROM).
    private static string InstallRom(string path, LaterRom rom)
    {
        var installed = Copy(path, Path.Combine(Root, rom.Folder), rom.Name);
        if (rom == Drive1541 && !File.Exists(Path.Combine(Root, Drives, Drive1541II.Name))) Copy(path, Path.Combine(Root, Drives), Drive1541II.Name);
        return installed;
    }

    /// The C64 ROM a player's file is (Computers.c64ROMName): 8 KB is the KERNAL or BASIC (by name, then BASIC V2's
    /// "CBMBASIC" or the KERNAL's reset vector), 4 KB the character ROM, 16 KB a 1541 or 1541-II drive ROM.
    private static LaterRom? C64Rom(string path, string lower, long size, LaterRom[] roms)
    {
        if (roms.FirstOrDefault(r => r.Name.Equals(lower, StringComparison.OrdinalIgnoreCase)) is { } exact) return exact.Sizes.Contains(size) ? exact : null;
        switch (size)
        {
            case 8192:
                if (lower.Contains("kernal") || lower.Contains("901227")) return roms[0];
                if (lower.Contains("basic") || lower.Contains("901226")) return roms[1];
                var data = File.ReadAllBytes(path);
                if (global::System.Text.Encoding.ASCII.GetString(data, 4, 8) == "CBMBASIC") return roms[1];
                return (data[^4] | data[^3] << 8) >= 0xE000 ? roms[0] : null;
            case 4096:
                return roms[2];
            case 16384:
                return lower.Contains("1541ii") || lower.Contains("1541-ii") || lower.Contains("1541_ii") || lower.Contains("251968") ? Drive1541II : Drive1541;
            default:
                return null;
        }
    }

    /// Commodore's 8 KB BASIC carries "CBMBASIC" after its two start vectors; anything else that size is the KERNAL.
    private static LaterRom? CommodoreBasicOrKernal(string path, List<LaterRom> sized)
    {
        var head = new byte[12];
        using (var file = File.OpenRead(path)) file.ReadExactly(head);
        var basic = global::System.Text.Encoding.ASCII.GetString(head, 4, 8) == "CBMBASIC";
        return sized.FirstOrDefault(r => r.Name.Contains(basic ? "basic" : "kernal", StringComparison.OrdinalIgnoreCase));
    }

    /// A Kickstart by its CRC-32, for dumps under other names.
    private static string? KickstartByCrc(string path, long size)
    {
        if (!Kickstarts.Any(k => k.size == size)) return null;
        using var file = File.OpenRead(path);
        var crc = Crc32.Of(file);
        return Kickstarts.FirstOrDefault(k => k.crc == crc && k.size == size).name;
    }

    /// The later kinds' files, recognised among games only by their exact names and sizes (and the NAOMI boards' BIOS
    /// sets and GD-ROM discs by MAME's names). `lower` is the whole file name, lowercased.
    private static SystemFile? RecogniseLater(string lower, long size)
    {
        var ext = Path.GetExtension(lower).TrimStart('.');
        if (ext is "zip" or "7z" && NaomiBiosNames.Contains(Path.GetFileNameWithoutExtension(lower))) return NaomiBios;
        if (ext == "chd" && global::System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileNameWithoutExtension(lower), @"^gd[lst]-\d{4}[a-z]?$")) return NaomiBios;
        if (KickstartNames.TryGetValue(lower, out var kick)) return Kickstarts.Any(k => k.name == kick && k.size == size) ? AmigaKickstart : null;
        foreach (var file in Later)
        {
            // The generic names (rom.bin, bios.rom, font.rom, BASIC.bin...) could be anything: only distinctive ones count.
            if (file.Id is "x16ROM" or "pc98BIOS" or "p2000tROMs" or "atariSTTOS") continue;
            if (file.LaterRoms.FirstOrDefault(r => r.Name.Equals(lower, StringComparison.OrdinalIgnoreCase)) is { } rom
                && rom.Sizes.Contains(size)) return file;
        }
        return null;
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
            if (RecogniseLater(Path.GetFileName(path).ToLowerInvariant(), size) is SystemFile later) return later;
            // Arcade BIOS and device sets, the Neo Geo's BIOS zips, and discs arcade games need (a disc already in its
            // set's folder beside the set is left there).
            if (Models.NeoGeoBios.NameOf(path, cd: true, byContents: false) != null) return NeoGeoCdBios;
            if (ArcadeSets.IsSupportFile(path)) return ArcadeBios;
            if (Models.NeoGeoBios.NameOf(path, cd: false, byContents: false) != null) return NeoGeoBios;
            if (ArcadeSets.IsDisc(path)) return ArcadeSets.IsDiscInPlace(path) ? null : ArcadeBios;
            if (ext == ".img" && lower == "lynxboot") return size == 512 ? LynxBios : null;
            // The iPhone's BIOSDrop names: bios.sms, bios.gg and disksys.rom.
            if (lower == "bios" && ext == ".sms") return size is >= 8 * 1024 and <= 256 * 1024 && size % (8 * 1024) == 0 ? MasterSystemBios : null;
            if (lower == "bios" && ext == ".gg") return size == 1024 ? GameGearBios : null;
            if (lower == "disksys" && ext == ".rom") return size == 8 * 1024 ? FdsBios : null;
            if (ext == ".txt" && lower == "aes_keys" && size < 1 << 20) return N3dsKeys;
            // PS Vita updates (PSVUPDAT, and the font package PSP2UPDAT) by name: they are as large as the PS3's.
            if (ext == ".pup" && (lower.StartsWith("psvupdat", StringComparison.Ordinal) || lower.StartsWith("psp2updat", StringComparison.Ordinal))) return VitaFirmware;
            if (ext == ".pup" && size > 100L << 20) return Ps3Firmware;
            if (ext == ".txt" && lower == "keys" && size < 4 << 20) return WiiUKeys;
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
