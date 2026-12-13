using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Controller;

/// The twelve-key keypad on the Jaguar's, Intellivision's, ColecoVision's and Atari 5200's controllers (iOS
/// JaguarKeypad). The cores read it as the keyboard's number row, minus for * and equals for #, whatever the controller
/// does: Virtual Jaguar by itself, the others through cores/patches/*-keypad. On a PC the number row and the number pad
/// press it, and the pause menu has it for a controller.
public static class Keypads
{
    /// Consoles whose controller has the keypad.
    public static bool HasKeypad(this GameSystem system) => system is GameSystem.jaguar or GameSystem.intellivision
        or GameSystem.colecoVision or GameSystem.atari5200;

    /// The keys' names in the keypad's own order, top row first. The Intellivision's bottom row is Clear, 0 and Enter.
    public static string[] Labels(GameSystem system) => system == GameSystem.intellivision
        ? new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "Clear", "0", "Enter" }
        : new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "*", "0", "#" };

    /// The libretro key each keypad key is read as, in the same order.
    private static readonly uint[] Codes = { 49, 50, 51, 52, 53, 54, 55, 56, 57, 45, 48, 61 };

    /// The keys held, as buttons bits 16-27 (the shared keypad patches read joypad ids 16 + key), so they go into an
    /// online room with the other buttons. Alone, the keyboard key is pressed too, for cores without those patches.
    public static int Held { get; private set; }

    /// Consoles whose keypad is read from the buttons as well (the shared patches); the Jaguar's core reads the keyboard.
    public static bool InButtons(this GameSystem system) => system.HasKeypad() && system != GameSystem.jaguar;

    public static void Set(int index, bool down)
    {
        LibretroCore.Computer.SetKey(Codes[index], down);
        Held = down ? Held | 1 << (16 + index) : Held & ~(1 << (16 + index));
    }

    public static void Clear() => Held = 0;

    /// The keypad key a key of the PC's keyboard presses: the number row with - and =, or the number pad with * and /.
    public static int? Index(Key key) => key switch
    {
        Key.D0 or Key.NumPad0 => 10,
        >= Key.D1 and <= Key.D9 => key - Key.D1,
        >= Key.NumPad1 and <= Key.NumPad9 => key - Key.NumPad1,
        Key.OemMinus or Key.Multiply => 9,
        Key.OemPlus or Key.Divide => 11,
        _ => null,
    };
}
