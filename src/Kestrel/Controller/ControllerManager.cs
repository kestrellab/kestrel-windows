using System.Diagnostics;
using System.Threading;

namespace Kestrel.Controller;

/// What a button means in the menus (iOS PadCommand).
public enum PadCommand { up, down, left, right, confirm, back, favorite, secondary, previousTab, nextTab, menu }

/// Controllers (through SDL: XInput, DualShock and DualSense, Switch Pro and others) and the keyboard, turned into
/// menu commands for whichever screen is in front, and into button states for the game.
/// Ported from the iOS ControllerManager: the same handler stack, button meanings and repeat timings.
public sealed class ControllerManager
{
    public const int MaxPlayers = 4;
    /// A held direction fires once, then repeats after 0.38 s every 0.11 s so long lists scroll.
    private const double RepeatDelay = 0.38, RepeatInterval = 0.11;

    private readonly List<(string id, bool capturesMenu, Action<PadCommand> run)> _handlers = new();
    private readonly List<IntPtr> _pads = new();
    /// Rumble a game asked for (libretro: strong and weak motor, 0-65535) per port, sent by the polling thread.
    private readonly int[] _rumbleStrong = new int[MaxPlayers], _rumbleWeak = new int[MaxPlayers];
    private readonly int[] _rumbleSent = new int[MaxPlayers];

    public void SetRumble(int port, bool strong, ushort strength)
    {
        if (port is < 0 or >= MaxPlayers) return;
        if (strong) Volatile.Write(ref _rumbleStrong[port], strength); else Volatile.Write(ref _rumbleWeak[port], strength);
    }

    public void StopRumble()
    {
        for (var port = 0; port < MaxPlayers; port++) { Volatile.Write(ref _rumbleStrong[port], 0); Volatile.Write(ref _rumbleWeak[port], 0); }
    }
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private readonly int[] _gameButtons = new int[MaxPlayers];
    private readonly short[,] _gameAxes = new short[MaxPlayers, 4];
    private volatile int _keyboardButtons;
    private bool _sdlReady;

    /// Retro joypad button ids (libretro RETRO_DEVICE_ID_JOYPAD_*).
    public const int RetroB = 0, RetroY = 1, RetroSelect = 2, RetroStart = 3, RetroUp = 4, RetroDown = 5, RetroLeft = 6, RetroRight = 7,
        RetroA = 8, RetroX = 9, RetroL = 10, RetroR = 11, RetroL2 = 12, RetroR2 = 13, RetroL3 = 14, RetroR3 = 15;

    public bool IsConnected { get; private set; }
    public string Name { get; private set; } = "";
    public bool AudioAvailable => _sdlReady;

    /// Every command, before the screen in front gets it (menu sounds).
    public Action<PadCommand>? OnCommand;
    /// Menu when the screen in front doesn't capture it: the quick menu.
    public Action? OnMenu;
    /// While a game plays, the Guide button asks for the pause menu.
    public Action? OnGuide;
    public event Action? ConnectionChanged;
    /// True while a game has the controllers: no menu commands, only button states.
    public volatile bool GameHasInput;

    public ControllerManager()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Kestrel controllers" };
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(5));
    }

    // MARK: Handler stack

    public void Push(string id, Action<PadCommand> run, bool capturesMenu = false)
    {
        _handlers.RemoveAll(h => h.id == id);
        _handlers.Add((id, capturesMenu, run));
    }

    public void Pop(string id) => _handlers.RemoveAll(h => h.id == id);

    public string? TopHandler => _handlers.Count > 0 ? _handlers[^1].id : null;

    /// Entry point for controller buttons and for keyboard keys mapped to the same commands. UI thread.
    public void Send(PadCommand command)
    {
        OnCommand?.Invoke(command);
        if (command == PadCommand.menu && (_handlers.Count == 0 || !_handlers[^1].capturesMenu))
            OnMenu?.Invoke();
        else if (_handlers.Count > 0)
            _handlers[^1].run(command);
    }

    // MARK: Game input

    /// The retro joypad buttons player `port` holds on a controller (bit per RetroB..RetroR3).
    public int PadButtons(int port) => port is >= 0 and < MaxPlayers ? Volatile.Read(ref _gameButtons[port]) : 0;

    /// Player 1's keyboard buttons.
    public int KeyboardButtons => _keyboardButtons;

    /// Analog stick value: index 0 left, 1 right; axis 0 x, 1 y.
    public short Axis(int port, int index, int axis)
    {
        if (port < 0 || port >= MaxPlayers) return 0;
        lock (_gameAxes) return _gameAxes[port, index * 2 + axis];
    }

    public void SetKeyboardButton(int retroId, bool pressed)
    {
        int current, next;
        do
        {
            current = _keyboardButtons;
            next = pressed ? current | (1 << retroId) : current & ~(1 << retroId);
        } while (Interlocked.CompareExchange(ref _keyboardButtons, next, current) != current);
    }

    public void ClearKeyboard() => _keyboardButtons = 0;

    // MARK: Keyboard (UI thread)

    private readonly HashSet<Key> _keysDown = new();
    private DispatcherTimer? _keyRepeat;
    private PadCommand? _keyHeld;

    /// A keyboard drives the same commands as a controller: arrows, Return or Space, Escape, M, F and the brackets.
    /// Returns true when the key was a menu key.
    public bool KeyDown(Key key)
    {
        if (!_keysDown.Add(key)) return IsMenuKey(key); // The system's own key repeat is replaced by ours.
        PadCommand? command = key switch
        {
            Key.Up => PadCommand.up,
            Key.Down => PadCommand.down,
            Key.Left => PadCommand.left,
            Key.Right => PadCommand.right,
            Key.Enter or Key.Space => PadCommand.confirm,
            Key.Escape or Key.Back => PadCommand.back,
            Key.M => PadCommand.menu,
            Key.F => PadCommand.favorite,
            Key.OemOpenBrackets => PadCommand.previousTab,
            Key.OemCloseBrackets => PadCommand.nextTab,
            _ => null,
        };
        if (command is not PadCommand pressed) return false;
        Send(pressed);
        if (pressed is PadCommand.up or PadCommand.down or PadCommand.left or PadCommand.right)
        {
            _keyHeld = pressed;
            _keyRepeat?.Stop();
            _keyRepeat = new DispatcherTimer { Interval = TimeSpan.FromSeconds(RepeatDelay) };
            _keyRepeat.Tick += (_, _) =>
            {
                if (_keyRepeat == null) return;
                _keyRepeat.Interval = TimeSpan.FromSeconds(RepeatInterval);
                if (_keyHeld is PadCommand held) Send(held);
            };
            _keyRepeat.Start();
        }
        return true;
    }

    public void KeyUp(Key key)
    {
        _keysDown.Remove(key);
        if (_keyHeld != null && key is Key.Up or Key.Down or Key.Left or Key.Right)
        {
            _keyHeld = null;
            _keyRepeat?.Stop();
            _keyRepeat = null;
        }
    }

    public void ResetKeys()
    {
        _keysDown.Clear();
        _keyHeld = null;
        _keyRepeat?.Stop();
        _keyRepeat = null;
    }

    private static bool IsMenuKey(Key key) => key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Enter or Key.Space or Key.Escape
        or Key.Back or Key.M or Key.F or Key.OemOpenBrackets or Key.OemCloseBrackets;

    // MARK: SDL thread

    private unsafe void Run()
    {
        try
        {
            // Controllers keep working while another window (the game's) has focus, and Nintendo pads report their
            // buttons by position, so the bottom face button is always "A" in the menus, as on iOS.
            Sdl.SDL_SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
            Sdl.SDL_SetHint("SDL_GAMECONTROLLER_USE_BUTTON_LABELS", "0");
            Sdl.SDL_SetHint("SDL_JOYSTICK_THREAD", "1");
            if (Sdl.SDL_Init(Sdl.InitJoystick | Sdl.InitGameController | Sdl.InitAudio) != 0)
            {
                Models.Log.Write("SDL: " + Sdl.Error());
                _ready.Set();
                return;
            }
            _sdlReady = true;
        }
        catch (Exception error)
        {
            Models.Log.Write("SDL unavailable: " + error.Message);
            _ready.Set();
            return;
        }
        _ready.Set();

        var clock = Stopwatch.StartNew();
        PadCommand? held = null;
        double nextRepeat = 0;
        var previous = new bool[16];
        Sdl.Event e;
        while (true)
        {
            var changed = false;
            while (Sdl.SDL_PollEvent(&e) != 0)
            {
                if (e.type is Sdl.EventControllerDeviceAdded or Sdl.EventControllerDeviceRemoved) changed = true;
            }
            if (changed) RefreshPads();

            for (var port = 0; port < MaxPlayers; port++)
            {
                var pad = port < _pads.Count ? _pads[port] : IntPtr.Zero;
                Volatile.Write(ref _gameButtons[port], pad == IntPtr.Zero ? 0 : ReadButtons(pad, port));
                // Rumble: sent when it changes, and renewed while it lasts (SDL stops it after the duration given).
                var strong = Volatile.Read(ref _rumbleStrong[port]);
                var weak = Volatile.Read(ref _rumbleWeak[port]);
                var wanted = strong << 16 | weak;
                if (pad != IntPtr.Zero && (wanted != _rumbleSent[port] || wanted != 0))
                {
                    Sdl.SDL_GameControllerRumble(pad, (ushort)strong, (ushort)weak, wanted == 0 ? 0u : 250u);
                    _rumbleSent[port] = wanted;
                }
            }

            // Menu commands come from the first controller only.
            var first = _pads.Count > 0 ? _pads[0] : IntPtr.Zero;
            if (first != IntPtr.Zero)
            {
                bool Down(Sdl.Button b) => Sdl.SDL_GameControllerGetButton(first, b) != 0;
                var now = Down(Sdl.Button.A); var bDown = Down(Sdl.Button.B); var x = Down(Sdl.Button.X); var y = Down(Sdl.Button.Y);
                var l = Down(Sdl.Button.LeftShoulder); var r = Down(Sdl.Button.RightShoulder); var start = Down(Sdl.Button.Start);
                var guide = Down(Sdl.Button.Guide);
                var buttons = new[] { now, bDown, x, y, l, r, start, guide };
                var commands = new PadCommand?[] { PadCommand.confirm, PadCommand.back, PadCommand.secondary, PadCommand.favorite,
                    PadCommand.previousTab, PadCommand.nextTab, PadCommand.menu, null };
                for (var i = 0; i < buttons.Length; i++)
                {
                    if (buttons[i] && !previous[i])
                    {
                        if (i == 7) { if (GameHasInput) Post(() => OnGuide?.Invoke()); else Post(() => Send(PadCommand.menu)); }
                        else if (!GameHasInput && commands[i] is PadCommand command) Post(() => Send(command));
                    }
                    previous[i] = buttons[i];
                }

                // Direction: the d-pad, or the left stick past 0.6.
                PadCommand? direction = null;
                if (Down(Sdl.Button.DpadUp)) direction = PadCommand.up;
                else if (Down(Sdl.Button.DpadDown)) direction = PadCommand.down;
                else if (Down(Sdl.Button.DpadLeft)) direction = PadCommand.left;
                else if (Down(Sdl.Button.DpadRight)) direction = PadCommand.right;
                else
                {
                    var sx = Sdl.SDL_GameControllerGetAxis(first, Sdl.Axis.LeftX) / 32767.0;
                    var sy = -Sdl.SDL_GameControllerGetAxis(first, Sdl.Axis.LeftY) / 32767.0;
                    if (Math.Max(Math.Abs(sx), Math.Abs(sy)) >= 0.6)
                        direction = Math.Abs(sx) > Math.Abs(sy) ? (sx > 0 ? PadCommand.right : PadCommand.left) : (sy > 0 ? PadCommand.up : PadCommand.down);
                }
                if (GameHasInput) direction = null;
                var t = clock.Elapsed.TotalSeconds;
                if (direction != held)
                {
                    held = direction;
                    if (direction is PadCommand d) { Post(() => Send(d)); nextRepeat = t + RepeatDelay; }
                }
                else if (held is PadCommand h && t >= nextRepeat)
                {
                    Post(() => Send(h));
                    nextRepeat = t + RepeatInterval;
                }
            }
            else
            {
                held = null;
                Array.Clear(previous);
            }
            Thread.Sleep(4);
        }
    }

    private static void Post(Action action) => Dispatcher.UIThread.Post(action);

    private int ReadButtons(IntPtr pad, int port)
    {
        bool Down(Sdl.Button b) => Sdl.SDL_GameControllerGetButton(pad, b) != 0;
        var lx = Sdl.SDL_GameControllerGetAxis(pad, Sdl.Axis.LeftX);
        var ly = Sdl.SDL_GameControllerGetAxis(pad, Sdl.Axis.LeftY);
        var rx = Sdl.SDL_GameControllerGetAxis(pad, Sdl.Axis.RightX);
        var ry = Sdl.SDL_GameControllerGetAxis(pad, Sdl.Axis.RightY);
        lock (_gameAxes)
        {
            _gameAxes[port, 0] = lx; _gameAxes[port, 1] = ly; _gameAxes[port, 2] = rx; _gameAxes[port, 3] = ry;
        }
        const short threshold = 16384;
        var buttons = 0;
        void Set(int id, bool on) { if (on) buttons |= 1 << id; }
        // Positional, like the iOS app: the bottom face button is the console's bottom button (B on Nintendo pads).
        Set(RetroB, Down(Sdl.Button.A));
        Set(RetroA, Down(Sdl.Button.B));
        Set(RetroY, Down(Sdl.Button.X));
        Set(RetroX, Down(Sdl.Button.Y));
        Set(RetroSelect, Down(Sdl.Button.Back));
        Set(RetroStart, Down(Sdl.Button.Start));
        Set(RetroUp, Down(Sdl.Button.DpadUp) || ly < -threshold);
        Set(RetroDown, Down(Sdl.Button.DpadDown) || ly > threshold);
        Set(RetroLeft, Down(Sdl.Button.DpadLeft) || lx < -threshold);
        Set(RetroRight, Down(Sdl.Button.DpadRight) || lx > threshold);
        Set(RetroL, Down(Sdl.Button.LeftShoulder));
        Set(RetroR, Down(Sdl.Button.RightShoulder));
        Set(RetroL2, Sdl.SDL_GameControllerGetAxis(pad, Sdl.Axis.TriggerLeft) > threshold);
        Set(RetroR2, Sdl.SDL_GameControllerGetAxis(pad, Sdl.Axis.TriggerRight) > threshold);
        Set(RetroL3, Down(Sdl.Button.LeftStick));
        Set(RetroR3, Down(Sdl.Button.RightStick));
        return buttons;
    }

    /// Keeps open controllers in the order they connected; the first one drives the menus and is player 1.
    private void RefreshPads()
    {
        _pads.RemoveAll(pad =>
        {
            if (Sdl.SDL_GameControllerGetAttached(pad) != 0) return false;
            Sdl.SDL_GameControllerClose(pad);
            return true;
        });
        var open = new HashSet<int>(_pads.Select(pad => Sdl.SDL_JoystickInstanceID(Sdl.SDL_GameControllerGetJoystick(pad))));
        for (var index = 0; index < Sdl.SDL_NumJoysticks(); index++)
        {
            if (Sdl.SDL_IsGameController(index) == 0 || open.Contains(Sdl.SDL_JoystickGetDeviceInstanceID(index))) continue;
            var pad = Sdl.SDL_GameControllerOpen(index);
            if (pad != IntPtr.Zero) _pads.Add(pad);
        }
        var name = _pads.Count > 0 ? Sdl.String(Sdl.SDL_GameControllerName(_pads[0])) ?? "Controller" : "";
        var connected = _pads.Count > 0;
        Post(() =>
        {
            IsConnected = connected;
            Name = name;
            ConnectionChanged?.Invoke();
        });
    }
}
