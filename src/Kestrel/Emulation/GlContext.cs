using System.Runtime.InteropServices;

namespace Kestrel.Emulation;

/// OpenGL for cores that draw with the GPU (libretro RETRO_ENVIRONMENT_SET_HW_RENDER): a hidden window with its own
/// WGL context, made current on the emulation thread, and an off-screen framebuffer the core draws into. Each frame is
/// read back into the core's picture, so the player window shows it the same way as a software core's.
/// iOS uses Metal/GLES through its own host; on a PC desktop OpenGL is everywhere.
public sealed unsafe class GlContext : IDisposable
{
    // MARK: Win32 and WGL

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClass
    {
        public uint Style; public IntPtr WndProc; public int ClsExtra, WndExtra; public IntPtr Instance, Icon, Cursor, Background;
        public string? MenuName; public string ClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PixelFormatDescriptor
    {
        public ushort Size, Version; public uint Flags; public byte PixelType, ColorBits, RedBits, RedShift, GreenBits, GreenShift,
            BlueBits, BlueShift, AlphaBits, AlphaShift, AccumBits, AccumRedBits, AccumGreenBits, AccumBlueBits, AccumAlphaBits,
            DepthBits, StencilBits, AuxBuffers, LayerType, Reserved; public uint LayerMask, VisibleMask, DamageMask;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassW(ref WndClass wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowExW(uint exStyle, string cls, string name, uint style,
        int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProcW(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? name);
    [DllImport("gdi32.dll")] private static extern int ChoosePixelFormat(IntPtr dc, ref PixelFormatDescriptor pfd);
    [DllImport("gdi32.dll")] private static extern bool SetPixelFormat(IntPtr dc, int format, ref PixelFormatDescriptor pfd);
    [DllImport("opengl32.dll")] private static extern IntPtr wglCreateContext(IntPtr dc);
    [DllImport("opengl32.dll")] private static extern bool wglMakeCurrent(IntPtr dc, IntPtr context);
    [DllImport("opengl32.dll")] private static extern bool wglDeleteContext(IntPtr context);
    [DllImport("opengl32.dll", CharSet = CharSet.Ansi)] private static extern IntPtr wglGetProcAddress(string name);

    private const int ContextMajor = 0x2091, ContextMinor = 0x2092, ContextFlags = 0x2094, ContextProfileMask = 0x9126;
    private const int CoreProfile = 0x1, CompatibilityProfile = 0x2, DebugFlag = 0x1;

    // MARK: GL entry points

    private const uint Framebuffer = 0x8D40, ReadFramebuffer = 0x8CA8, Renderbuffer = 0x8D41, Texture2D = 0x0DE1, Rgba8 = 0x8058,
        Rgba = 0x1908, Bgra = 0x80E1, UnsignedByte = 0x1401, ColorAttachment0 = 0x8CE0, DepthStencilAttachment = 0x821A,
        DepthAttachment = 0x8D00, Depth24Stencil8 = 0x88F0, DepthComponent24 = 0x81A6, TextureMinFilter = 0x2801, Nearest = 0x2600,
        PackAlignment = 0x0D05, PackRowLength = 0x0D02, PixelPackBuffer = 0x88EB, PixelPackBufferBinding = 0x88ED,
        StreamRead = 0x88E1, MapRead = 0x0001, SyncGpuCommandsComplete = 0x9117, SyncFlushCommands = 0x1, WaitFailed = 0x911D;

    private delegate* unmanaged<int, uint*, void> _genFramebuffers, _genRenderbuffers, _genTextures, _deleteFramebuffers,
        _deleteRenderbuffers, _deleteTextures;
    private delegate* unmanaged<uint, uint, void> _bindFramebuffer, _bindRenderbuffer, _bindTexture;
    private delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void> _texImage2D;
    private delegate* unmanaged<uint, uint, int, void> _texParameteri;
    private delegate* unmanaged<uint, uint, int, int, void> _renderbufferStorage;
    private delegate* unmanaged<uint, uint, uint, uint, int, void> _framebufferTexture2D;
    private delegate* unmanaged<uint, uint, uint, uint, void> _framebufferRenderbuffer;
    private delegate* unmanaged<int, int, int, int, uint, uint, void*, void> _readPixels;
    private delegate* unmanaged<uint, int, void> _pixelStorei;
    private delegate* unmanaged<void> _finish, _flush;
    // Asynchronous read-back (pixel buffer objects and fences, OpenGL 3.2): optional, null on old drivers.
    private delegate* unmanaged<int, uint*, void> _genBuffers, _deleteBuffers;
    private delegate* unmanaged<uint, uint, void> _bindBuffer;
    private delegate* unmanaged<uint, nint, void*, uint, void> _bufferData;
    private delegate* unmanaged<uint, nint, nint, uint, void*> _mapBufferRange;
    private delegate* unmanaged<uint, byte> _unmapBuffer;
    private delegate* unmanaged<uint, uint, IntPtr> _fenceSync;
    private delegate* unmanaged<IntPtr, uint, ulong, uint> _clientWaitSync;
    private delegate* unmanaged<IntPtr, void> _deleteSync;
    private delegate* unmanaged<uint, int*, void> _getIntegerv;

    private static IntPtr _opengl32 = IntPtr.Zero;
    private static readonly WndProcDelegate KeepWndProc = (h, m, w, l) => DefWindowProcW(h, m, w, l);
    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    private static bool _classRegistered;

    private IntPtr _window, _dc, _context;
    private uint _fbo, _color, _depth;
    private int _width, _height;
    public bool Depth { get; init; }
    public bool Stencil { get; init; }
    public bool BottomLeftOrigin { get; init; }
    public uint Framebuffer0 => _fbo;

    /// Makes a context of at least the version asked for (`core`: a core profile) and makes it current on this thread.
    public static GlContext Create(int major, int minor, bool core, bool debug, bool depth, bool stencil, bool bottomLeft)
    {
        var gl = new GlContext { Depth = depth, Stencil = stencil, BottomLeftOrigin = bottomLeft };
        gl.Open(major, minor, core, debug);
        return gl;
    }

    private void Open(int major, int minor, bool core, bool debug)
    {
        var instance = GetModuleHandleW(null);
        if (!_classRegistered)
        {
            var wc = new WndClass { Style = 0x20 /* CS_OWNDC */, WndProc = Marshal.GetFunctionPointerForDelegate(KeepWndProc), Instance = instance, ClassName = "KestrelLabGL" };
            RegisterClassW(ref wc);
            _classRegistered = true;
        }
        _window = CreateWindowExW(0, "KestrelLabGL", "Kestrel Lab GL", 0x80000000 /* WS_POPUP, never shown */, 0, 0, 16, 16, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        if (_window == IntPtr.Zero) throw new InvalidOperationException("The graphics window couldn't be created.");
        _dc = GetDC(_window);
        var pfd = new PixelFormatDescriptor
        {
            Size = (ushort)sizeof(PixelFormatDescriptor), Version = 1, Flags = 0x4 | 0x20 | 0x1 /* window, OpenGL, double buffer */,
            ColorBits = 32, AlphaBits = 8, DepthBits = 24, StencilBits = 8,
        };
        var format = ChoosePixelFormat(_dc, ref pfd);
        if (format == 0 || !SetPixelFormat(_dc, format, ref pfd)) throw new InvalidOperationException("No OpenGL pixel format on this graphics card.");
        var legacy = wglCreateContext(_dc);
        if (legacy == IntPtr.Zero || !wglMakeCurrent(_dc, legacy)) throw new InvalidOperationException("OpenGL couldn't start. Update the graphics driver.");
        _context = legacy;
        var createAttribs = wglGetProcAddress("wglCreateContextAttribsARB");
        if (createAttribs != IntPtr.Zero)
        {
            var create = (delegate* unmanaged<IntPtr, IntPtr, int*, IntPtr>)createAttribs;
            // Ask for what the core wants; drivers return the newest compatible version.
            var attributes = stackalloc int[]
            {
                ContextMajor, Math.Max(major, core ? 3 : 1), ContextMinor, major == 0 ? 0 : minor,
                ContextProfileMask, core ? CoreProfile : CompatibilityProfile, ContextFlags, debug ? DebugFlag : 0, 0,
            };
            var modern = create(_dc, IntPtr.Zero, attributes);
            if (modern != IntPtr.Zero && wglMakeCurrent(_dc, modern))
            {
                wglDeleteContext(legacy);
                _context = modern;
            }
            else if (core) throw new InvalidOperationException($"This game needs OpenGL {major}.{minor}, which the graphics driver doesn't offer.");
        }
        Bind();
    }

    /// GL functions, for the core too: extensions from WGL, OpenGL 1.1 from opengl32.dll.
    public static IntPtr ProcAddress(string name)
    {
        var address = wglGetProcAddress(name);
        // wglGetProcAddress returns small sentinel values instead of null on some drivers.
        if ((long)address is > 3 and not -1) return address;
        if (_opengl32 == IntPtr.Zero) _opengl32 = NativeLibrary.Load("opengl32.dll");
        return NativeLibrary.TryGetExport(_opengl32, name, out var exported) ? exported : IntPtr.Zero;
    }

    private void Bind()
    {
        IntPtr Need(string name) => ProcAddress(name) is var p && p != IntPtr.Zero ? p
            : throw new InvalidOperationException($"The graphics driver lacks {name}. Update the graphics driver.");
        _genFramebuffers = (delegate* unmanaged<int, uint*, void>)Need("glGenFramebuffers");
        _genRenderbuffers = (delegate* unmanaged<int, uint*, void>)Need("glGenRenderbuffers");
        _genTextures = (delegate* unmanaged<int, uint*, void>)Need("glGenTextures");
        _deleteFramebuffers = (delegate* unmanaged<int, uint*, void>)Need("glDeleteFramebuffers");
        _deleteRenderbuffers = (delegate* unmanaged<int, uint*, void>)Need("glDeleteRenderbuffers");
        _deleteTextures = (delegate* unmanaged<int, uint*, void>)Need("glDeleteTextures");
        _bindFramebuffer = (delegate* unmanaged<uint, uint, void>)Need("glBindFramebuffer");
        _bindRenderbuffer = (delegate* unmanaged<uint, uint, void>)Need("glBindRenderbuffer");
        _bindTexture = (delegate* unmanaged<uint, uint, void>)Need("glBindTexture");
        _texImage2D = (delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void>)Need("glTexImage2D");
        _texParameteri = (delegate* unmanaged<uint, uint, int, void>)Need("glTexParameteri");
        _renderbufferStorage = (delegate* unmanaged<uint, uint, int, int, void>)Need("glRenderbufferStorage");
        _framebufferTexture2D = (delegate* unmanaged<uint, uint, uint, uint, int, void>)Need("glFramebufferTexture2D");
        _framebufferRenderbuffer = (delegate* unmanaged<uint, uint, uint, uint, void>)Need("glFramebufferRenderbuffer");
        _readPixels = (delegate* unmanaged<int, int, int, int, uint, uint, void*, void>)Need("glReadPixels");
        _pixelStorei = (delegate* unmanaged<uint, int, void>)Need("glPixelStorei");
        _finish = (delegate* unmanaged<void>)Need("glFinish");
        _flush = (delegate* unmanaged<void>)Need("glFlush");
        _getIntegerv = (delegate* unmanaged<uint, int*, void>)Need("glGetIntegerv");
        IntPtr[] async =
        {
            ProcAddress("glGenBuffers"), ProcAddress("glDeleteBuffers"), ProcAddress("glBindBuffer"), ProcAddress("glBufferData"),
            ProcAddress("glMapBufferRange"), ProcAddress("glUnmapBuffer"), ProcAddress("glFenceSync"), ProcAddress("glClientWaitSync"),
            ProcAddress("glDeleteSync"),
        };
        if (Array.IndexOf(async, IntPtr.Zero) >= 0 || System.Environment.GetEnvironmentVariable("KESTREL_GL_SYNC_READ") == "1") return;
        _genBuffers = (delegate* unmanaged<int, uint*, void>)async[0];
        _deleteBuffers = (delegate* unmanaged<int, uint*, void>)async[1];
        _bindBuffer = (delegate* unmanaged<uint, uint, void>)async[2];
        _bufferData = (delegate* unmanaged<uint, nint, void*, uint, void>)async[3];
        _mapBufferRange = (delegate* unmanaged<uint, nint, nint, uint, void*>)async[4];
        _unmapBuffer = (delegate* unmanaged<uint, byte>)async[5];
        _fenceSync = (delegate* unmanaged<uint, uint, IntPtr>)async[6];
        _clientWaitSync = (delegate* unmanaged<IntPtr, uint, ulong, uint>)async[7];
        _deleteSync = (delegate* unmanaged<IntPtr, void>)async[8];
    }

    // MARK: Showing frames without reading them back (WGL_NV_DX_interop2)
    //
    // The core's frame is copied on the graphics card into a Direct3D 11 texture the window's compositor shares
    // (GpuPresenter), so nothing crosses to the CPU. Supported by NVIDIA, AMD and Intel drivers.

    private delegate* unmanaged<IntPtr, IntPtr> _dxOpenDevice;
    private delegate* unmanaged<IntPtr, bool> _dxCloseDevice;
    private delegate* unmanaged<IntPtr, IntPtr, uint, uint, uint, IntPtr> _dxRegisterObject;
    private delegate* unmanaged<IntPtr, IntPtr, bool> _dxUnregisterObject;
    private delegate* unmanaged<IntPtr, int, IntPtr*, bool> _dxLockObjects, _dxUnlockObjects;
    private delegate* unmanaged<int, int, int, int, int, int, int, int, uint, uint, void> _blitFramebuffer;
    private delegate* unmanaged<uint, byte> _isEnabled;
    private delegate* unmanaged<uint, void> _enable, _disable;
    private delegate* unmanaged<uint, uint> _checkFramebufferStatus;
    private const uint DrawFramebuffer = 0x8CA9, ScissorTest = 0x0C11, ColorBufferBit = 0x4000, FramebufferComplete = 0x8CD5,
        AccessWriteDiscard = 0x0002;

    /// Opens the GL side of the interop for a Direct3D 11 device; zero when the driver lacks it.
    public IntPtr OpenInterop(IntPtr d3dDevice)
    {
        IntPtr Get(string name) => ProcAddress(name);
        IntPtr[] entry =
        {
            Get("wglDXOpenDeviceNV"), Get("wglDXCloseDeviceNV"), Get("wglDXRegisterObjectNV"), Get("wglDXUnregisterObjectNV"),
            Get("wglDXLockObjectsNV"), Get("wglDXUnlockObjectsNV"), Get("glBlitFramebuffer"), Get("glIsEnabled"), Get("glEnable"),
            Get("glDisable"), Get("glCheckFramebufferStatus"),
        };
        if (Array.IndexOf(entry, IntPtr.Zero) >= 0) return IntPtr.Zero;
        _dxOpenDevice = (delegate* unmanaged<IntPtr, IntPtr>)entry[0];
        _dxCloseDevice = (delegate* unmanaged<IntPtr, bool>)entry[1];
        _dxRegisterObject = (delegate* unmanaged<IntPtr, IntPtr, uint, uint, uint, IntPtr>)entry[2];
        _dxUnregisterObject = (delegate* unmanaged<IntPtr, IntPtr, bool>)entry[3];
        _dxLockObjects = (delegate* unmanaged<IntPtr, int, IntPtr*, bool>)entry[4];
        _dxUnlockObjects = (delegate* unmanaged<IntPtr, int, IntPtr*, bool>)entry[5];
        _blitFramebuffer = (delegate* unmanaged<int, int, int, int, int, int, int, int, uint, uint, void>)entry[6];
        _isEnabled = (delegate* unmanaged<uint, byte>)entry[7];
        _enable = (delegate* unmanaged<uint, void>)entry[8];
        _disable = (delegate* unmanaged<uint, void>)entry[9];
        _checkFramebufferStatus = (delegate* unmanaged<uint, uint>)entry[10];
        return _dxOpenDevice(d3dDevice);
    }

    public void CloseInterop(IntPtr interop)
    {
        if (interop != IntPtr.Zero) _dxCloseDevice(interop);
    }

    /// A Direct3D texture as a GL texture with its own framebuffer. False when the driver refuses it.
    public bool RegisterShared(IntPtr interop, IntPtr d3dTexture, out IntPtr handle, out uint texture, out uint framebuffer)
    {
        uint id;
        _genTextures(1, &id);
        texture = id;
        framebuffer = 0;
        handle = _dxRegisterObject(interop, d3dTexture, texture, Texture2D, AccessWriteDiscard);
        if (handle == IntPtr.Zero) { _deleteTextures(1, &id); texture = 0; return false; }
        _genFramebuffers(1, &id);
        framebuffer = id;
        var locked = handle;
        if (!_dxLockObjects(interop, 1, &locked)) { UnregisterShared(interop, handle, texture, framebuffer); return false; }
        _bindFramebuffer(Framebuffer, framebuffer);
        _framebufferTexture2D(Framebuffer, ColorAttachment0, Texture2D, texture, 0);
        var complete = _checkFramebufferStatus(Framebuffer) == FramebufferComplete;
        _bindFramebuffer(Framebuffer, 0);
        _dxUnlockObjects(interop, 1, &locked);
        if (!complete) { UnregisterShared(interop, handle, texture, framebuffer); return false; }
        return true;
    }

    public void UnregisterShared(IntPtr interop, IntPtr handle, uint texture, uint framebuffer)
    {
        uint id;
        if (handle != IntPtr.Zero) _dxUnregisterObject(interop, handle);
        if (framebuffer != 0) { id = framebuffer; _deleteFramebuffers(1, &id); }
        if (texture != 0) { id = texture; _deleteTextures(1, &id); }
    }

    /// For checking on other drivers: KESTREL_GPU_FLIP=1 turns the shared picture over.
    private static readonly bool InvertShared = System.Environment.GetEnvironmentVariable("KESTREL_GPU_FLIP") == "1";

    /// Copies the core's last frame (`width` x `height`) into a registered texture.
    public bool BlitToShared(IntPtr interop, IntPtr handle, uint framebuffer, int width, int height)
    {
        width = Math.Min(width, _width);
        height = Math.Min(height, _height);
        var locked = handle;
        if (!_dxLockObjects(interop, 1, &locked)) return false;
        var scissor = _isEnabled(ScissorTest) != 0;
        if (scissor) _disable(ScissorTest);
        _bindFramebuffer(ReadFramebuffer, _fbo);
        _bindFramebuffer(DrawFramebuffer, framebuffer);
        // The compositor reads the shared texture bottom row first, as GL does; a core that draws top-down is turned over.
        if (BottomLeftOrigin == InvertShared) _blitFramebuffer(0, 0, width, height, 0, height, width, 0, ColorBufferBit, Nearest);
        else _blitFramebuffer(0, 0, width, height, 0, 0, width, height, ColorBufferBit, Nearest);
        _bindFramebuffer(Framebuffer, 0);
        if (scissor) _enable(ScissorTest);
        _dxUnlockObjects(interop, 1, &locked);
        return true;
    }

    // MARK: Asynchronous read-back
    //
    // glReadPixels straight into memory makes the CPU wait until the graphics card has finished the frame, then copy it:
    // 3.5-7 ms a frame for Dolphin. Instead the frame is read into a pixel buffer on the card (which returns at once), and
    // collected just before the core's next frame, by when the card has long finished: the emulator never waits.

    private uint _pbo;
    private int _pboBytes;
    private IntPtr _fence;
    private int _pendingWidth, _pendingHeight;

    /// Whether this driver can read frames back without waiting.
    public bool CanReadAsync => _fenceSync != null;
    /// A frame has been started with BeginRead and not yet collected with FinishRead.
    public bool HasPendingFrame => _fence != IntPtr.Zero;
    public int PendingWidth => _pendingWidth;
    public int PendingHeight => _pendingHeight;
    /// Where read-back time goes (Stopwatch ticks), for the speed log: starting the copy, waiting for the card, copying out.
    public long BeginTicks, WaitTicks, CopyTicks;
    private static long Now => System.Diagnostics.Stopwatch.GetTimestamp();

    /// Starts copying the core's last frame into the pixel buffer. Collect it with FinishRead.
    public void BeginRead(int width, int height)
    {
        var started = Now;
        width = Math.Min(width, _width);
        height = Math.Min(height, _height);
        var bytes = width * height * 4;
        int previous;
        _getIntegerv(PixelPackBufferBinding, &previous);
        if (_pbo == 0) { uint id; _genBuffers(1, &id); _pbo = id; }
        _bindBuffer(PixelPackBuffer, _pbo);
        if (bytes > _pboBytes)
        {
            _bufferData(PixelPackBuffer, bytes, null, StreamRead);
            _pboBytes = bytes;
        }
        _bindFramebuffer(ReadFramebuffer, _fbo);
        _pixelStorei(PackAlignment, 4);
        _pixelStorei(PackRowLength, 0);
        _readPixels(0, 0, width, height, Bgra, UnsignedByte, null);
        _bindFramebuffer(ReadFramebuffer, 0);
        _bindBuffer(PixelPackBuffer, (uint)previous);
        _fence = _fenceSync(SyncGpuCommandsComplete, 0);
        _flush();
        _pendingWidth = width;
        _pendingHeight = height;
        BeginTicks += Now - started;
    }

    /// Collects the frame BeginRead started into `target` (PendingWidth x PendingHeight, top-down 0xAARRGGBB).
    public bool FinishRead(uint[] target)
    {
        if (_fence == IntPtr.Zero) return false;
        var started = Now;
        var waited = _clientWaitSync(_fence, SyncFlushCommands, 1_000_000_000UL);
        _deleteSync(_fence);
        _fence = IntPtr.Zero;
        WaitTicks += Now - started;
        started = Now;
        if (waited == WaitFailed) return false;
        int width = _pendingWidth, height = _pendingHeight, previous;
        if (target.Length < width * height) return false;
        _getIntegerv(PixelPackBufferBinding, &previous);
        _bindBuffer(PixelPackBuffer, _pbo);
        var source = (uint*)_mapBufferRange(PixelPackBuffer, 0, width * height * 4, MapRead);
        if (source != null)
        {
            fixed (uint* pixels = target)
                for (var y = 0; y < height; y++)
                {
                    // GL rows run bottom to top; cores that draw top-down (bottom_left_origin false) are already flipped.
                    var from = source + (BottomLeftOrigin ? height - 1 - y : y) * width;
                    OpaqueCopy(from, pixels + y * width, width);
                }
            _unmapBuffer(PixelPackBuffer);
        }
        _bindBuffer(PixelPackBuffer, (uint)previous);
        CopyTicks += Now - started;
        return source != null;
    }

    /// Copies a row and sets every pixel's alpha (GL cores often leave it 0).
    private static void OpaqueCopy(uint* from, uint* to, int count)
    {
        var i = 0;
        if (System.Numerics.Vector.IsHardwareAccelerated)
        {
            var alpha = new System.Numerics.Vector<uint>(0xFF000000u);
            var step = System.Numerics.Vector<uint>.Count;
            for (; i + step <= count; i += step)
                *(System.Numerics.Vector<uint>*)(to + i) = *(System.Numerics.Vector<uint>*)(from + i) | alpha;
        }
        for (; i < count; i++) to[i] = from[i] | 0xFF000000u;
    }

    /// The framebuffer the core draws into, at least `width` x `height` (the core's largest picture).
    public void EnsureFramebuffer(int width, int height)
    {
        width = Math.Max(width, 1);
        height = Math.Max(height, 1);
        if (_fbo != 0 && width <= _width && height <= _height) return;
        DeleteFramebuffer();
        _width = width;
        _height = height;
        uint id;
        _genTextures(1, &id); _color = id;
        _bindTexture(Texture2D, _color);
        _texParameteri(Texture2D, TextureMinFilter, (int)Nearest);
        _texImage2D(Texture2D, 0, (int)Rgba8, width, height, 0, Rgba, UnsignedByte, null);
        _bindTexture(Texture2D, 0);
        _genFramebuffers(1, &id); _fbo = id;
        _bindFramebuffer(Framebuffer, _fbo);
        _framebufferTexture2D(Framebuffer, ColorAttachment0, Texture2D, _color, 0);
        if (Depth || Stencil)
        {
            _genRenderbuffers(1, &id); _depth = id;
            _bindRenderbuffer(Renderbuffer, _depth);
            _renderbufferStorage(Renderbuffer, Stencil ? Depth24Stencil8 : DepthComponent24, width, height);
            _framebufferRenderbuffer(Framebuffer, Stencil ? DepthStencilAttachment : DepthAttachment, Renderbuffer, _depth);
            _bindRenderbuffer(Renderbuffer, 0);
        }
        _bindFramebuffer(Framebuffer, 0);
    }

    /// Copies the core's last frame (`width` x `height` from the framebuffer's corner) into `target` as top-down
    /// 0xAARRGGBB pixels.
    public void ReadFrame(uint[] target, int width, int height)
    {
        width = Math.Min(width, _width);
        height = Math.Min(height, _height);
        _bindFramebuffer(ReadFramebuffer, _fbo);
        _pixelStorei(PackAlignment, 4);
        _pixelStorei(PackRowLength, 0);
        fixed (uint* pixels = target)
        {
            _readPixels(0, 0, width, height, Bgra, UnsignedByte, pixels);
            // GL rows run bottom to top. Cores that draw top-down (bottom_left_origin false) are already flipped.
            if (BottomLeftOrigin)
            {
                var swap = new uint[width];
                fixed (uint* temp = swap)
                    for (int top = 0, bottom = height - 1; top < bottom; top++, bottom--)
                    {
                        var a = pixels + top * width;
                        var b = pixels + bottom * width;
                        Buffer.MemoryCopy(a, temp, width * 4, width * 4);
                        Buffer.MemoryCopy(b, a, width * 4, width * 4);
                        Buffer.MemoryCopy(temp, b, width * 4, width * 4);
                    }
            }
            for (var i = 0; i < width * height; i++) pixels[i] |= 0xFF000000u;
        }
        _bindFramebuffer(ReadFramebuffer, 0);
    }

    private void DeleteFramebuffer()
    {
        uint id;
        if (_fbo != 0) { id = _fbo; _deleteFramebuffers(1, &id); _fbo = 0; }
        if (_color != 0) { id = _color; _deleteTextures(1, &id); _color = 0; }
        if (_depth != 0) { id = _depth; _deleteRenderbuffers(1, &id); _depth = 0; }
        if (_fence != IntPtr.Zero) { _deleteSync(_fence); _fence = IntPtr.Zero; }
        if (_pbo != 0) { id = _pbo; _deleteBuffers(1, &id); _pbo = 0; _pboBytes = 0; }
    }

    public void Dispose()
    {
        if (_context != IntPtr.Zero)
        {
            try { DeleteFramebuffer(); } catch { }
            wglMakeCurrent(IntPtr.Zero, IntPtr.Zero);
            wglDeleteContext(_context);
            _context = IntPtr.Zero;
        }
        if (_dc != IntPtr.Zero) { ReleaseDC(_window, _dc); _dc = IntPtr.Zero; }
        if (_window != IntPtr.Zero) { DestroyWindow(_window); _window = IntPtr.Zero; }
    }
}
