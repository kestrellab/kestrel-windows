using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Kestrel.Controller;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// Which libretro core plays each console in this build. The same cores, at the same upstream revisions, as the
/// iOS app (LibretroCore.Kind.forSystem): Mesen for the NES, Mesen-S for the Super NES, and mGBA for the Game Boy,
/// Game Boy Color and Game Boy Advance.
public static class CoreCatalog
{
    private static readonly Dictionary<GameSystem, string> Cores = new()
    {
        [GameSystem.nes] = "mesen_libretro",
        [GameSystem.snes] = "mesens_libretro",
        [GameSystem.gb] = "mgba_libretro",
        [GameSystem.gbc] = "mgba_libretro",
        [GameSystem.gba] = "mgba_libretro",
        [GameSystem.genesis] = "clownmdemu_libretro",
        // Mega CD: ClownMDEmu starts discs without a BIOS.
        [GameSystem.segaCD] = "clownmdemu_libretro",
        [GameSystem.ps1] = "pcsx_rearmed_libretro",
        [GameSystem.nds] = "melonds_libretro",
        [GameSystem.n64] = "mupen64plus_next_libretro",
        [GameSystem.dreamcast] = "flycast_libretro",
        [GameSystem.psp] = "ppsspp_libretro",
        [GameSystem.gamecube] = "dolphin_libretro",
        [GameSystem.wii] = "dolphin_libretro",
        [GameSystem.ps2] = "play_libretro",
        [GameSystem.n3ds] = "azahar_libretro",
        // Consoles the iPhone app doesn't have.
        [GameSystem.masterSystem] = "gearsystem_libretro",
        [GameSystem.gameGear] = "gearsystem_libretro",
        [GameSystem.sg1000] = "gearsystem_libretro",
        [GameSystem.pcEngine] = "mednafen_pce_fast_libretro",
        [GameSystem.atari2600] = "stella_libretro",
        [GameSystem.lynx] = "handy_libretro",
        [GameSystem.virtualBoy] = "mednafen_vb_libretro",
        [GameSystem.ngp] = "mednafen_ngp_libretro",
        [GameSystem.wonderSwan] = "mednafen_wswan_libretro",
        [GameSystem.jaguar] = "virtualjaguar_libretro",
        // Saturn: the player's own BIOS (Settings > System files).
        [GameSystem.saturn] = "mednafen_saturn_libretro",
        // The iPhone's later batches (LibretroCore.Kind.forSystem and ThirdBatch.swift), built by cores/build-core-more.sh.
        [GameSystem.arcade] = "mame_libretro",
        [GameSystem.neoGeo] = "geolith_libretro",
        [GameSystem.neoGeoCD] = "geolith_libretro",
        [GameSystem.atari7800] = "prosystem_libretro",
        [GameSystem.atari5200] = "a5200_libretro",
        [GameSystem.colecoVision] = "gearcoleco_libretro",
        [GameSystem.intellivision] = "freeintv_libretro",
        [GameSystem.pcfx] = "mednafen_pcfx_libretro",
        [GameSystem.pokemonMini] = "pokemini_libretro",
        [GameSystem.channelF] = "freechaf_libretro",
        [GameSystem.odyssey2] = "o2em_libretro",
        [GameSystem.gameAndWatch] = "gw_libretro",
        [GameSystem.vectrex] = "vecx_libretro",
        [GameSystem.superCassetteVision] = "emuscv_libretro",
        [GameSystem.superGrafx] = "mednafen_supergrafx_libretro",
        [GameSystem.supervision] = "potator_libretro",
        [GameSystem.megaDuck] = "sameduck_libretro",
        // NAOMI and Atomiswave boards run on Flycast, as on iPhone.
        [GameSystem.naomi] = "flycast_libretro",
        [GameSystem.atomiswave] = "flycast_libretro",
        [GameSystem.pico8] = "fake08_libretro",
        [GameSystem.tic80] = "tic80_libretro",
        [GameSystem.wasm4] = "wasm4_libretro",
        [GameSystem.lowResNX] = "lowresnx_libretro",
        [GameSystem.arduboy] = "arduous_libretro",
        [GameSystem.uzebox] = "uzem_libretro",
        [GameSystem.vircon32] = "vircon32_libretro",
        [GameSystem.lutro] = "lutro_libretro",
        [GameSystem.chip8] = "jaxe_libretro",
        [GameSystem.cdi] = "zcdi_libretro",
        [GameSystem.creatiVision] = "jollycv_libretro",
        [GameSystem.myVision] = "jollycv_libretro",
        [GameSystem.vmu] = "vemulator_libretro",
        [GameSystem.hyperScan] = "hyperscanemu_libretro",
        [GameSystem.playdia] = "playdiaemu_libretro",
        [GameSystem.microW8] = "uw8_libretro",
        [GameSystem.gameTank] = "gametank_libretro",
        [GameSystem.uxn] = "uxn_libretro",
        // Home computers (LibretroCore.Kind.forSystem and ExtrasBatch.swift), built by cores/build-core-computers.sh. The
        // CD32 runs on PUAE, as on iPhone (ThirdBatch.swift).
        [GameSystem.msx] = "bluemsx_libretro",
        [GameSystem.c64] = "vice_x64sc_libretro",
        [GameSystem.amiga] = "puae_libretro",
        [GameSystem.cd32] = "puae_libretro",
        [GameSystem.dos] = "dosbox_pure_libretro",
        [GameSystem.zxSpectrum] = "fuse_libretro",
        [GameSystem.amstradCPC] = "cap32_libretro",
        [GameSystem.atari8bit] = "atari800_libretro",
        [GameSystem.atariST] = "hatari_libretro",
        [GameSystem.vic20] = "vice_xvic_libretro",
        [GameSystem.c128] = "vice_x128_libretro",
        [GameSystem.plus4] = "vice_xplus4_libretro",
        [GameSystem.pet] = "vice_xpet_libretro",
        [GameSystem.zx81] = "81_libretro",
        [GameSystem.mac] = "minivmac_libretro",
        [GameSystem.x1] = "x1_libretro",
        [GameSystem.pc98] = "np2kai_libretro",
        [GameSystem.appleII] = "applewin_libretro",
        [GameSystem.fmTowns] = "geartowns_libretro",
        [GameSystem.bbcMicro] = "b2_libretro",
        [GameSystem.commanderX16] = "x16emu_libretro",
        [GameSystem.p2000t] = "m2000_libretro",
        [GameSystem.bk] = "bk_libretro",
        [GameSystem.enterprise] = "ep128emu_core_libretro",
        [GameSystem.pcXT] = "virtualxt_libretro",
        // The extras batch's consoles and game music (ExtrasBatch.swift), built by cores/build-core-extras.sh.
        [GameSystem.cassetteVision] = "pd777_libretro",
        [GameSystem.ti83] = "numero_libretro",
        [GameSystem.gameMusic] = "gme_libretro",
        // Game engines, and DICE's discrete-logic arcade games. A free game's engine follows its launcher (FreeGameCore).
        [GameSystem.scummvm] = "scummvm_libretro",
        [GameSystem.doom] = "prboom_libretro",
        [GameSystem.quake] = "tyrquake_libretro",
        [GameSystem.wolf3d] = "ecwolf_libretro",
        [GameSystem.caveStory] = "nxengine_libretro",
        [GameSystem.rpgMaker] = "easyrpg_libretro",
        [GameSystem.doom3] = "boom3_libretro",
        [GameSystem.dice] = "dice_libretro",
        [GameSystem.freeGames] = "mrboom_libretro",
        // Quake II's mission packs are builds of their own (Engines.Quake2Core).
        [GameSystem.quake2] = "vitaquake2_libretro",
    };

    /// The free games are each built into their own engine; the library's launcher file says which (FreeGames.kind).
    private static string FreeGameCore(string path) => Path.GetExtension(path).TrimStart('.').ToLowerInvariant() switch
    {
        "jnb" => "jumpnbump_libretro",
        "craft" => "craft_libretro",
        "2048" => "2048_libretro",
        _ => "mrboom_libretro",
    };

    /// Arcade sets: the zip is the game (its ROM chips, by name), opened by the core as it is, never unpacked.
    public static bool IsRomSet(this GameSystem system) => system is GameSystem.arcade or GameSystem.naomi or GameSystem.atomiswave;

    /// Cores that write files of their own beside a game (fake-08's cart data, Lutro's saves, Vircon32's memory card,
    /// Uzebox EEPROM...) under fixed names: each game gets a save folder of its own so two games never share one
    /// (the iPhone's thirdBatchSaveFolder).
    public static readonly HashSet<string> SaveFolderCores = new()
    {
        "vircon32_libretro", "fake08_libretro", "lutro_libretro", "uzem_libretro", "tic80_libretro", "wasm4_libretro", "emuscv_libretro",
        "sameduck_libretro", "o2em_libretro", "freechaf_libretro", "zcdi_libretro", "vemulator_libretro", "uw8_libretro", "gametank_libretro",
        "uxn_libretro", "hyperscanemu_libretro", "playdiaemu_libretro",
        // The extras batch's (LibretroCore.Kind.extrasSaveFolder): PD777's and Game Music Emu's files, Numero's calculator
        // state. The free games and DICE are engines (Engines.Cores).
        "pd777_libretro", "numero_libretro", "gme_libretro",
        // PCSX2: each game's own memory card (Ps2Cards).
        Ps2Cards.Core,
    };

    /// A core that keeps each game's files in a save folder of its own: the cores above, the alternative cores
    /// (CoreChoice.AlternateCores), the home computers and the engines (Computers.Cores, Engines.Cores).
    public static bool OwnSaveFolder(string core) => SaveFolderCores.Contains(core) || CoreChoice.AlternateCores.Contains(core)
        || Computers.Cores.Contains(core) || Engines.Cores.Contains(core);

    /// PlayStation 2 has two cores, as on iPhone: PCSX2 (the more compatible and faster one) needs a BIOS from the
    /// player's own console in System\pcsx2\bios; Play! needs none, so it runs when there is no BIOS.
    public static string? CoreName(GameSystem system) =>
        system == GameSystem.ps2 && SystemFile.Ps2Bios.Installed.Count > 0 && File.Exists(Path.Combine(AppPaths.Cores, "pcsx2_libretro.dll"))
            ? "pcsx2_libretro" : Cores.GetValueOrDefault(system);

    /// The core this game starts on: the one the player chose for it or its console, where the console has more than one
    /// (CoreChoice), otherwise the automatic pick (AutomaticCoreName).
    public static string? CoreName(Game game) => CoreChoice.For(game);

    /// The core for this game with no choice made: its console's, for a free game the engine its launcher names, and for
    /// Quake II the build of the mission pack whose folder the game is in.
    public static string? AutomaticCoreName(Game game) => game.System switch
    {
        GameSystem.freeGames => FreeGameCore(game.Path),
        GameSystem.quake2 => Engines.Quake2Core(game.Path),
        _ => CoreName(game.System),
    };

    public static string? CorePath(GameSystem system) => Installed(CoreName(system));

    public static string? CorePath(Game game) => Installed(CoreName(game));

    private static string? Installed(string? name) =>
        name != null && File.Exists(Path.Combine(AppPaths.Cores, name + ".dll")) ? Path.Combine(AppPaths.Cores, name + ".dll") : null;

    /// Xbox 360, PS3 and Switch are played by whole emulators (ExternalEmulator) when this copy has them.
    public static bool CanPlay(GameSystem system) => CorePath(system) != null || ExternalEmulator.For(system) is { Available: true };

    /// Why a console can't be played: its core is missing from this copy's cores folder, or it has none yet.
    public static string Unplayable(GameSystem system) => ExternalEmulator.For(system) is { } emulator
        ? emulator.NotReady() ?? ""
        : CoreName(system) is string name
        ? $"{system.Name()} games need {name}.dll in the cores folder next to KestrelLab.exe, and this copy doesn't have it. Use the full Kestrel Lab download."
        : $"{system.Name()} games can't be played in this build yet; more consoles are on the way.";
}

/// One game running: the core on its own thread, paced by the sound card, with battery saves and save states.
public sealed partial class EmulatorSession : IDisposable, Netplay.INetplayGame
{
    private const int OutputRate = 48000;
    /// How much sound waits in the queue before the next frame runs: the latency, and what keeps the pace.
    /// Settings › Playing › Sound delay (the iPhone's sound.latency): 40, 60 (the default), 90 or 130 ms. More stops
    /// crackling on a busy PC; less makes sound follow the buttons sooner. Read when the game starts.
    /// A game can choose its own in Game settings (GamePreferences.SoundLatencyMs).
    private readonly double QueueSeconds;
    private const double MenuHoldSeconds = 0.45;

    private readonly ControllerManager _pad;
    private readonly ConcurrentQueue<Action> _jobs = new();
    private Thread? _runner;
    private long _frame;
    private volatile bool _stopping;
    private volatile bool _paused;
    private uint _audioDevice;
    /// RetroAchievements checks this game (someone is signed in and its console has achievements): set once at the start,
    /// so the loop costs nothing more when it doesn't.
    private bool _achievements;
    private string _coreName = "";

    // MARK: Run-ahead (the iPhone's RunAhead)

    /// Consoles light enough to run up to three frames in the time of one, with small, quick save states (the iPhone's
    /// GameSystem.supportsRunAhead), on the cores whose states load back to exactly the same machine.
    private static readonly HashSet<string> RunAheadCores = new(StringComparer.OrdinalIgnoreCase)
    {
        "mesen_libretro", "mesens_libretro", "clownmdemu_libretro", "mgba_libretro", "pcsx_rearmed_libretro", "melonds_libretro",
        "gearsystem_libretro", "mednafen_pce_fast_libretro", "stella_libretro", "handy_libretro", "mednafen_ngp_libretro",
        "mednafen_wswan_libretro", "mednafen_vb_libretro", "prosystem_libretro", "a5200_libretro", "pokemini_libretro", "bluemsx_libretro",
        "gearcoleco_libretro", "freeintv_libretro", "geolith_libretro",
    };

    public static bool RunAheadConsole(GameSystem system) => system is GameSystem.nes or GameSystem.snes or GameSystem.genesis
        or GameSystem.gb or GameSystem.gbc or GameSystem.gba or GameSystem.ps1 or GameSystem.nds or GameSystem.sg1000
        or GameSystem.masterSystem or GameSystem.gameGear or GameSystem.pcEngine or GameSystem.atari2600 or GameSystem.lynx
        or GameSystem.ngp or GameSystem.wonderSwan or GameSystem.virtualBoy or GameSystem.atari7800 or GameSystem.atari5200
        or GameSystem.pokemonMini or GameSystem.msx or GameSystem.colecoVision or GameSystem.intellivision
        or GameSystem.neoGeo or GameSystem.segaCD;

    /// This game can be played online with Kestrel netplay: the same consoles and cores as run-ahead (their save states
    /// are quick and complete, and they run the same way on every PC).
    public bool SupportsNetplay => (RunAheadConsole(Game.System) && RunAheadCores.Contains(_coreName) && !Core.UsesGpu) || PlaysMatches
        || OnlineOnly(Game.System, _coreName);

    /// Consoles played online but too heavy for run-ahead: Nintendo 64 on mupen64plus_next and Saturn on Beetle Saturn,
    /// the small way (their state sent, checked by memory), with the phones on their shared builds.
    private static bool OnlineOnly(GameSystem system, string? core) =>
        system == GameSystem.n64 && core == "mupen64plus_next_libretro" || system == GameSystem.saturn && core == "mednafen_saturn_libretro"
        || system == GameSystem.gamecube && core == "dolphin_libretro";

    /// Whether a console can be played online on a core, before the game starts.
    public static bool CanPlayOnline(GameSystem system, string? core) =>
        CanRunAhead(system, core) || OnlineOnly(system, core) || system == GameSystem.arcade && core == "mame_libretro";

    /// Arcade on MAME is played online the large-console way (docs/online-cores.md section 4): no state is sent, and
    /// every device starts the game again from cold with the host's NVRAM and the room's clock.
    private bool PlaysMatches => Game.System == GameSystem.arcade && _coreName == "mame_libretro"
        || Game.System == GameSystem.gamecube && _coreName == "dolphin_libretro";

    /// A GameCube match's slot A: the GCI folder in the match's save folder (KESTREL_NETPLAY_GCI_A, dolphin-0011).
    public static string MatchGciFolder(string matchSaves) => Path.Combine(matchSaves, "Card A");
    private string? _matchGci;

    /// The match's environment, cleared when its game closes: the next game starts on its own clock and cards, with
    /// MAME's recompiler (OnlinePlay.Apply clears them for every start too).
    public static void ClearMatchEnvironment()
    {
        System.Environment.SetEnvironmentVariable("KESTREL_NETPLAY_RTC", null);
        System.Environment.SetEnvironmentVariable("KESTREL_NETPLAY_GCI_A", null);
    }

    /// The game's GameCube saves on slot A (Saves\User\GC\<region>\Card A\<maker>-<code>-*.gci), its own region's
    /// first; during a match, every file of the match's slot A.
    public static List<string> GameCubeSlotA(Game game, string? matchGci)
    {
        if (matchGci != null) return Directory.Exists(matchGci) ? Directory.EnumerateFiles(matchGci, "*.gci").ToList() : new List<string>();
        if (game.MediaId is not { Length: 6 } id) return new List<string>();
        var first = GameCubeCard.SuggestedRegion(id);
        return GameCubeCard.Regions.OrderBy(region => region == first ? 0 : 1)
            .Select(region => GameCubeCard.Folder(region, "Card A")).Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, $"{id[4..6]}-{id[..4]}-*.gci")).ToList();
    }

    /// What a large console's match starts again with (AppModel): the save folder holding only the host's saves, the
    /// room's options, and the room, attached before the first frame runs.
    public sealed record MatchStart(string SaveFolder, IReadOnlyDictionary<string, string> Options, Netplay.NetplaySession Net, long Clock);

    /// Netplay asked for the game to start again from cold for a match: the saves, the room's clock, and what to call once
    /// the new game waits before frame 0. Raised on the game's thread; the window closes and AppModel starts it again.
    public event Action<IReadOnlyDictionary<string, byte[]>, long, Action>? MatchRestart;

    /// The save folder the core writes to.
    private string _saveFolder = AppPaths.Saves;

    /// The folder a core writes a game's own files to (MAME's NVRAM under mame\nvram\<set>), outside a match.
    public static string HomeSaveFolder(Game game, string coreName) =>
        CoreCatalog.OwnSaveFolder(coreName) || CoreSaveFolders.Uses(coreName, game.System)
            ? AppPaths.Ensure(Path.Combine(AppPaths.Saves, coreName, game.Id.ToString().ToUpperInvariant()))
            : AppPaths.Saves;

    IReadOnlyDictionary<string, byte[]> Netplay.INetplayGame.SavePackage()
    {
        var files = new Dictionary<string, byte[]>();
        var ram = Core.SaveRam;
        if (!ram.IsEmpty) files["battery"] = ram.ToArray();
        // An arcade game: MAME's NVRAM files for the set (its settings, scores and coin counts), as it last wrote them.
        // Only the flat folder named after the set: a set on another BIOS (<set>_<n>) or a driver that writes one file
        // named <set> starts its match with no saves instead.
        if (ArcadeSets.NvramName(Game) is string set && Path.Combine(_saveFolder, "mame", "nvram", set) is var folder && Directory.Exists(folder))
            foreach (var file in Directory.EnumerateFiles(folder))
                if (Path.GetFileName(file) is { Length: > 0 and <= 255 } name && name != "battery" && !files.ContainsKey(name))
                    files[name] = File.ReadAllBytes(file);
        // GameCube: slot A's .gci files for the game (Android's slot A folder).
        if (Game.System == GameSystem.gamecube)
            foreach (var file in GameCubeSlotA(Game, _matchGci))
                if (Path.GetFileName(file) is { Length: > 0 and <= 255 } name && name != "battery" && !files.ContainsKey(name))
                    files[name] = File.ReadAllBytes(file);
        return files;
    }

    bool Netplay.INetplayGame.Restart(IReadOnlyDictionary<string, byte[]> files, long clock, Action done)
    {
        if (!PlaysMatches || MatchRestart is not { } restart) return false;
        restart(files, clock, done);
        return true;
    }
    public string CoreName => _coreName;

    /// Kestrel netplay, while this game is hosted or joined: its buttons come from there, one frame at a time.
    public Netplay.NetplaySession? Netplay
    {
        get => _netplay;
        // A joiner plays the host's game, saves and all: nothing of it is written over this PC's own saves.
        set { _netplay = value; if (value is { IsHost: false }) _playedAsGuest = true; }
    }
    private Netplay.NetplaySession? _netplay;
    private bool _playedAsGuest;
    public bool PlayedAsGuest => _playedAsGuest;

    /// Online, a console whose memory card isn't in its states (PlayStation: PCSX ReARMed keeps the card out) sends the
    /// host's card with its state: the state, the card, then the card's length as a little-endian uint32, the same in
    /// all three apps (docs/online-cores.md). A guest plays with it and never writes it to its own card file.
    private bool CardTravels => Game.System == GameSystem.ps1;
    byte[]? Netplay.INetplayGame.Serialize()
    {
        var state = Core.Serialize();
        if (state == null || !CardTravels) return state;
        var card = Core.SaveRam;
        var whole = new byte[state.Length + card.Length + 4];
        state.CopyTo(whole, 0);
        card.CopyTo(whole.AsSpan(state.Length));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(whole.AsSpan(whole.Length - 4), (uint)card.Length);
        return whole;
    }
    byte[]? Netplay.INetplayGame.CheckState() => Kestrel.Netplay.NetplayCheck.Clean(_coreName, Core.Serialize());
    bool Netplay.INetplayGame.Unserialize(byte[] state)
    {
        if (CardTravels)
        {
            if (state.Length < 4) return false;
            var length = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(state.AsSpan(state.Length - 4));
            var card = Core.SaveRam;
            if (length > state.Length - 4 || length != card.Length) return false;
            state.AsSpan(state.Length - 4 - (int)length, (int)length).CopyTo(card);
            state = state[..(state.Length - 4 - (int)length)];
        }
        ClearRewind();
        // The first state a friend's game takes: loaded, one frame run, loaded again, so the little a core keeps out of
        // its states (sound timing) comes from the host's game and not from a game that has only just started.
        if (_netLoads++ == 0 && Core.Unserialize(state)) RunFrame(alone: false);
        return Core.Unserialize(state);
    }
    private int _netLoads;
    (int buttons, short lx, short ly, short rx, short ry) Netplay.INetplayGame.LocalInput() =>
        (WithTriggers(WithKeypad(0, ButtonsFor(0))), _pad.Axis(0, 0, 0), _pad.Axis(0, 0, 1), _pad.Axis(0, 1, 0), _pad.Axis(0, 1, 1));

    // MARK: Trigger depth

    /// GameCube: how far L and R are pressed, which Dolphin reads as analog buttons. A button the player maps to a
    /// trigger presses it fully; the controller's own triggers give their depth, a light press included.
    private short GameAnalogButton(int port, int id)
    {
        if (Game.System != GameSystem.gamecube || id is not (ControllerManager.RetroL2 or ControllerManager.RetroR2)) return 0;
        if (Netplay is { Active: true } net)
        {
            // Online, the depth travels in buttons bits 16-31 (docs/online-cores.md section 3): L in 16-23, R in 24-31.
            var depth = (net.Buttons(port) >> (id == ControllerManager.RetroL2 ? 16 : 24)) & 0xFF;
            return depth == 255 ? (short)32767 : (short)(depth * 128);
        }
        return TriggerDepth(port, id);
    }

    private short TriggerDepth(int port, int id)
    {
        const short threshold = 16384;
        var raw = _pad.PadButtons(port);
        // Both triggers held for rewind (Settings) press neither.
        if (port == 0 && TriggerRewind && (raw & BothTriggers) == BothTriggers) return 0;
        var table = _padTable;
        var want = 1 << id;
        var depth = 0;
        for (var bit = 0; bit < table.Length; bit++)
        {
            if ((table[bit] & want) == 0) continue;
            var held = (raw & (1 << bit)) != 0;
            var side = bit == ControllerManager.RetroL2 ? 0 : bit == ControllerManager.RetroR2 ? 1 : -1;
            if (side >= 0)
            {
                // The trigger's own depth; held without it (a keyboard key) is a full press.
                var axis = _pad.Trigger(port, side);
                depth = Math.Max(depth, held && axis <= threshold ? 32767 : axis);
            }
            else if (held) depth = 32767;
        }
        // The game's buttons say L2 or R2 by some other way (a key with no pad behind it): a full press.
        if (depth == 0 && (ButtonsAlreadyRead(port) & want) != 0) depth = 32767;
        return (short)depth;
    }

    /// The buttons this player's game last read, without reading them again (Start's hold-for-menu counts reads).
    private int ButtonsAlreadyRead(int port) => port is >= 0 and < 4 ? _lastButtons[port] : 0;
    private readonly int[] _lastButtons = new int[4];

    /// Player 1's trigger depth for an online GameCube game, as 0 to 255 in bits 16-31; 32767 is sent as 255.
    private int WithTriggers(int buttons)
    {
        if (Game.System != GameSystem.gamecube) return buttons;
        static int Byte(short depth) => depth >= 32767 ? 255 : Math.Clamp(depth / 128, 0, 255);
        return (buttons & 0xFFFF) | Byte(TriggerDepth(0, ControllerManager.RetroL2)) << 16 | Byte(TriggerDepth(0, ControllerManager.RetroR2)) << 24;
    }
    byte[] Netplay.INetplayGame.MemoryPieceHash(int piece, int pieces) => Core.SystemRamPieceHash(piece, pieces);
    double Netplay.INetplayGame.Fps => Core.AvInfo.Timing.Fps > 0 ? Core.AvInfo.Timing.Fps : 60;

    private int GameButtons(int port)
    {
        var buttons = Netplay is { Active: true } net ? net.Buttons(port) : WithKeypad(port, ButtonsFor(port));
        if (port is >= 0 and < 4) _lastButtons[port] = buttons;
        return buttons;
    }

    /// Player 1's keypad keys held on this PC (Keypads), as buttons bits 16-27.
    private int WithKeypad(int port, int buttons) => port == 0 && Game.System.InButtons() ? buttons | Kestrel.Controller.Keypads.Held : buttons;
    private short GameAxis(int port, int index, int axis) => Netplay is { Active: true } net ? net.Axis(port, index, axis) : _pad.Axis(port, index, axis);

    /// This game can run ahead: its console and core, drawn in software.
    public bool SupportsRunAhead => CanRunAhead(Game.System, _coreName) && !Core.UsesGpu;
    /// The same before the game starts, by its console and core.
    public static bool CanRunAhead(GameSystem system, string? core) => core != null && RunAheadConsole(system) && RunAheadCores.Contains(core);

    /// Frames the player chose (0 off); Game settings changes it while the game runs.
    public int RunAheadChoice
    {
        get => _runAheadChoice;
        set { _runAheadChoice = Math.Clamp(value, 0, 2); _runAheadNow = SupportsRunAhead ? _runAheadChoice : 0; _runAheadSlow = 0; }
    }
    private volatile int _runAheadChoice, _runAheadNow;
    private int _runAheadSlow;
    private volatile string? _runAheadNotice;

    /// A message once run-ahead stepped down or stopped (the player shows it once).
    public string? TakeRunAheadNotice() => Interlocked.Exchange(ref _runAheadNotice, null);

    /// One frame. With run-ahead: the real frame runs with its sound but no picture, its state is kept, the next frames
    /// run silently with only the last one's picture shown, and the kept state comes back, so what's on screen is that
    /// many frames ahead of the game and a button press shows sooner. Too slow for this PC (most frames over 85% of the
    /// frame time for a second and a half): one frame fewer, then off, with a notice.
    private void RunFrame(bool alone)
    {
        var ahead = alone ? _runAheadNow : 0;
        if (ahead <= 0) { Core.Run(); return; }
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        Core.SkipVideo = true;
        try
        {
            Core.Run();
            var state = Core.Serialize();
            if (state == null) { _runAheadNow = 0; _runAheadNotice = "Run-ahead is off: this game has no save state to run from"; return; }
            Core.SkipAudio = true;
            for (var i = 0; i < ahead; i++)
            {
                Core.SkipVideo = i < ahead - 1;
                Core.Run();
            }
            Core.SkipVideo = Core.SkipAudio = false;
            if (!Core.Unserialize(state)) { _runAheadNow = 0; _runAheadNotice = "Run-ahead is off: this game's save states don't load back"; }
        }
        finally { Core.SkipVideo = Core.SkipAudio = false; }
        var fps = Core.AvInfo.Timing.Fps > 0 ? Core.AvInfo.Timing.Fps : 60;
        var spent = (System.Diagnostics.Stopwatch.GetTimestamp() - started) / (double)System.Diagnostics.Stopwatch.Frequency;
        _runAheadSlow = Math.Max(0, _runAheadSlow + (spent > 0.85 / fps ? 1 : -1));
        if (_runAheadSlow > fps * 1.5)
        {
            _runAheadSlow = 0;
            _runAheadNow = ahead - 1;
            _runAheadNotice = _runAheadNow > 0 ? "Run-ahead stepped down to 1 frame: 2 was too slow on this PC" : "Run-ahead is off: it was too slow for this game on this PC";
        }
    }
    private byte[]? _lastBattery;
    /// On melonDS DS: the usual DS core's save file for the game, kept up to date with every save (OnlinePlay).
    private string? _dsLegacySave;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _resamplePosition;
    private short _lastLeft, _lastRight;

    public Game Game { get; }
    public LibretroCore Core { get; }

    // MARK: Speed and rewind

    /// 1 is normal speed; more is fast-forward (iOS EmulatorSession.speed), up to the game's FastSpeed.
    public int Speed { get; set; } = 1;
    /// Tab held: the game's fast-forward speed while held, whatever Speed says.
    public volatile bool FastForwardHeld;
    /// The game's fast-forward speed (GamePreferences.FastForwardSpeedFor: its own, else Settings', 4x at first).
    public int FastSpeed => _fastSpeed;
    private volatile int _fastSpeed = 4;
    /// The speeds fast-forward offers, for Game settings and Settings.
    public static readonly int[] FastForwardChoices = { 2, 3, 4, 6, 8 };
    public static int ClampSpeed(int speed) => Math.Clamp(speed, 2, 8);
    /// The pause menu's speed steps: normal, then doubling up to the game's speed (4x: 1, 2, 4; 8x: 1, 2, 4, 8; 3x: 1, 2, 3).
    public int NextSpeed(int speed)
    {
        var steps = new List<int> { 1 };
        for (var s = 2; s < _fastSpeed; s *= 2) steps.Add(s);
        steps.Add(_fastSpeed);
        var at = steps.IndexOf(speed);
        return steps[(at + 1) % steps.Count];
    }
    /// The game's speed was changed in Game settings or Settings: used from the next frame.
    public void RefreshFastSpeed()
    {
        _fastSpeed = GamePreferences.For(Game.Id).FastForwardSpeedFor();
        if (Speed > _fastSpeed) Speed = _fastSpeed;
    }
    /// Backspace held: the game steps back through its checkpoints.
    public volatile bool RewindHeld;
    /// L2 + R2 together rewind too, on consoles where the triggers are only L and R again (iOS
    /// allowsTriggerRewind); there they don't reach the game while both are down.
    public bool TriggerRewind => SupportsRewind && !Game.System.HasExtendedPad() && !Achievements.BlocksAssists && !IsOnline;
    private const int BothTriggers = 1 << ControllerManager.RetroL2 | 1 << ControllerManager.RetroR2;
    private bool PadRewindHeld => TriggerRewind && (_pad.PadButtons(0) & BothTriggers) == BothTriggers;
    public bool IsRewinding { get; private set; }

    /// The game plays online (OnlinePlay): the views turn off cheats, save-state loading, rewind and fast-forward,
    /// as the note the player agreed to says.
    public bool IsOnline { get; private init; }
    /// Online, the game keeps the console's own speed: the server and the other players expect it.
    public int EffectiveSpeed => IsOnline ? 1 : FastForwardHeld ? _fastSpeed : Math.Max(1, Speed);

    /// The consoles iOS rewinds (GameSystem.supportsRewind), plus Mega CD on a PC.
    /// The iPhone's list now also has the small-state consoles of the later batches (RewindsCheaply).
    public bool SupportsRewind => Game.System == GameSystem.segaCD || Game.System.RewindsCheaply() || LargeRewind;
    /// Never in RetroAchievements hardcore (Achievements.BlocksAssists), as on the iPhone, nor online (IsOnline).
    public bool CanRewind => SupportsRewind && !(LargeRewind ? _large.Unavailable : _history.Unavailable) && !Achievements.BlocksAssists && !IsOnline;

    /// Consoles whose states run to megabytes (P3): their checkpoints go to DeltaRewindHistory, spaced by how long the
    /// core takes to save and taken when a frame has time to spare. KESTREL_REWIND=0 turns it off (for comparing speed).
    private bool LargeRewind => _largeRewind ??= (Game.System is GameSystem.n64 or GameSystem.psp or GameSystem.dreamcast
        or GameSystem.saturn or GameSystem.gamecube or GameSystem.wii
        // MAME's depend on the game's board; Geolith's CD states are about 7 MB and Virtual Jaguar's 2.5 MB.
        or GameSystem.arcade or GameSystem.neoGeoCD or GameSystem.jaguar) && Environment.GetEnvironmentVariable("KESTREL_REWIND") != "0";
    private bool? _largeRewind;
    private readonly DeltaRewindHistory _large = new();
    /// The frame the next large checkpoint is due, and the frames between them (from the time a save takes).
    private long _largeDue;
    private int _largeInterval = RewindHistory.Interval;
    /// Seconds a save takes (core's size and save), averaged.
    private double _largeCost;
    private int _largeTaken, _largeDeferred, _largeForced;
    private double _largeLogged;

    private readonly RewindHistory _history = new();
    /// Checkpoints are compressed off the game's thread, one after another.
    private Task _historyWork = Task.CompletedTask;
    private double _lastRewindStep;
    public Func<double> Volume = () => 1;
    /// The Start button held 0.45 s, or Guide: the player wants the pause menu. Raised on the session thread.
    public event Action? MenuRequested;
    /// The game's thread stopped on an error (logged). Raised on the session thread.
    public event Action<string>? Crashed;
    /// The game froze (no frames for EmulationWatchdog.StallSeconds), or the window stopped answering. Raised on the
    /// watchdog's thread. The player can wait (Recovered follows if it moves again) or end it (EndFrozen, then
    /// CrashReports.RestartApp).
    public event Action<EmulationWatchdog.Stall>? Stalled;
    /// A frozen game makes frames again, after this many seconds. Raised on the watchdog's thread.
    public event Action<int>? Recovered;
    /// Watches this game's thread while it plays (P2).
    public EmulationWatchdog? Watchdog { get; private set; }
    private DateTime _started = DateTime.Now;
    /// The newest session, so a game that froze and is still stuck keeps another from loading into the same process.
    private static EmulatorSession? _last;

    /// The game froze and the player chose to end it. Keeps its save as far as a frozen core allows (the battery
    /// memory, read from another thread, given 3 s), writes the crash report and returns it. A frozen core can't be
    /// unloaded: the caller then restarts Kestrel Lab (CrashReports.RestartApp).
    public CrashReport EndFrozen()
    {
        var what = Watchdog?.Snapshot ?? "frozen";
        Log.Write($"frozen: {Game.DisplayTitle} ended by the player; the emulation thread was {what}");
        var saver = new Thread(() =>
        {
            try
            {
                if (_playedAsGuest) return;
                var ram = Core.SaveRam;
                if (ram.IsEmpty) return;
                var bytes = ram.ToArray();
                AtomicFile.Write(BatteryPath, bytes);
                if (_dsLegacySave != null) AtomicFile.Write(_dsLegacySave, bytes);
                Log.Write($"frozen: the game's save ({bytes.Length} bytes) was kept");
            }
            catch (Exception error) { Log.Write("frozen: the save couldn't be kept: " + error.Message); }
        }) { IsBackground = true, Name = "Kestrel frozen save" };
        saver.Start();
        if (!saver.Join(TimeSpan.FromSeconds(3))) Log.Write("frozen: the core didn't hand over its save in time");
        _stopping = true;
        return CrashReports.GameFrozen(Game, _coreName, Core.Version, what, _started, IsOnline);
    }
    /// Set when the game's thread stopped on an error, for a window that subscribes after it happened.
    public string? Fault { get; private set; }

    public bool Paused
    {
        get => _paused;
        set
        {
            _paused = value;
            if (value) _pad.StopRumble(); // a paused game doesn't keep shaking
        }
    }

    /// Controller button (positional bit) to the bits it presses on this console, from the player's profile.
    private int[] _padTable = new int[16];
    /// Settings › Controller layout changed while playing: the next frame reads the new table.
    public void SetPadTable(int[] table) => Volatile.Write(ref _padTable, table);

    private EmulatorSession(Game game, LibretroCore core, ControllerManager pad)
    {
        Game = game;
        Core = core;
        _pad = pad;
        QueueSeconds = ((GamePreferences.For(game.Id).SoundLatencyMs ?? AppSettings.Shared?.SoundLatencyMs) is int ms and >= 20 and <= 250 ? ms : 60) / 1000.0;
    }

    /// Consoles whose every game needs a BIOS from the player's own console: said before the core starts, instead of the
    /// core's own "couldn't open this game".
    private static readonly HashSet<GameSystem> BiosForEveryGame = new()
    {
        GameSystem.intellivision, GameSystem.colecoVision, GameSystem.pcfx, GameSystem.odyssey2, GameSystem.channelF,
        GameSystem.superCassetteVision, GameSystem.cdi, GameSystem.creatiVision, GameSystem.cd32,
        GameSystem.neoGeo, GameSystem.neoGeoCD,
    };

    /// What a game still needs before it can start: a console's BIOS, a computer's ROMs for this game (and the model its
    /// core options choose), an engine game's missing data (Computers.LoadProblem, Engines.LoadProblem).
    public static string? MissingSystemFile(Game game)
    {
        if (BiosForEveryGame.Contains(game.System)
            && SystemFile.All.FirstOrDefault(file => file.System == game.System && file.Required && file.Installed.Count == 0) is SystemFile file)
            return $"{game.System.Name()} games need the {file.Title} from your own console. Add it in Settings › System files.";
        if (CoreCatalog.CoreName(game) is not string core) return null;
        // A zipped game is judged by the file inside, which is what plays.
        var path = Archives.IsArchive(game.Path) && game.System != GameSystem.dos && Archives.GameInside(game.Path) is { } inside
            ? Path.Combine(Path.GetDirectoryName(game.Path) ?? "", Path.GetFileName(inside.entry)) : game.Path;
        var options = GamePreferences.For(game.Id).OwnCoreOptions;
        return Computers.LoadProblem(game.System, core, path, options) ?? Engines.LoadProblem(core, path);
    }

    /// Loads the core and the game on the session's own thread. Throws with a message for the player.
    public static Task<EmulatorSession> StartAsync(Game game, ControllerManager pad, int[] padTable, IReadOnlyDictionary<string, string>? optionsOverride = null,
        MatchStart? match = null)
    {
        // A match is played with the room's options alone, like a joiner's start.
        if (match != null) optionsOverride = match.Options;
        // A game that froze is still stuck in its core: nothing else can load into this Kestrel Lab.
        if (_last is { Finished: false, _stopping: true } stuck && !SpinWait.SpinUntil(() => stuck.Finished, TimeSpan.FromSeconds(5)))
            throw new InvalidOperationException("The last game froze and is still stuck, so another game can't start. Close Kestrel Lab and open it again.");
        var dll = CoreCatalog.CorePath(game) ?? throw new InvalidOperationException(CoreCatalog.Unplayable(game.System));
        // A DS game with Nintendo Wi-Fi on plays on melonDS DS, the DS core with Wi-Fi to the internet (OnlinePlay).
        if (game.System == GameSystem.nds && optionsOverride == null && OnlinePlay.UsesDsCore(game.Id))
            dll = Path.Combine(AppPaths.Cores, OnlinePlay.DsCore + ".dll");
        if (MissingSystemFile(game) is string missing) throw new InvalidOperationException(missing);
        // DOSBox Pure also opens a DOS game's folder.
        if (!File.Exists(game.Path) && !(game.System == GameSystem.dos && Directory.Exists(game.Path)))
            throw new FileNotFoundException("The game's file isn't where it was added from.", game.Path);
        var ready = new TaskCompletionSource<EmulatorSession>();
        EmulatorSession? session = null;
        Thread? thread = null;
        thread = new Thread(() =>
        {
            TimerResolution.Acquire();
            try
            {
                CoreAssets.Install(dll, AppPaths.SystemFiles);
                WiiMotion.Configure(game, GamePreferences.For(game.Id));
                var coreName = Path.GetFileNameWithoutExtension(dll);
                var saves = HomeSaveFolder(game, coreName);
                // Joining a friend's game: the host's game is played, and nothing of it is kept here. A core that writes
                // save files of its own writes them to a throwaway folder, never over this player's saves, on whatever
                // core the match is played (CoreChoice.ForOnline can pick one the player doesn't use, whose saves may
                // be in another format).
                if (optionsOverride != null) saves = match?.SaveFolder ?? GuestSaveFolder();
                // The computers' and engines' support files, and the folder of their own some read as their system
                // directory (blueMSX, Atari800, Hatari, Mini vMac, ScummVM).
                Computers.Prepare(coreName);
                Engines.Prepare(coreName);
                var systemFolder = Computers.SystemFolder(coreName) ?? Engines.SystemFolder(coreName, saves);
                var content = game.System == GameSystem.n3ds && N3dsDecryption.Ready(game) is string decrypted ? decrypted
                    : game.System.IsRomSet() ? ArcadeSets.LaunchFile(game) : Archives.Playable(game);
                // Flycast's VMUs and the like: the game's earlier files, into its own save folder (CoreSaveFolders).
                if (optionsOverride == null) CoreSaveFolders.Adopt(coreName, game.System, content, saves);
                // Options that follow the game file (a computer's model, PUAE's Kickstart) under the game's own.
                var options = Computers.FileOptions(game.System, coreName, content);
                // Arcade light-gun games (iOS LibretroCore.Kind.optionDefaults for MAME): MAME reads the libretro light gun,
                // which the mouse aims and fires (LightGun); reload shots go to the bottom right corner, off the picture.
                var lightgun = coreName is "mame_libretro" or "flycast_libretro" && LightGuns.Uses(game);
                if (lightgun && coreName == "mame_libretro")
                {
                    options["mame_lightgun_mode"] = "lightgun";
                    options["mame_lightgun_offscreen_mode"] = "fixed (bottom right)";
                }
                foreach (var (key, value) in GamePreferences.For(game.Id).CoreOptions(game)) options[key] = value;
                // Hosting a friend whose device needs the core's shared mode: for this start only.
                if (optionsOverride == null && CoreChoice.OptionsForOnline is { } shared && shared.Game == game.Id)
                    foreach (var (key, value) in shared.Options) options[key] = value;
                // Joining a netplay game: the host's core options and nothing else (any it didn't send at the core's
                // default), so both players run it the same way.
                if (optionsOverride != null) options = new Dictionary<string, string>(optionsOverride);
                // A match keeps MAME's NVRAM flat in <save dir>\mame\nvram\<set>\, where the package is put and read back:
                // set here on every device, not one of the room's announced options (those stay exactly Android's).
                if (match != null && coreName == "mame_libretro") options["mame_mame_paths_enable"] = "disabled";
                // GameCube: shaders compiled while the game runs are drawn a moment later instead of pausing both devices.
                // This device's own choice, never announced (as Android): it changes only the picture.
                if (match != null && coreName == "dolphin_libretro") options["dolphin_shader_compilation_mode"] = "3";
                // Online play (OnlinePlay): the core's network options and the environment the patched cores read, set
                // or cleared for every game. Off while joining a netplay game, whose options are the host's alone.
                var online = OnlinePlay.For(game.System, game.Id, coreName, allowed: optionsOverride == null);
                if (optionsOverride == null) foreach (var (key, value) in online.Options) options[key] = value;
                OnlinePlay.Apply(online);
                // A match: the machine's clock starts from the room's (the core's netplay clock patch reads it with
                // GetEnvironmentVariableA as the game loads, and turns MAME's recompiler off). Cleared when the match's
                // game closes (AppModel), and by every other start (OnlinePlay.Apply).
                if (match != null) System.Environment.SetEnvironmentVariable("KESTREL_NETPLAY_RTC", Math.Max(1, match.Clock).ToString(System.Globalization.CultureInfo.InvariantCulture));
                // GameCube: slot A is the match's GCI folder, with only the host's saves (dolphin-0011); slot B is empty.
                string? matchGci = null;
                if (match != null && game.System == GameSystem.gamecube)
                {
                    matchGci = AppPaths.Ensure(MatchGciFolder(match.SaveFolder));
                    System.Environment.SetEnvironmentVariable("KESTREL_NETPLAY_GCI_A", matchGci);
                }
                // A computer that writes to its disks plays the game's own copy of them; an engine may open its game
                // through a layout of its own (Computers.LaunchFile, Engines.LaunchFile).
                content = Computers.Cores.Contains(coreName) ? Computers.LaunchFile(coreName, content, saves) : Engines.LaunchFile(coreName, content);
                // A room on a core's shared build that runs from a copy of its own (Nintendo 64's mupen64plus_next_online,
                // NetplayBuilds.SharedDll): that DLL, with the shared mode's options, for this start only. The game keeps
                // the usual core's name, so its build label, saves and settings are the usual core's.
                var load = dll;
                if (Kestrel.Netplay.NetplayBuilds.SharedDll(coreName) is string copy
                    && (optionsOverride != null ? CoreChoice.SharedForOnline == game.Id : CoreChoice.OptionsForOnline is { } room && room.Game == game.Id)
                    && Path.Combine(AppPaths.Cores, copy + ".dll") is var copyPath && File.Exists(copyPath))
                {
                    if (Kestrel.Netplay.NetplayBuilds.SharedMode(coreName) is { } mode) foreach (var (key, value) in mode) options[key] = value;
                    load = copyPath;
                    Log.Write($"online: {coreName} runs from {copy}.dll for this room");
                }
                var core = LibretroCore.Load(load, systemFolder != null ? AppPaths.Ensure(systemFolder) : AppPaths.SystemFiles, saves);
                core.GameOptions = options;
                core.OnlyGameOptions = optionsOverride != null;
                session = new EmulatorSession(game, core, pad) { _runner = thread, _padTable = padTable, _coreName = coreName, IsOnline = online.IsOn,
                    _playedAsGuest = optionsOverride != null, _saveFolder = saves, _matchGci = matchGci };
                core.Buttons = session.GameButtons;
                LibretroCore.Rumble = pad.SetRumble;
                core.Axis = session.GameAxis;
                core.AnalogButton = session.GameAnalogButton;
                core.UsesComputerInput = game.System.HasKeyboard() || game.System.UsesMouse();
                // Online, only the controllers' buttons travel, so a keypad key would put the games out of step.
                core.UsesKeypad = game.System.HasKeypad() && !online.IsOn;
                core.UsesLightgun = lightgun;
                LightGun.Reset();
                Keypads.Clear();
                LibretroCore.Computer.ReleaseAll();
                // A game on several discs starts from a playlist of them, on cores that read one.
                var playlist = DiscSets.Playlist(game);
                if (playlist != null && !core.Opens("m3u")) { Log.Write($"discs: {coreName} takes no playlist, so only the first disc is in"); playlist = null; }
                // The DS's save goes with the game between melonDS and melonDS DS: the newer copy is put where this core reads it.
                if (game.System == GameSystem.nds && optionsOverride == null) session._dsLegacySave = BridgeDsSave(game, coreName, content);
                if (coreName == Ps2Cards.Core && optionsOverride == null) Ps2Cards.Prepare(game, playlist ?? content);
                try { core.Start(playlist ?? content); }
                catch (InvalidOperationException error) when (game.System.IsRomSet() || game.System is GameSystem.neoGeo or GameSystem.neoGeoCD)
                {
                    // MAME, Flycast and Geolith only say no: what the set is missing says why.
                    throw new InvalidOperationException(game.System.IsRomSet() ? ArcadeSets.LoadProblem(game) : NeoGeoBios.LoadProblem(game.System == GameSystem.neoGeoCD), error);
                }
                catch (InvalidOperationException error) when (game.System == GameSystem.n3ds && core.LastMessage is string why)
                {
                    // Azahar says why it turned the game down (cores/patches/azahar-0011): an installer, encrypted, a
                    // New 3DS game, an update instead of the game.
                    throw new InvalidOperationException(why, error);
                }
                SaveStateStore.Playing(game.Id, coreName, game.System, core.Version);
                session.RefreshFastSpeed();
                DiscordPresence.Playing(game);
                // Ports that take another device than the joypad, and the keyboards on ports of their own (Fuse, 81),
                // plugged in after the load.
                foreach (var (port, device) in Computers.PortDevices(coreName).Concat(Engines.PortDevices(coreName))) core.SetPortDevice(port, device);
                // A NAOMI or Atomiswave gun game: player 1 holds Flycast's light gun (iOS EmulatorSession.connectPort).
                if (lightgun && coreName == "flycast_libretro") core.SetPortDevice(0, LibretroCore.DeviceLightgun);
                // Azahar opens the game while setting up its graphics and can only say so in a message: a sentence that
                // says why (cores/patches/azahar-0011).
                if (game.System == GameSystem.n3ds && core.ContextResetMessage is string failure)
                    throw new InvalidOperationException(failure);
                // The game's ID as the emulator read it, for texture packs on files Kestrel Lab can't read an ID from.
                var identity = core.CheatIdentity();
                if (identity.DiscId is string disc) game.MediaId = disc;
                else if (identity.TitleId != 0) game.MediaId = identity.TitleId.ToString("X16");
                // The Wii controller (WiiControls): the game's choice, else the iPhone's suggestion by disc ID, read above.
                if (game.System == GameSystem.wii && coreName == "dolphin_libretro") core.SetPortDevice(0, session.WiiDevice());
                // RetroAchievements: only while someone is signed in, and for the consoles it knows (Achievements.ConsoleId).
                // A DOS game is identified by the zip the player added. In hardcore no cheats go in.
                session._achievements = Achievements.GameStarted(game, game.System == GameSystem.dos ? game.Path : content,
                    core.MemoryDataFunction, core.MemorySizeFunction);
                if (GameCheats.Supports(game.System) && !Achievements.BlocksAssists && !online.IsOn)
                {
                    core.InstallCheats(game.System, GameCheats.For(game.Id));
                    CheatFreeze.Playing(game.Id, GameCheats.For(game.Id));
                }
                session.LoadBattery();
                if (pad.AudioAvailable) session._audioDevice = Sdl.OpenOutput(OutputRate, 1024);
                ready.SetResult(session);
            }
            catch (Exception error)
            {
                Log.Write($"start {game.Path}: {error}");
                CheatFreeze.Ended(game.Id);
                if (session?._achievements == true) { try { Achievements.GameStopped(); } catch (Exception) { } }
                try { session?.Core.Dispose(); } catch (Exception) { }
                ready.SetException(error);
                TimerResolution.Release();
                return;
            }
            _last = session;
            // A match's room is attached before the first frame: the game waits at frame 0 until everyone is ready.
            if (match != null) session!.Netplay = match.Net;
            session!.StartWatching();
            // A fault in the game's thread ends the game, not the app.
            try { session!.Loop(); }
            catch (Exception error)
            {
                Log.Write($"session {game.Path}: {error}");
                session!._stopping = true;
                session.Fault = error.Message;
                CrashReports.GameStopped(game, session._coreName, session.Core.Version, error, session._started, session.IsOnline);
                session.Crashed?.Invoke(error.Message);
            }
            finally { session!.Finish(); TimerResolution.Release(); }
        }) { IsBackground = true, Name = "Kestrel emulation", Priority = ThreadPriority.AboveNormal };
        thread.Start();
        return ready.Task;
    }

    /// Runs `job` between frames, on the session's thread.
    public Task<T> Invoke<T>(Func<T> job)
    {
        var done = new TaskCompletionSource<T>();
        _jobs.Enqueue(() =>
        {
            try { done.SetResult(job()); }
            catch (Exception error) { done.SetException(error); }
        });
        return done.Task;
    }

    private void Loop()
    {
        var frameStart = _clock.Elapsed.TotalSeconds;
        var lastBatterySave = frameStart;
        var output = new List<short>(4096);
        var input = new short[65536];
        var lastAchievementIdle = frameStart;
        var smooth = SmoothPacingWanted();
        var display = smooth ? DisplayClock.Open() : null;
        var lastDisplayCheck = frameStart;
        while (!_stopping)
        {
            Watchdog?.Mark(EmulationWatchdog.Stage.work, newLoop: true);
            while (_jobs.TryDequeue(out var job)) job();
            if (_paused)
            {
                Watchdog?.Mark(EmulationWatchdog.Stage.paused);
                Thread.Sleep(5);
                frameStart = _clock.Elapsed.TotalSeconds;
                // Keeps RetroAchievements' connection alive while the game is paused.
                if (_achievements && frameStart - lastAchievementIdle >= 1)
                {
                    lastAchievementIdle = frameStart;
                    Achievements.Idle();
                }
                continue;
            }
            // Netplay: every player's buttons for this frame must be here first.
            var net = Netplay is { Active: true } online ? online : null;
            if (net != null && !net.BeforeFrame(this))
            {
                Watchdog?.Mark(EmulationWatchdog.Stage.waiting);
                Thread.Sleep(1);
                frameStart = _clock.Elapsed.TotalSeconds;
                continue;
            }
            if ((RewindHeld || PadRewindHeld) && CanRewind && net == null)
            {
                Watchdog?.Mark(EmulationWatchdog.Stage.rewind);
                StepBack();
                frameStart = _clock.Elapsed.TotalSeconds;
                continue;
            }
            if (IsRewinding)
            {
                IsRewinding = false;
                if (_rewoundSteps > 0 && Environment.GetEnvironmentVariable("KESTREL_PERF") == "1")
                    Log.Write($"rewind: back {_rewoundFrom - _frame} frames in {_rewoundSteps} steps, {_rewoundFlat} without a picture");
                _rewoundSteps = _rewoundFlat = 0;
            }

            // Fast-forward runs several frames per pass and keeps only the last one's sound, so the sound card still
            // sets the pace and the speed is the number of frames.
            var steps = net != null ? 1 : EffectiveSpeed;
            Core.FastForwarding = steps > 1;
            var count = 0;
            if (Core.PendingAudio > input.Length) input = new short[Core.PendingAudio];
            var passStarted = _clock.Elapsed.TotalSeconds;
            try
            {
                for (var step = 0; step < steps && !_stopping; step++)
                {
                    var runStarted = System.Diagnostics.Stopwatch.GetTimestamp();
                    Watchdog?.Mark(EmulationWatchdog.Stage.core);
                    RunFrame(alone: steps == 1 && net == null);
                    Watchdog?.Mark(EmulationWatchdog.Stage.between, frame: true);
                    net?.AfterFrame();
                    if (_achievements) { Watchdog?.Mark(EmulationWatchdog.Stage.achievements); Achievements.Frame(); }
                    _speedRunTicks += System.Diagnostics.Stopwatch.GetTimestamp() - runStarted;
                    _speedFrames++;
                    _framesRun++;
                    LogSpeed();
                    _frame++;
                    if (step < steps - 1) Core.TakeAudio(input);
                    RecordCheckpoint();
                }
                // Hardcore was turned on mid-game: rcheevos asks for the game to start again.
                if (_achievements && Achievements.TakeResetRequest())
                {
                    ClearRewind();
                    Core.Reset();
                    Achievements.Reset();
                }
            }
            catch (Exception error)
            {
                Log.Write("run: " + error);
                _stopping = true;
                Fault = error.Message;
                CrashReports.GameStopped(Game, _coreName, Core.Version, error, _started, IsOnline);
                Crashed?.Invoke(error.Message);
                break;
            }

            var fps = Core.AvInfo.Timing.Fps > 0 ? Core.AvInfo.Timing.Fps : 60;
            var rate = Core.AvInfo.Timing.SampleRate > 0 ? Core.AvInfo.Timing.SampleRate : OutputRate;
            // Follow the display: the monitor's refresh sets the pace when the game's rate fits it (not in netplay,
            // where every player keeps the same time). Checked again every two seconds, in case the window moved.
            if (display != null && _clock.Elapsed.TotalSeconds - lastDisplayCheck > 2)
            {
                lastDisplayCheck = _clock.Elapsed.TotalSeconds;
                display.Follow();
            }
            var refreshes = display != null && net == null ? display.RefreshesPerFrame(fps) : 0;
            // When the display's rate doesn't fit (a 144 Hz monitor), a precise clock spaces the frames evenly
            // instead of the sound card, whose queue drains in bursts (two frames at once, several times a second).
            // A VRR display (G-Sync, FreeSync) then shows each frame as it comes.
            var clockPaced = smooth && refreshes == 0 && net == null;
            var mode = refreshes > 0 ? 1 : clockPaced ? 2 : 0;
            if (mode != _pacingMode)
            {
                _pacingMode = mode;
                Log.Write(mode switch
                {
                    1 => $"pacing: following the display ({display!.Device}, {1 / display.Period:0.00} Hz, a frame every {refreshes} refresh{(refreshes > 1 ? "es" : "")}; the game's own rate is {fps:0.##} fps)",
                    2 => $"pacing: even frame timing at {fps:0.##} fps" + (display != null ? $" (the display's {1 / display.Period:0.00} Hz doesn't fit it)" : ""),
                    _ => "pacing: the sound card keeps time",
                });
            }
            if (Core.PendingAudio > input.Length) input = new short[Core.PendingAudio];
            count = Core.TakeAudio(input);
            if (_recorder is { StoppedItself: true } full)
            {
                _recorder = null;
                full.StopAsync().ContinueWith(done => RecordingEnded?.Invoke(done.Result, "the drive is almost full"));
            }
            if (_recorder is { } recorder)
            {
                // Recording: a GPU core shown straight in the window reads its picture back each frame (only now).
                if (Core.Presenter is { Active: true }) Core.CaptureGpuFrame();
                lock (Core.FrameLock) recorder.Add(Core.Frame, Core.FrameWidth, Core.FrameHeight, input.AsSpan(0, count), rate);
            }
            // Large-state rewind: the checkpoint goes in the time left before the next frame is due (the sound queue
            // covers it), so it doesn't hold up a picture.
            if (LargeRewind) LargeCheckpoint(1 / fps - (_clock.Elapsed.TotalSeconds - passStarted), anyTime: steps > 1, fps);
            if (_audioDevice != 0 && count > 0)
            {
                output.Clear();
                var limit = (uint)(OutputRate * 4 * QueueSeconds);
                var source = (double)rate;
                if (refreshes > 0 || clockPaced)
                {
                    // The game runs at the display's rate, so its sound comes that much faster or slower; and up to
                    // half a percent more (dynamic rate control, as RetroArch) keeps the queue near its size without
                    // waiting on it. Too small to hear.
                    var queued = Sdl.SDL_GetQueuedAudioSize(_audioDevice) / (OutputRate * 4.0);
                    var drift = Math.Clamp((QueueSeconds - queued) / QueueSeconds, -1, 1);
                    var paced = refreshes > 0 ? 1 / (display!.Period * refreshes) : fps;
                    source = rate * paced / fps / (1 + 0.005 * drift);
                }
                Resample(input.AsSpan(0, count), source, output);
                QueueAudio(output);
                // The sound card sets the pace: wait while more than QueueSeconds of sound is waiting (following the
                // display, only if the queue ran far over).
                if (refreshes > 0 || clockPaced) limit *= 3;
                var waitedSince = _clock.Elapsed.TotalSeconds;
                while (!_stopping && Sdl.SDL_GetQueuedAudioSize(_audioDevice) > limit && _clock.Elapsed.TotalSeconds - waitedSince < 0.25)
                    Thread.Sleep(1);
            }
            if (refreshes == 0 && (clockPaced || _audioDevice == 0 || count == 0))
            {
                // Even frame timing, or no sound card: keep time with the clock.
                frameStart += 1 / fps;
                var now = _clock.Elapsed.TotalSeconds;
                if (frameStart > now)
                {
                    // Sleep most of the way (1 ms timer resolution), then spin the last stretch for an even pace.
                    Watchdog?.Mark(EmulationWatchdog.Stage.sleeping);
                    while (!_stopping && frameStart - _clock.Elapsed.TotalSeconds > 0.002) Thread.Sleep(1);
                    while (!_stopping && frameStart > _clock.Elapsed.TotalSeconds) Thread.SpinWait(64);
                }
                else if (now - frameStart > 0.25) frameStart = now;
            }
            if (refreshes > 0)
            {
                for (var i = 0; i < refreshes && display != null; i++)
                    if (!display.Wait())
                    {
                        Log.Write("pacing: the display's refresh went away; the sound card keeps time");
                        display.Dispose();
                        display = null;
                    }
                frameStart = _clock.Elapsed.TotalSeconds;
            }
            NotePace(refreshes > 0 ? display?.Period * refreshes ?? 1 / fps : 1 / fps);

            if (_clock.Elapsed.TotalSeconds - lastBatterySave > 30)
            {
                lastBatterySave = _clock.Elapsed.TotalSeconds;
                SaveBattery();
            }
        }
        display?.Dispose();
        // The game closed while recording: the video is finished and closed before the core goes.
        if (_recorder is { } open)
        {
            _recorder = null;
            if (!open.StopAsync().Wait(TimeSpan.FromSeconds(15))) Log.Write("record: still writing as the game closed");
        }
    }

    /// Settings › Playing › Smooth frame pacing (or KESTREL_PACING=display).
    private static bool SmoothPacingWanted() => Environment.GetEnvironmentVariable("KESTREL_PACING") is string pacing
        ? pacing == "display"
        : AppSettings.Shared?.FollowDisplay == true;

    private int _pacingMode = -1;
    private long _lastPace;
    private int _latePasses;
    private double _worstPace;

    /// Stutter: a pass that ended more than one and a half frames after the one before (a refresh with no new
    /// picture). Pauses, menus and rewinding don't count (gaps over a quarter second).
    private void NotePace(double expected)
    {
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_lastPace != 0)
        {
            var seconds = (now - _lastPace) / (double)System.Diagnostics.Stopwatch.Frequency;
            if (seconds < 0.25)
            {
                if (seconds > expected * 1.5) _latePasses++;
                _worstPace = Math.Max(_worstPace, seconds);
            }
        }
        _lastPace = now;
    }

    private long _framesRun;
    /// Frames the core has run since the game started (the frame counter reads it once a second).
    public long FramesRun => Interlocked.Read(ref _framesRun);

    private long _speedRunTicks, _speedFrames, _speedCopyTicks, _speedSince = System.Diagnostics.Stopwatch.GetTimestamp();
    private static readonly double SpeedEvery = Environment.GetEnvironmentVariable("KESTREL_PERF") == "1" ? 5 : 30;

    /// Every half minute (5 s with KESTREL_PERF=1): frames a second, and per frame the time in the core and the part
    /// of it spent copying a GPU picture back, so a slow game can be told apart from a slow PC.
    private (long Begin, long Wait, long Copy) _speedGpu;

    private void LogSpeed()
    {
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var seconds = (now - _speedSince) / (double)System.Diagnostics.Stopwatch.Frequency;
        if (seconds < SpeedEvery || _speedFrames == 0) return;
        var ms = 1000.0 / System.Diagnostics.Stopwatch.Frequency / _speedFrames;
        var copy = Core.PictureCopyTicks - _speedCopyTicks;
        var parts = Core.GpuReadTicks;
        var detail = Core.UsesGpu
            ? $" (start {(parts.Begin - _speedGpu.Begin) * ms:0.00}, wait {(parts.Wait - _speedGpu.Wait) * ms:0.00}, copy out {(parts.Copy - _speedGpu.Copy) * ms:0.00}; {Core.FrameWidth}x{Core.FrameHeight})"
            : "";
        _speedGpu = parts;
        Log.Write($"speed: {_speedFrames / seconds:0.0} fps (target {Core.AvInfo.Timing.Fps:0.##}), core {_speedRunTicks * ms:0.0} ms a frame (picture included), picture copy {copy * ms:0.0} ms{detail}; "
            + $"paced by {(_pacingMode == 1 ? "the display" : _pacingMode == 2 ? "the clock" : "sound")}, late {_latePasses}, longest gap {_worstPace * 1000:0.0} ms");
        _latePasses = 0;
        _worstPace = 0;
        _speedFrames = _speedRunTicks = 0;
        _speedCopyTicks = Core.PictureCopyTicks;
        _speedSince = now;
    }

    private void RecordCheckpoint()
    {
        // Never in a netplay room: no rewinding there, and a state taken on one PC only can move its game on a frame
        // (mupen64plus_next runs to the next picture when it saves), which puts the two games out of step.
        if (!CanRewind || _frame % RewindHistory.Interval != 0 || LargeRewind || Netplay is { Active: true }) return;
        byte[]? state;
        try { state = Core.Serialize(); }
        catch (Exception) { state = null; }
        if (state == null) return;
        var frame = _frame;
        _historyWork = _historyWork.ContinueWith(_ => _history.Append(state, frame), TaskScheduler.Default);
    }

    private int _largeFailures;
    private int _rewoundSteps, _rewoundFlat;
    private long _rewoundFrom;

    /// A checkpoint for the large-state consoles, once due: when the frame has `slack` seconds left for it, or
    /// regardless a whole interval late (or while fast-forwarding, which isn't paced). The interval keeps saving to
    /// about a twentieth of the play time, between a quarter second and a second.
    private void LargeCheckpoint(double slack, bool anyTime, double fps)
    {
        if (_frame < _largeDue || !CanRewind || Netplay is { Active: true }) return;
        // The last one is still being packed: never let them queue up.
        if (!_historyWork.IsCompleted) { _largeDeferred++; return; }
        var tight = _largeCost * 1.25 > slack;
        if (tight && !anyTime)
        {
            if (_frame < _largeDue + _largeInterval) { _largeDeferred++; return; }
            _largeForced++;
        }
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        byte[]? state;
        try { state = Core.Serialize(_large.Rent); }
        catch (Exception) { state = null; }
        var cost = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds;
        if (state == null)
        {
            // Some cores can't save while starting up: try again in a second, and give up after a while.
            _largeDue = _frame + (long)fps;
            if (++_largeFailures == 20)
            {
                _large.Unavailable = true;
                Log.Write("rewind: the core doesn't save states here; no rewinding in this game");
            }
            return;
        }
        _largeFailures = 0;
        _largeCost = _largeTaken++ == 0 ? cost : _largeCost * 0.8 + cost * 0.2;
        // Also far enough apart that the budget holds about 40 seconds (GameCube's changes run to megabytes), but never more
        // than a second apart, so each step back stays short.
        var forMinute = _large.Holds > 0 ? 40 * fps / _large.Holds : 0;
        _largeInterval = Math.Clamp((int)Math.Ceiling(Math.Max(_largeCost * fps * 20, forMinute)), RewindHistory.Interval, (int)fps);
        _largeDue = _frame + _largeInterval;
        var frame = _frame;
        _historyWork = _historyWork.ContinueWith(_ => _large.Append(state, frame), TaskScheduler.Default);
        var now = _clock.Elapsed.TotalSeconds;
        if (_largeTaken == 1)
        {
            _largeLogged = now;
            Log.Write($"rewind: states of {state.Length / 1048576.0:0.0} MB, saved in {cost * 1000:0.0} ms");
        }
        else if (_largeTaken > 3 && _largeCost > 0.15)
        {
            _large.Unavailable = true;
            Log.Write($"rewind: saving a state takes {_largeCost * 1000:0} ms in this game, too long to rewind it");
        }
        else if (now - _largeLogged >= 10 && Environment.GetEnvironmentVariable("KESTREL_PERF") == "1")
        {
            _largeLogged = now;
            Log.Write($"rewind: {_largeTaken} taken, {_largeDeferred} waited, {_largeForced} late; saving {_largeCost * 1000:0.0} ms, "
                + $"a checkpoint every {_largeInterval} frames; {_large.Stats()}");
        }
    }

    /// Empties the rewind history: a loaded state, a restart or a netplay start begins a new timeline.
    private void ClearRewind()
    {
        _historyWork.Wait();
        _history.Clear();
        _large.Clear();
        _largeDue = 0;
    }

    /// One step back while rewind is held: about 15 checkpoints (a quarter second each) a second; for the large-state
    /// consoles, whose checkpoints are further apart, at about twice the game's speed and at least four steps a second.
    private void StepBack()
    {
        var now = _clock.Elapsed.TotalSeconds;
        if (!IsRewinding)
        {
            IsRewinding = true;
            _historyWork.Wait();
            _lastRewindStep = 0;
        }
        var fps = Core.AvInfo.Timing.Fps > 0 ? Core.AvInfo.Timing.Fps : 60;
        var stepEvery = LargeRewind ? Math.Clamp(_largeInterval / fps / 2, 1.0 / 15, 0.25) : 1.0 / 15;
        if (now - _lastRewindStep < stepEvery) { Thread.Sleep(2); return; }
        _lastRewindStep = now;
        if (LargeRewind)
        {
            var point = _large.TakeBack(_frame, long.MaxValue);
            if (point == null) { Thread.Sleep(5); return; }
            if (!Core.Unserialize(point.State)) { Log.Write($"rewind: the core didn't take the checkpoint of frame {point.Frame}"); return; }
            if (_rewoundSteps++ == 0) _rewoundFrom = _frame;
            _frame = point.Frame;
            _largeDue = 0;
        }
        else
        {
            var entry = _history.TakeBefore(_frame);
            if (entry == null) { Thread.Sleep(5); return; } // the oldest moment kept: hold there
            if (!Core.Unserialize(entry.RestoreData())) return;
            _frame = entry.Frame;
        }
        // GameCube and Wii show a flat purple for the first frames after loading (DrawsAnew): those aren't shown.
        if (DrawsAnew)
        {
            Core.SkipVideo = true;
            try { for (var i = 0; i < 3; i++) { Core.Run(); _frame++; } }
            finally { Core.SkipVideo = false; }
        }
        // One silent frame for the picture.
        Core.Run();
        _frame++;
        Core.TakeAudio(Span<short>.Empty); // its sound is dropped
        if (DrawsAnew && Environment.GetEnvironmentVariable("KESTREL_PERF") == "1" && ShowsNothing()) _rewoundFlat++;
        _resamplePosition = 0;
    }

    /// Shuts down on this thread, where the core has always run: after the loop ends, and after a fault too.
    private void Finish()
    {
        Watchdog?.Mark(EmulationWatchdog.Stage.stopped);
        Watchdog?.Dispose();
        DiscordPresence.Stopped();
        WiiMotion.Configure(null, null);
        LibretroCore.Rumble = null;
        _pad.StopRumble();
        while (_jobs.TryDequeue(out var job))
        {
            try { job(); } catch (Exception error) { Log.Write("job: " + error.Message); }
        }
        // Closed while the rewind timeline was open: the save memory must be the present's, not an earlier moment's.
        try { LeaveTimeline(picture: false); } catch (Exception error) { Log.Write("rewind: " + error.Message); }
        try { SaveBattery(); } catch (Exception error) { Log.Write("battery: " + error.Message); }
        // With the core still loaded: RetroAchievements keeps the game's list and lets go of its memory.
        if (_achievements)
        {
            _achievements = false;
            try { Achievements.GameStopped(); } catch (Exception error) { Log.Write("retroachievements: " + error.Message); }
        }
        if (_audioDevice != 0) Sdl.SDL_CloseAudioDevice(_audioDevice);
        _audioDevice = 0;
        try { Core.Dispose(); } catch (Exception error) { Log.Write("core: " + error.Message); }
        // Closed (normally, or after an error that was reported): not a crash at the next start.
        CrashReports.GameClosed();
        CheatFreeze.Ended(Game.Id);
        // Only a session still stuck is kept (its memory, rewind included, goes with it otherwise).
        Interlocked.CompareExchange(ref _last, null, this);
    }

    /// Starts the watchdog and the "a game is running" record, on the session's thread just before its loop.
    private void StartWatching()
    {
        _started = DateTime.Now;
        CrashReports.GameStarted(Game, _coreName, Core.Version, IsOnline);
        var watchdog = new EmulationWatchdog(
            () => $"{Game.DisplayTitle} on {_coreName}, {(DateTime.Now - _started).TotalMinutes:0.#} min in" + (IsOnline ? ", online" : ""),
            action => Avalonia.Threading.Dispatcher.UIThread.Post(action));
        watchdog.Stalled += stall =>
        {
            if (stall == EmulationWatchdog.Stall.noFrames) CrashReports.GameFroze(watchdog.Snapshot);
            CheatFreeze.Stalled(Game.Id);
            Stalled?.Invoke(stall);
        };
        watchdog.Recovered += seconds =>
        {
            CrashReports.GameFroze(null);
            Recovered?.Invoke(seconds);
        };
        Watchdog = watchdog;
        // Testing only (with KESTREL_TEST_SCRIPT): KESTREL_TEST_FREEZE="after,seconds" holds the game's thread, as a
        // frozen core would, `seconds` long from `after` seconds in.
        if (Environment.GetEnvironmentVariable("KESTREL_TEST_SCRIPT") != null
            && Environment.GetEnvironmentVariable("KESTREL_TEST_FREEZE")?.Split(',') is [var after, var length]
            && double.TryParse(after, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var start)
            && double.TryParse(length, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var hold))
            _ = Task.Delay(TimeSpan.FromSeconds(start)).ContinueWith(_ => _jobs.Enqueue(() =>
            {
                Log.Write($"test: the game's thread is held for {hold} s");
                Thread.Sleep(TimeSpan.FromSeconds(hold));
            }));
    }

    /// Linear resampling from the core's rate to the output's 48 kHz, with the game volume.
    private void Resample(ReadOnlySpan<short> input, double sourceRate, List<short> output)
    {
        var frames = input.Length / 2;
        if (frames == 0) return;
        var step = sourceRate / OutputRate;
        var volume = Math.Clamp(Volume(), 0, 1);
        // Positions run from -1 (between the last block's final frame and this block's first) up to, but not
        // including, the last frame: each output interpolates frames i and i + 1. At equal rates (Mesen's 48 kHz) the
        // step is exactly 1, so p lands on frames - 1 itself and would read past the end; it waits for the next block.
        var p = _resamplePosition;
        while (p < frames - 1)
        {
            var i = (int)Math.Floor(p);
            var f = p - i;
            double l0, r0;
            if (i < 0) { l0 = _lastLeft; r0 = _lastRight; } else { l0 = input[i * 2]; r0 = input[i * 2 + 1]; }
            double l1 = input[(i + 1) * 2], r1 = input[(i + 1) * 2 + 1];
            output.Add((short)Math.Clamp((l0 + (l1 - l0) * f) * volume, short.MinValue, short.MaxValue));
            output.Add((short)Math.Clamp((r0 + (r1 - r0) * f) * volume, short.MinValue, short.MaxValue));
            p += step;
        }
        _resamplePosition = p - frames;
        _lastLeft = input[(frames - 1) * 2];
        _lastRight = input[(frames - 1) * 2 + 1];
    }

    private unsafe void QueueAudio(List<short> samples)
    {
        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(samples);
        fixed (short* data = span) Sdl.SDL_QueueAudio(_audioDevice, data, (uint)(span.Length * 2));
    }

    // MARK: Buttons

    private double _startDownAt = -1;
    private long _startPulseUntil = -1;
    private bool _startConsumed;

    /// The buttons the game sees. On a controller, tapping Start is Start; holding it 0.45 s opens the pause menu
    /// (as on iOS), so Start reaches the game when the tap ends. The keyboard's Start (Return) goes straight through.
    private int ButtonsFor(int port)
    {
        var raw = _pad.PadButtons(port);
        if (port == WiiMotion.Player && WiiMotion.Enabled) raw = RecenterCombo(raw);
        if (port == 0 && TriggerRewind && (raw & BothTriggers) == BothTriggers) raw &= ~BothTriggers;
        var pad = Remap(raw);
        if (port != 0) return pad;
        const int start = 1 << ControllerManager.RetroStart;
        var now = _clock.Elapsed.TotalSeconds;
        if ((pad & start) != 0)
        {
            if (_startDownAt < 0) { _startDownAt = now; _startConsumed = false; }
            if (!_startConsumed && now - _startDownAt >= MenuHoldSeconds)
            {
                _startConsumed = true;
                MenuRequested?.Invoke();
            }
            pad &= ~start;
        }
        else if (_startDownAt >= 0)
        {
            if (!_startConsumed) _startPulseUntil = _frame + 6;
            _startDownAt = -1;
        }
        if (_frame < _startPulseUntil) pad |= start;
        return pad | _pad.KeyboardButtons;
    }

    /// Wii motion's Recenter on the controller: the first button held, then the second pressed. The second
    /// doesn't reach the game while the first is held (R3 is the Wii Remote's Home).
    public static string RecenterButtons = "L3 + R3";
    private bool _recenterHeld;
    public event Action? Recentered;

    private int RecenterCombo(int raw)
    {
        var (first, second) = RecenterButtons switch
        {
            "Select + R3" => (ControllerManager.RetroSelect, ControllerManager.RetroR3),
            "Select + L3" => (ControllerManager.RetroSelect, ControllerManager.RetroL3),
            "L3 + R3" => (ControllerManager.RetroL3, ControllerManager.RetroR3),
            _ => (-1, -1),
        };
        if (first < 0 || (raw & (1 << first)) == 0) { _recenterHeld = false; return raw; }
        if ((raw & (1 << second)) != 0)
        {
            if (!_recenterHeld) { WiiMotion.Recenter(); Recentered?.Invoke(); }
            _recenterHeld = true;
            return raw & ~(1 << second);
        }
        _recenterHeld = false;
        return raw;
    }

    /// Motion turned on or off: Dolphin asks again for sensors when the Wii Remote is plugged in again.
    public Task<bool> RefreshMotionAsync() => Invoke(() => { Core.SetPortDevice(0, Game.System == GameSystem.wii ? WiiDevice() : 1); return true; });

    /// Dolphin's device for the Wii Remote on player 1's port: the game's Wii controller, with a MotionPlus or not.
    internal uint WiiDevice()
    {
        var prefs = GamePreferences.For(Game.Id);
        return prefs.WiiControllerFor(Game).Device(prefs.MotionPlusFor());
    }

    /// The Wii controller, MotionPlus or stick swing changed in Game settings: plugged in again, and the swing option
    /// set, without restarting the game.
    public Task<bool> RefreshWiiControllerAsync() => Invoke(() =>
    {
        var prefs = GamePreferences.For(Game.Id);
        Core.ChangeOption(WiiControls.SwingOption, WiiControls.SwingValue(prefs.StickSwingFor()));
        Core.SetPortDevice(0, WiiDevice());
        return true;
    });

    /// The d-pad, sticks and Start keep their jobs; every other button presses what the player's profile says.
    private int Remap(int raw)
    {
        const int kept = 1 << ControllerManager.RetroUp | 1 << ControllerManager.RetroDown | 1 << ControllerManager.RetroLeft
            | 1 << ControllerManager.RetroRight | 1 << ControllerManager.RetroStart;
        var result = raw & kept;
        var rest = raw & ~kept;
        for (var bit = 0; rest != 0; bit++, rest >>= 1)
            if ((rest & 1) != 0) result |= _padTable[bit];
        return result;
    }

    // MARK: Saves

    private string BatteryPath => BatteryFile(Game);
    /// A game's in-game save (battery save; on the PlayStation, its memory card).
    public static string BatteryFile(Game game) => Path.Combine(AppPaths.Saves, game.Id.ToString().ToUpperInvariant() + ".sav");

    private void LoadBattery()
    {
        var ram = Core.SaveRam;
        if (ram.IsEmpty || !File.Exists(BatteryPath)) return;
        var saved = File.ReadAllBytes(BatteryPath);
        saved.AsSpan(0, Math.Min(saved.Length, ram.Length)).CopyTo(ram);
        _lastBattery = ram.ToArray();
    }

    private void SaveBattery()
    {
        if (_playedAsGuest) return;
        var ram = Core.SaveRam;
        if (ram.IsEmpty) return;
        if (_lastBattery != null && ram.SequenceEqual(_lastBattery)) return;
        _lastBattery = ram.ToArray();
        try { AtomicFile.Write(BatteryPath, _lastBattery); }
        catch (IOException error) { Log.Write("battery: " + error.Message); }
        if (_dsLegacySave != null)
        {
            try { AtomicFile.Write(_dsLegacySave, _lastBattery); }
            catch (IOException error) { Log.Write("battery: " + error.Message); }
        }
    }

    /// The save folder a core gets while this PC joins a friend's game: emptied each time, outside Saves (so it is never
    /// backed up or synced as the player's).
    private static string GuestSaveFolder()
    {
        var folder = Path.Combine(AppPaths.Root, "Online guest saves");
        try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("guest saves: " + error.Message); }
        return AppPaths.Ensure(folder);
    }

    /// The usual DS core (melonDS) keeps a game's save in a file of its own (OnlinePlay.DsLegacySave); melonDS DS hands
    /// it to the app as battery memory (BatteryFile). Before a DS game starts, the newer of the two is copied over the
    /// other for the core about to play. Returns the usual core's file when the game plays on melonDS DS, which
    /// SaveBattery then keeps current too.
    private static string? BridgeDsSave(Game game, string coreName, string content)
    {
        var legacy = OnlinePlay.DsLegacySave(content);
        var battery = BatteryFile(game);
        try
        {
            if (coreName == OnlinePlay.DsCore)
            {
                if (File.Exists(legacy) && (!File.Exists(battery) || File.GetLastWriteTimeUtc(legacy) > File.GetLastWriteTimeUtc(battery)))
                    File.Copy(legacy, battery, true);
                return legacy;
            }
            if (coreName == "melonds_libretro" && File.Exists(battery)
                && (!File.Exists(legacy) || File.GetLastWriteTimeUtc(battery) > File.GetLastWriteTimeUtc(legacy)))
                File.Copy(battery, legacy, true);
        }
        catch (IOException error) { Log.Write("DS save: " + error.Message); }
        return null;
    }

    public Task<byte[]?> SaveStateAsync() => Invoke(() => { if (_timelineNow != null) return _timelineNow; Core.CaptureGpuFrame(); return Core.Serialize(); });

    // MARK: Recording

    private volatile GameRecorder? _recorder;

    /// A recording is running (since RecordingStarted).
    public bool Recording => _recorder != null;
    public DateTime? RecordingStarted => _recorder?.Started;

    /// A recording that ended by itself (the drive ran low on space): the video's path (kept) and why. Raised on a
    /// worker thread.
    public event Action<string?, string>? RecordingEnded;

    /// Starts recording the game to an MP4 in the recordings folder (Settings; else Recordings in the data folder):
    /// its path, or an exception with the reason (no picture yet, or the drive is almost full).
    public Task<string> StartRecordingAsync() => Invoke(() =>
    {
        if (_recorder is { } running) return running.Path;
        Core.CaptureGpuFrame();
        int width, height;
        lock (Core.FrameLock) { width = Core.FrameWidth; height = Core.FrameHeight; }
        var chosen = AppSettings.Shared?.RecordingFolder;
        var folder = string.IsNullOrWhiteSpace(chosen) ? AppPaths.Recordings : AppPaths.Ensure(chosen);
        var name = string.Concat(Game.DisplayTitle.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var path = Path.Combine(folder, $"{name} {DateTime.Now:yyyy-MM-dd HH.mm.ss}.mp4");
        var fps = Core.AvInfo.Timing.Fps > 0 ? Core.AvInfo.Timing.Fps : 60;
        _recorder = GameRecorder.Start(path, width, height, Core.AspectRatio, fps);
        return path;
    });

    /// Ends the recording: the video's path once it is written, or null if there was none or it failed.
    public async Task<string?> StopRecordingAsync()
    {
        var recorder = await Invoke(() => { var r = _recorder; _recorder = null; return r; });
        return recorder == null ? null : await recorder.StopAsync();
    }

    /// Brings the core's picture up to date for a screenshot (GPU cores shown straight in the window don't keep it).
    public Task<bool> CaptureAsync() => Invoke(() => { Core.CaptureGpuFrame(); return true; });

    /// Goes back to the newest checkpoint at or before `target` (or the oldest kept). On the session's thread.
    private bool GoBackTo(long target)
    {
        _historyWork.Wait();
        if (LargeRewind)
        {
            var point = _large.TakeBack(_frame, target);
            if (point == null || !Core.Unserialize(point.State)) return false;
            _frame = point.Frame;
            _largeDue = 0;
        }
        else
        {
            RewindHistory.Entry? chosen = null;
            while (_history.TakeBefore(chosen?.Frame ?? _frame) is { } entry)
            {
                chosen = entry;
                if (entry.Frame <= target) break;
            }
            if (chosen == null || !Core.Unserialize(chosen.RestoreData())) return false;
            _frame = chosen.Frame;
        }
        _frame += RunForPicture();
        return true;
    }

    public Task<bool> ApplyCheatsAsync(List<GameCheat> cheats)
    {
        var copy = cheats.ToList();
        // Online: no cheats (the note the player agreed to says so; servers ban for them).
        if (IsOnline) return Task.FromResult(false);
        return Invoke(() => { Core.InstallCheats(Game.System, copy); CheatFreeze.Playing(Game.Id, copy); return true; });
    }

    /// The running game's disc ID (GameCube/Wii) or title ID (3DS), as its core reports them, for finding cheats.
    public Task<GameCheats.Identity> CheatIdentityAsync() => Invoke(() => Core.CheatIdentity());

    /// The running core's options, their categories and current values.
    public Task<(List<LibretroCore.CoreOption> Options, Dictionary<string, string> Categories, Dictionary<string, string> Values)> CoreOptionsAsync() =>
        Invoke(() =>
        {
            var (options, categories) = Core.OptionList();
            var values = options.ToDictionary(o => o.Key, o => Core.OptionValue(o.Key) ?? o.Default);
            return (options, categories, values);
        });

    /// Applies a game's changed settings to the running core.
    public Task<bool> ApplyOptionsAsync(Dictionary<string, string> options) => Invoke(() =>
    {
        foreach (var (key, value) in options) Core.ChangeOption(key, value);
        return true;
    });

    /// Discs: (current from 1, count); count is 0 or 1 for games on one disc.
    public Task<(int current, int count)> DiscsAsync() => Invoke(() => (Core.DiscIndex + 1, Core.DiscCount));

    /// Puts in the next disc (after the last, the first).
    public Task<int> NextDiscAsync() => Invoke(() =>
    {
        var count = Core.DiscCount;
        if (count < 2) return 0;
        var next = (Core.DiscIndex + 1) % count;
        return Core.InsertDisc(next) ? next + 1 : 0;
    });

    /// A loaded state or a restart starts a new timeline: the rewind checkpoints go.
    /// Refused in RetroAchievements hardcore (the player sees why: HardcoreNote).
    public Task<bool> LoadStateAsync(byte[] state) => Invoke(() =>
    {
        if (Achievements.BlocksAssists || Netplay is { Active: true } || IsOnline) return false;
        ClearRewind();
        var loaded = Core.Unserialize(state);
        // The game's memory jumped: RetroAchievements starts its checks again rather than unlock on the jump.
        if (loaded && _achievements) Achievements.Reset();
        return loaded;
    });

    public Task<bool> RestartAsync() => Invoke(() =>
    {
        ClearRewind();
        Core.Reset();
        if (_achievements) Achievements.Reset();
        return true;
    });

    /// Stops the game: the session's thread saves the battery, closes the sound and unloads the core.
    /// The emulation thread has stopped: its last save is written and the core unloaded (Dolphin writes its card then).
    public bool Finished => _runner is not { IsAlive: true };

    public void Dispose()
    {
        _stopping = true;
        _paused = false;
        if (_runner != null && _runner != Thread.CurrentThread) _runner.Join(TimeSpan.FromSeconds(3));
    }
}
