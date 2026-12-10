namespace Kestrel.Emulation;

/// Shows a GPU core's frames without reading them back to the CPU: each frame is copied, on the graphics card, into one of
/// a few Direct3D 11 textures shared with the window's compositor (GpuScreen), which shows the newest. A keyed mutex on each
/// texture keeps the two sides from using one at the same time (key 0: free for the core's thread, key 1: for the window).
///
/// The emulation thread calls Present; the window's thread calls TakeLatest and Shown. If any step isn't supported, Failed
/// is set and the core goes back to reading frames back (LibretroCore.ReadGpuFrame).
public sealed class GpuPresenter
{
    public sealed class Target
    {
        public IntPtr Texture, Mutex, Handle, GlHandle;
        public uint GlTexture, GlFramebuffer;
        public int Width, Height, Generation;
        /// The key that gives this side the texture next: 0 after the window has shown it, 1 when it was skipped.
        public ulong AcquireKey;
        public TargetState State;
        public long Serial;
    }

    public enum TargetState { Free, Ready, Showing }

    private const int Count = 3;
    private readonly object _lock = new();
    private readonly byte[]? _luid;
    private IntPtr _device, _interop;
    private List<Target> _targets = new();
    private readonly List<Target> _retired = new();
    private readonly HashSet<int> _releasedGenerations = new();
    private int _generation, _width, _height;
    private long _serial;
    private bool _opened;

    /// Called on the emulation thread after each new frame, for the window to pick it up.
    public Action? FrameReady;
    /// Why GPU presenting stopped, once it has.
    public string? Failed { get; private set; }
    public bool Active => Failed == null;

    /// `luid`: the compositor's graphics card (ICompositionGpuInterop.DeviceLuid).
    public GpuPresenter(byte[]? luid) => _luid = luid;

    // MARK: Emulation thread

    /// Copies the core's last frame into a free shared texture. False when it can't (then Failed says why, or there was no
    /// free texture this time and the frame is skipped).
    public bool Present(GlContext gl, int width, int height)
    {
        if (Failed != null) return false;
        try
        {
            if (!_opened)
            {
                _opened = true;
                _device = D3DShare.CreateDevice(_luid);
                if (_device == IntPtr.Zero) return Fail("no Direct3D 11 device");
                _interop = gl.OpenInterop(_device);
                if (_interop == IntPtr.Zero) return Fail("the OpenGL driver has no WGL_NV_DX_interop");
            }
            FreeReleased(gl);
            if (width != _width || height != _height || _targets.Count == 0)
            {
                lock (_lock)
                {
                    _retired.AddRange(_targets);
                    _targets = new List<Target>();
                }
                _generation++;
                _width = width;
                _height = height;
                var created = new List<Target>();
                for (var i = 0; i < Count; i++)
                {
                    if (!D3DShare.CreateSharedTexture(_device, width, height, out var texture, out var mutex, out var handle))
                        return Fail("couldn't make a shared texture");
                    var target = new Target { Texture = texture, Mutex = mutex, Handle = handle, Width = width, Height = height, Generation = _generation };
                    if (!gl.RegisterShared(_interop, texture, out target.GlHandle, out target.GlTexture, out target.GlFramebuffer))
                    {
                        D3DShare.Release(mutex);
                        D3DShare.Release(texture);
                        return Fail("the OpenGL driver couldn't use a shared texture");
                    }
                    created.Add(target);
                }
                lock (_lock) _targets = created;
            }

            Target? free;
            lock (_lock) free = _targets.Where(t => t.State == TargetState.Free).MinBy(t => t.Serial);
            if (free == null) return true; // the window is behind: this frame is skipped
            if (!D3DShare.Acquire(free.Mutex, free.AcquireKey, 100)) return true;
            var drawn = gl.BlitToShared(_interop, free.GlHandle, free.GlFramebuffer, width, height);
            D3DShare.ReleaseSync(free.Mutex, 1);
            if (!drawn) return Fail("couldn't lock a shared texture");
            lock (_lock)
            {
                free.AcquireKey = 1;
                free.State = TargetState.Ready;
                free.Serial = ++_serial;
            }
            FrameReady?.Invoke();
            return true;
        }
        catch (Exception error)
        {
            return Fail(error.Message);
        }
    }

    private bool Fail(string why)
    {
        Failed = why;
        Models.Log.Write("gpu presenter: " + why + "; reading frames back instead");
        return false;
    }

    /// Frees textures of earlier sizes that the window no longer uses.
    private void FreeReleased(GlContext gl)
    {
        List<Target> done;
        lock (_lock)
        {
            done = _retired.Where(t => _releasedGenerations.Contains(t.Generation)).ToList();
            foreach (var target in done) _retired.Remove(target);
        }
        foreach (var target in done) Destroy(gl, target);
    }

    private void Destroy(GlContext? gl, Target target)
    {
        try { gl?.UnregisterShared(_interop, target.GlHandle, target.GlTexture, target.GlFramebuffer); } catch { }
        D3DShare.Release(target.Mutex);
        D3DShare.Release(target.Texture);
    }

    /// Frees everything; on the emulation thread with the GL context current, before it goes.
    public void Dispose(GlContext? gl)
    {
        lock (_lock)
        {
            foreach (var target in _targets.Concat(_retired)) Destroy(gl, target);
            _targets.Clear();
            _retired.Clear();
        }
        if (_interop != IntPtr.Zero) { try { gl?.CloseInterop(_interop); } catch { } _interop = IntPtr.Zero; }
        D3DShare.Release(_device);
        _device = IntPtr.Zero;
        Failed ??= "closed";
    }

    // MARK: Window thread

    /// The newest frame, now the window's to show; older unshown frames go back to the core's thread.
    public Target? TakeLatest()
    {
        lock (_lock)
        {
            var latest = _targets.Where(t => t.State == TargetState.Ready).MaxBy(t => t.Serial);
            if (latest == null) return null;
            foreach (var target in _targets)
                if (target.State == TargetState.Ready && target != latest) target.State = TargetState.Free; // key stays 1
            latest.State = TargetState.Showing;
            return latest;
        }
    }

    /// The compositor has copied `target` (and released key 0), or gave up on it (`shown` false: key still 1).
    public void Shown(Target target, bool shown)
    {
        lock (_lock)
        {
            target.AcquireKey = shown ? 0UL : 1UL;
            target.State = TargetState.Free;
        }
    }

    /// The window has dropped every texture of `generation` (an earlier size).
    public void ReleaseGeneration(int generation)
    {
        lock (_lock) _releasedGenerations.Add(generation);
    }

    public int Generation
    {
        get { lock (_lock) return _generation; }
    }
}
