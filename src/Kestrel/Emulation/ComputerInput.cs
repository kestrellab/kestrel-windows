using Avalonia.Input;

namespace Kestrel.Emulation;

/// The keyboard and mouse of a home computer (MSX, Commodore 64, Amiga, DOS...), as the iPhone's ComputerInput. Only
/// systems with a keyboard get keys, so nothing here runs for a console.
///
/// Keys arrive from the player window on the UI thread. The cores read them two ways, so both are served: some poll
/// the libretro keyboard device every frame (blueMSX), others take key events through the callback they register
/// (RETRO_ENVIRONMENT_SET_KEYBOARD_CALLBACK: VICE, PUAE, DOSBox Pure), which is called here on the emulation thread at
/// the start of each frame, never from the UI thread.
public sealed unsafe class ComputerInput
{
    /// RETROK_LAST, rounded up.
    public const int KeyCount = 512;

    private readonly object _lock = new();
    /// Keys held now (UI thread writes, under the lock).
    private readonly bool[] _held = new bool[KeyCount];
    /// Key changes since the last frame, in order.
    private readonly List<(uint Code, bool Down)> _pending = new();
    /// What the core sees this frame: held keys, and keys pressed and released again within the frame (so a quick tap
    /// still reaches a core that only polls).
    private readonly bool[] _frameKeys = new bool[KeyCount];

    /// Mouse movement waiting for the next frame, in mouse units.
    private double _moveX, _moveY;
    private bool _leftHeld, _rightHeld;
    private short _frameMoveX, _frameMoveY;
    private bool _frameLeft, _frameRight;

    // MARK: UI thread

    public void SetKey(uint code, bool down)
    {
        // Key 0 is RETROK_UNKNOWN, which blueMSX polls for the keys it leaves unmapped.
        if (code == 0 || code >= KeyCount) return;
        lock (_lock)
        {
            if (_held[code] == down) return;
            _held[code] = down;
            _pending.Add((code, down));
        }
    }

    /// A key of the PC's keyboard. Returns false for keys a computer has no use for.
    public bool SetKey(Key key, bool down)
    {
        if (RetroKey(key) is not uint code) return false;
        SetKey(code, down);
        return true;
    }

    public void MoveMouse(double x, double y)
    {
        lock (_lock) { _moveX += x; _moveY += y; }
    }

    public void SetMouseButton(bool right, bool down)
    {
        lock (_lock) { if (right) _rightHeld = down; else _leftHeld = down; }
    }

    /// Lets go of every key and button, for leaving the game or opening the menu.
    public void ReleaseAll()
    {
        lock (_lock)
        {
            for (var code = 0u; code < KeyCount; code++)
                if (_held[code]) { _held[code] = false; _pending.Add((code, false)); }
            _leftHeld = _rightHeld = false;
            _moveX = _moveY = 0;
        }
    }

    // MARK: Emulation thread

    /// At the start of each frame, before the core reads input. The callback is the core's keyboard callback, if it
    /// registered one.
    public void Poll(delegate* unmanaged[Cdecl]<byte, uint, uint, ushort, void> keyboardEvent)
    {
        (uint Code, bool Down)[] events;
        lock (_lock)
        {
            events = _pending.Count == 0 ? Array.Empty<(uint, bool)>() : _pending.ToArray();
            _pending.Clear();
            Array.Copy(_held, _frameKeys, KeyCount);
            foreach (var change in events) if (change.Down) _frameKeys[change.Code] = true;
            double x = Math.Truncate(_moveX), y = Math.Truncate(_moveY);
            _frameMoveX = (short)Math.Clamp(x, -32767, 32767);
            _frameMoveY = (short)Math.Clamp(y, -32767, 32767);
            _moveX -= x;
            _moveY -= y;
            _frameLeft = _leftHeld;
            _frameRight = _rightHeld;
        }
        if (keyboardEvent == null) return;
        foreach (var (code, down) in events)
            keyboardEvent(down ? (byte)1 : (byte)0, code, Character(code, ShiftHeld), Modifiers);
    }

    /// The libretro keyboard device: 1 while the key is down this frame.
    public short Key(uint code) => code > 0 && code < KeyCount && _frameKeys[code] ? (short)1 : (short)0;

    /// The libretro mouse device: relative movement this frame, and the buttons.
    public short Mouse(uint id) => id switch
    {
        0 => _frameMoveX,
        1 => _frameMoveY,
        2 => _frameLeft ? (short)1 : (short)0,
        3 => _frameRight ? (short)1 : (short)0,
        _ => 0,
    };

    private bool ShiftHeld => _frameKeys[RetroKeys.LeftShift] || _frameKeys[RetroKeys.RightShift];

    private ushort Modifiers
    {
        get
        {
            ushort mods = 0;
            if (ShiftHeld) mods |= 0x01;
            if (_frameKeys[RetroKeys.LeftControl] || _frameKeys[RetroKeys.RightControl]) mods |= 0x02;
            if (_frameKeys[RetroKeys.LeftAlt] || _frameKeys[RetroKeys.RightAlt]) mods |= 0x04;
            if (_frameKeys[RetroKeys.LeftSuper] || _frameKeys[RetroKeys.RightSuper]) mods |= 0x08;
            return mods;
        }
    }

    /// The character a key types, for cores that read it from the event: printable ASCII keys only.
    private static uint Character(uint code, bool shifted)
    {
        if (code is < 32 or >= 127) return code == RetroKeys.Return ? 13u : 0u;
        return shifted && code is >= 97 and <= 122 ? code - 32 : code;
    }

    // MARK: The PC's keys

    /// A key (by its place on a US layout, as Avalonia names it) as a libretro RETROK code.
    public static uint? RetroKey(Key key) => key switch
    {
        >= Avalonia.Input.Key.A and <= Avalonia.Input.Key.Z => 97u + (uint)(key - Avalonia.Input.Key.A),
        >= Avalonia.Input.Key.D0 and <= Avalonia.Input.Key.D9 => 48u + (uint)(key - Avalonia.Input.Key.D0),
        >= Avalonia.Input.Key.F1 and <= Avalonia.Input.Key.F15 => 282u + (uint)(key - Avalonia.Input.Key.F1),
        >= Avalonia.Input.Key.NumPad0 and <= Avalonia.Input.Key.NumPad9 => 256u + (uint)(key - Avalonia.Input.Key.NumPad0),
        Avalonia.Input.Key.Back => 8,
        Avalonia.Input.Key.Tab => 9,
        Avalonia.Input.Key.Return => RetroKeys.Return,
        Avalonia.Input.Key.Pause => 19,
        Avalonia.Input.Key.Escape => 27,
        Avalonia.Input.Key.Space => 32,
        Avalonia.Input.Key.OemQuotes => 39,
        Avalonia.Input.Key.OemComma => 44,
        Avalonia.Input.Key.OemMinus => 45,
        Avalonia.Input.Key.OemPeriod => 46,
        Avalonia.Input.Key.OemQuestion => 47,
        Avalonia.Input.Key.OemSemicolon => 59,
        Avalonia.Input.Key.OemPlus => 61,
        Avalonia.Input.Key.OemOpenBrackets => 91,
        Avalonia.Input.Key.OemPipe or Avalonia.Input.Key.OemBackslash => 92,
        Avalonia.Input.Key.OemCloseBrackets => 93,
        Avalonia.Input.Key.OemTilde => 96,
        Avalonia.Input.Key.Delete => 127,
        Avalonia.Input.Key.Decimal => 266,
        Avalonia.Input.Key.Divide => 267,
        Avalonia.Input.Key.Multiply => 268,
        Avalonia.Input.Key.Subtract => 269,
        Avalonia.Input.Key.Add => 270,
        Avalonia.Input.Key.Up => 273,
        Avalonia.Input.Key.Down => 274,
        Avalonia.Input.Key.Right => 275,
        Avalonia.Input.Key.Left => 276,
        Avalonia.Input.Key.Insert => 277,
        Avalonia.Input.Key.Home => 278,
        Avalonia.Input.Key.End => 279,
        Avalonia.Input.Key.PageUp => 280,
        Avalonia.Input.Key.PageDown => 281,
        Avalonia.Input.Key.NumLock => 300,
        Avalonia.Input.Key.CapsLock => 301,
        Avalonia.Input.Key.Scroll => 302,
        Avalonia.Input.Key.RightShift => RetroKeys.RightShift,
        Avalonia.Input.Key.LeftShift => RetroKeys.LeftShift,
        Avalonia.Input.Key.RightCtrl => RetroKeys.RightControl,
        Avalonia.Input.Key.LeftCtrl => RetroKeys.LeftControl,
        Avalonia.Input.Key.RightAlt => RetroKeys.RightAlt,
        Avalonia.Input.Key.LeftAlt => RetroKeys.LeftAlt,
        Avalonia.Input.Key.LWin => RetroKeys.LeftSuper,
        Avalonia.Input.Key.RWin => RetroKeys.RightSuper,
        Avalonia.Input.Key.PrintScreen => 316,
        Avalonia.Input.Key.Apps => 319,
        _ => null,
    };
}

/// The libretro key codes (RETROK_*) the frontend itself names.
public static class RetroKeys
{
    public const uint Return = 13, RightShift = 303, LeftShift = 304, RightControl = 305, LeftControl = 306,
        RightAlt = 307, LeftAlt = 308, LeftSuper = 311, RightSuper = 312;
}
