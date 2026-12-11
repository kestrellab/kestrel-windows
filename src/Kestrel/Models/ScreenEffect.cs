namespace Kestrel.Models;

/// The look of the game picture, as on the iPhone: none, an LCD grid, a CRT, or scanlines. Offered for the consoles of
/// the sprite era (handhelds and TV consoles up to the PlayStation and N64); later consoles draw at high resolution.
public enum ScreenEffect { none, lcd, crt, scanlines }

public static class ScreenEffects
{
    public static readonly ScreenEffect[] All = Enum.GetValues<ScreenEffect>();

    public static string Title(this ScreenEffect effect) => effect switch
    {
        ScreenEffect.lcd => "LCD grid",
        ScreenEffect.crt => "CRT",
        ScreenEffect.scanlines => "Scanlines",
        _ => "No effect",
    };

    public static string Summary(this ScreenEffect effect) => effect switch
    {
        ScreenEffect.lcd => "The fine grid between the pixels of a handheld's screen.",
        ScreenEffect.crt => "A tube TV: scanlines, a colour mask and darker corners.",
        ScreenEffect.scanlines => "Flat scanlines, as on a TV of the time.",
        _ => "The game's pixels as they are.",
    };

    public static readonly HashSet<GameSystem> Handhelds = new()
    {
        GameSystem.gb, GameSystem.lynx, GameSystem.gameGear, GameSystem.gbc, GameSystem.ngp, GameSystem.wonderSwan,
        GameSystem.gba, GameSystem.nds, GameSystem.psp, GameSystem.virtualBoy,
    };

    public static readonly HashSet<GameSystem> TvConsoles = new()
    {
        GameSystem.atari2600, GameSystem.nes, GameSystem.sg1000, GameSystem.masterSystem, GameSystem.snes, GameSystem.pcEngine,
        GameSystem.genesis, GameSystem.segaCD, GameSystem.jaguar, GameSystem.n64, GameSystem.saturn, GameSystem.ps1,
        GameSystem.arcade, GameSystem.neoGeo, GameSystem.neoGeoCD, GameSystem.dreamcast,
    };

    public static bool Supports(GameSystem system) => Handhelds.Contains(system) || TvConsoles.Contains(system);

    /// Settings' default for this console's group: None until the player picks one.
    public static ScreenEffect Default(GameSystem system, AppSettings settings) =>
        Handhelds.Contains(system) ? settings.HandheldEffect : TvConsoles.Contains(system) ? settings.TvEffect : ScreenEffect.none;
}
