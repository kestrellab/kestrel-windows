using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Views;

/// The picture of a GPU core, straight from the graphics card: frames arrive as shared Direct3D textures (GpuPresenter)
/// and the compositor shows them, so they never pass through the CPU. Ready raises once the compositor can do this; until
/// then (or if it can't) the player shows the read-back picture as before.
public sealed class GpuScreen : Control
{
    private Compositor? _compositor;
    private CompositionSurfaceVisual? _visual;
    private CompositionDrawingSurface? _surface;
    private ICompositionGpuInterop? _interop;
    private readonly Dictionary<GpuPresenter.Target, ICompositionImportedGpuImage> _imported = new();
    private readonly Dictionary<GpuPresenter.Target, int> _pending = new();
    private readonly Action _update;
    private bool _queued;
    private int _shownGeneration;

    public GpuPresenter? Presenter { get; private set; }
    /// The presenter, once the compositor supports shared textures (on the window's thread).
    public event Action<GpuPresenter>? Ready;
    /// The first frame has been shown.
    public event Action? FirstFrame;
    private bool _firstShown;

    public GpuScreen()
    {
        _update = Update;
        IsHitTestVisible = false;
    }

    protected override async void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_compositor != null) return;
        try
        {
            _compositor = ElementComposition.GetElementVisual(this)?.Compositor;
            if (_compositor == null) return;
            _interop = await _compositor.TryGetCompositionGpuInterop();
            if (_interop == null || !_interop.SupportedImageHandleTypes.Contains(KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureGlobalSharedHandle)
                || _interop.GetSynchronizationCapabilities(KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureGlobalSharedHandle)
                    .HasFlag(CompositionGpuImportedImageSynchronizationCapabilities.KeyedMutex) == false)
            {
                Log.Write("gpu presenter: the window's renderer can't share textures; reading frames back");
                return;
            }
            _surface = _compositor.CreateDrawingSurface();
            _visual = _compositor.CreateSurfaceVisual();
            _visual.Surface = _surface;
            _visual.Size = new Vector(Bounds.Width, Bounds.Height);
            ElementComposition.SetElementChildVisual(this, _visual);
            Presenter = new GpuPresenter(_interop.DeviceLuid);
            Presenter.FrameReady = () => Dispatcher.UIThread.Post(Queue, DispatcherPriority.Render);
            Ready?.Invoke(Presenter);
        }
        catch (Exception error)
        {
            Log.Write("gpu presenter: " + error.Message);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty && _visual != null) _visual.Size = new Vector(Bounds.Width, Bounds.Height);
    }

    private void Queue()
    {
        if (_queued || _compositor == null) return;
        _queued = true;
        _compositor.RequestCompositionUpdate(_update);
    }

    private void Update()
    {
        _queued = false;
        if (Presenter == null || _surface == null || _interop == null || _visual == null) return;
        var target = Presenter.TakeLatest();
        if (target == null) return;
        _visual.Size = new Vector(Bounds.Width, Bounds.Height);
        try
        {
            if (!_imported.TryGetValue(target, out var image))
            {
                image = _interop.ImportImage(
                    new PlatformHandle(target.Handle, KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureGlobalSharedHandle),
                    new PlatformGraphicsExternalImageProperties
                    {
                        Width = target.Width, Height = target.Height, Format = PlatformGraphicsExternalImageFormat.R8G8B8A8UNorm,
                    });
                _imported[target] = image;
            }
            _pending[target] = _pending.GetValueOrDefault(target) + 1;
            if (target.Generation > _shownGeneration) _shownGeneration = target.Generation;
            _surface.UpdateWithKeyedMutexAsync(image, 1, 0).ContinueWith(task =>
            {
                Presenter.Shown(target, !task.IsFaulted && !task.IsCanceled);
                if (task.IsFaulted) Log.Write("gpu presenter: " + task.Exception?.GetBaseException().Message);
                Dispatcher.UIThread.Post(() => Finished(target));
            });
            if (!_firstShown)
            {
                _firstShown = true;
                FirstFrame?.Invoke();
            }
        }
        catch (Exception error)
        {
            Presenter.Shown(target, false);
            Log.Write("gpu presenter: " + error.Message);
        }
    }

    /// After a frame is shown: drops textures of earlier sizes once nothing is waiting on them.
    private void Finished(GpuPresenter.Target target)
    {
        if (_pending.TryGetValue(target, out var count))
        {
            if (count <= 1) _pending.Remove(target);
            else _pending[target] = count - 1;
        }
        if (Presenter == null) return;
        var old = _imported.Keys.Where(t => t.Generation < _shownGeneration && !_pending.ContainsKey(t)).ToList();
        foreach (var stale in old)
        {
            _ = _imported[stale].DisposeAsync();
            _imported.Remove(stale);
        }
        if (!_pending.Keys.Any(t => t.Generation < _shownGeneration))
            for (var generation = 1; generation < _shownGeneration; generation++) Presenter.ReleaseGeneration(generation);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        foreach (var image in _imported.Values) _ = image.DisposeAsync();
        _imported.Clear();
        _surface?.Dispose();
    }
}
