namespace Kestrel.Models;

/// The look of the game picture, as on the iPhone: none, an LCD grid, a CRT, or scanlines. Offered for the consoles of
/// the sprite era (handhelds and TV consoles up to the PlayStation and N64); later consoles draw at high resolution.
/// Texel 1.0.6 added Pocket Green, Soft Panel and Arcade Tube (Texel Pro there; free here). Titles follow the iPhone;
/// the enum names stay as they were so saved settings still load.
public enum ScreenEffect { none, lcd, crt, scanlines, gameBoyGreen, softLCD, arcadeCRT }

public static class ScreenEffects
{
    public static readonly ScreenEffect[] All = Enum.GetValues<ScreenEffect>();

    public static string Title(this ScreenEffect effect) => effect switch
    {
        ScreenEffect.lcd => "LCD grid",
        ScreenEffect.crt => "CRT",
        ScreenEffect.scanlines => "Scanlines",
        ScreenEffect.gameBoyGreen => "Pocket Green",
        ScreenEffect.softLCD => "Soft Panel",
        ScreenEffect.arcadeCRT => "Arcade Tube",
        _ => "No effect",
    };

    public static string Summary(this ScreenEffect effect) => effect switch
    {
        ScreenEffect.lcd => "The fine grid between the pixels of a handheld's screen.",
        ScreenEffect.crt => "A tube TV: scanlines, a colour mask and darker corners.",
        ScreenEffect.scanlines => "Flat scanlines, as on a TV of the time.",
        ScreenEffect.gameBoyGreen => "The original Game Boy's four shades of green, with its dot grid.",
        ScreenEffect.softLCD => "An early handheld screen: moving things leave a faint trail, under a light grid.",
        ScreenEffect.arcadeCRT => "An arcade monitor: deeper curve, rounded corners, strong scanlines and a stripe mask.",
        _ => "The game's pixels as they are.",
    };

    /// The iPhone's ScreenEffect.handhelds, with the Virtual Boy.
    public static readonly HashSet<GameSystem> Handhelds = new()
    {
        GameSystem.gb, GameSystem.lynx, GameSystem.gameGear, GameSystem.gbc, GameSystem.ngp, GameSystem.wonderSwan,
        GameSystem.gba, GameSystem.nds, GameSystem.psp, GameSystem.virtualBoy,
        GameSystem.pokemonMini, GameSystem.gameAndWatch, GameSystem.supervision, GameSystem.megaDuck, GameSystem.arduboy, GameSystem.vmu,
    };

    public static readonly HashSet<GameSystem> TvConsoles = new()
    {
        GameSystem.atari2600, GameSystem.nes, GameSystem.sg1000, GameSystem.masterSystem, GameSystem.snes, GameSystem.pcEngine,
        GameSystem.genesis, GameSystem.segaCD, GameSystem.jaguar, GameSystem.n64, GameSystem.saturn, GameSystem.ps1,
        GameSystem.arcade, GameSystem.neoGeo, GameSystem.neoGeoCD, GameSystem.dreamcast,
        // The later batches, as the iPhone's ScreenEffect.tvConsoles lists them: the consoles of the sprite era, the
        // home computers (shown on a TV or a monitor of the time), the arcade boards and the Uzebox.
        GameSystem.intellivision, GameSystem.colecoVision, GameSystem.atari5200, GameSystem.atari7800, GameSystem.pcfx,
        GameSystem.msx, GameSystem.c64, GameSystem.amiga, GameSystem.dos,
        GameSystem.pet, GameSystem.appleII, GameSystem.atari8bit, GameSystem.vic20, GameSystem.zx81, GameSystem.zxSpectrum, GameSystem.x1,
        GameSystem.pc98, GameSystem.amstradCPC, GameSystem.plus4, GameSystem.mac, GameSystem.c128, GameSystem.atariST,
        GameSystem.channelF, GameSystem.odyssey2, GameSystem.superCassetteVision, GameSystem.superGrafx, GameSystem.cd32, GameSystem.naomi,
        GameSystem.atomiswave, GameSystem.uzebox,
        GameSystem.cdi, GameSystem.creatiVision, GameSystem.myVision, GameSystem.hyperScan, GameSystem.playdia,
        GameSystem.fmTowns, GameSystem.bbcMicro, GameSystem.commanderX16, GameSystem.pcXT, GameSystem.p2000t, GameSystem.bk, GameSystem.enterprise,
        GameSystem.cassetteVision,
    };

    public static bool Supports(GameSystem system) => Handhelds.Contains(system) || TvConsoles.Contains(system);

    public static readonly HashSet<GameSystem> GameBoyFamily = new() { GameSystem.gb, GameSystem.gbc, GameSystem.gba };

    /// Texel's suits: Game Boy green for the Game Boy family, Soft LCD for handhelds, Arcade CRT for TV consoles; the
    /// others for every console that has effects.
    public static bool Suits(this ScreenEffect effect, GameSystem system) => Supports(system) && effect switch
    {
        ScreenEffect.gameBoyGreen => GameBoyFamily.Contains(system),
        ScreenEffect.softLCD => Handhelds.Contains(system),
        ScreenEffect.arcadeCRT => TvConsoles.Contains(system),
        _ => true,
    };

    /// The choices for one console, in order.
    public static ScreenEffect[] ChoicesFor(GameSystem system) => All.Where(e => e.Suits(system)).ToArray();

    /// The choices Settings offers for a group of consoles: any that suits one of them.
    public static ScreenEffect[] ChoicesFor(HashSet<GameSystem> group) => All.Where(e => group.Any(system => e.Suits(system))).ToArray();

    /// Settings' default for this console's group: None until the player picks one.
    /// None too for a console the chosen effect doesn't suit (Game Boy green for a DS game).
    public static ScreenEffect Default(GameSystem system, AppSettings settings)
    {
        var effect = Handhelds.Contains(system) ? settings.HandheldEffect : TvConsoles.Contains(system) ? settings.TvEffect : ScreenEffect.none;
        return effect.Suits(system) ? effect : ScreenEffect.none;
    }
}
