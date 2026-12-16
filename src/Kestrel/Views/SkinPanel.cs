using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Kestrel.Models;

namespace Kestrel.Views;

/// Skin pictures, PNG or PDF (drawn by Windows' own PDF renderer, PdfPages, with its see-through parts kept clear).
public static class SkinImages
{
    private static readonly Dictionary<string, Task<Bitmap?>> Previews = new();

    /// A small picture for Settings' list, kept while the app runs.
    public static Task<Bitmap?> PreviewAsync(string path, int width)
    {
        var key = path + "|" + width;
        lock (Previews)
        {
            if (!Previews.TryGetValue(key, out var task)) Previews[key] = task = LoadAsync(path, width);
            return task;
        }
    }

    /// The picture `width` pixels across (a PNG larger than that is shown whole).
    public static async Task<Bitmap?> LoadAsync(string path, int width)
    {
        try
        {
            if (Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                using var pdf = await PdfPages.OpenAsync(path);
                var png = await pdf.RenderAsync(0, width, transparent: true);
                return png == null ? null : new Bitmap(new MemoryStream(png));
            }
            return await Task.Run(() =>
            {
                if (width >= 1024) return new Bitmap(path);
                using var stream = File.OpenRead(path);
                return Bitmap.DecodeToWidth(stream, width, BitmapInterpolationMode.HighQuality);
            });
        }
        catch (Exception error)
        {
            Log.Write($"skins: {Path.GetFileName(path)}: {error.Message}");
            return null;
        }
    }
}

/// A Delta skin round the game (SkinStore.Chosen): the skin's picture fitted to the window, and the game in the skin's
/// screen. A DS skin with two screens shows each of the DS's screens in its own place, cut from the core's picture (the
/// iPhone's DSScreen crops) when the screens are stacked or side by side; otherwise the whole picture goes in the space
/// both take. A skin without a screen is drawn over the game, see-through, as the iPhone does. A click on one of the
/// skin's buttons presses that game button; the keyboard and controllers work as always. Only built when a console has
/// a skin chosen, so games without one draw exactly as before (BezelPanel).
public sealed class SkinPanel : Panel
{
    private readonly Control _content;
    private readonly DeltaSkin.Layout _layout;
    private readonly Image _art = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    private readonly SkinScreen[] _screens;
    private readonly Rect? _screenRect;
    private readonly bool _artOver;
    private readonly Dictionary<int, HashSet<int>> _held = new();

    public DeltaSkin Skin { get; }
    public bool HasButtons => _layout.Items.Length > 0;

    /// A game button (libretro joypad id) pressed or let go by a click on the skin.
    public Action<int, bool>? SetButton;
    /// One of the skin's own buttons (the menu, fast-forward, rewind) pressed or let go.
    public Action<DeltaSkin.SkinAction, bool>? SetAction;

    private const int ActionBase = 100;

    private SkinPanel(DeltaSkin skin, DeltaSkin.Layout layout, Control content, Func<Bitmap?>? frame, (bool SideBySide, bool Swapped)? dsPicture, bool smooth)
    {
        Skin = skin;
        _layout = layout;
        _content = content;
        // Clicks anywhere on the skin reach it (and go on to the window as before).
        Background = Brushes.Transparent;
        if (layout.DSScreens.Length == 2 && dsPicture is { } ds && frame != null)
        {
            _screens = layout.DSScreens.Select(screen => new SkinScreen(frame, screen, screen.Crop(ds.SideBySide, ds.Swapped), smooth)).ToArray();
            // The core's whole picture stays laid out, unseen, under the touch screen: the mouse is measured against it.
            content.Opacity = 0;
        }
        else
        {
            _screens = Array.Empty<SkinScreen>();
            _screenRect = layout.ScreenFrame;
            if (layout.DSScreens.Length > 0)
                _screenRect = layout.DSScreens.Select(s => s.Output).Aggregate((a, b) => a.Union(b));
        }
        _artOver = _screens.Length == 0 && _screenRect == null;
        if (_artOver)
        {
            _art.Opacity = 0.7;
            Children.Add(content);
            Children.Add(_art);
        }
        else
        {
            if (layout.Translucent) _art.Opacity = 0.7;
            Children.Add(_art);
            Children.Add(content);
            foreach (var screen in _screens) Children.Add(screen);
        }
        PointerPressed += (_, e) => Track(e, e.GetCurrentPoint(this).Properties.IsLeftButtonPressed);
        PointerMoved += (_, e) => { if (_held.ContainsKey(e.Pointer.Id)) Track(e, e.GetCurrentPoint(this).Properties.IsLeftButtonPressed); };
        PointerReleased += (_, e) => Track(e, false);
        PointerCaptureLost += (_, e) => Apply(e.Pointer.Id, new HashSet<int>());
    }

    /// The skin chosen for the game's console, or null for Default. `frame` is the core's picture when the player
    /// copies it each frame (not a GPU core's shared picture): only then can a DS skin cut the two screens out of it.
    public static SkinPanel? For(Game game, GamePreferences prefs, Control content, Func<Bitmap?>? frame, bool smooth, PixelSize screen)
    {
        if (SkinStore.Chosen(game.System) is not DeltaSkin skin || skin.PlayLayout is not DeltaSkin.Layout layout) return null;
        (bool, bool)? ds = null;
        if (game.System == GameSystem.nds && DualScreens.For(prefs, GameSystem.nds) is var arrangement
            && arrangement is DualScreens.Stacked or DualScreens.SideBySide)
            ds = (arrangement == DualScreens.SideBySide, prefs.DsSwapScreens);
        var panel = new SkinPanel(skin, layout, content, frame, ds, smooth);
        Log.Write($"skins: {skin.Name} ({layout.Key}, {layout.MappingSize.Width}x{layout.MappingSize.Height}, "
            + (panel._screens.Length == 2 ? "two DS screens" : panel._screenRect is Rect r ? $"screen {r.Width}x{r.Height} at {r.X},{r.Y}" : "drawn over the game") + ")");
        // Drawn at the size it takes on this screen.
        var scale = Math.Min(Math.Max(screen.Width, 640) / layout.MappingSize.Width, Math.Max(screen.Height, 480) / layout.MappingSize.Height);
        var width = (int)Math.Clamp(Math.Ceiling(layout.MappingSize.Width * scale), 256, 4096);
        _ = panel.LoadArtAsync(width);
        return panel;
    }

    private async Task LoadArtAsync(int width)
    {
        var bitmap = await SkinImages.LoadAsync(_layout.Image, width);
        Dispatcher.UIThread.Post(() =>
        {
            if (bitmap == null) Log.Write($"skins: {Path.GetFileName(_layout.Image)} couldn't be drawn");
            _art.Source = bitmap;
        });
    }

    /// The core's picture changed: the DS screens draw it again.
    public void FrameChanged()
    {
        foreach (var screen in _screens) screen.InvalidateVisual();
    }

    // MARK: Layout

    private double _scale = 1;
    private Point _origin;

    private Rect Place(Rect mapped) => new(_origin.X + mapped.X * _scale, _origin.Y + mapped.Y * _scale, mapped.Width * _scale, mapped.Height * _scale);

    protected override Size ArrangeOverride(Size finalSize)
    {
        var mapping = _layout.MappingSize;
        // The skin keeps its proportions, as large as the window allows, in the middle.
        _scale = Math.Min(finalSize.Width / mapping.Width, finalSize.Height / mapping.Height);
        _origin = new Point((finalSize.Width - mapping.Width * _scale) / 2, (finalSize.Height - mapping.Height * _scale) / 2);
        _art.Arrange(Place(new Rect(mapping)));
        if (_screens.Length == 2)
        {
            foreach (var screen in _screens) screen.Arrange(Place(screen.Output));
            var touch = _layout.DSScreens.FirstOrDefault(s => s.IsTouchScreen) ?? _layout.DSScreens[1];
            _content.Arrange(Place(touch.Output));
        }
        else _content.Arrange(_screenRect is Rect screen ? Place(screen) : new Rect(finalSize));
        return finalSize;
    }

    /// Where the mouse is in the core's picture, for the DS's touch screen when the two screens are cut apart: a point
    /// in the unseen whole picture's space (`picture`, the size it is laid out at). Null when the picture is shown whole.
    public Point? PicturePoint(PointerEventArgs e, Size picture)
    {
        if (_screens.Length != 2) return null;
        var touch = _screens.FirstOrDefault(s => s.IsTouch) ?? _screens[1];
        if (touch.Shown is not Rect shown || shown.Width <= 0 || shown.Height <= 0) return new Point(-1, -1);
        var at = e.GetPosition(touch);
        double fx = (at.X - shown.X) / shown.Width, fy = (at.Y - shown.Y) / shown.Height;
        if (fx is < 0 or > 1 || fy is < 0 or > 1) return new Point(-1, -1);
        var crop = touch.Crop;
        return new Point((crop.X + fx * crop.Width) * picture.Width, (crop.Y + fy * crop.Height) * picture.Height);
    }

    // MARK: Buttons

    private void Track(PointerEventArgs e, bool down)
    {
        var held = new HashSet<int>();
        if (down && _scale > 0)
        {
            var at = e.GetPosition(this);
            var point = new Point((at.X - _origin.X) / _scale, (at.Y - _origin.Y) / _scale);
            foreach (var item in _layout.Items)
            {
                if (!item.HitFrame.Contains(point)) continue;
                switch (item.Target.Kind)
                {
                    case DeltaSkin.TargetKind.buttons:
                        held.UnionWith(item.Target.Buttons);
                        break;
                    case DeltaSkin.TargetKind.dpad:
                        // Out from the d-pad's middle: a third of the way to an edge presses that direction (diagonals too).
                        var frame = item.Frame;
                        double dx = (point.X - frame.Center.X) / Math.Max(1, frame.Width / 2), dy = (point.Y - frame.Center.Y) / Math.Max(1, frame.Height / 2);
                        if (dy < -0.33) held.Add(4);
                        if (dy > 0.33) held.Add(5);
                        if (dx < -0.33) held.Add(6);
                        if (dx > 0.33) held.Add(7);
                        break;
                    case DeltaSkin.TargetKind.action:
                        held.Add(ActionBase + (int)item.Target.Action);
                        break;
                }
            }
        }
        Apply(e.Pointer.Id, held);
    }

    private void Apply(int pointer, HashSet<int> now)
    {
        var before = _held.TryGetValue(pointer, out var was) ? was : new HashSet<int>();
        foreach (var id in before.Except(now)) Send(id, false);
        foreach (var id in now.Except(before)) Send(id, true);
        if (now.Count == 0) _held.Remove(pointer);
        else _held[pointer] = now;
    }

    private void Send(int id, bool pressed)
    {
        if (id >= ActionBase) SetAction?.Invoke((DeltaSkin.SkinAction)(id - ActionBase), pressed);
        else SetButton?.Invoke(id, pressed);
    }

    /// Lets go of everything the mouse holds (the game paused or the window lost focus).
    public void ReleaseAll()
    {
        foreach (var pointer in _held.Keys.ToList()) Apply(pointer, new HashSet<int>());
    }

    /// One of a DS skin's screens: its part of the core's picture, in proportion, in the middle of the skin's place for it.
    private sealed class SkinScreen : Control
    {
        private readonly Func<Bitmap?> _frame;
        public Rect Crop { get; }
        public Rect Output { get; }
        public bool IsTouch { get; }
        /// Where the picture was last drawn in this control.
        public Rect? Shown { get; private set; }

        public SkinScreen(Func<Bitmap?> frame, DeltaSkin.DSScreen screen, Rect crop, bool smooth)
        {
            _frame = frame;
            Crop = crop;
            Output = screen.Output;
            IsTouch = screen.IsTouchScreen;
            IsHitTestVisible = false;
            RenderOptions.SetBitmapInterpolationMode(this, smooth ? BitmapInterpolationMode.HighQuality : BitmapInterpolationMode.None);
        }

        public override void Render(DrawingContext context)
        {
            if (_frame() is not Bitmap bitmap) return;
            var size = bitmap.Size;
            var source = new Rect(Crop.X * size.Width, Crop.Y * size.Height, Crop.Width * size.Width, Crop.Height * size.Height);
            if (source.Width <= 0 || source.Height <= 0 || Bounds.Width <= 0 || Bounds.Height <= 0) return;
            var fit = Math.Min(Bounds.Width / source.Width, Bounds.Height / source.Height);
            var shown = new Rect((Bounds.Width - source.Width * fit) / 2, (Bounds.Height - source.Height * fit) / 2, source.Width * fit, source.Height * fit);
            Shown = shown;
            context.DrawImage(bitmap, source, shown);
        }
    }
}
