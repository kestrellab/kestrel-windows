using System.Runtime.InteropServices;
using Avalonia.Platform;

namespace Kestrel.Views;

/// A native child window inside the game window, for emulators that draw to a window of their own: Ryujinx's Vulkan
/// renderer presents to it, and Xenia's, RPCS3's or Lichii's game window is put inside it. It is disabled, so clicks
/// and keys stay with Kestrel Lab's window (and its pause card); controllers aren't affected.
public sealed class NativeGameView : NativeControlHost
{
    public IntPtr Handle { get; private set; }
    /// The window exists (on the window's thread).
    public event Action<IntPtr>? Created;

    private const string ClassName = "KestrelGameView";
    private static bool _registered;

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        if (!OperatingSystem.IsWindows()) return base.CreateNativeControlCore(parent);
        var instance = GetModuleHandleW(null);
        if (!_registered)
        {
            var info = new WindowClass
            {
                Size = (uint)Marshal.SizeOf<WindowClass>(),
                Style = 0x0020, // own DC, as Vulkan likes
                WndProc = GetProcAddress(GetModuleHandleW("user32.dll"), "DefWindowProcW"),
                Instance = instance,
                Background = GetStockObject(4 /* black brush */),
                ClassName = ClassName,
            };
            _registered = RegisterClassExW(ref info) != 0;
        }
        const uint child = 0x40000000, visible = 0x10000000, disabled = 0x08000000, clipChildren = 0x02000000, clipSiblings = 0x04000000;
        Handle = CreateWindowExW(0, ClassName, "Kestrel Lab game", child | visible | disabled | clipChildren | clipSiblings,
            0, 0, Math.Max(1, (int)Bounds.Width), Math.Max(1, (int)Bounds.Height), parent.Handle, IntPtr.Zero, instance, IntPtr.Zero);
        if (Handle == IntPtr.Zero) return base.CreateNativeControlCore(parent);
        Created?.Invoke(Handle);
        return new PlatformHandle(Handle, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        if (OperatingSystem.IsWindows() && control.Handle == Handle && Handle != IntPtr.Zero)
        {
            DestroyWindow(Handle);
            Handle = IntPtr.Zero;
            return;
        }
        base.DestroyNativeControlCore(control);
    }

    /// The view's size in physical pixels.
    public (int width, int height) PixelSize
    {
        get
        {
            var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            return (Math.Max(1, (int)Math.Round(Bounds.Width * scale)), Math.Max(1, (int)Math.Round(Bounds.Height * scale)));
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Size, Style;
        public IntPtr WndProc;
        public int ClassExtra, WindowExtra;
        public IntPtr Instance, Icon, Cursor, Background;
        public string? MenuName;
        public string ClassName;
        public IntPtr IconSmall;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassExW(ref WindowClass info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowExW(uint exStyle, string className, string title, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? name);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] private static extern IntPtr GetProcAddress(IntPtr module, string name);
    [DllImport("gdi32.dll")] private static extern IntPtr GetStockObject(int index);
}
