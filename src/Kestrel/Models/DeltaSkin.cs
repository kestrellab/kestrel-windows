using System.Text.Json;

namespace Kestrel.Models;

/// A controller skin in the `.deltaskin` format (and Manic EMU's `.manicskin`, the same kind of zip): `info.json` and the
/// images it names, unpacked into the data folder's Skins folder (SkinStore). Read as the iPhone's DeltaSkin.swift reads
/// it: the console from gameTypeIdentifier, then each representation's image, mapping size, items and screens. On the PC
/// a skin is a frame round the game (SkinPanel): its picture fills the window and the game goes in its screen.
public sealed class DeltaSkin
{
    /// Something a skin button can do besides pressing a game button.
    public enum SkinAction { menu, quickSave, quickLoad, toggleFastForward, fastForward, rewind }

    public enum TargetKind { buttons, dpad, stick, action }

    /// What an item does: game buttons (libretro joypad ids, as the iPhone's RetroPad), the d-pad, a stick or an action.
    public sealed record Target(TargetKind Kind, int[] Buttons, int Stick = 0, SkinAction Action = SkinAction.menu);

    public sealed record Thumbstick(string Image, Size Size);

    public sealed record Item(Rect Frame, Rect HitFrame, Target Target, Thumbstick? Thumbstick);

    /// One of a DS skin's two screens: where it goes on the skin and which part of the 256 × 384 stacked picture it shows.
    public sealed record DSScreen(Rect Output, Rect Input)
    {
        public bool IsTouchScreen => Input.Y >= 192;

        /// The part of the core's picture this screen shows, in fractions of it. Delta skins address a 256 × 384 stacked
        /// picture; the PC's DS cores draw stacked or side by side, and with the screens swapped the touch screen comes first.
        public Rect Crop(bool sideBySide, bool swapped)
        {
            var second = IsTouchScreen != swapped;
            var y = Input.Y - (IsTouchScreen ? 192 : 0);
            return sideBySide
                ? new Rect(((second ? 256 : 0) + Input.X) / 512, y / 192, Input.Width / 512, Input.Height / 192)
                : new Rect(Input.X / 256, ((second ? 192 : 0) + y) / 384, Input.Width / 256, Input.Height / 384);
        }
    }

    public sealed record Layout(string Key, string Image, Size MappingSize, Item[] Items, Rect? ScreenFrame, DSScreen[] DSScreens, bool Translucent)
    {
        public bool Landscape => Key.EndsWith(".landscape", StringComparison.Ordinal);
    }

    public string Id { get; }
    public string Name { get; }
    public GameSystem[] Systems { get; }
    public string Folder { get; }
    /// Keyed "device.display.orientation", for example "iphone.edgeToEdge.portrait".
    public IReadOnlyDictionary<string, Layout> Layouts { get; }

    private DeltaSkin(string id, string name, GameSystem[] systems, string folder, Dictionary<string, Layout> layouts)
    {
        Id = id;
        Name = name;
        Systems = systems;
        Folder = folder;
        Layouts = layouts;
    }

    /// The best layout for an orientation, in the iPhone's order (iPhone, then iPad; edge to edge, standard, split view),
    /// then any other device's; null when the skin has none for that orientation.
    public Layout? LayoutFor(bool landscape)
    {
        var orientation = landscape ? "landscape" : "portrait";
        foreach (var device in new[] { "iphone", "ipad" })
            foreach (var display in new[] { "edgeToEdge", "standard", "splitView" })
                if (Layouts.TryGetValue($"{device}.{display}.{orientation}", out var layout)) return layout;
        return Layouts.Where(pair => pair.Key.EndsWith("." + orientation, StringComparison.Ordinal)).OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => pair.Value).FirstOrDefault();
    }

    /// The PC's layout: the landscape one if the skin has it, otherwise the portrait one.
    public Layout? PlayLayout => LayoutFor(landscape: true) ?? LayoutFor(landscape: false) ?? Layouts.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Value).FirstOrDefault();

    // MARK: Reading

    /// The consoles a gameTypeIdentifier names (its last part: "com.rileytestut.delta.game.gba" is the GBA).
    public static GameSystem[] SystemsFor(string gameType) => (gameType.ToLowerInvariant().Split('.').LastOrDefault() ?? "") switch
    {
        "gba" => new[] { GameSystem.gba },
        "gbc" => new[] { GameSystem.gbc, GameSystem.gb },
        "gb" => new[] { GameSystem.gb },
        "nes" => new[] { GameSystem.nes },
        "snes" => new[] { GameSystem.snes },
        "n64" => new[] { GameSystem.n64 },
        "ds" or "nds" => new[] { GameSystem.nds },
        "ps1" or "psx" => new[] { GameSystem.ps1 },
        "genesis" or "megadrive" or "md" => new[] { GameSystem.genesis },
        // Other consoles Manic EMU's skins (.manicskin) name. The PC has no 32X, so its skins aren't offered.
        "fds" => new[] { GameSystem.nes },
        "3ds" => new[] { GameSystem.n3ds },
        "psp" => new[] { GameSystem.psp },
        "ms" or "sms" or "mastersystem" => new[] { GameSystem.masterSystem },
        "gg" or "gamegear" => new[] { GameSystem.gameGear },
        "sg1000" or "sg" => new[] { GameSystem.sg1000 },
        "mcd" or "segacd" or "megacd" => new[] { GameSystem.segaCD },
        "ss" or "saturn" => new[] { GameSystem.saturn },
        "dc" or "dreamcast" => new[] { GameSystem.dreamcast },
        "pce" or "pcengine" or "tg16" => new[] { GameSystem.pcEngine },
        "ngp" or "ngpc" => new[] { GameSystem.ngp },
        "vb" or "virtualboy" => new[] { GameSystem.virtualBoy },
        _ => Array.Empty<GameSystem>(),
    };

    /// Every console a skin can be for, in the order Settings lists them.
    public static readonly GameSystem[] SkinSystems =
    {
        GameSystem.gba, GameSystem.gbc, GameSystem.gb, GameSystem.nes, GameSystem.snes, GameSystem.n64, GameSystem.nds, GameSystem.n3ds,
        GameSystem.ps1, GameSystem.psp, GameSystem.genesis, GameSystem.masterSystem, GameSystem.gameGear, GameSystem.sg1000, GameSystem.segaCD,
        GameSystem.saturn, GameSystem.dreamcast, GameSystem.pcEngine, GameSystem.ngp, GameSystem.virtualBoy,
    };

    private static double? Number(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;

    private static JsonElement? Child(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : null;

    private static Rect? RectFrom(JsonElement? value)
    {
        if (value is not { ValueKind: JsonValueKind.Object } d) return null;
        if (Number(d, "x") is not double x || Number(d, "y") is not double y || Number(d, "width") is not double w || Number(d, "height") is not double h) return null;
        return new Rect(x, y, Math.Max(0, w), Math.Max(0, h));
    }

    /// A file the skin names, only when it is inside the skin's own folder.
    private static string? Asset(string name, string folder)
    {
        try
        {
            var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var file = Path.GetFullPath(Path.Combine(root, name));
            return file.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(file) ? file : null;
        }
        catch (Exception) { return null; }
    }

    private static (double Top, double Left, double Bottom, double Right) Edges(JsonElement? value)
    {
        var d = value ?? default;
        return (Number(d, "top") ?? 0, Number(d, "left") ?? 0, Number(d, "bottom") ?? 0, Number(d, "right") ?? 0);
    }

    // libretro joypad ids (the iPhone's RetroPad): b, y, select, start, up, down, left, right, a, x, l, r, l2, r2, l3, r3.
    private const int B = 0, Y = 1, Select = 2, Start = 3, Up = 4, Down = 5, Left = 6, Right = 7, A = 8, X = 9, L = 10, R = 11, L2 = 12, R2 = 13, L3 = 14, R3 = 15;

    private static Target? TargetFor(JsonElement? inputs, GameSystem? system)
    {
        if (inputs is { ValueKind: JsonValueKind.Object } map)
        {
            if (!map.TryGetProperty("up", out var upValue) || upValue.ValueKind != JsonValueKind.String || !map.TryGetProperty("left", out _)) return null;
            var up = upValue.GetString()!.ToLowerInvariant();
            if (up.Contains("stick")) return new Target(TargetKind.stick, Array.Empty<int>(), up.Contains("right") ? 1 : 0);
            return new Target(TargetKind.dpad, Array.Empty<int>());
        }
        if (inputs is not { ValueKind: JsonValueKind.Array } list) return null;
        var names = list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToList();
        if (names.Count == 0) return null;
        if (Enum.TryParse<SkinAction>(names[0], ignoreCase: false, out var action) && Enum.IsDefined(action))
            return new Target(TargetKind.action, Array.Empty<int>(), Action: action);
        var buttons = new List<int>();
        foreach (var name in names)
        {
            int? button = null;
            if (system == GameSystem.n64)
                button = name switch
                {
                    "a" => B, "b" => Y, "z" => L2, "l" => Select, "r" => R2,
                    "cUp" or "c-up" => X, "cDown" or "c-down" => A, "cLeft" or "c-left" => L, "cRight" or "c-right" => R,
                    _ => null,
                };
            if (button == null && system == GameSystem.genesis)
                button = name switch { "a" => Y, "b" => B, "c" => A, "x" => L, "y" => X, "z" => R, _ => null };
            button ??= name switch
            {
                "a" or "circle" => A,
                "b" or "cross" => B,
                "x" or "triangle" => X,
                "y" or "square" => Y,
                "l2" => L2,
                "r2" => R2,
                "l3" => L3,
                "r3" => R3,
                "l" or "l1" => L,
                "r" or "r1" => R,
                "start" => Start,
                "select" => Select,
                "up" => Up,
                "down" => Down,
                "left" => Left,
                "right" => Right,
                _ => null,
            };
            if (button is int id) buttons.Add(id);
        }
        return buttons.Count == 0 ? null : new Target(TargetKind.buttons, buttons.ToArray());
    }

    /// Reads an unpacked skin folder. Returns null when `info.json` is missing or has no usable layout.
    public static DeltaSkin? Load(string folder)
    {
        try
        {
            var infoPath = Path.Combine(folder, "info.json");
            if (!File.Exists(infoPath)) return null;
            using var document = JsonDocument.Parse(File.ReadAllBytes(infoPath), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var info = document.RootElement;
            if (Child(info, "name") is not { ValueKind: JsonValueKind.String } nameValue
                || Child(info, "gameTypeIdentifier") is not { ValueKind: JsonValueKind.String } typeValue
                || Child(info, "representations") is not { ValueKind: JsonValueKind.Object } representations) return null;
            var systems = SystemsFor(typeValue.GetString()!);
            var system = systems.Length > 0 ? systems[0] : (GameSystem?)null;

            var layouts = new Dictionary<string, Layout>();
            foreach (var device in representations.EnumerateObject())
            {
                if (device.Value.ValueKind != JsonValueKind.Object) continue;
                foreach (var display in device.Value.EnumerateObject())
                {
                    if (display.Value.ValueKind != JsonValueKind.Object) continue;
                    foreach (var orientation in display.Value.EnumerateObject())
                    {
                        var layout = orientation.Value;
                        if (layout.ValueKind != JsonValueKind.Object || Child(layout, "assets") is not { ValueKind: JsonValueKind.Object } assets) continue;
                        var image = new[] { "resizable", "large", "medium", "small" }
                            .Select(key => Child(assets, key) is { ValueKind: JsonValueKind.String } file ? Asset(file.GetString()!, folder) : null)
                            .FirstOrDefault(path => path != null);
                        var mapping = Child(layout, "mappingSize");
                        if (image == null || mapping == null || Number(mapping.Value, "width") is not double mw || Number(mapping.Value, "height") is not double mh
                            || mw <= 0 || mh <= 0) continue;
                        var shared = Edges(Child(layout, "extendedEdges"));
                        var items = new List<Item>();
                        if (Child(layout, "items") is { ValueKind: JsonValueKind.Array } itemList)
                            foreach (var item in itemList.EnumerateArray())
                            {
                                if (RectFrom(Child(item, "frame")) is not Rect frame || TargetFor(Child(item, "inputs"), system) is not Target target) continue;
                                // Extended edges enlarge the touch area beyond the drawn button.
                                var own = Child(item, "extendedEdges") ?? default;
                                double top = Number(own, "top") ?? shared.Top, bottom = Number(own, "bottom") ?? shared.Bottom;
                                double left = Number(own, "left") ?? shared.Left, right = Number(own, "right") ?? shared.Right;
                                var grown = new Rect(frame.X - left, frame.Y - top, frame.Width + left + right, frame.Height + top + bottom);
                                Thumbstick? cap = null;
                                if (Child(item, "thumbstick") is { ValueKind: JsonValueKind.Object } spec && Child(spec, "name") is { ValueKind: JsonValueKind.String } capName
                                    && Asset(capName.GetString()!, folder) is string capFile && Number(spec, "width") is double cw && Number(spec, "height") is double ch && cw > 0 && ch > 0)
                                    cap = new Thumbstick(capFile, new Size(cw, ch));
                                items.Add(new Item(frame, grown, target, cap));
                            }
                        var screens = Child(layout, "screens") is { ValueKind: JsonValueKind.Array } screenList ? screenList.EnumerateArray().ToList() : new List<JsonElement>();
                        var screen = RectFrom(Child(layout, "gameScreenFrame")) ?? (screens.Count > 0 ? RectFrom(Child(screens[0], "outputFrame")) : null);
                        var dsScreens = new List<DSScreen>();
                        if (systems.Contains(GameSystem.nds))
                            foreach (var entry in screens)
                            {
                                if (RectFrom(Child(entry, "inputFrame")) is not Rect input || RectFrom(Child(entry, "outputFrame")) is not Rect output
                                    || input.Width <= 0 || input.Height <= 0 || output.Width <= 0 || output.Height <= 0) continue;
                                if (!new Rect(0, input.Y >= 192 ? 192 : 0, 256, 192).Contains(input)) continue;
                                dsScreens.Add(new DSScreen(output, input));
                            }
                        var key = $"{device.Name}.{display.Name}.{orientation.Name}";
                        var translucent = Child(layout, "translucent") is { ValueKind: JsonValueKind.True };
                        layouts[key] = new Layout(key, image, new Size(mw, mh), items.ToArray(), screen, dsScreens.ToArray(), translucent);
                    }
                }
            }
            if (layouts.Count == 0) return null;
            return new DeltaSkin(Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar)), nameValue.GetString()!, systems, folder, layouts);
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Write($"skins: {Path.GetFileName(folder)}: {error.Message}");
            return null;
        }
    }
}
