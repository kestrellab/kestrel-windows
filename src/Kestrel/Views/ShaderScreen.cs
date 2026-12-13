using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Kestrel.Models;
using SkiaSharp;
using System.Threading;

namespace Kestrel.Views;

/// The CRT and LCD looks as shaders on the graphics card, drawn from the console's own pixels: a CRT's scanlines grow
/// with the brightness of the line (bright lines bloom into the gap, dark ones stay thin), with an aperture grille and
/// darker corners; an LCD shows the gap between its cells. It covers the plain picture underneath, which still shows if
/// the window's renderer can't run shaders. GPU cores keep the overlay (ScreenEffectOverlay): their picture never
/// passes through here.
public sealed class ShaderScreen : Control
{
    private ScreenEffect _effect;
    private Frame? _frame;
    // The picture before it: Soft LCD's trail.
    private Frame? _previous;
    private bool _dim;

    public ShaderScreen() => IsHitTestVisible = false;

    /// The shader compiled (on first use; a failure is logged once and the overlay takes over).
    public static bool Available => Effect.Value != null;

    /// The looks drawn here; the others stay with the overlay.
    public static bool Handles(ScreenEffect effect) =>
        effect is ScreenEffect.crt or ScreenEffect.lcd or ScreenEffect.gameBoyGreen or ScreenEffect.softLCD or ScreenEffect.arcadeCRT
        && Environment.GetEnvironmentVariable("KESTREL_SHADER") != "0";

    public ScreenEffect Look
    {
        get => _effect;
        set { if (_effect == value) return; _effect = value; IsVisible = value != ScreenEffect.none; InvalidateVisual(); }
    }

    /// Game Boy family: unlit screens, whose mid-tones the games were drawn darker for.
    public void SetSystem(GameSystem system) => _dim = system is GameSystem.gb or GameSystem.gbc or GameSystem.gba;

    /// The newest picture, in the core's own pixels (BGRA, one uint each); called with the core's frame lock held.
    public unsafe void Push(uint[] pixels, int width, int height)
    {
        if (_effect == ScreenEffect.none || width <= 0 || height <= 0) return;
        SKImage? image;
        fixed (uint* data = pixels)
            image = SKImage.FromPixelCopy(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque), (IntPtr)data, width * 4);
        if (image == null) return;
        _previous?.Release();
        _previous = _frame;
        _frame = new Frame(image);
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _frame?.Release();
        _frame = null;
        _previous?.Release();
        _previous = null;
    }

    public override void Render(DrawingContext context)
    {
        if (_effect == ScreenEffect.none || _frame == null || Bounds.Width < 1 || Bounds.Height < 1 || Effect.Value == null)
        {
            Note($"not drawn (look {_effect}, picture {(_frame == null ? "none" : "ready")}, {Bounds.Width:0}x{Bounds.Height:0})");
            return;
        }
        var previous = _effect == ScreenEffect.softLCD && _previous != null ? _previous : _frame;
        _frame.AddRef();
        previous.AddRef();
        var mode = _effect switch
        {
            ScreenEffect.crt => 1, ScreenEffect.gameBoyGreen => 3, ScreenEffect.softLCD => 4, ScreenEffect.arcadeCRT => 5, _ => 2,
        };
        context.Custom(new Draw(new Rect(Bounds.Size), _frame, previous, mode, _dim ? 1 : 0));
    }

    /// A picture shared by the window (until the next one) and the draws still queued for the render thread.
    private sealed class Frame(SKImage image)
    {
        private int _refs = 1;
        public SKImage Image { get; } = image;
        public void AddRef() => Interlocked.Increment(ref _refs);
        public void Release() { if (Interlocked.Decrement(ref _refs) == 0) Image.Dispose(); }
    }

    private static string? _noted;
    private static void Note(string state)
    {
        if (_noted == state) return;
        _noted = state;
        Log.Write("shader: " + state);
    }

    private sealed class Draw(Rect bounds, Frame frame, Frame previous, float mode, float dim) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { frame.Release(); previous.Release(); }

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature || Effect.Value is not { } effect) { Note("no Skia canvas"); return; }
            using var lease = feature.Lease();
            // Only on the graphics card: Skia's software path can't run these shaders (it stopped the app in a test
            // capture); there the plain picture underneath shows.
            if (lease.GrContext == null) { Note("software canvas; plain picture"); return; }
            var canvas = lease.SkCanvas;
            Note("drawing on the graphics card, " + canvas.TotalMatrix.ScaleX.ToString("0.##") + "x");
            var image = frame.Image;
            using var source = image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp);
            using var before = previous.Image.Width == image.Width && previous.Image.Height == image.Height
                ? previous.Image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp) : image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp);
            var uniforms = new SKRuntimeEffectUniforms(effect)
            {
                ["source"] = new[] { (float)image.Width, (float)image.Height },
                ["size"] = new[] { (float)bounds.Width, (float)bounds.Height },
                ["pixel"] = Math.Max(0.5f, canvas.TotalMatrix.ScaleX),
                ["mode"] = mode,
                ["dim"] = dim,
            };
            var children = new SKRuntimeEffectChildren(effect) { ["image"] = source, ["prev"] = before };
            using var shader = effect.ToShader(true, uniforms, children);
            if (shader == null) { Note("the shader couldn't be made"); return; }
            using var paint = new SKPaint { Shader = shader };
            canvas.DrawRect(SKRect.Create(0, 0, (float)bounds.Width, (float)bounds.Height), paint);
        }
    }

    // MARK: The shader

    // Written once; SAMPLE and CHILD are filled in for the Skia the app runs on (the child shader's keyword and the
    // sampling call changed between Skia versions), and FETCH[t] reads the console pixel t. The app's Skia can't sample
    // a child inside a helper function (the GPU program fails to build), so every read is in main.
    private const string Source = """
        CHILD image;
        CHILD prev;
        uniform float2 source;  // the console's pixels
        uniform float2 size;    // the drawn size
        uniform float pixel;    // screen pixels per unit of size
        uniform float mode;     // 1 CRT, 2 LCD, 3 Game Boy green, 4 Soft LCD, 5 Arcade CRT
        uniform float dim;      // Game Boy mid-tones

        // The older Skia lacks smoothstep, fract and mod.
        float ease(float a, float b, float x) { float t = clamp((x - a) / (b - a), 0.0, 1.0); return t * t * (3.0 - 2.0 * t); }

        // One console line's light at distance d (in lines) from its centre: wider for brighter lines.
        float3 beam(float3 a, float3 b, float fx, float d, float hard) {
            float3 c = mix(a, b, fx);
            c = c * c;
            float l = max(max(c.r, c.g), c.b);
            float sigma = mix(0.2, 0.42, l) * hard;
            return c * exp(-d * d / (2.0 * sigma * sigma)) / (sigma * 2.5066);
        }

        // Texel's LCD line shape: how much of a cell's light shows at distance q (0 centre, 0.5 edge) with strength k.
        float cellLine(float2 q, float k) { float y = max(q.x, q.y); y = y * y; float yy = y * y; return clamp(1.0 - k * (yy - 2.7 * yy * y), 0.0, 1.0); }

        // The original Game Boy's four greens, darkest to lightest, along a colour's brightness.
        float3 dmg(float3 c) {
            float level = clamp(dot(c, float3(0.299, 0.587, 0.114)), 0.0, 1.0) * 3.0;
            float3 a = float3(0.059, 0.220, 0.059);
            float3 b = float3(0.188, 0.384, 0.188);
            float3 d = float3(0.545, 0.675, 0.059);
            float3 e = float3(0.608, 0.737, 0.059);
            if (level < 1.0) return mix(a, b, level);
            if (level < 2.0) return mix(b, d, level - 1.0);
            return mix(d, e, min(level - 2.0, 1.0));
        }

        half4 main(float2 p) {
            float2 uv = p / size;
            float visible = 1.0;
            if (mode > 4.5) {
                // Arcade CRT: a deeper curve, black beyond it and its rounded corners.
                float2 c = uv * 2.0 - float2(1.0);
                c = c * float2(1.0 + c.y * c.y * 0.06, 1.0 + c.x * c.x * 0.08);
                uv = c * 0.5 + float2(0.5);
                float2 inside = min(uv, float2(1.0) - uv) * size * pixel;
                float radius = 0.035 * min(size.x, size.y) * pixel;
                float2 r = max(float2(radius) - inside, float2(0.0));
                visible = clamp(min(min(inside.x, inside.y), radius - length(r)) + 0.5, 0.0, 1.0);
                uv = clamp(uv, float2(0.0), float2(1.0));
            }
            float2 s = uv * source;
            float3 col;
            float cells = min(size.x * pixel / source.x, size.y * pixel / source.y);
            if (mode > 2.5 && mode < 3.5) {
                // Game Boy green: each cell's shade of green, the gaps the screen's lightest green.
                float2 t = floor(s);
                float w = cellLine(abs(s - t - float2(0.5)), 14.0 * ease(2.0, 4.0, cells));
                col = mix(float3(0.608, 0.737, 0.059) * 0.97, dmg(FETCH[t]), w);
            } else if (mode > 3.5 && mode < 4.5) {
                // Soft LCD: a little soft between dots, the frame before left as a trail, a light grid over it.
                float2 t = floor(s);
                float2 b = floor(s - float2(0.5));
                float2 f = s - float2(0.5) - b;
                float3 now = mix(FETCH[t], mix(mix(FETCH[b], FETCH[float2(b.x + 1.0, b.y)], f.x), mix(FETCH[float2(b.x, b.y + 1.0)], FETCH[float2(b.x + 1.0, b.y + 1.0)], f.x), f.y), 0.3);
                float3 was = mix(PREV[t], mix(mix(PREV[b], PREV[float2(b.x + 1.0, b.y)], f.x), mix(PREV[float2(b.x, b.y + 1.0)], PREV[float2(b.x + 1.0, b.y + 1.0)], f.x), f.y), 0.3);
                col = mix(now, was, 0.42);
                col *= cellLine(abs(s - t - float2(0.5)), 9.0 * ease(2.0, 4.0, cells));
                if (dim > 0.5) col *= float3(0.6) + 0.4 * col;
            } else if (mode < 1.5 || mode > 4.5) {
                float arcade = mode > 4.5 ? 1.0 : 0.0;
                float hard = mix(1.0, 0.72, arcade);
                // CRT, worked in (roughly) linear light.
                float lines = size.y * pixel / source.y;   // screen pixels a console line covers
                float2 base = floor(s - float2(0.5));
                float fx = ease(0.2, 0.8, s.x - 0.5 - base.x);
                float d = s.y - 0.5 - base.y;
                if (lines >= 2.0) {
                    col = beam(FETCH[float2(base.x, base.y - 1.0)], FETCH[float2(base.x + 1.0, base.y - 1.0)], fx, d + 1.0, hard)
                        + beam(FETCH[base], FETCH[float2(base.x + 1.0, base.y)], fx, d, hard)
                        + beam(FETCH[float2(base.x, base.y + 1.0)], FETCH[float2(base.x + 1.0, base.y + 1.0)], fx, d - 1.0, hard)
                        + beam(FETCH[float2(base.x, base.y + 2.0)], FETCH[float2(base.x + 1.0, base.y + 2.0)], fx, d - 2.0, hard);
                } else {
                    float row = floor(s.y);
                    float3 c = mix(FETCH[float2(base.x, row)], FETCH[float2(base.x + 1.0, row)], fx);
                    col = c * c;
                }
                // Aperture grille: one screen pixel of each colour.
                float column = floor(p.x * pixel);
                float m = column - 3.0 * floor(column / 3.0);
                float low = mix(0.72, 0.45, arcade);
                float3 mask = m < 1.0 ? float3(1.0, low, low) : (m < 2.0 ? float3(low, 1.0, low) : float3(low, low, 1.0));
                col *= mask * mix(1.22, 1.55, arcade);
                // Darker corners; an arcade tube's edges darker still.
                float2 v = uv * (float2(1.0) - uv);
                float glass = clamp(v.x * v.y * 16.0, 0.0, 1.0);
                col *= arcade > 0.5 ? mix(0.55, 1.0, pow(glass, 0.25)) : pow(glass, 0.18);
                col = sqrt(clamp(col, float3(0.0), float3(1.0))) * visible;
            } else {
                // LCD: each console pixel a cell, with a thin gap around it.
                float2 t = floor(s);
                col = FETCH[t];
                float cell = min(size.x * pixel / source.x, size.y * pixel / source.y);
                if (cell >= 2.5) {
                    float2 f = s - t;
                    float edge = 1.2 / cell;
                    float g = min(ease(0.0, edge, f.x) * ease(0.0, edge, 1.0 - f.x), ease(0.0, edge, f.y) * ease(0.0, edge, 1.0 - f.y));
                    col *= mix(0.7, 1.0, g);
                }
                if (dim > 0.5) col = col * float3(0.93, 0.97, 0.9);
            }
            return half4(half3(col), 1.0);
        }
        """;

    private static readonly Lazy<SKRuntimeEffect?> Effect = new(Compile);

    private static SKRuntimeEffect? Compile()
    {
        var errors = new List<string>();
        foreach (var (child, sample) in new[]
        {
            ("uniform shader", "image.eval"),
            ("uniform shader", "sample(image, "),
            ("in shader", "sample(image, "),
        })
        {
            var text = System.Text.RegularExpressions.Regex.Replace(Source, @"FETCH\[(.*?)\]", "float3(SAMPLE(clamp($1, float2(0.0), source - float2(1.0)) + float2(0.5)).rgb)");
            text = System.Text.RegularExpressions.Regex.Replace(text, @"PREV\[(.*?)\]", "float3(BEFORE(clamp($1, float2(0.0), source - float2(1.0)) + float2(0.5)).rgb)")
                .Replace("CHILD", child).Replace("SAMPLE(", sample.EndsWith(' ') ? sample : sample + "(")
                .Replace("BEFORE(", (sample.EndsWith(' ') ? sample : sample + "(").Replace("image", "prev"));
            try
            {
                var effect = SKRuntimeEffect.Create(text, out var error);
                if (effect != null)
                {
                    Log.Write($"shader: screen effects ready ({child}, {sample.Trim().TrimEnd('(', ',')})");
                    return effect;
                }
                errors.Add(error);
            }
            catch (Exception exception)
            {
                errors.Add(exception.Message);
            }
        }
        Log.Write("shader: couldn't compile; the overlay draws the looks instead: " + string.Join(" | ", errors.Select(e => e.Replace('\n', ' '))));
        return null;
    }
}
