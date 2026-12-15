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

    private readonly List<(string id, bool capturesMenu, Action<PadCommand> run, bool modal)> _handlers = new();
    private readonly List<IntPtr> _pads = new();
    /// What kind each open pad is (same order as _pads), so its buttons are read by their labels.
    private readonly List<PadKind> _kinds = new();
    /// The console being played, or null in the menus: a Wii Remote is held upright for the Wii and sideways for the rest.
    private volatile int _activeSystem = -1;
    public Models.GameSystem? ActiveSystem
    {
        get => _activeSystem < 0 ? null : (Models.GameSystem)_activeSystem;
        set => _activeSystem = value is Models.GameSystem system ? (int)system : -1;
    }
    /// Rumble a game asked for (libretro: strong and weak motor, 0-65535) per port, sent by the polling thread.
    private readonly int[] _rumbleStrong = new int[MaxPlayers], _rumbleWeak = new int[MaxPlayers];
    private readonly int[] _rumbleSent = new int[MaxPlayers];

    /// Settings › Controller rumble: 0 is off, else the strength (0.1 to 1) every motor is scaled by.
    public static double RumbleScale = 1;
    /// The game being played has rumble off in its Game settings (GamePreferences.RumbleOff); set when a game starts.
    public static volatile bool GameRumbleOff;

    public void SetRumble(int port, bool strong, ushort strength)
    {
        if (port is < 0 or >= MaxPlayers) return;
        strength = GameRumbleOff ? (ushort)0 : (ushort)Math.Clamp(strength * RumbleScale, 0, 65535);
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
    /// How far each player's left and right triggers are pressed, 0 to 32767 (SDL's trigger axes).
    private readonly short[,] _gameTriggers = new short[MaxPlayers, 2];
    private volatile int _keyboardButtons;
    private bool _sdlReady;

    /// Retro joypad button ids (libretro RETRO_DEVICE_ID_JOYPAD_*).
    public const int RetroB = 0, RetroY = 1, RetroSelect = 2, RetroStart = 3, RetroUp = 4, RetroDown = 5, RetroLeft = 6, RetroRight = 7,
        RetroA = 8, RetroX = 9, RetroL = 10, RetroR = 11, RetroL2 = 12, RetroR2 = 13, RetroL3 = 14, RetroR3 = 15;

    public bool IsConnected { get; private set; }
    /// How many controllers are open (players with a pad), for emulators that seat one player per controller.
    public int PadCount => Volatile.Read(ref _padCount);
    private int _padCount;
    public string Name { get; private set; } = "";
    /// Player 1's controller kind (the Controls page names buttons by it).
    public PadKind Kind { get; private set; } = PadKind.generic;
    public bool AudioAvailable => _sdlReady;

    /// Press to assign (iOS onCaptureSource): while set, player 1's next remappable button press goes here (UI thread)
    /// instead of becoming a menu command.
    public volatile Action<PadSource>? CaptureSource;
    private int _capturePrevious;

    /// Every command, before the screen in front gets it (menu sounds).
    public Action<PadCommand>? OnCommand;
    /// Menu when the screen in front doesn't capture it: the quick menu.
    public Action? OnMenu;
    /// While a game plays, the Guide button asks for the pause menu.
    public Action? OnGuide;
    public event Action? ConnectionChanged;

    /// One connected controller and the player it plays as (iOS ControllerManager.Seat). Power is SDL's level:
    /// -1 unknown, 0 empty, 1 low, 2 medium, 3 full, 4 wired (charging or no battery), 5 max.
    public sealed record Seat(int Player, string Name, PadKind Kind, int Power);

    /// The connected controllers in player order (UI thread). Charge is read every 30 seconds.
    public IReadOnlyList<Seat> Seats { get; private set; } = Array.Empty<Seat>();

    /// Seat changes the UI asks for, carried out on the controller thread (which owns the pads).
    private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _padOps = new();

    /// Makes Player `player`'s controller Player 1: it trades seats with the current Player 1, and drives the menus.
    public void MakePlayerOne(int player) => _padOps.Enqueue(() =>
    {
        var from = player - 1;
        if (from <= 0 || from >= _pads.Count) return;
        (_pads[0], _pads[from]) = (_pads[from], _pads[0]);
        (_kinds[0], _kinds[from]) = (_kinds[from], _kinds[0]);
    });

    /// Hands Player 1 to the next controller (the pause menu's Player 1 row): everyone moves up one player and Player 1
    /// goes last, so pressing it again keeps going round all of them.
    public void PassPlayerOne() => _padOps.Enqueue(() =>
    {
        if (_pads.Count < 2) return;
        var pad = _pads[0]; var kind = _kinds[0];
        _pads.RemoveAt(0); _kinds.RemoveAt(0);
        _pads.Add(pad); _kinds.Add(kind);
    });
    /// Runs `op` on the controller thread, which owns SDL (a phone's virtual pad is attached and detached there).
    public void RunOnPadThread(Action op) => _padOps.Enqueue(op);

    /// True while a game has the controllers: no menu commands, only button states.
    public volatile bool GameHasInput;

    /// True while the last thing pressed was on a controller, not the mouse or a keyboard: choosing a text box then opens
    /// the on-screen keyboard, and choosing files the controller's own list.
    public static volatile bool UsingPad;
    /// The app's one manager, for dialogs that aren't given it.
    public static ControllerManager? Current { get; private set; }

    public ControllerManager()
    {
        Current = this;
        _thread = new Thread(Run) { IsBackground = true, Name = "Kestrel controllers" };
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(5));
    }

    // MARK: Handler stack

    /// `modal`: a dialog or the on-screen keyboard, which stays in front of any page pushed while it is open.
    public void Push(string id, Action<PadCommand> run, bool capturesMenu = false, bool modal = false)
    {
        _handlers.RemoveAll(h => h.id == id);
        var firstModal = modal ? -1 : _handlers.FindIndex(h => h.modal);
        _handlers.Insert(firstModal < 0 ? _handlers.Count : firstModal, (id, capturesMenu, run, modal));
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
    /// How far a player's trigger is pressed (side 0 left, 1 right), 0 to 32767.
    public short Trigger(int port, int side)
    {
        if (port < 0 || port >= MaxPlayers || side is < 0 or > 1) return 0;
        lock (_gameAxes) return _gameTriggers[port, side];
    }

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
        UsingPad = false;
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
            // Wii Remotes (alone, with a Nunchuk or a Classic Controller) and Wii U Pro controllers paired over
            // Bluetooth. Off in SDL by default because it doesn't suit Mayflash's DolphinBar, which shows up as its own pad.
            Sdl.SDL_SetHint("SDL_JOYSTICK_HIDAPI_WII", "1");
            Sdl.SDL_SetHint("SDL_JOYSTICK_HIDAPI_WII_PLAYER_LED", "1");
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
        var known = IntPtr.Zero;
        var settling = false;
        Sdl.Event e;
        while (true)
        {
            var changed = false;
            while (Sdl.SDL_PollEvent(&e) != 0)
            {
                if (e.type is Sdl.EventControllerDeviceAdded or Sdl.EventControllerDeviceRemoved) changed = true;
            }
            // Seats the player rearranged, then a fresh picture of them (and of their charge every 30 seconds).
            var rearranged = false;
            while (_padOps.TryDequeue(out var op)) { op(); rearranged = true; }
            if (rearranged)
            {
                // Rumble starts over for the new seats: a motor left running belongs to the old player.
                for (var port = 0; port < MaxPlayers; port++) _rumbleSent[port] = -1;
            }
            if (changed || rearranged) RefreshPads();
            else if (_powerClock.Elapsed.TotalSeconds >= _nextPowerCheck) PublishSeats();

            for (var port = 0; port < MaxPlayers; port++)
            {
                var pad = port < _pads.Count ? _pads[port] : IntPtr.Zero;
                Volatile.Write(ref _gameButtons[port], pad == IntPtr.Zero ? 0 : ReadButtons(pad, port, _kinds[port]));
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
                // A controller that has just connected (or become player 1) says nothing to the menus until what it seems to
                // hold is let go once: its first reading can be a direction nobody pressed.
                if (first != known)
                {
                    known = first;
                    settling = true;
                    Array.Fill(previous, true);
                }
                bool Down(Sdl.Button b) => Sdl.SDL_GameControllerGetButton(first, b) != 0;
                // The pad read by its labels: confirm is A on Nintendo pads (and the GameCube's big A), the bottom
                // button on the others; back is the button beside it.
                var kind = _kinds[0];
                var bits = Volatile.Read(ref _gameButtons[0]);
                bool Bit(int id) => (bits & (1 << id)) != 0;
                var confirmsWithA = kind.ConfirmsWithA();
                var now = confirmsWithA ? Bit(RetroA) : Bit(RetroB);
                var bDown = confirmsWithA ? Bit(RetroB) : Bit(RetroA);
                var x = Bit(RetroY); var y = Bit(RetroX);
                // A GameCube pad has no bumpers: its L and R change tabs.
                var gameCube = kind == PadKind.gameCube;
                var l = Bit(RetroL) || (gameCube && Bit(RetroL2)); var r = Bit(RetroR) || (gameCube && Bit(RetroR2));
                var start = Bit(RetroStart);
                var guide = Down(Sdl.Button.Guide);
                var capture = CaptureSource;
                if (capture != null)
                {
                    foreach (var source in ControlMappings.Sources)
                    {
                        var bit = 1 << source.RawBit();
                        if ((bits & bit) == 0 || (_capturePrevious & bit) != 0) continue;
                        var pressed = source;
                        UsingPad = true;
                        Post(() => CaptureSource?.Invoke(pressed));
                        break;
                    }
                }
                _capturePrevious = bits;
                var buttons = new[] { now, bDown, x, y, l, r, start, guide };
                var commands = new PadCommand?[] { PadCommand.confirm, PadCommand.back, PadCommand.secondary, PadCommand.favorite,
                    PadCommand.previousTab, PadCommand.nextTab, PadCommand.menu, null };
                for (var i = 0; i < buttons.Length; i++)
                {
                    if (buttons[i] && !previous[i])
                    {
                        UsingPad = true;
                        if (i == 7) { if (GameHasInput) Post(() => OnGuide?.Invoke()); else Post(() => Send(PadCommand.menu)); }
                        else if (!GameHasInput && capture == null && commands[i] is PadCommand command) Post(() => Send(command));
                    }
                    previous[i] = buttons[i];
                }

                // Direction: the d-pad or the left stick, as read for the pad (a sideways Wii Remote's d-pad turned).
                PadCommand? direction = null;
                if (Bit(RetroUp)) direction = PadCommand.up;
                else if (Bit(RetroDown)) direction = PadCommand.down;
                else if (Bit(RetroLeft)) direction = PadCommand.left;
                else if (Bit(RetroRight)) direction = PadCommand.right;
                if (direction == null) settling = false;
                if (GameHasInput || settling || capture != null) direction = null;
                var t = clock.Elapsed.TotalSeconds;
                if (direction != held)
                {
                    held = direction;
                    if (direction is PadCommand d) { UsingPad = true; Post(() => Send(d)); nextRepeat = t + RepeatDelay; }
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
                known = IntPtr.Zero;
                Array.Clear(previous);
            }
            PollMotion();
            Thread.Sleep(4);
        }
    }

    // MARK: Wii motion from player 1's gyro

    private IntPtr _motionPad;
    private bool _motionReady;
    private ulong _gyroStamp;
    private long _gyroTicks;

    /// Turns the motion player's sensors on only while a Wii game asks for controller gyro, and feeds them to WiiMotion.
    private unsafe void PollMotion()
    {
        var player = Emulation.WiiMotion.Player;
        var pad = Emulation.WiiMotion.WantsControllerGyro && player < _pads.Count ? _pads[player] : IntPtr.Zero;
        if (pad != _motionPad)
        {
            if (_motionPad != IntPtr.Zero && _motionReady && _pads.Contains(_motionPad))
            {
                Sdl.SDL_GameControllerSetSensorEnabled(_motionPad, Sdl.SensorAccel, 0);
                Sdl.SDL_GameControllerSetSensorEnabled(_motionPad, Sdl.SensorGyro, 0);
            }
            _motionPad = pad;
            _motionReady = false;
            _gyroStamp = 0;
            _gyroTicks = 0;
            if (pad != IntPtr.Zero)
            {
                _motionReady = Sdl.SDL_GameControllerHasSensor(pad, Sdl.SensorAccel) != 0 && Sdl.SDL_GameControllerHasSensor(pad, Sdl.SensorGyro) != 0
                    && Sdl.SDL_GameControllerSetSensorEnabled(pad, Sdl.SensorAccel, 1) == 0 && Sdl.SDL_GameControllerSetSensorEnabled(pad, Sdl.SensorGyro, 1) == 0;
                Models.Log.Write(_motionReady ? $"motion: {Name}'s gyro is on" : $"motion: {Name} has no gyro SDL can read");
            }
        }
        if (pad == IntPtr.Zero || !_motionReady) return;
        float* a = stackalloc float[3];
        float* g = stackalloc float[3];
        ulong accelStamp, gyroStamp;
        if (Sdl.SDL_GameControllerGetSensorDataWithTimestamp(pad, Sdl.SensorGyro, &gyroStamp, g, 3) != 0) return;
        if (Sdl.SDL_GameControllerGetSensorDataWithTimestamp(pad, Sdl.SensorAccel, &accelStamp, a, 3) != 0) return;
        double dt;
        if (gyroStamp != 0)
        {
            if (gyroStamp == _gyroStamp) return;
            dt = _gyroStamp == 0 || gyroStamp < _gyroStamp ? 0 : (gyroStamp - _gyroStamp) / 1e6;
            _gyroStamp = gyroStamp;
        }
        else
        {
            var now = System.Diagnostics.Stopwatch.GetTimestamp();
            dt = _gyroTicks == 0 ? 0 : (now - _gyroTicks) / (double)System.Diagnostics.Stopwatch.Frequency;
            _gyroTicks = now;
        }
        // SDL: +X right, +Y up, +Z toward the player, held like a controller. The remote: +X left, +Y back, +Z up.
        const float gravity = 9.80665f;
        Emulation.WiiMotion.Feed(-a[0] / gravity, a[2] / gravity, a[1] / gravity, -g[0], g[2], g[1], dt);
    }

    private static void Post(Action action) => Dispatcher.UIThread.Post(action);

    /// The retro bits a pad holds, read by its labels. The bits are slots (ControlMappings.PadSource.RawBit): the
    /// bottom face button of an Xbox or PlayStation pad, and the button labelled B on any Nintendo pad, are the
    /// south slot (RetroB), so a console's standard layout gives A to A and B to B whichever pad is in hand.
    private int ReadButtons(IntPtr pad, int port, PadKind kind)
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
        bool up = Down(Sdl.Button.DpadUp), down = Down(Sdl.Button.DpadDown), left = Down(Sdl.Button.DpadLeft), right = Down(Sdl.Button.DpadRight);
        var leftDepth = Math.Max((short)0, Sdl.SDL_GameControllerGetAxis(pad, Sdl.Axis.TriggerLeft));
        var rightDepth = Math.Max((short)0, Sdl.SDL_GameControllerGetAxis(pad, Sdl.Axis.TriggerRight));
        lock (_gameAxes) { _gameTriggers[port, 0] = leftDepth; _gameTriggers[port, 1] = rightDepth; }
        var leftTrigger = leftDepth > threshold;
        var rightTrigger = rightDepth > threshold;
        var wii = ActiveSystem == Models.GameSystem.wii;
        switch (kind)
        {
            case PadKind.gameCube:
                // SDL puts a GameCube-shaped pad's big A at the bottom, B on the left and X on the right.
                Set(RetroA, Down(Sdl.Button.A));
                Set(RetroB, Down(Sdl.Button.X));
                Set(RetroX, Down(Sdl.Button.B));
                Set(RetroY, Down(Sdl.Button.Y));
                break;
            case PadKind.wiiRemote when wii:
                // Upright, as the Wii holds it. SDL: its A is the remote's B (trigger), B the remote's A, X is 1, Y is 2.
                Set(RetroA, Down(Sdl.Button.B));
                Set(RetroB, Down(Sdl.Button.A));
                Set(RetroStart, Down(Sdl.Button.X));
                Set(RetroSelect, Down(Sdl.Button.Y));
                Set(RetroL, Down(Sdl.Button.Back));
                Set(RetroR, Down(Sdl.Button.Start));
                break;
            case PadKind.wiiRemote:
                // Sideways, d-pad on the left, as for the Wii's own NES and SNES games: 2 is A, 1 is B, the remote's A
                // and B are X and Y; the d-pad turns with it.
                Set(RetroA, Down(Sdl.Button.Y));
                Set(RetroB, Down(Sdl.Button.X));
                Set(RetroX, Down(Sdl.Button.B));
                Set(RetroY, Down(Sdl.Button.A));
                Set(RetroSelect, Down(Sdl.Button.Back));
                Set(RetroStart, Down(Sdl.Button.Start));
                (up, down, left, right) = (right, left, up, down);
                break;
            case PadKind.wiiRemoteNunchuk:
                // SDL: C is the left shoulder and Z the left trigger; the Nunchuk's stick is the left stick.
                Set(RetroA, Down(Sdl.Button.B));
                Set(RetroB, Down(Sdl.Button.A));
                Set(RetroX, Down(Sdl.Button.LeftShoulder));
                Set(RetroY, leftTrigger);
                Set(wii ? RetroStart : RetroL, Down(Sdl.Button.X));
                Set(wii ? RetroSelect : RetroR, Down(Sdl.Button.Y));
                Set(wii ? RetroL : RetroSelect, Down(Sdl.Button.Back));
                Set(wii ? RetroR : RetroStart, Down(Sdl.Button.Start));
                Set(RetroUp, up || ly < -threshold);
                Set(RetroDown, down || ly > threshold);
                Set(RetroLeft, left || lx < -threshold);
                Set(RetroRight, right || lx > threshold);
                return buttons;
            default:
                // By position: Nintendo pads already have A on the right, where the retro A is.
                Set(RetroB, Down(Sdl.Button.A));
                Set(RetroA, Down(Sdl.Button.B));
                Set(RetroY, Down(Sdl.Button.X));
                Set(RetroX, Down(Sdl.Button.Y));
                break;
        }
        if (kind is not PadKind.wiiRemote)
        {
            Set(RetroSelect, Down(Sdl.Button.Back));
            Set(RetroStart, Down(Sdl.Button.Start));
            Set(RetroL, Down(Sdl.Button.LeftShoulder));
            Set(RetroR, Down(Sdl.Button.RightShoulder));
            Set(RetroL2, leftTrigger);
            Set(RetroR2, rightTrigger);
            Set(RetroL3, Down(Sdl.Button.LeftStick));
            Set(RetroR3, Down(Sdl.Button.RightStick));
        }
        Set(RetroUp, up || ly < -threshold);
        Set(RetroDown, down || ly > threshold);
        Set(RetroLeft, left || lx < -threshold);
        Set(RetroRight, right || lx > threshold);
        return buttons;
    }

    /// Keeps open controllers in the order they connected; the first one drives the menus and is player 1.
    private void RefreshPads()
    {
        for (var i = _pads.Count - 1; i >= 0; i--)
        {
            if (Sdl.SDL_GameControllerGetAttached(_pads[i]) != 0) continue;
            Sdl.SDL_GameControllerClose(_pads[i]);
            _pads.RemoveAt(i);
            _kinds.RemoveAt(i);
        }
        var open = new HashSet<int>(_pads.Select(pad => Sdl.SDL_JoystickInstanceID(Sdl.SDL_GameControllerGetJoystick(pad))));
        for (var index = 0; index < Sdl.SDL_NumJoysticks(); index++)
        {
            if (Sdl.SDL_IsGameController(index) == 0 || open.Contains(Sdl.SDL_JoystickGetDeviceInstanceID(index))) continue;
            var pad = Sdl.SDL_GameControllerOpen(index);
            if (pad == IntPtr.Zero) continue;
            var padName = Sdl.String(Sdl.SDL_GameControllerName(pad)) ?? "";
            var kind = PadKinds.Detect(padName, Sdl.SDL_GameControllerGetType(pad), Sdl.SDL_GameControllerGetVendor(pad), Sdl.SDL_GameControllerGetProduct(pad));
            Models.Log.Write($"controller: {padName} ({Sdl.SDL_GameControllerGetVendor(pad):X4}:{Sdl.SDL_GameControllerGetProduct(pad):X4}, type {Sdl.SDL_GameControllerGetType(pad)}) read as {kind.Title()}");
            _pads.Add(pad);
            _kinds.Add(kind);
        }
        PublishSeats(force: true);
    }

    private double _nextPowerCheck;
    private readonly Stopwatch _powerClock = Stopwatch.StartNew();
    private string _seatsKey = "";

    /// Tells the UI who is connected, in player order, with each pad's player light set to match.
    private void PublishSeats(bool force = false)
    {
        _nextPowerCheck = _powerClock.Elapsed.TotalSeconds + 30;
        Volatile.Write(ref _padCount, _pads.Count);
        var seats = new List<Seat>();
        for (var i = 0; i < _pads.Count; i++)
        {
            var padName = Sdl.String(Sdl.SDL_GameControllerName(_pads[i])) ?? "Controller";
            var power = Sdl.SDL_JoystickCurrentPowerLevel(Sdl.SDL_GameControllerGetJoystick(_pads[i]));
            seats.Add(new Seat(i + 1, padName, _kinds[i], power));
            try { Sdl.SDL_GameControllerSetPlayerIndex(_pads[i], i < MaxPlayers ? i : -1); } catch (EntryPointNotFoundException) { }
        }
        var key = string.Join("|", seats);
        if (!force && key == _seatsKey) return;
        _seatsKey = key;
        var name = seats.Count > 0 ? seats[0].Name : "";
        var connected = seats.Count > 0;
        var firstKind = seats.Count > 0 ? seats[0].Kind : PadKind.generic;
        Post(() =>
        {
            IsConnected = connected;
            Name = name;
            Kind = firstKind;
            Seats = seats;
            ConnectionChanged?.Invoke();
        });
    }
}
