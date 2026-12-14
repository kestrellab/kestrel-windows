using Kestrel.Design;
using Kestrel.Models;

namespace Kestrel.Views;

/// Settings › Add files › What each console takes (the iPhone's AddingGamesGuide): the file types of each console's
/// games, and which need a BIOS, keys or ROMs of the player's own. What is needed comes from SystemFile, so this page
/// and System files always say the same.
public sealed partial class SettingsView
{
    public const string GameFilesPage = "What each console takes";
    private TextBox? _filesSearchBox;
    private string _filesSearch = "";

    private static readonly Dictionary<GameSystem, string> GameFiles = new()
    {
        [GameSystem.nes] = "NES, FDS, UNF, UNIF",
        [GameSystem.snes] = "SFC, SMC, FIG, SWC, BS (Satellaview)",
        [GameSystem.n64] = "Z64, N64, V64",
        [GameSystem.gamecube] = "RVZ, ISO, GCM, GCZ, CISO, WIA, TGC, DOL. Add every disc of a game together",
        [GameSystem.wii] = "RVZ, WBFS, ISO, WIA, GCZ, CISO, WAD, DOL",
        [GameSystem.wiiu] = "WUA, RPX in its game folder, WUD, WUX",
        [GameSystem.nintendoSwitch] = "NSP, XCI, NRO, NSZ, XCZ",
        [GameSystem.nintendoSwitch2] = "NSP, XCI, NUP",
        [GameSystem.gb] = "GB, SGB",
        [GameSystem.gbc] = "GBC",
        [GameSystem.gba] = "GBA",
        [GameSystem.nds] = "NDS, DSI, IDS",
        [GameSystem.n3ds] = "3DS, CCI, CIA, CXI, 3DSX, Z3DSX, ZCCI, ZCXI",
        [GameSystem.virtualBoy] = "VB, VBOY",
        [GameSystem.pokemonMini] = "MIN",
        [GameSystem.gameAndWatch] = "MGW",
        [GameSystem.ps1] = "BIN/CUE, CHD, PBP, ISO, IMG, M3U for several discs",
        [GameSystem.ps2] = "ISO, CHD, BIN/CUE, CSO",
        [GameSystem.ps3] = "The game's folder, with PS3_GAME inside",
        [GameSystem.psp] = "ISO, CSO, PBP, CHD",
        [GameSystem.vita] = "VPK; PKG through Settings › System files",
        [GameSystem.xbox360] = "ISO, the game's folder with default.xex, installed game packages",
        [GameSystem.iphoneOS] = "IPA (unencrypted), or the game's .app folder",
        [GameSystem.xbox] = "ISO (Redump or XISO). A game kept as a folder needs making into an XISO first",
        [GameSystem.sg1000] = "SG, MV (Othello Multivision)",
        [GameSystem.masterSystem] = "SMS",
        [GameSystem.gameGear] = "GG",
        [GameSystem.genesis] = "MD, GEN, SMD, BIN",
        [GameSystem.segaCD] = "BIN/CUE, CHD, ISO",
        [GameSystem.saturn] = "BIN/CUE, CHD, CCD, M3U for several discs",
        [GameSystem.dreamcast] = "GDI, CDI, CHD, CUE, M3U for several discs",
        [GameSystem.vmu] = "VMS, DCI",
        [GameSystem.atari2600] = "A26, BIN",
        [GameSystem.atari5200] = "A52, BIN",
        [GameSystem.atari7800] = "A78, BIN, CDF",
        [GameSystem.lynx] = "LNX, LYX",
        [GameSystem.jaguar] = "J64, JAG, ROM, ABS, COF",
        [GameSystem.pcEngine] = "PCE; BIN/CUE, CHD, CCD for CD games",
        [GameSystem.superGrafx] = "SGX, PCE",
        [GameSystem.pcfx] = "BIN/CUE, CHD, CCD",
        [GameSystem.ngp] = "NGP, NGC, NGPC, NPC",
        [GameSystem.neoGeo] = "NEO, or a MAME Neo Geo set moved here with Change console",
        [GameSystem.neoGeoCD] = "BIN/CUE, CHD",
        [GameSystem.wonderSwan] = "WS, WSC, PC2",
        [GameSystem.arcade] = "MAME ROM sets: ZIP or 7z, kept zipped and named as MAME names them. A clone needs its parent set beside it",
        [GameSystem.naomi] = "MAME ROM sets: ZIP or 7z; GD-ROM games also need their CHD",
        [GameSystem.atomiswave] = "MAME ROM sets: ZIP or 7z",
        [GameSystem.intellivision] = "INT, BIN, ROM",
        [GameSystem.colecoVision] = "COL, CV, ROM, BIN, DDP (ADAM data packs)",
        [GameSystem.channelF] = "CHF, BIN",
        [GameSystem.odyssey2] = "BIN",
        [GameSystem.vectrex] = "VEC, BIN",
        [GameSystem.superCassetteVision] = "CART, BIN, ROM",
        [GameSystem.cassetteVision] = "BIN777 with its PTN777 file beside it",
        [GameSystem.supervision] = "SV, BIN",
        [GameSystem.megaDuck] = "DUCK, BIN",
        [GameSystem.cd32] = "BIN/CUE, ISO, CHD, CCD",
        [GameSystem.cdi] = "CHD, BIN/CUE, ISO",
        [GameSystem.creatiVision] = "ROM, BIN",
        [GameSystem.myVision] = "MYV",
        [GameSystem.hyperScan] = "BIN/CUE",
        [GameSystem.playdia] = "BIN/CUE, ISO",
        [GameSystem.ti83] = "8XP, 8XK, 8XG",
        [GameSystem.dice] = "DMY launchers, with Add the free games; ZIP for the few games with ROMs",
        [GameSystem.pico8] = "P8, P8.PNG",
        [GameSystem.tic80] = "TIC",
        [GameSystem.wasm4] = "WASM",
        [GameSystem.lowResNX] = "NX",
        [GameSystem.arduboy] = "HEX",
        [GameSystem.uzebox] = "UZE",
        [GameSystem.vircon32] = "V32",
        [GameSystem.lutro] = "LUTRO, LOVE",
        [GameSystem.chip8] = "CH8, SC8, XO8",
        [GameSystem.microW8] = "UW8",
        [GameSystem.gameTank] = "GTR",
        [GameSystem.uxn] = "ROM",
        [GameSystem.msx] = "ROM, MX1, MX2, RI; DSK disks; CAS tapes; M3U for several disks",
        [GameSystem.c64] = "D64, D71, D81, G64 disks; T64, TAP tapes; PRG, P00; CRT cartridges; M3U for several disks",
        [GameSystem.c128] = "D64, D71, D81 disks; T64, TAP tapes; PRG; CRT cartridges; M3U for several disks",
        [GameSystem.vic20] = "D64 disks; T64, TAP tapes; PRG; CRT cartridges; M3U for several disks",
        [GameSystem.plus4] = "D64 disks; T64, TAP tapes; PRG; CRT cartridges; M3U for several disks",
        [GameSystem.pet] = "D64, D80, D82, G64 disks; T64, TAP tapes; PRG, P00; M3U for several disks",
        [GameSystem.amiga] = "ADF, ADZ, DMS, FDI disks; HDF, HDZ hard disks; LHA (WHDLoad); M3U for several disks",
        [GameSystem.atariST] = "ST, MSA, STX, DIM disks; M3U for several disks",
        [GameSystem.atari8bit] = "ATR, XFD, ATX, DCM disks; XEX; CAR cartridges; CAS tapes; M3U for several disks",
        [GameSystem.appleII] = "DSK, DO, PO, NIB, WOZ disks; 2MG, HDV hard disks; M3U for several disks",
        [GameSystem.mac] = "DSK, IMG, HVF disk images, one of them with System 6 or 7",
        [GameSystem.dos] = "A ZIP of the game's folder (or the same named DOSZ); IMA, IMG, VHD disks; JRC cartridges",
        [GameSystem.pcXT] = "IMG floppy or hard disk images that start by themselves",
        [GameSystem.zx81] = "P, T81, TZX",
        [GameSystem.zxSpectrum] = "TZX, TAP tapes; Z80, SNA, SZX, RZX; DSK, TRD, SCL disks; DCK cartridges",
        [GameSystem.amstradCPC] = "DSK disks; CDT tapes; SNA; CPR cartridges; M3U for several disks",
        [GameSystem.bbcMicro] = "SSD, DSD",
        [GameSystem.enterprise] = "TAP, DTF tapes; COM, TRN, 128 programs; IMG, DSK disks",
        [GameSystem.p2000t] = "CAS",
        [GameSystem.bk] = "BIN programs; IMG, DSK, BKD disks",
        [GameSystem.commanderX16] = "PRG, IMG, CRT",
        [GameSystem.x1] = "2D, D88, DX1, TFD, 2HD, HDM, XDF, DUP",
        [GameSystem.pc98] = "FDI, D88, D98, HDM, XDF, NFD, FDD disks; HDI, NHD, THD hard disks",
        [GameSystem.fmTowns] = "CUE, CHD, ISO discs; D77, D88, HDM, XDF, MFM disks; M3U for several discs",
        [GameSystem.scummvm] = "The game's folder, with the files from your own copy. For a game it doesn't know, add a text file named game.scummvm holding ScummVM's id for it",
        [GameSystem.doom] = "WAD. An add-on WAD goes in one folder with the WAD of the game it needs",
        [GameSystem.quake] = "The Quake folder, with id1\\pak0.pak, or PAK0.PAK on its own",
        [GameSystem.quake2] = "The Quake II folder, with baseq2\\pak0.pak",
        [GameSystem.doom3] = "The Doom 3 folder, with base\\pak000.pk4",
        [GameSystem.wolf3d] = "The game's folder, with its WL6, WL1, SOD, SDM or N3D files",
        [GameSystem.caveStory] = "The game's folder, with Doukutsu.exe and its data folder",
        [GameSystem.rpgMaker] = "An RPG Maker 2000 or 2003 game's folder, with RPG_RT.ldb",
        [GameSystem.freeGames] = "Built in: Add files › Add the free games",
        [GameSystem.gameMusic] = "NSF, NSFE, SPC, GBS, HES, KSS, AY, SAP, GYM, VGM, VGZ",
    };

    /// The files of the player's own a console can use. Atomiswave's are added with NAOMI's.
    private static List<SystemFile> OwnFiles(GameSystem system) =>
        SystemFile.All.Where(f => f.System == (system == GameSystem.atomiswave ? GameSystem.naomi : system)).ToList();

    private void BuildGameFiles(StackPanel form)
    {
        form.Children.Add(KTheme.Body("Add copies of games you own. ZIP and 7z files work for cartridge games. When several consoles share a file type and the file doesn't say which it's for, Kestrel Lab asks.", 14, opacity: 0.7)
            .With(t => { t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(4, 0, 4, 0); }));
        var search = new TextBox { Watermark = "Search a console or file type (PS1, CHD…)", Text = _filesSearch, Margin = new Thickness(4, 0) };
        _filesSearchBox = search;
        form.Children.Add(search);

        var rows = new List<(string text, Control row, (FocusRing ring, Action action) focus)>();
        foreach (var system in GameSystems.TabOrder.Where(Emulation.CoreCatalog.CanPlay))
        {
            if (!GameFiles.TryGetValue(system, out var types)) continue;
            var files = OwnFiles(system);
            var missing = files.Any(f => f.Required && f.Installed.Count == 0);
            var state = files.Count == 0 ? "" : missing ? "Needs your files" : files.Any(f => f.Required) ? "Ready" : files.Any(f => f.Installed.Count > 0) ? "Added" : "Nothing needed";
            var text = UI.VStack(2, KTheme.Body(system.Name(), 15, FontWeight.SemiBold),
                KTheme.Body(types, 12.5, opacity: 0.6).With(t => t.TextWrapping = TextWrapping.Wrap)).Pad(0, 9, 12, 9);
            // A console with files of its own opens System files; the others have nothing more to show.
            var row = Row(system.Name(), files.Count > 0 ? Chevron(state) : KTheme.Body("Nothing needed", 14, opacity: 0.55), () =>
            {
                if (files.Count == 0) return;
                _detail = SystemFilesPage;
                _focus = 0;
                Build();
            }, content: text);
            rows.Add(($"{system.Name()} {system.RawValue()} {types}".ToLowerInvariant(), row, _focusables[^1]));
        }
        var none = KTheme.Body("No console matches.", 14, opacity: 0.55).Pad(16, 12, 16, 12);
        var before = _focusables.Count - rows.Count;
        void Filter()
        {
            _filesSearch = search.Text ?? "";
            var words = _filesSearch.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // A controller skips the rows the search hides.
            _focusables.RemoveRange(before, _focusables.Count - before);
            foreach (var (text, row, focus) in rows)
            {
                row.IsVisible = words.All(text.Contains);
                if (row.IsVisible) _focusables.Add(focus);
            }
            none.IsVisible = _focusables.Count == before;
            _focus = 0;
        }
        search.TextChanged += (_, _) => { Filter(); UpdateFocus(scroll: false); };
        form.Children.Add(Section("Consoles", "BIOS files, keys and firmware come from your own consoles. Kestrel Lab never includes or downloads them.",
            rows.Select(r => r.row).Append(none).ToArray()));
        Filter();
    }
}
