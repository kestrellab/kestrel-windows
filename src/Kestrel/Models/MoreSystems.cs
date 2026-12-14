namespace Kestrel.Models;

/// Everything the systems after the first block need that other files switch on, in one place, as the iPhone keeps it
/// in ThirdBatch.swift and ExtrasBatch.swift: the second batch of consoles, the home computers, the third and fourth
/// batches, the fantasy consoles, the game engines and the extras batch. The switches in GameSystem.cs, CoverArt.cs and
/// ScreenScraper.cs list the first block and ask here for the rest, so adding a system touches only this file.
public static partial class MoreSystems
{
    // libretro's RETRO_DEVICE_ID_JOYPAD numbers, as the iPhone's RetroPad.
    private const int B = 0, Y = 1, Select = 2, Start = 3, A = 8, X = 9, L = 10, R = 11, L2 = 12, R2 = 13, L3 = 14, R3 = 15;

    // MARK: Groups (GameSystem.swift, ThirdBatch.swift, ExtrasBatch.swift)

    /// The second batch of consoles (GameSystem.secondBatch).
    public static readonly HashSet<GameSystem> SecondBatch = new()
    {
        GameSystem.intellivision, GameSystem.colecoVision, GameSystem.atari5200, GameSystem.atari7800, GameSystem.pcfx, GameSystem.pokemonMini,
    };

    /// The consoles, handhelds and arcade boards of the third and fourth batches, placed in the tabs by release
    /// (GameSystem.thirdBatch).
    public static readonly HashSet<GameSystem> ThirdBatch = new()
    {
        GameSystem.channelF, GameSystem.odyssey2, GameSystem.gameAndWatch, GameSystem.vectrex, GameSystem.superCassetteVision,
        GameSystem.superGrafx, GameSystem.supervision, GameSystem.megaDuck, GameSystem.cd32, GameSystem.naomi, GameSystem.atomiswave,
        GameSystem.cdi, GameSystem.creatiVision, GameSystem.myVision, GameSystem.vmu, GameSystem.hyperScan, GameSystem.playdia,
    };

    /// Machines made for new games rather than sold with a library (GameSystem.fantasyConsoles).
    public static readonly HashSet<GameSystem> FantasyConsoles = new()
    {
        GameSystem.pico8, GameSystem.tic80, GameSystem.wasm4, GameSystem.lowResNX, GameSystem.arduboy, GameSystem.uzebox,
        GameSystem.vircon32, GameSystem.lutro, GameSystem.chip8, GameSystem.microW8, GameSystem.gameTank, GameSystem.uxn,
    };

    /// The extras batch's computers (GameSystem.extrasComputers), also among the second set of computers.
    public static readonly HashSet<GameSystem> ExtrasComputers = new()
    {
        GameSystem.fmTowns, GameSystem.bbcMicro, GameSystem.commanderX16, GameSystem.pcXT, GameSystem.p2000t, GameSystem.bk, GameSystem.enterprise,
    };

    /// The extras batch's consoles, placed in the tabs by release (GameSystem.extrasConsoles).
    public static readonly HashSet<GameSystem> ExtrasConsoles = new() { GameSystem.cassetteVision, GameSystem.ti83, GameSystem.dice };

    /// Doom 3, Quake II, the free games and game music: with the game engines (GameSystem.extrasEngines).
    public static readonly HashSet<GameSystem> ExtrasEngines = new() { GameSystem.doom3, GameSystem.quake2, GameSystem.freeGames, GameSystem.gameMusic };

    /// The first four home computers (GameSystem.isComputer's own list).
    public static readonly HashSet<GameSystem> FirstComputers = new() { GameSystem.msx, GameSystem.c64, GameSystem.amiga, GameSystem.dos };

    /// The second set of home computers, with the extras batch's (GameSystem.secondComputers).
    public static readonly HashSet<GameSystem> SecondComputers = new(new[]
    {
        GameSystem.pet, GameSystem.appleII, GameSystem.atari8bit, GameSystem.vic20, GameSystem.zx81, GameSystem.zxSpectrum, GameSystem.x1,
        GameSystem.pc98, GameSystem.amstradCPC, GameSystem.plus4, GameSystem.mac, GameSystem.c128, GameSystem.atariST,
        GameSystem.fmTowns, GameSystem.bbcMicro, GameSystem.commanderX16, GameSystem.pcXT, GameSystem.p2000t, GameSystem.bk, GameSystem.enterprise,
    });

    /// The first game engines (GameSystem.isEngine's own list).
    public static readonly HashSet<GameSystem> FirstEngines = new()
    {
        GameSystem.scummvm, GameSystem.doom, GameSystem.quake, GameSystem.wolf3d, GameSystem.caveStory, GameSystem.rpgMaker,
    };

    /// The extras batch: computers, consoles and engines (GameSystem.extrasBatch).
    public static readonly HashSet<GameSystem> ExtrasBatch = new(ExtrasComputers.Concat(ExtrasConsoles).Concat(ExtrasEngines));

    /// The extras batch's systems the tabs place by hand; its engines stay at the end (GameSystem.extrasPlaced).
    public static readonly HashSet<GameSystem> ExtrasPlaced = new(ExtrasComputers.Concat(ExtrasConsoles));

    /// Systems whose engine keeps no save states: GameSystem.withoutStates and extrasWithoutStates, the Macintosh (Mini
    /// vMac), and ScummVM, TyrQuake, NXEngine and EasyRPG Player, whose games save in their own menus.
    public static readonly HashSet<GameSystem> WithoutStates = new()
    {
        GameSystem.gameAndWatch, GameSystem.lowResNX, GameSystem.lutro, GameSystem.vmu, GameSystem.uxn,
        GameSystem.cassetteVision, GameSystem.pcXT, GameSystem.doom3, GameSystem.quake2, GameSystem.dice, GameSystem.freeGames, GameSystem.gameMusic,
        GameSystem.mac, GameSystem.scummvm, GameSystem.quake, GameSystem.caveStory, GameSystem.rpgMaker,
    };

    /// Systems whose colours the hue walk leaves alone because they are placed by hand or have hues of their own: the
    /// batches, the computers, the fantasy consoles and the engines (the skips in GameSystem.hueIndex).
    public static bool HasOwnHue(GameSystem system) => SecondBatch.Contains(system) || ThirdBatch.Contains(system) || ExtrasBatch.Contains(system)
        || system.IsComputer() || system.IsFantasy() || system.IsEngine();

    // MARK: Tab order

    /// The console each of the second batch follows in the tabs, by release (GameSystem.secondBatchFollows).
    private static readonly (GameSystem system, GameSystem follows)[] SecondBatchFollows =
    {
        (GameSystem.intellivision, GameSystem.atari2600), (GameSystem.colecoVision, GameSystem.intellivision), (GameSystem.atari5200, GameSystem.colecoVision),
        (GameSystem.atari7800, GameSystem.masterSystem), (GameSystem.pcfx, GameSystem.saturn), (GameSystem.pokemonMini, GameSystem.gba),
    };

    /// The console each of the third and fourth batches follows, by release; null puts it first (ThirdBatch.swift
    /// thirdBatchFollows). Applied in order, so one can follow another added here.
    private static readonly (GameSystem system, GameSystem? follows)[] ThirdBatchFollows =
    {
        (GameSystem.channelF, null),                              // 1976
        (GameSystem.odyssey2, GameSystem.atari2600),              // 1978
        (GameSystem.gameAndWatch, GameSystem.intellivision),      // 1980
        (GameSystem.vectrex, GameSystem.atari5200),               // 1982
        (GameSystem.superCassetteVision, GameSystem.sg1000),      // 1984
        (GameSystem.superGrafx, GameSystem.pcEngine),             // 1989
        (GameSystem.supervision, GameSystem.gameGear),            // 1992
        (GameSystem.megaDuck, GameSystem.supervision),            // 1993
        (GameSystem.cd32, GameSystem.jaguar),                     // 1993
        (GameSystem.naomi, GameSystem.neoGeoCD),                  // 1998, an arcade board: beside the other arcade systems
        (GameSystem.atomiswave, GameSystem.naomi),                // 2003
        (GameSystem.creatiVision, GameSystem.gameAndWatch),       // 1981
        (GameSystem.myVision, GameSystem.superCassetteVision),    // 1983
        (GameSystem.cdi, GameSystem.supervision),                 // 1991
        (GameSystem.playdia, GameSystem.cd32),                    // 1994
        (GameSystem.vmu, GameSystem.dreamcast),                   // 1998
        (GameSystem.hyperScan, GameSystem.wii),                   // 2006
    };

    /// The console or computer each of the extras batch follows, by release; null puts it first (ExtrasBatch.swift).
    private static readonly (GameSystem system, GameSystem? follows)[] ExtrasFollows =
    {
        (GameSystem.dice, null),                          // Pong and the other discrete-logic games, 1972 onward
        (GameSystem.cassetteVision, GameSystem.creatiVision), // 1981
        (GameSystem.ti83, GameSystem.n64),                // 1996
        (GameSystem.p2000t, GameSystem.pet),              // 1980
        (GameSystem.bbcMicro, GameSystem.appleII),        // 1981
        (GameSystem.pcXT, GameSystem.bbcMicro),           // 1983 (the XT)
        (GameSystem.bk, GameSystem.atari8bit),            // 1985
        (GameSystem.enterprise, GameSystem.zxSpectrum),   // 1985
        (GameSystem.fmTowns, GameSystem.pc98),            // 1989
        (GameSystem.commanderX16, GameSystem.atariST),    // 2019
    };

    /// Every system in tab order, as GameSystem.tabOrder builds it: every case in declaration order less the ones placed
    /// by hand, then the second batch, the third and fourth batches and the extras batch each put after the system it
    /// follows. The PC-only systems go back beside their neighbours afterwards (the Xbox 360 and PS3 right after the
    /// Wii, the Switch 2 right after the Switch), so the iPhone's order is otherwise unchanged.
    public static GameSystem[] BuildTabOrder()
    {
        var pcOnly = new[] { GameSystem.xbox, GameSystem.xbox360, GameSystem.ps3, GameSystem.nintendoSwitch2, GameSystem.iphoneOS };
        var order = Enum.GetValues<GameSystem>()
            .Where(s => !pcOnly.Contains(s) && !SecondBatch.Contains(s) && !ThirdBatch.Contains(s) && !ExtrasPlaced.Contains(s)).ToList();
        foreach (var (system, follows) in SecondBatchFollows)
        {
            var index = order.IndexOf(follows);
            order.Insert(index >= 0 ? index + 1 : order.Count, system);
        }
        void Place((GameSystem system, GameSystem? follows)[] list)
        {
            foreach (var (system, follows) in list)
            {
                var index = follows is GameSystem after && order.IndexOf(after) is var found && found >= 0 ? found + 1 : 0;
                order.Insert(Math.Min(index, order.Count), system);
            }
        }
        Place(ThirdBatchFollows);
        Place(ExtrasFollows);
        void After(GameSystem neighbour, params GameSystem[] systems)
        {
            var index = order.IndexOf(neighbour);
            order.InsertRange(index >= 0 ? index + 1 : order.Count, systems);
        }
        After(GameSystem.wii, GameSystem.xbox, GameSystem.xbox360, GameSystem.ps3);
        After(GameSystem.nintendoSwitch, GameSystem.nintendoSwitch2);
        After(GameSystem.vita, GameSystem.iphoneOS);
        return order.ToArray();
    }

    // MARK: Colours

    /// Each new console's place on the colour arc, between the two consoles around it in the tabs, so no other colour
    /// moves: GameSystem.secondBatchPlaces, placeThirdBatchHues and placeExtrasHues, in that order. Called once the walk
    /// has placed the first block and the Jaguar.
    public static void PlaceHues(Dictionary<GameSystem, double> result)
    {
        void Between(GameSystem system, GameSystem after, GameSystem before, double place)
        {
            if (result.TryGetValue(after, out var low) && result.TryGetValue(before, out var high)) result[system] = low + (high - low) * place;
        }
        // The second batch.
        Between(GameSystem.intellivision, GameSystem.atari2600, GameSystem.nes, 0.25);
        Between(GameSystem.colecoVision, GameSystem.atari2600, GameSystem.nes, 0.5);
        Between(GameSystem.atari5200, GameSystem.atari2600, GameSystem.nes, 0.75);
        Between(GameSystem.atari7800, GameSystem.masterSystem, GameSystem.snes, 0.5);
        Between(GameSystem.pcfx, GameSystem.saturn, GameSystem.ps1, 0.5);
        Between(GameSystem.pokemonMini, GameSystem.gba, GameSystem.ps2, 0.5);
        // The third batch. The Channel F sits before the Atari 2600, the first console on the arc.
        if (result.TryGetValue(GameSystem.atari2600, out var first)) result[GameSystem.channelF] = first - 0.25;
        Between(GameSystem.odyssey2, GameSystem.atari2600, GameSystem.nes, 0.125);
        Between(GameSystem.gameAndWatch, GameSystem.atari2600, GameSystem.nes, 0.375);
        Between(GameSystem.vectrex, GameSystem.atari2600, GameSystem.nes, 0.875);
        Between(GameSystem.superCassetteVision, GameSystem.sg1000, GameSystem.masterSystem, 0.5);
        Between(GameSystem.superGrafx, GameSystem.pcEngine, GameSystem.genesis, 0.5);
        Between(GameSystem.supervision, GameSystem.gameGear, GameSystem.virtualBoy, 0.33);
        Between(GameSystem.megaDuck, GameSystem.gameGear, GameSystem.virtualBoy, 0.66);
        Between(GameSystem.cd32, GameSystem.jaguar, GameSystem.gameGear, 0.5);
        // After the Neo Geo CD, the last on the arc.
        if (result.TryGetValue(GameSystem.neoGeoCD, out var last)) { result[GameSystem.naomi] = last + 0.15; result[GameSystem.atomiswave] = last + 0.3; }
        // The fourth batch.
        Between(GameSystem.creatiVision, GameSystem.atari2600, GameSystem.nes, 0.5);
        Between(GameSystem.myVision, GameSystem.sg1000, GameSystem.masterSystem, 0.75);
        Between(GameSystem.cdi, GameSystem.gameGear, GameSystem.virtualBoy, 0.85);
        Between(GameSystem.playdia, GameSystem.jaguar, GameSystem.gameGear, 0.75);
        Between(GameSystem.vmu, GameSystem.dreamcast, GameSystem.nintendoSwitch, 0.2);
        Between(GameSystem.hyperScan, GameSystem.wii, GameSystem.n3ds, 0.5);
        // The extras batch's consoles (placeExtrasHues).
        if (result.TryGetValue(GameSystem.atari2600, out var atari)) result[GameSystem.dice] = atari - 0.5;
        Between(GameSystem.cassetteVision, GameSystem.atari2600, GameSystem.nes, 0.625);
        Between(GameSystem.ti83, GameSystem.n64, GameSystem.saturn, 0.5);
    }

    /// The home computers' warm hues off the consoles' arc (GameSystem.computerHues and extrasComputerHues), and the
    /// fantasy consoles' greens (fantasyHues).
    private static readonly Dictionary<GameSystem, double> FamilyHues = new()
    {
        [GameSystem.msx] = 0.075, [GameSystem.c64] = 0.11, [GameSystem.amiga] = 0.145, [GameSystem.dos] = 0.18,
        [GameSystem.pet] = 0.0, [GameSystem.appleII] = 0.02, [GameSystem.atari8bit] = 0.04, [GameSystem.vic20] = 0.058, [GameSystem.zx81] = 0.093,
        [GameSystem.zxSpectrum] = 0.128, [GameSystem.x1] = 0.163, [GameSystem.pc98] = 0.198, [GameSystem.amstradCPC] = 0.215, [GameSystem.plus4] = 0.232,
        [GameSystem.mac] = 0.249, [GameSystem.c128] = 0.266, [GameSystem.atariST] = 0.283,
        [GameSystem.p2000t] = 0.962, [GameSystem.bbcMicro] = 0.972, [GameSystem.bk] = 0.982, [GameSystem.enterprise] = 0.992, [GameSystem.pcXT] = 0.30,
        [GameSystem.fmTowns] = 0.312, [GameSystem.commanderX16] = 0.324,
        [GameSystem.pico8] = 0.22, [GameSystem.tic80] = 0.245, [GameSystem.wasm4] = 0.27, [GameSystem.lowResNX] = 0.295, [GameSystem.arduboy] = 0.32,
        [GameSystem.uzebox] = 0.345, [GameSystem.vircon32] = 0.37, [GameSystem.lutro] = 0.395, [GameSystem.chip8] = 0.42, [GameSystem.microW8] = 0.445,
        [GameSystem.gameTank] = 0.47, [GameSystem.uxn] = 0.495,
    };

    /// The game engines' muted hues (GameSystem.engineHues and extrasEngineHues).
    private static readonly Dictionary<GameSystem, double> EngineHues = new()
    {
        [GameSystem.scummvm] = 0.08, [GameSystem.doom] = 0.0, [GameSystem.quake] = 0.14, [GameSystem.wolf3d] = 0.6, [GameSystem.caveStory] = 0.5,
        [GameSystem.rpgMaker] = 0.75,
        [GameSystem.doom3] = 0.03, [GameSystem.quake2] = 0.2, [GameSystem.freeGames] = 0.33, [GameSystem.gameMusic] = 0.88,
    };

    /// A computer's or fantasy console's own hue; null for a system on the consoles' arc.
    public static double? FamilyHue(GameSystem system) => FamilyHues.TryGetValue(system, out var hue) ? hue : null;

    /// An engine's hue, drawn muted; null for anything else.
    public static double? EngineHue(GameSystem system) => EngineHues.TryGetValue(system, out var hue) ? hue : null;

    // MARK: Names

    /// GameSystem.name for the systems after the first block (name, thirdBatchName, extrasName); null for the rest.
    public static string? Name(GameSystem system) => system switch
    {
        GameSystem.intellivision => "Intellivision",
        GameSystem.colecoVision => "ColecoVision",
        GameSystem.atari5200 => "Atari 5200",
        GameSystem.atari7800 => "Atari 7800",
        GameSystem.pcfx => "PC-FX",
        GameSystem.pokemonMini => "Pokémon Mini",
        GameSystem.msx => "MSX",
        GameSystem.c64 => "Commodore 64",
        GameSystem.amiga => "Amiga",
        GameSystem.dos => "DOS",
        GameSystem.scummvm => "ScummVM",
        GameSystem.doom => "Doom",
        GameSystem.quake => "Quake",
        GameSystem.wolf3d => "Wolfenstein 3D",
        GameSystem.caveStory => "Cave Story",
        GameSystem.rpgMaker => "RPG Maker",
        GameSystem.pet => "Commodore PET",
        GameSystem.appleII => "Apple II",
        GameSystem.atari8bit => "Atari 8-bit",
        GameSystem.vic20 => "VIC-20",
        GameSystem.zx81 => "ZX81",
        GameSystem.zxSpectrum => "ZX Spectrum",
        GameSystem.x1 => "Sharp X1",
        GameSystem.pc98 => "PC-98",
        GameSystem.amstradCPC => "Amstrad CPC",
        GameSystem.plus4 => "Commodore Plus/4",
        GameSystem.mac => "Macintosh",
        GameSystem.c128 => "Commodore 128",
        GameSystem.atariST => "Atari ST",
        GameSystem.channelF => "Channel F",
        GameSystem.odyssey2 => "Odyssey²",
        GameSystem.gameAndWatch => "Game & Watch",
        GameSystem.vectrex => "Vectrex",
        GameSystem.superCassetteVision => "Super Cassette Vision",
        GameSystem.superGrafx => "SuperGrafx",
        GameSystem.supervision => "Supervision",
        GameSystem.megaDuck => "Mega Duck",
        GameSystem.cd32 => "Amiga CD32",
        GameSystem.naomi => "NAOMI",
        GameSystem.atomiswave => "Atomiswave",
        GameSystem.pico8 => "PICO-8",
        GameSystem.tic80 => "TIC-80",
        GameSystem.wasm4 => "WASM-4",
        GameSystem.lowResNX => "LowRes NX",
        GameSystem.arduboy => "Arduboy",
        GameSystem.uzebox => "Uzebox",
        GameSystem.vircon32 => "Vircon32",
        GameSystem.lutro => "Lutro",
        GameSystem.chip8 => "CHIP-8",
        GameSystem.cdi => "CD-i",
        GameSystem.creatiVision => "CreatiVision",
        GameSystem.myVision => "My Vision",
        GameSystem.vmu => "VMU",
        GameSystem.hyperScan => "HyperScan",
        GameSystem.playdia => "Playdia",
        GameSystem.microW8 => "MicroW8",
        GameSystem.gameTank => "GameTank",
        GameSystem.uxn => "Uxn",
        GameSystem.fmTowns => "FM Towns",
        GameSystem.bbcMicro => "BBC Micro",
        GameSystem.commanderX16 => "Commander X16",
        GameSystem.pcXT => "IBM PC/XT",
        GameSystem.p2000t => "Philips P2000T",
        GameSystem.bk => "Elektronika BK",
        GameSystem.enterprise => "Enterprise",
        GameSystem.cassetteVision => "Cassette Vision",
        GameSystem.ti83 => "TI-83",
        GameSystem.dice => "Discrete Arcade",
        GameSystem.doom3 => "Doom 3",
        GameSystem.quake2 => "Quake II",
        GameSystem.freeGames => "Free Games",
        GameSystem.gameMusic => "Game Music",
        _ => null,
    };

    /// GameSystem.tag for the systems after the first block (tag, thirdBatchTag, extrasTag); null for the rest.
    public static string? Tag(GameSystem system) => system switch
    {
        GameSystem.intellivision => "INTV",
        GameSystem.colecoVision => "CV",
        GameSystem.atari5200 => "5200",
        GameSystem.atari7800 => "7800",
        GameSystem.pcfx => "PC-FX",
        GameSystem.pokemonMini => "PM",
        GameSystem.msx => "MSX",
        GameSystem.c64 => "C64",
        GameSystem.amiga => "AMIGA",
        GameSystem.dos => "DOS",
        GameSystem.scummvm => "SCUMM",
        GameSystem.doom => "DOOM",
        GameSystem.quake => "QUAKE",
        GameSystem.wolf3d => "WOLF3D",
        GameSystem.caveStory => "CAVE",
        GameSystem.rpgMaker => "RPGM",
        GameSystem.pet => "PET",
        GameSystem.appleII => "APPLE II",
        GameSystem.atari8bit => "A8",
        GameSystem.vic20 => "VIC-20",
        GameSystem.zx81 => "ZX81",
        GameSystem.zxSpectrum => "ZX",
        GameSystem.x1 => "X1",
        GameSystem.pc98 => "PC-98",
        GameSystem.amstradCPC => "CPC",
        GameSystem.plus4 => "+4",
        GameSystem.mac => "MAC",
        GameSystem.c128 => "C128",
        GameSystem.atariST => "ST",
        GameSystem.channelF => "CHF",
        GameSystem.odyssey2 => "O²",
        GameSystem.gameAndWatch => "G&W",
        GameSystem.vectrex => "VEC",
        GameSystem.superCassetteVision => "SCV",
        GameSystem.superGrafx => "SGX",
        GameSystem.supervision => "SV",
        GameSystem.megaDuck => "DUCK",
        GameSystem.cd32 => "CD32",
        GameSystem.naomi => "NAOMI",
        GameSystem.atomiswave => "AW",
        GameSystem.pico8 => "PICO-8",
        GameSystem.tic80 => "TIC-80",
        GameSystem.wasm4 => "WASM-4",
        GameSystem.lowResNX => "NX",
        GameSystem.arduboy => "ARDU",
        GameSystem.uzebox => "UZE",
        GameSystem.vircon32 => "V32",
        GameSystem.lutro => "LUTRO",
        GameSystem.chip8 => "CHIP-8",
        GameSystem.cdi => "CD-i",
        GameSystem.creatiVision => "CRV",
        GameSystem.myVision => "MYV",
        GameSystem.vmu => "VMU",
        GameSystem.hyperScan => "HS",
        GameSystem.playdia => "PLAYDIA",
        GameSystem.microW8 => "UW8",
        GameSystem.gameTank => "GT",
        GameSystem.uxn => "UXN",
        GameSystem.fmTowns => "TOWNS",
        GameSystem.bbcMicro => "BBC",
        GameSystem.commanderX16 => "X16",
        GameSystem.pcXT => "XT",
        GameSystem.p2000t => "P2000",
        GameSystem.bk => "BK",
        GameSystem.enterprise => "EP",
        GameSystem.cassetteVision => "CV",
        GameSystem.ti83 => "TI-83",
        GameSystem.dice => "DICE",
        GameSystem.doom3 => "D3",
        GameSystem.quake2 => "Q2",
        GameSystem.freeGames => "FREE",
        GameSystem.gameMusic => "MUSIC",
        _ => null,
    };

    /// Width over height of the system's retail box (GameSystem.boxAspect, thirdBatchBoxAspect, extrasBoxAspect); null
    /// for the first block, which GameSystem.cs answers.
    public static double? BoxAspect(GameSystem system)
    {
        if (!(SecondBatch.Contains(system) || ThirdBatch.Contains(system) || FantasyConsoles.Contains(system) || ExtrasBatch.Contains(system)
              || system.IsComputer() || system.IsEngine())) return null;
        return system switch
        {
            // PC-FX games came in CD cases; Pokémon Mini cartridges in small upright boxes.
            GameSystem.pcfx => 1.0,
            GameSystem.pokemonMini => 0.78,
            // Smaller boxes for the handhelds, CD cases for the CD systems, square art for the fantasy consoles (their
            // covers are the cart's label or a screen).
            GameSystem.gameAndWatch or GameSystem.supervision or GameSystem.megaDuck or GameSystem.arduboy or GameSystem.vmu => 0.78,
            GameSystem.cd32 or GameSystem.cdi or GameSystem.playdia or GameSystem.hyperScan => 1.0,
            GameSystem.microW8 or GameSystem.gameTank or GameSystem.uxn => 1.0,
            GameSystem.pico8 or GameSystem.tic80 or GameSystem.wasm4 or GameSystem.lowResNX or GameSystem.vircon32 or GameSystem.lutro or GameSystem.chip8 => 1.0,
            // Music comes as albums; the TI-83 in a small box.
            GameSystem.gameMusic => 1.0,
            GameSystem.ti83 => 0.78,
            // Everything else in upright boxes: cartridge consoles, flyers for the arcade boards, computer and big-box PC
            // games.
            _ => 0.71,
        };
    }

    // MARK: Cover art and ScreenScraper

    /// The libretro-thumbnails repository with this system's box art (the iPhone's CoverArt.repository, with
    /// thirdBatchCoverRepository and extrasCoverRepository); null where the database has no collection.
    public static string? CoverRepository(GameSystem system) => system switch
    {
        GameSystem.intellivision => "Mattel_-_Intellivision",
        GameSystem.colecoVision => "Coleco_-_ColecoVision",
        GameSystem.atari5200 => "Atari_-_5200",
        GameSystem.atari7800 => "Atari_-_7800",
        GameSystem.pcfx => "NEC_-_PC-FX",
        GameSystem.pokemonMini => "Nintendo_-_Pokemon_Mini",
        // Home computers. MSX2 games have their own folder (Microsoft_-_MSX2), which this doesn't search.
        GameSystem.msx => "Microsoft_-_MSX",
        GameSystem.c64 => "Commodore_-_64",
        GameSystem.amiga => "Commodore_-_Amiga",
        GameSystem.dos => "DOS",
        // Game engines: the libretro database's own collections for each.
        GameSystem.scummvm => "ScummVM",
        GameSystem.doom => "DOOM",
        GameSystem.quake => "Quake",
        GameSystem.wolf3d => "Wolfenstein_3D",
        GameSystem.caveStory => "Cave_Story",
        GameSystem.rpgMaker => "RPG_Maker",
        GameSystem.pet => "Commodore_-_PET",
        GameSystem.appleII => "Apple_-_II",
        GameSystem.atari8bit => "Atari_-_8-bit",
        GameSystem.vic20 => "Commodore_-_VIC-20",
        GameSystem.zx81 => "Sinclair_-_ZX_81",
        GameSystem.zxSpectrum => "Sinclair_-_ZX_Spectrum",
        GameSystem.x1 => "Sharp_-_X1",
        GameSystem.pc98 => "NEC_-_PC-98",
        GameSystem.amstradCPC => "Amstrad_-_CPC",
        GameSystem.plus4 => "Commodore_-_Plus-4",
        GameSystem.mac => "Apple_-_Macintosh",
        GameSystem.c128 => "Commodore_-_128",
        GameSystem.atariST => "Atari_-_ST",
        // The third and fourth batches: only the systems the database has art for (the Mega Duck, PICO-8, Uzebox,
        // CHIP-8 and the rest have no collection).
        GameSystem.channelF => "Fairchild_-_Channel_F",
        GameSystem.odyssey2 => "Magnavox_-_Odyssey2",
        GameSystem.gameAndWatch => "Handheld_Electronic_Game",
        GameSystem.vectrex => "GCE_-_Vectrex",
        GameSystem.superCassetteVision => "Epoch_-_Super_Cassette_Vision",
        GameSystem.superGrafx => "NEC_-_PC_Engine_SuperGrafx",
        GameSystem.supervision => "Watara_-_Supervision",
        GameSystem.cd32 => "Commodore_-_CD32",
        GameSystem.naomi => "Sega_-_Naomi",
        GameSystem.atomiswave => "Atomiswave",
        GameSystem.tic80 => "TIC-80",
        GameSystem.wasm4 => "WASM-4",
        GameSystem.lowResNX => "LowRes_NX",
        GameSystem.arduboy => "Arduboy_Inc_-_Arduboy",
        GameSystem.vircon32 => "Vircon32",
        GameSystem.lutro => "Lutro",
        GameSystem.cdi => "Philips_-_CD-i",
        GameSystem.creatiVision => "VTech_-_CreatiVision",
        // The extras batch.
        GameSystem.fmTowns => "Fujitsu_-_FM_Towns",
        GameSystem.bbcMicro => "Acorn_-_BBC_Micro",
        GameSystem.bk => "Elektronika_-_BK-0010-BK-0011M",
        GameSystem.enterprise => "Enterprise_-_128",
        GameSystem.p2000t => "Philips_-_P2000T",
        GameSystem.quake2 => "Quake_II",
        _ => null,
    };

    /// ScreenScraper's console number (`systemeid`) for the systems after the first block (ScreenScraper.systemID);
    /// null where it has no list.
    public static int? ScreenScraperId(GameSystem system) => system switch
    {
        GameSystem.atari5200 => 40,
        GameSystem.atari7800 => 41,
        GameSystem.atariST => 42,
        GameSystem.atari8bit => 43,
        GameSystem.colecoVision => 48,
        GameSystem.gameAndWatch => 52,
        GameSystem.atomiswave => 53,
        GameSystem.naomi => 56,
        GameSystem.amiga => 64,
        GameSystem.amstradCPC => 65,
        GameSystem.c64 => 66,
        GameSystem.superCassetteVision => 67,
        GameSystem.pcfx => 72,
        GameSystem.vic20 => 73,
        GameSystem.zxSpectrum => 76,
        GameSystem.zx81 => 77,
        GameSystem.channelF => 80,
        GameSystem.appleII => 86,
        GameSystem.megaDuck => 90,
        GameSystem.plus4 => 99,
        GameSystem.vectrex => 102,
        GameSystem.odyssey2 => 104,
        GameSystem.msx => 113,
        GameSystem.intellivision => 115,
        GameSystem.scummvm => 123,
        GameSystem.cd32 => 130,
        GameSystem.cdi => 133,
        GameSystem.dos => 135,
        GameSystem.mac => 146,
        GameSystem.supervision => 207,
        GameSystem.pc98 => 208,
        GameSystem.pokemonMini => 211,
        GameSystem.x1 => 220,
        GameSystem.tic80 => 222,
        GameSystem.pico8 => 234,
        GameSystem.creatiVision => 241,
        GameSystem.arduboy => 263,
        GameSystem.vircon32 => 272,
        _ => null,
    };

    // MARK: Pad buttons

    /// What each pad button does in the game, for the controller mapping screen, from each core's own input code (the
    /// iPhone's GameSystem.padButtons in MappingStore.swift, thirdBatchPadButtons and extrasPadButtons). Ids are libretro
    /// RETRO_DEVICE_ID_JOYPAD numbers. Empty for the first block, which ControlMappings answers.
    public static (int retroId, string name)[] PadButtons(GameSystem system) => system switch
    {
        // FreeIntv: the three action buttons on A, B and Y; L2 and R2 are the keypad's Clear and Enter, L3 and R3 its 0 and
        // 5; X repeats the last keypad key.
        GameSystem.intellivision => new[] { (A, "Left action"), (B, "Right action"), (Y, "Top action"), (X, "Last keypad key"), (L2, "Keypad Clear"),
            (R2, "Keypad Enter"), (L3, "Keypad 0"), (R3, "Keypad 5"), (Start, "Pause"), (Select, "Swap controllers") },
        // Gearcoleco: B is the left button, A the right; keypad 1 to 8 on Y, X, L, R, L2, R2, L3, R3, * on Start, # on Select.
        GameSystem.colecoVision => new[] { (B, "Left button"), (A, "Right button"), (Y, "Keypad 1"), (X, "Keypad 2"), (L, "Keypad 3"), (R, "Keypad 4"),
            (L2, "Keypad 5"), (R2, "Keypad 6"), (L3, "Keypad 7"), (R3, "Keypad 8"), (Start, "Keypad *"), (Select, "Keypad #") },
        // a5200: the two fire buttons on A and B, keypad * and # on Y and X, 0, 1, 5, 3 and 7 on R, R2, R3, L2 and L3.
        GameSystem.atari5200 => new[] { (A, "Fire 1"), (B, "Fire 2"), (Y, "Keypad *"), (X, "Keypad #"), (R, "Keypad 0"), (R2, "Keypad 1"),
            (R3, "Keypad 5"), (L2, "Keypad 3"), (L3, "Keypad 7"), (Select, "Pause"), (Start, "Start") },
        // ProSystem: button 1 is B, 2 is A; the console's switches on X, Select, Start, L and R.
        GameSystem.atari7800 => new[] { (B, "1"), (A, "2"), (X, "Reset"), (Select, "Select"), (Start, "Pause"), (L, "Left difficulty"),
            (R, "Right difficulty") },
        // Beetle PC-FX: I to VI on A, B, X, Y, L, R; the two mode switches on L2 and R2.
        GameSystem.pcfx => new[] { (A, "I"), (B, "II"), (X, "III"), (Y, "IV"), (L, "V"), (R, "VI"), (L2, "Mode 1"), (R2, "Mode 2"),
            (Select, "Select"), (Start, "Run") },
        // PokeMini: A, B, C on R, the shake sensor on L, the power button on Select.
        GameSystem.pokemonMini => new[] { (A, "A"), (B, "B"), (R, "C"), (L, "Shake"), (Select, "Power") },
        // blueMSX: the joystick's two triggers.
        GameSystem.msx => new[] { (A, "Trigger A"), (B, "Trigger B") },
        // VICE (and its other machines): B fires, X is Space, L2 RUN/STOP and R2 Return; F1 on Select and Return on Start.
        GameSystem.c64 or GameSystem.vic20 or GameSystem.c128 or GameSystem.plus4 or GameSystem.pet => new[] { (B, "Fire"), (X, "Space"), (Select, "F1"),
            (Start, "Return"), (L2, "RUN/STOP"), (R2, "Return") },
        // PUAE: B fires, X is Space, L2 and R2 the mouse buttons; Select is Esc and Start Return.
        GameSystem.amiga => new[] { (B, "Fire"), (A, "Fire 2"), (X, "Space"), (Select, "Esc"), (Start, "Return"), (L2, "Left mouse button"),
            (R2, "Right mouse button") },
        // DOSBox Pure maps the pad per game from its own list; otherwise the pad is a joystick.
        GameSystem.dos => new[] { (B, "Button 1"), (A, "Button 2"), (Y, "Button 3"), (X, "Button 4") },
        // The engines, named for what the buttons do.
        GameSystem.scummvm => new[] { (A, "Left click"), (B, "Right click"), (X, "Game menu (F5)"), (Y, "Escape"), (L, "F1"), (R, "Space"),
            (Select, "Skip line"), (Start, "ScummVM menu") },
        GameSystem.doom => new[] { (Y, "Use"), (A, "Next weapon"), (X, "Previous weapon"), (B, "Last message"), (L2, "Run"), (R2, "Fire"),
            (L, "Quick load"), (R, "Quick save"), (Select, "Map"), (Start, "Menu") },
        GameSystem.quake => new[] { (B, "Swim down"), (A, "Strafe right"), (X, "Strafe left"), (Y, "Swim up"), (L, "Previous weapon"),
            (R, "Next weapon"), (L2, "Jump"), (R2, "Fire"), (Select, "Scores"), (Start, "Menu") },
        GameSystem.wolf3d => new[] { (A, "Fire"), (B, "Use"), (X, "Run"), (Y, "Status"), (L, "Strafe left"), (R, "Strafe right"),
            (L2, "Previous weapon"), (R2, "Next weapon"), (Select, "Map"), (Start, "Menu") },
        GameSystem.caveStory => new[] { (B, "Jump"), (A, "Fire"), (L, "Previous weapon"), (R, "Next weapon"), (X, "Map"), (Select, "Options"),
            (Start, "Inventory") },
        GameSystem.rpgMaker => new[] { (A, "OK"), (B, "Cancel"), (X, "Menu"), (Y, "Shift"), (Start, "Settings") },
        // Fuse: every face button fires; L is Enter and R Space.
        GameSystem.zxSpectrum => new[] { (B, "Fire"), (A, "Fire"), (Y, "Fire"), (L, "Enter"), (R, "Space") },
        // 81: the joystick keys 5 to 8, every button is 0.
        GameSystem.zx81 => new[] { (B, "0 (fire)"), (A, "0 (fire)") },
        // Caprice32: the joystick's two fire buttons.
        GameSystem.amstradCPC => new[] { (B, "Fire 1"), (A, "Fire 2") },
        // Atari800: B and A fire, Y Space, X Return; the console keys on Select, Start and L.
        GameSystem.atari8bit => new[] { (B, "Fire"), (A, "Fire 2"), (Y, "Space"), (X, "Return"), (Select, "Select"), (Start, "Start"), (L, "Option"),
            (L2, "Esc"), (R2, "Help") },
        // Hatari: B fires, Y jumps (Up), A is the third button.
        GameSystem.atariST => new[] { (B, "Fire"), (Y, "Jump"), (A, "Fire 3") },
        // Mini vMac: the Mac has no joystick; Select switches the pad to moving the mouse, A clicks.
        GameSystem.mac => new[] { (Select, "Pad moves the mouse"), (A, "Click") },
        // X Millennium and Neko Project II Kai: the joystick's buttons on A, B, X and Y.
        GameSystem.x1 or GameSystem.pc98 => new[] { (A, "Button 1"), (B, "Button 2"), (X, "Button 3"), (Y, "Button 4") },
        // AppleWin: the joystick's two buttons (Open and Solid Apple).
        GameSystem.appleII => new[] { (A, "Button 0"), (B, "Button 1") },
        // FreeChaF: the hand controller's knob pushed, pulled and twisted; Select swaps the controllers, Start turns the
        // pad over to the console's own four buttons.
        GameSystem.channelF => new[] { (B, "Push down"), (X, "Pull up"), (Y, "Twist left"), (A, "Twist right"), (Select, "Swap controllers"),
            (Start, "Console buttons") },
        // O2EM: the action button on B; Select shows the console's keyboard and Y moves along it; X to R3 are keys 0 to 6.
        GameSystem.odyssey2 => new[] { (B, "Action"), (Select, "Show keyboard"), (Y, "Move on keyboard"), (X, "Key 0"), (L, "Key 1"), (R, "Key 2"),
            (L2, "Key 3"), (R2, "Key 4"), (L3, "Key 5"), (R3, "Key 6") },
        // gw-libretro: the games' own buttons on A, B, X, Y; Game A, Game B and Time on L, R and L2.
        GameSystem.gameAndWatch => new[] { (A, "Action"), (B, "Action 2"), (X, "Action 3"), (Y, "Action 4"), (L, "Game A"), (R, "Game B"), (L2, "Time") },
        // vecx: the four buttons along the controller.
        GameSystem.vectrex => new[] { (A, "1"), (B, "2"), (X, "3"), (Y, "4") },
        // EmuSCV: button 1 (right) on A, button 2 (left) on B; Select opens the console's controls, Start pauses.
        GameSystem.superCassetteVision => new[] { (A, "Button 1"), (B, "Button 2"), (Select, "Console controls"), (Start, "Pause") },
        // Beetle SuperGrafx: as the PC Engine, with the six-button pad's III to VI on Y, X, L, R.
        GameSystem.superGrafx => new[] { (A, "I"), (B, "II"), (Y, "III"), (X, "IV"), (L, "V"), (R, "VI"), (Select, "Select"), (Start, "Run") },
        GameSystem.supervision or GameSystem.megaDuck => new[] { (A, "A"), (B, "B"), (Select, "Select"), (Start, "Start") },
        // PUAE's CD32 pad: red on B, blue on A, green on Y, yellow on X, the shoulders, Play on Start.
        GameSystem.cd32 => new[] { (B, "Red"), (A, "Blue"), (Y, "Green"), (X, "Yellow"), (L, "Reverse"), (R, "Forward"), (Start, "Play") },
        // Flycast: buttons 1 to 4 on B, A, Y, X, 5 on R and 6 on L; Select drops a coin; L3 and R3 test and service.
        GameSystem.naomi => new[] { (B, "Button 1"), (A, "Button 2"), (Y, "Button 3"), (X, "Button 4"), (R, "Button 5"), (L, "Button 6"),
            (Select, "Coin"), (Start, "Start"), (L3, "Test"), (R3, "Service") },
        GameSystem.atomiswave => new[] { (B, "Button 1"), (A, "Button 2"), (Y, "Button 3"), (X, "Button 4"), (R, "Button 5"),
            (Select, "Coin"), (Start, "Start"), (L3, "Test"), (R3, "Service") },
        // fake-08: O on B, X on A, Pause on Start.
        GameSystem.pico8 => new[] { (B, "O"), (A, "X"), (Start, "Pause") },
        // TIC-80: its A on B, B on A, X on Y and Y on X.
        GameSystem.tic80 => new[] { (B, "A"), (A, "B"), (Y, "X"), (X, "Y") },
        // WASM-4: button 1 ("X") on A, button 2 ("Z") on B.
        GameSystem.wasm4 => new[] { (A, "X (button 1)"), (B, "Z (button 2)") },
        GameSystem.lowResNX => new[] { (A, "A"), (B, "B"), (Start, "Pause") },
        GameSystem.arduboy => new[] { (A, "A"), (B, "B") },
        // Uzem and Lutro: a whole SNES pad.
        GameSystem.uzebox or GameSystem.lutro => new[] { (B, "B"), (A, "A"), (Y, "Y"), (X, "X"), (L, "L"), (R, "R"), (Select, "Select"), (Start, "Start") },
        GameSystem.vircon32 => new[] { (A, "A"), (B, "B"), (X, "X"), (Y, "Y"), (L, "L"), (R, "R"), (Start, "Start") },
        // JAXE: the hex keypad spread over the pad; the d-pad is 5, 7, 8 and 9.
        GameSystem.chip8 => new[] { (A, "Key 6"), (B, "Key 0"), (X, "Key C"), (Y, "Key 2"), (Start, "Key 1"), (Select, "Key 3"), (L, "Key 4"),
            (R, "Key A"), (L2, "Key B"), (R2, "Key D"), (L3, "Key E"), (R3, "Key F") },
        // zcdi: the d-pad moves the pointer; button 1 on B, button 2 on A, both on Y.
        GameSystem.cdi => new[] { (B, "Button 1"), (A, "Button 2"), (Y, "Both buttons") },
        // JollyCV.
        GameSystem.creatiVision => new[] { (B, "Fire (left)"), (A, "Fire (right)"), (L2, "Shift"), (Select, "Start 1 / Reset"), (Start, "Start 2 / Reset") },
        GameSystem.myVision => new[] { (B, "1 / 5 / 9"), (A, "2 / 6 / 10"), (Y, "3 / 7 / 11"), (X, "4 / 8 / 12"), (R, "13"), (L2, "Shift 1"),
            (R2, "Shift 2"), (Select, "E"), (Start, "14") },
        // VeMUlator: the VMU's A and B.
        GameSystem.vmu => new[] { (A, "A"), (B, "B") },
        // HyperScanEmu: the controller's coloured buttons, shoulders and triggers.
        GameSystem.hyperScan => new[] { (B, "Red"), (A, "Green"), (Y, "Yellow"), (X, "Blue"), (L, "L"), (R, "R"), (L2, "L2"), (R2, "R2"),
            (Select, "Select"), (Start, "Start") },
        GameSystem.playdia => new[] { (A, "A"), (B, "B"), (Select, "Select"), (Start, "Start") },
        // MicroW8: its A, B, X and Y.
        GameSystem.microW8 => new[] { (B, "A"), (A, "B"), (Y, "X"), (X, "Y") },
        // GameTank: A, B, C and Start.
        GameSystem.gameTank => new[] { (A, "A"), (B, "B"), (X, "C"), (Start, "Start") },
        // Uxn: Varvara's controller: A is Ctrl, B is Alt, Select is Shift, Start is Home.
        GameSystem.uxn => new[] { (A, "A (Ctrl)"), (B, "B (Alt)"), (Select, "Select (Shift)"), (Start, "Start (Home)") },
        // The extras batch, from each core's own input code.
        GameSystem.fmTowns => new[] { (A, "A"), (B, "B"), (Start, "Run"), (Select, "Select") },
        GameSystem.bbcMicro => new[] { (B, "Fire"), (A, "Space"), (Start, "Return"), (Select, "Shift + Break (boot the disc)") },
        GameSystem.commanderX16 => new[] { (B, "B"), (A, "A"), (Y, "Y"), (X, "X"), (L, "L"), (R, "R"), (Select, "Select"), (Start, "Start") },
        GameSystem.pcXT => new[] { (B, "Button 1"), (A, "Button 2") },
        GameSystem.p2000t => new[] { (B, "Space"), (Start, "Return") },
        GameSystem.bk => new[] { (B, "Fire"), (A, "Fire 2") },
        GameSystem.enterprise => new[] { (B, "Fire"), (A, "Space"), (Start, "Return") },
        GameSystem.cassetteVision => new[] { (B, "Button 1"), (A, "Button 2"), (Select, "Game select"), (Start, "Start") },
        GameSystem.ti83 => new[] { (A, "2nd"), (B, "Alpha"), (X, "Enter"), (Y, "Mode"), (Select, "Clear"), (Start, "On") },
        GameSystem.dice => new[] { (B, "Button 1"), (A, "Button 2"), (Select, "Coin"), (Start, "Start") },
        GameSystem.doom3 => new[] { (R2, "Fire"), (L2, "Jump"), (A, "Use"), (B, "Crouch"), (X, "Reload"), (Y, "Flashlight"), (L, "Previous weapon"),
            (R, "Next weapon"), (Select, "PDA"), (Start, "Menu") },
        GameSystem.quake2 => new[] { (R2, "Fire"), (L2, "Jump"), (B, "Crouch"), (A, "Use item"), (L, "Previous weapon"), (R, "Next weapon"),
            (Select, "Inventory"), (Start, "Menu") },
        GameSystem.freeGames => new[] { (B, "B"), (A, "A"), (Y, "Y"), (X, "X"), (Select, "Select"), (Start, "Start") },
        GameSystem.gameMusic => new[] { (A, "Play / pause"), (L, "Previous track"), (R, "Next track") },
        _ => Array.Empty<(int, string)>(),
    };
}
