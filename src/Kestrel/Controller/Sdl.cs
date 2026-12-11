using System.Runtime.InteropServices;

namespace Kestrel.Controller;

/// The few SDL2 calls Kestrel Lab uses: game controllers and queued audio. SDL2.dll comes from the Ultz.Native.SDL
/// package (zlib licence).
internal static unsafe class Sdl
{
    private const string Lib = "SDL2";

    public const uint InitAudio = 0x10;
    public const uint InitJoystick = 0x200;
    public const uint InitGameController = 0x2000;

    public const uint EventControllerDeviceAdded = 0x653;
    public const uint EventControllerDeviceRemoved = 0x654;
    public const uint EventJoyDeviceAdded = 0x605;
    public const uint EventJoyDeviceRemoved = 0x606;

    public const ushort AudioS16 = 0x8010;

    public enum Button
    {
        A, B, X, Y, Back, Guide, Start, LeftStick, RightStick, LeftShoulder, RightShoulder, DpadUp, DpadDown, DpadLeft, DpadRight,
        Misc1, Paddle1, Paddle2, Paddle3, Paddle4, Touchpad,
    }

    public enum Axis { LeftX, LeftY, RightX, RightY, TriggerLeft, TriggerRight }

    [StructLayout(LayoutKind.Sequential)]
    public struct AudioSpec
    {
        public int freq;
        public ushort format;
        public byte channels;
        public byte silence;
        public ushort samples;
        public ushort padding;
        public uint size;
        public IntPtr callback;
        public IntPtr userdata;
    }

    /// SDL_Event is a 56-byte union; only its type (and a device index) is read here.
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    public struct Event
    {
        [FieldOffset(0)] public uint type;
        [FieldOffset(4)] public uint timestamp;
        [FieldOffset(8)] public int which;
    }

    [DllImport(Lib)] public static extern int SDL_Init(uint flags);
    [DllImport(Lib)] public static extern int SDL_InitSubSystem(uint flags);
    [DllImport(Lib)] public static extern void SDL_Quit();
    [DllImport(Lib)] public static extern int SDL_SetHint([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);
    [DllImport(Lib)] public static extern IntPtr SDL_GetError();
    [DllImport(Lib)] public static extern int SDL_PollEvent(Event* e);
    [DllImport(Lib)] public static extern void SDL_GameControllerUpdate();

    [DllImport(Lib)] public static extern int SDL_NumJoysticks();
    [DllImport(Lib)] public static extern int SDL_IsGameController(int index);
    [DllImport(Lib)] public static extern IntPtr SDL_GameControllerOpen(int index);
    [DllImport(Lib)] public static extern int SDL_GameControllerRumble(IntPtr pad, ushort low, ushort high, uint milliseconds);
    [DllImport(Lib)] public static extern void SDL_GameControllerClose(IntPtr controller);
    [DllImport(Lib)] public static extern int SDL_GameControllerGetAttached(IntPtr controller);
    [DllImport(Lib)] public static extern IntPtr SDL_GameControllerName(IntPtr controller);
    [DllImport(Lib)] public static extern IntPtr SDL_GameControllerGetJoystick(IntPtr controller);
    [DllImport(Lib)] public static extern int SDL_GameControllerGetType(IntPtr controller);
    [DllImport(Lib)] public static extern ushort SDL_GameControllerGetVendor(IntPtr controller);
    [DllImport(Lib)] public static extern ushort SDL_GameControllerGetProduct(IntPtr controller);
    // Motion sensors (SDL 2.0.14; the timestamped read is 2.26). Accelerometer in m/s², gyro in rad/s, with the
    // controller held in front of you: +X right, +Y up, +Z toward you.
    public const int SensorAccel = 1, SensorGyro = 2;
    [DllImport(Lib)] public static extern int SDL_GameControllerHasSensor(IntPtr controller, int type);
    [DllImport(Lib)] public static extern int SDL_GameControllerSetSensorEnabled(IntPtr controller, int type, int enabled);
    [DllImport(Lib)] public static extern unsafe int SDL_GameControllerGetSensorDataWithTimestamp(IntPtr controller, int type, ulong* timestamp, float* data, int count);
    [DllImport(Lib)] public static extern int SDL_JoystickInstanceID(IntPtr joystick);
    [DllImport(Lib)] public static extern int SDL_JoystickGetDeviceInstanceID(int index);
    [DllImport(Lib)] public static extern int SDL_JoystickCurrentPowerLevel(IntPtr joystick);
    /// Lights the player number on pads that show one (DualSense, Switch Pro, Wii Remote, Xbox 360).
    [DllImport(Lib)] public static extern void SDL_GameControllerSetPlayerIndex(IntPtr controller, int player);
    [DllImport(Lib)] public static extern byte SDL_GameControllerGetButton(IntPtr controller, Button button);

    /// A virtual controller (SDL 2.24's SDL_VirtualJoystickDesc, version 1): a phone used as a controller. Given 6 axes
    /// and 15 buttons and no masks, SDL maps them in its game controller order.
    [StructLayout(LayoutKind.Sequential)]
    public struct VirtualJoystickDesc
    {
        public ushort version, type, naxes, nbuttons, nhats, vendor_id, product_id, padding;
        public uint button_mask, axis_mask;
        public IntPtr name, userdata, Update, SetPlayerIndex, Rumble, RumbleTriggers, SetLED, SendEffect;
    }
    public const ushort JoystickTypeGameController = 1;
    [DllImport(Lib)] public static extern int SDL_JoystickAttachVirtualEx(VirtualJoystickDesc* desc);
    [DllImport(Lib)] public static extern int SDL_JoystickDetachVirtual(int deviceIndex);
    [DllImport(Lib)] public static extern IntPtr SDL_JoystickOpen(int deviceIndex);
    [DllImport(Lib)] public static extern void SDL_JoystickClose(IntPtr joystick);
    [DllImport(Lib)] public static extern int SDL_JoystickSetVirtualAxis(IntPtr joystick, int axis, short value);
    [DllImport(Lib)] public static extern int SDL_JoystickSetVirtualButton(IntPtr joystick, int button, byte value);
    [DllImport(Lib)] public static extern short SDL_GameControllerGetAxis(IntPtr controller, Axis axis);

    [DllImport(Lib)] public static extern uint SDL_OpenAudioDevice(IntPtr device, int iscapture, AudioSpec* desired, AudioSpec* obtained, int allowedChanges);
    [DllImport(Lib)] public static extern void SDL_CloseAudioDevice(uint device);
    [DllImport(Lib)] public static extern void SDL_PauseAudioDevice(uint device, int pause);
    [DllImport(Lib)] public static extern int SDL_QueueAudio(uint device, void* data, uint length);
    [DllImport(Lib)] public static extern uint SDL_GetQueuedAudioSize(uint device);
    [DllImport(Lib)] public static extern void SDL_ClearQueuedAudio(uint device);

    public static string Error() => Marshal.PtrToStringUTF8(SDL_GetError()) ?? "";
    public static string? String(IntPtr text) => text == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(text);

    /// Opens an output at 48 kHz, 16-bit stereo, with SDL converting if the device runs at another rate.
    public static uint OpenOutput(int frequency = 48000, ushort samples = 1024)
    {
        var want = new AudioSpec { freq = frequency, format = AudioS16, channels = 2, samples = samples };
        AudioSpec have;
        var device = SDL_OpenAudioDevice(IntPtr.Zero, 0, &want, &have, 0);
        if (device == 0) Models.Log.Write("audio: " + Error());
        else SDL_PauseAudioDevice(device, 0);
        return device;
    }
}
