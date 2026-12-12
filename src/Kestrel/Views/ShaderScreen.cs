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
    private bool _dim;

    public ShaderScreen() => IsHitTestVisible = false;

    /// The shader compiled (on first use; a failure is logged once and the overlay takes over).
    public static bool Available => Effect.Value != null;

    /// The looks drawn here; the others stay with the overlay.
    public static bool Handles(ScreenEffect effect) =>
        effect is ScreenEffect.crt or ScreenEffect.lcd && Environment.GetEnvironmentVariable("KESTREL_SHADER") != "0";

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
        _frame?.Release();
        _frame = new Frame(image);
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _frame?.Release();
        _frame = null;
    }

    public override void Render(DrawingContext context)
    {
        if (_effect == ScreenEffect.none || _frame == null || Bounds.Width < 1 || Bounds.Height < 1 || Effect.Value == null)
        {
            Note($"not drawn (look {_effect}, picture {(_frame == null ? "none" : "ready")}, {Bounds.Width:0}x{Bounds.Height:0})");
            return;
        }
        _frame.AddRef();
        context.Custom(new Draw(new Rect(Bounds.Size), _frame, _effect == ScreenEffect.crt ? 1 : 2, _dim ? 1 : 0));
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

    private sealed class Draw(Rect bounds, Frame frame, float mode, float dim) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() => frame.Release();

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
            var uniforms = new SKRuntimeEffectUniforms(effect)
            {
                ["source"] = new[] { (float)image.Width, (float)image.Height },
                ["size"] = new[] { (float)bounds.Width, (float)bounds.Height },
                ["pixel"] = Math.Max(0.5f, canvas.TotalMatrix.ScaleX),
                ["mode"] = mode,
                ["dim"] = dim,
            };
            var children = new SKRuntimeEffectChildren(effect) { ["image"] = source };
            using var shader = effect.ToShader(true, uniforms, children);
            if (shader == null) { Note("the shader couldn't be made"); return; }
            using var paint = new SKPaint { Shader = shader };
            if (Environment.GetEnvironmentVariable("KESTREL_SHADER") == "red") { paint.Shader = null; paint.Color = SKColors.Red; }
            canvas.DrawRect(SKRect.Create(0, 0, (float)bounds.Width, (float)bounds.Height), paint);
        }
    }

    // MARK: The shader

    // Written once; SAMPLE and CHILD are filled in for the Skia the app runs on (the child shader's keyword and the
    // sampling call changed between Skia versions), and FETCH[t] reads the console pixel t. The app's Skia can't sample
    // a child inside a helper function (the GPU program fails to build), so every read is in main.
    private const string Source = """
        CHILD image;
        uniform float2 source;  // the console's pixels
        uniform float2 size;    // the drawn size
        uniform float pixel;    // screen pixels per unit of size
        uniform float mode;     // 1 CRT, 2 LCD
        uniform float dim;      // Game Boy mid-tones

        // The older Skia lacks smoothstep, fract and mod.
        float ease(float a, float b, float x) { float t = clamp((x - a) / (b - a), 0.0, 1.0); return t * t * (3.0 - 2.0 * t); }

        // One console line's light at distance d (in lines) from its centre: wider for brighter lines.
        float3 beam(float3 a, float3 b, float fx, float d) {
            float3 c = mix(a, b, fx);
            c = c * c;
            float l = max(max(c.r, c.g), c.b);
            float sigma = mix(0.2, 0.42, l);
            return c * exp(-d * d / (2.0 * sigma * sigma)) / (sigma * 2.5066);
        }

        half4 main(float2 p) {
            float2 uv = p / size;
            float2 s = uv * source;
            float3 col;
            if (mode < 1.5) {
                // CRT, worked in (roughly) linear light.
                float lines = size.y * pixel / source.y;   // screen pixels a console line covers
                float2 base = floor(s - float2(0.5));
                float fx = ease(0.2, 0.8, s.x - 0.5 - base.x);
                float d = s.y - 0.5 - base.y;
                if (lines >= 2.0) {
                    col = beam(FETCH[float2(base.x, base.y - 1.0)], FETCH[float2(base.x + 1.0, base.y - 1.0)], fx, d + 1.0)
                        + beam(FETCH[base], FETCH[float2(base.x + 1.0, base.y)], fx, d)
                        + beam(FETCH[float2(base.x, base.y + 1.0)], FETCH[float2(base.x + 1.0, base.y + 1.0)], fx, d - 1.0)
                        + beam(FETCH[float2(base.x, base.y + 2.0)], FETCH[float2(base.x + 1.0, base.y + 2.0)], fx, d - 2.0);
                } else {
                    float row = floor(s.y);
                    float3 c = mix(FETCH[float2(base.x, row)], FETCH[float2(base.x + 1.0, row)], fx);
                    col = c * c;
                }
                // Aperture grille: one screen pixel of each colour.
                float column = floor(p.x * pixel);
                float m = column - 3.0 * floor(column / 3.0);
                float3 mask = m < 1.0 ? float3(1.0, 0.72, 0.72) : (m < 2.0 ? float3(0.72, 1.0, 0.72) : float3(0.72, 0.72, 1.0));
                col *= mask * 1.22;
                // Darker corners.
                float2 v = uv * (float2(1.0) - uv);
                col *= pow(clamp(v.x * v.y * 16.0, 0.0, 1.0), 0.18);
                col = sqrt(clamp(col, float3(0.0), float3(1.0)));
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
            var text = System.Text.RegularExpressions.Regex.Replace(Source, @"FETCH\[(.*?)\]", "float3(SAMPLE(clamp($1, float2(0.0), source - float2(1.0)) + float2(0.5)).rgb)")
                .Replace("CHILD", child).Replace("SAMPLE(", sample.EndsWith(' ') ? sample : sample + "(");
            try
            {
                var effect = SKRuntimeEffect.Create(text, out var error);
                if (effect != null)
                {
                    Log.Write($"shader: CRT and LCD ready ({child}, {sample.Trim().TrimEnd('(', ',')})");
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
