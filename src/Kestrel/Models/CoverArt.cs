using System.Threading;
using System.Threading.Tasks;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Kestrel.Models;

/// Box art (iOS CoverFiles and CoverArt). In order: the player's own picture (beside the game file with the same
/// name, or in the data folder's Covers folder named after the game), then one fetched from the libretro-thumbnails
/// database on GitHub by name, kept as Covers/<id>-box.jpg. The iOS app's other shapes come from SteamGridDB, which
/// needs an API key, so a PC shows box scans only for now.
public static class CoverArt
{
    public static string Folder => AppPaths.Ensure(Path.Combine(AppPaths.Root, "Covers"));
    private static string IndexFolder => AppPaths.Ensure(Path.Combine(AppPaths.Root, "Cache", "CoverIndex"));
    private static readonly string[] PictureExtensions = { ".png", ".jpg", ".jpeg", ".webp" };

    // MARK: Finding a game's picture

    public static string FetchedPath(Game game) => Path.Combine(Folder, game.Id.ToString().ToUpperInvariant() + "-box.jpg");

    /// Wide (920×430) art for landscape tiles, from SteamGridDB; ".none" beside it when it had none (tried again after
    /// two weeks).
    public static string WidePath(Game game) => Path.Combine(Folder, game.Id.ToString().ToUpperInvariant() + "-wide.jpg");
    // "-wide2": build 146 missed games named with a copy number ("Mario Kart 8 Deluxe 2"); those are looked up again.
    private static string WideMissPath(Game game) => Path.Combine(Folder, game.Id.ToString().ToUpperInvariant() + "-wide2.none");

    public static bool NeedsWide(Game game, bool retryMisses = false) => !File.Exists(WidePath(game)) && !Declined(game)
        && !(!retryMisses && RecentMiss(WideMissPath(game)));

    /// Looks up wide art for a game. A miss is remembered only when SteamGridDB answered.
    public static async Task<Outcome> FetchWideAsync(Game game, CancellationToken cancel = default)
    {
        var failed = false;
        foreach (var title in TitleTries(game.Title))
        {
            var (grids, ok) = await SteamGridDBAsync(title, exactOnly: true, limit: 1, cancel, "920x430,460x215");
            failed |= !ok;
            if (grids.FirstOrDefault() is CoverOption first && await DownloadOptionAsync(first, cancel) is byte[] data && Normalized(data) is byte[] jpeg)
            {
                await File.WriteAllBytesAsync(WidePath(game), jpeg, cancel);
                File.Delete(WideMissPath(game));
                return Outcome.Found;
            }
        }
        if (failed) return Outcome.Failed;
        await File.WriteAllTextAsync(WideMissPath(game), "", cancel);
        return Outcome.NotFound;
    }

    /// Upright (600×900) art, looked up only for games whose box art is landscape, for the places that show them upright.
    public static string PortraitPath(Game game) => Path.Combine(Folder, game.Id.ToString().ToUpperInvariant() + "-portrait.jpg");
    private static string PortraitMissPath(Game game) => Path.Combine(Folder, game.Id.ToString().ToUpperInvariant() + "-portrait.none");

    public static bool NeedsPortrait(Game game, bool retryMisses = false) => !File.Exists(PortraitPath(game)) && !Declined(game)
        && !(!retryMisses && RecentMiss(PortraitMissPath(game)))
        && !OwnPictures(game).Any(File.Exists) && Aspect(Load(game)) > 1.1;

    public static async Task<Outcome> FetchPortraitAsync(Game game, CancellationToken cancel = default)
    {
        var failed = false;
        foreach (var title in TitleTries(game.Title))
        {
            var (grids, ok) = await SteamGridDBAsync(title, exactOnly: true, limit: 1, cancel);
            failed |= !ok;
            if (grids.FirstOrDefault() is CoverOption first && await DownloadOptionAsync(first, cancel) is byte[] data && Normalized(data) is byte[] jpeg)
            {
                await File.WriteAllBytesAsync(PortraitPath(game), jpeg, cancel);
                File.Delete(PortraitMissPath(game));
                return Outcome.Found;
            }
        }
        if (failed) return Outcome.Failed;
        await File.WriteAllTextAsync(PortraitMissPath(game), "", cancel);
        return Outcome.NotFound;
    }

    // MARK: Banners (the iPhone's hero kind) and the player's own picks

    /// Panoramic (1920×620) art from SteamGridDB's heroes: a background where a game has no cover, and landscape art
    /// for a landscape space when the game has no wide art. ".none" beside it after a miss (tried again after two weeks).
    public static string BannerPath(Game game) => Path.Combine(Folder, game.Id.ToString().ToUpperInvariant() + "-banner.jpg");
    private static string BannerMissPath(Game game) => Path.Combine(Folder, game.Id.ToString().ToUpperInvariant() + "-banner.none");

    public static bool NeedsBanner(Game game, bool retryMisses = false) => !File.Exists(BannerPath(game)) && !Declined(game)
        && !(!retryMisses && RecentMiss(BannerMissPath(game)));

    public static async Task<Outcome> FetchBannerAsync(Game game, CancellationToken cancel = default)
    {
        var (jpeg, failed) = await FindGridAsync(game, ArtKind.hero, cancel);
        if (jpeg != null)
        {
            await File.WriteAllBytesAsync(BannerPath(game), jpeg, cancel);
            File.Delete(BannerMissPath(game));
            return Outcome.Found;
        }
        if (failed) return Outcome.Failed;
        await File.WriteAllTextAsync(BannerMissPath(game), "", cancel);
        return Outcome.NotFound;
    }

    public static Bitmap? LoadBanner(Game game, int width = 1280) => File.Exists(BannerPath(game)) ? LoadFile(BannerPath(game), width) : null;

    /// The file a kind of art is kept in (box: the player's chosen picture, which wins over a found one).
    public static string PathOf(Game game, ArtKind kind) => kind switch
    {
        ArtKind.wide => WidePath(game),
        ArtKind.portrait => PortraitPath(game),
        ArtKind.hero => BannerPath(game),
        _ => ChosenPath(game),
    };

    private static string MissPathOf(Game game, ArtKind kind) => kind switch
    {
        ArtKind.wide => WideMissPath(game),
        ArtKind.portrait => PortraitMissPath(game),
        ArtKind.hero => BannerMissPath(game),
        _ => DeclinedPath(game),
    };

    /// Marks art the player picked for a kind, so "Fetch all artwork again" leaves it (box: its chosen picture).
    private static string PickedPath(Game game, ArtKind kind) => Path.Combine(Folder, game.Id.ToString().ToUpperInvariant() + "-" + kind + ".picked");

    public static bool Picked(Game game, ArtKind kind) => kind == ArtKind.box ? File.Exists(ChosenPath(game)) : File.Exists(PickedPath(game, kind));

    /// The player picked any of the game's art (the iPhone's customArt): "Reset to automatic artwork" is offered.
    public static bool HasPicks(Game game) => Enum.GetValues<ArtKind>().Any(kind => Picked(game, kind)) || Declined(game);

    /// The picture a kind of art has now, if any (box: whatever box art is shown).
    public static Bitmap? LoadKind(Game game, ArtKind kind, int width = 480) => kind switch
    {
        ArtKind.box => Load(game, width),
        _ => File.Exists(PathOf(game, kind)) ? LoadFile(PathOf(game, kind), width) : null,
    };

    /// Upright art for an upright space (the game page's Tall art): the portrait picture, else the box art.
    public static Bitmap? LoadTall(Game game, int width = 480) =>
        File.Exists(PortraitPath(game)) ? LoadFile(PortraitPath(game), width) : Load(game, width);

    private static async Task SavePickAsync(Game game, ArtKind kind, byte[] jpeg, CancellationToken cancel = default)
    {
        await File.WriteAllBytesAsync(PathOf(game, kind), jpeg, cancel);
        if (kind == ArtKind.box) File.Delete(DeclinedPath(game));
        else
        {
            File.Delete(MissPathOf(game, kind));
            await File.WriteAllTextAsync(PickedPath(game, kind), "", cancel);
        }
    }

    /// Saves a picture file as one kind of the game's art. False when it isn't a picture.
    public static async Task<bool> ChooseFileAsync(Game game, ArtKind kind, string picture)
    {
        if (Normalized(await File.ReadAllBytesAsync(picture), kind == ArtKind.hero ? 1920 : 960) is not byte[] jpeg) return false;
        await SavePickAsync(game, kind, jpeg);
        return true;
    }

    /// Downloads a cover from the picker and makes it this kind of the game's art.
    public static async Task<bool> ChooseAsync(Game game, CoverOption option, ArtKind kind, CancellationToken cancel = default)
    {
        if (await DownloadOptionAsync(option, cancel) is not byte[] data || Normalized(data, kind == ArtKind.hero ? 1920 : 960) is not byte[] jpeg) return false;
        await SavePickAsync(game, kind, jpeg, cancel);
        return true;
    }

    /// The covers the picker offers for one kind: box scans (and SteamGridDB's upright covers) for box art, SteamGridDB's
    /// grids of that shape for wide and portrait, its heroes for banners.
    public static async Task<(List<CoverOption> options, bool failed)> SearchKindAsync(Game game, string title, ArtKind kind, CancellationToken cancel = default)
    {
        if (kind == ArtKind.box) return await SearchAsync(game, title, cancel);
        var (grids, ok) = kind switch
        {
            ArtKind.wide => await SteamGridDBAsync(title, exactOnly: false, limit: 16, cancel, "920x430,460x215"),
            ArtKind.hero => await SteamGridDBAsync(title, exactOnly: false, limit: 16, cancel, heroes: true),
            _ => await SteamGridDBAsync(title, exactOnly: false, limit: 16, cancel),
        };
        return (grids.Select(o => o with { Source = kind == ArtKind.wide ? "Wide" : kind == ArtKind.hero ? "Banner" : "Portrait" }).ToList(), !ok);
    }

    /// The first SteamGridDB picture of a kind for the game's exact name. `failed`: SteamGridDB didn't answer.
    private static async Task<(byte[]? jpeg, bool failed)> FindGridAsync(Game game, ArtKind kind, CancellationToken cancel)
    {
        var failed = false;
        foreach (var title in TitleTries(game.Title))
        {
            var (grids, ok) = kind switch
            {
                ArtKind.wide => await SteamGridDBAsync(title, exactOnly: true, limit: 1, cancel, "920x430,460x215"),
                ArtKind.hero => await SteamGridDBAsync(title, exactOnly: true, limit: 1, cancel, heroes: true),
                _ => await SteamGridDBAsync(title, exactOnly: true, limit: 1, cancel),
            };
            failed |= !ok;
            if (grids.FirstOrDefault() is CoverOption first && await DownloadOptionAsync(first, cancel) is byte[] data
                && Normalized(data, kind == ArtKind.hero ? 1920 : 960) is byte[] jpeg) return (jpeg, false);
        }
        return (null, failed);
    }

    /// The box scan for the game's name, from the database, else SteamGridDB's upright cover (FetchAsync's lookup).
    private static async Task<(byte[]? jpeg, bool failed)> FindBoxAsync(Game game, CancellationToken cancel)
    {
        var data = Repository(game.System) is string repository ? await FromDatabaseAsync(game, repository, cancel) : null;
        var failed = false;
        if (data == null)
        {
            foreach (var title in TitleTries(game.Title))
            {
                var (grids, ok) = await SteamGridDBAsync(title, exactOnly: true, limit: 1, cancel);
                failed |= !ok;
                if (grids.FirstOrDefault() is CoverOption first) { data = await DownloadOptionAsync(first, cancel); break; }
            }
        }
        return (data != null ? Normalized(data) : null, data == null && failed);
    }

    /// What "Fetch all artwork again" did for one game.
    public enum Refetch { Found, NotFound, Unreachable }

    /// Looks every kind of the game's art up again and replaces what was found, leaving the kinds the player picked
    /// (the iPhone's startArtBatch(.all)). Art that isn't found again stays.
    public static async Task<Refetch> RefetchAsync(Game game, CancellationToken cancel = default)
    {
        if (Declined(game)) return Refetch.NotFound;
        var found = 0;
        var failed = false;
        var ownBox = OwnPictures(game).Any(File.Exists);
        if (!ownBox)
        {
            var (box, boxFailed) = await FindBoxAsync(game, cancel);
            failed |= boxFailed;
            if (box != null) { await File.WriteAllBytesAsync(FetchedPath(game), box, cancel); found++; }
        }
        foreach (var kind in new[] { ArtKind.wide, ArtKind.portrait, ArtKind.hero })
        {
            if (Picked(game, kind)) continue;
            // Upright art only for games whose box art is landscape (or that had some), as when it's fetched by itself.
            if (kind == ArtKind.portrait && !File.Exists(PortraitPath(game)) && (ownBox || Aspect(Load(game)) <= 1.1)) continue;
            var (jpeg, kindFailed) = await FindGridAsync(game, kind, cancel);
            failed |= kindFailed;
            if (jpeg == null) continue;
            await File.WriteAllBytesAsync(PathOf(game, kind), jpeg, cancel);
            File.Delete(MissPathOf(game, kind));
            found++;
        }
        return found > 0 ? Refetch.Found : failed ? Refetch.Unreachable : Refetch.NotFound;
    }

    /// "Reset to automatic artwork": forgets the player's picks for every kind (and the plain cover) and fetches all the
    /// game's art again. When nothing could be looked up (offline), nothing is changed. Returns the kinds found, or null
    /// when the services didn't answer.
    public static async Task<int?> ResetAsync(Game game, CancellationToken cancel = default)
    {
        var (box, boxFailed) = await FindBoxAsync(game, cancel);
        var failed = boxFailed;
        var art = new Dictionary<ArtKind, byte[]>();
        if (box != null) art[ArtKind.box] = box;
        foreach (var kind in new[] { ArtKind.wide, ArtKind.portrait, ArtKind.hero })
        {
            if (kind == ArtKind.portrait && box != null && SkiaAspect(box) <= 1.1) continue;
            var (jpeg, kindFailed) = await FindGridAsync(game, kind, cancel);
            failed |= kindFailed;
            if (jpeg != null) art[kind] = jpeg;
        }
        if (art.Count == 0 && failed) return null;
        File.Delete(ChosenPath(game));
        File.Delete(DeclinedPath(game));
        File.Delete(FetchedPath(game));
        foreach (var kind in new[] { ArtKind.wide, ArtKind.portrait, ArtKind.hero })
        {
            File.Delete(PickedPath(game, kind));
            File.Delete(PathOf(game, kind));
            File.Delete(MissPathOf(game, kind));
        }
        File.Delete(PickedPath(game, ArtKind.box));
        foreach (var (kind, jpeg) in art)
            await File.WriteAllBytesAsync(kind == ArtKind.box ? FetchedPath(game) : PathOf(game, kind), jpeg, cancel);
        return art.Count;
    }

    private static double SkiaAspect(byte[] jpeg)
    {
        using var codec = SKCodec.Create(new MemoryStream(jpeg));
        return codec == null ? 0 : codec.Info.Width / (double)Math.Max(1, codec.Info.Height);
    }

    private static double Aspect(Bitmap? picture) => picture == null ? 0 : picture.PixelSize.Width / (double)Math.Max(1, picture.PixelSize.Height);

    /// The picture for a space of this shape (width / height), the iPhone's rule: a landscape space (1.15 or more) gets
    /// landscape art and an upright one (0.87 or less) upright art, judged by the pictures' real shape; a squarish one
    /// goes by the kind asked for. The player's own picture stays where box art was asked for. With no picture of the
    /// right shape, the one asked for, else any.
    public static Bitmap? LoadFor(Game game, double aspect, bool wide)
    {
        if (!wide && Declined(game)) return Load(game);
        if (!wide && OwnPictures(game).Any(File.Exists)) return Load(game);
        var asked = wide ? LoadWide(game) : Load(game);
        Func<Bitmap?, bool>? fits = aspect >= 1.15 ? p => Aspect(p) > 1.1 : aspect <= 0.87 ? p => p != null && Aspect(p) < 0.9 : null;
        if (fits == null || fits(asked)) return asked ?? Load(game) ?? LoadWide(game);
        Bitmap? Portrait() => File.Exists(PortraitPath(game)) ? LoadFile(PortraitPath(game), 480) : null;
        // Banners can be scenery alone, so they stand in only where landscape art was asked for (as on the iPhone).
        var order = aspect >= 1.15
            ? (wide ? new Func<Bitmap?>[] { () => LoadWide(game), () => Load(game), () => LoadBanner(game, 960) } : new Func<Bitmap?>[] { () => LoadWide(game), () => Load(game) })
            : new Func<Bitmap?>[] { Portrait, () => Load(game), () => LoadWide(game) };
        foreach (var next in order)
            if (next() is Bitmap picture && fits(picture)) return picture;
        return asked ?? Load(game) ?? LoadWide(game);
    }

    /// The wide picture, decoded and cached like Load.
    public static Bitmap? LoadWide(Game game, int width = 640) => File.Exists(WidePath(game)) ? LoadFile(WidePath(game), width) : null;

    /// The picture to show for a game, or null for the generated cover.
    public static string? PathFor(Game game)
    {
        foreach (var candidate in OwnPictures(game))
            if (File.Exists(candidate)) return candidate;
        var fetched = FetchedPath(game);
        return File.Exists(fetched) ? fetched : null;
    }

    /// A picture the player chose in Kestrel Lab (the game page's "Choose box art"), saved as Covers/<ID>.jpg.
    public static string ChosenPath(Game game) => Path.Combine(Folder, game.Id.ToString().ToUpperInvariant() + ".jpg");

    /// The player chose the generated cover: nothing is looked up online for the game again.
    private static string DeclinedPath(Game game) => Path.Combine(Folder, game.Id.ToString().ToUpperInvariant() + ".none");

    public static bool Declined(Game game) => File.Exists(DeclinedPath(game));

    /// Saves a picture file as the game's box art (scaled to 960 pixels, JPEG). False when it isn't a picture.
    public static bool Choose(Game game, string picture)
    {
        if (Normalized(File.ReadAllBytes(picture)) is not byte[] jpeg) return false;
        File.WriteAllBytes(ChosenPath(game), jpeg);
        File.Delete(DeclinedPath(game));
        return true;
    }

    /// Goes back to the generated cover. False when a picture beside the game's file still wins (Kestrel Lab
    /// doesn't delete files in the player's game folders).
    public static bool UseGenerated(Game game)
    {
        File.Delete(ChosenPath(game));
        File.Delete(FetchedPath(game));
        File.WriteAllText(DeclinedPath(game), "");
        return PathFor(game) == null;
    }

    /// Looks the game up again, even if it was declined or missed before.
    public static Task<Outcome> FindAgainAsync(Game game)
    {
        File.Delete(DeclinedPath(game));
        return FetchAsync(game);
    }

    private static IEnumerable<string> OwnPictures(Game game)
    {
        yield return ChosenPath(game);
        var folder = Path.GetDirectoryName(game.Path);
        var stem = Path.GetFileNameWithoutExtension(game.Path);
        if (folder != null)
            foreach (var ext in PictureExtensions) yield return Path.Combine(folder, stem + ext);
        var safe = SafeName(game.DisplayTitle);
        foreach (var ext in PictureExtensions)
        {
            yield return Path.Combine(Folder, stem + ext);
            yield return Path.Combine(Folder, safe + ext);
        }
    }

    private static string SafeName(string name) => string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    private static readonly Dictionary<string, Bitmap?> Cache = new();
    private static readonly Queue<string> CacheOrder = new();

    /// The decoded picture, scaled to at most `width` pixels across; cached.
    public static Bitmap? Load(Game game, int width = 480) => PathFor(game) is string path ? LoadFile(path, width) : null;

    private static Bitmap? LoadFile(string path, int width)
    {
        var key = $"{path}|{File.GetLastWriteTimeUtc(path).Ticks}|{width}";
        lock (Cache)
            if (Cache.TryGetValue(key, out var cached)) return cached;
        Bitmap? bitmap = null;
        try
        {
            using var stream = File.OpenRead(path);
            bitmap = Bitmap.DecodeToWidth(stream, width, BitmapInterpolationMode.HighQuality);
        }
        catch (Exception error) { Log.Write($"cover {path}: {error.Message}"); }
        lock (Cache)
        {
            Cache[key] = bitmap;
            CacheOrder.Enqueue(key);
            while (CacheOrder.Count > 400) Cache.Remove(CacheOrder.Dequeue());
        }
        return bitmap;
    }

    // "-3": SteamGridDB joined as a source (and build 120's key didn't work), so games missed before are looked up again.
    // "-4": names lose their version and leftover extension before SteamGridDB is asked, so misses are tried again.
    private static string MissedFile => Path.Combine(IndexFolder, "missed-4.json");

    /// Wide and upright misses remembered before names were cleaned for SteamGridDB don't count.
    private static readonly DateTime MissesCleanedAt = new(2026, 12, 14, 6, 0, 0, DateTimeKind.Utc);

    private static bool RecentMiss(string path) => File.Exists(path) && File.GetLastWriteTimeUtc(path) is var at
        && at > MissesCleanedAt && DateTime.UtcNow - at < TimeSpan.FromDays(14);

    /// Games looked up in the last two weeks and not found.
    public static HashSet<Guid> Missed()
    {
        try
        {
            if (File.Exists(MissedFile) && DateTime.UtcNow - File.GetCreationTimeUtc(MissedFile) < TimeSpan.FromDays(14))
                return JsonSerializer.Deserialize<HashSet<Guid>>(File.ReadAllText(MissedFile)) ?? new();
            File.Delete(MissedFile);
        }
        catch (Exception) { }
        return new();
    }

    public static void RememberMiss(Guid id)
    {
        var missed = Missed();
        if (missed.Add(id)) try { File.WriteAllText(MissedFile, JsonSerializer.Serialize(missed)); } catch (IOException) { }
    }

    // MARK: The libretro-thumbnails database

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("KestrelLab");
        return client;
    }

    private static string? Repository(GameSystem system) => system switch
    {
        GameSystem.nes => "Nintendo_-_Nintendo_Entertainment_System",
        GameSystem.snes => "Nintendo_-_Super_Nintendo_Entertainment_System",
        GameSystem.genesis => "Sega_-_Mega_Drive_-_Genesis",
        GameSystem.segaCD => "Sega_-_Mega-CD_-_Sega_CD",
        GameSystem.masterSystem => "Sega_-_Master_System_-_Mark_III",
        GameSystem.gameGear => "Sega_-_Game_Gear",
        GameSystem.saturn => "Sega_-_Saturn",
        GameSystem.dreamcast => "Sega_-_Dreamcast",
        GameSystem.gb => "Nintendo_-_Game_Boy",
        GameSystem.gbc => "Nintendo_-_Game_Boy_Color",
        GameSystem.gba => "Nintendo_-_Game_Boy_Advance",
        GameSystem.n64 => "Nintendo_-_Nintendo_64",
        GameSystem.nds => "Nintendo_-_Nintendo_DS",
        GameSystem.n3ds => "Nintendo_-_Nintendo_3DS",
        GameSystem.gamecube => "Nintendo_-_GameCube",
        GameSystem.wii => "Nintendo_-_Wii",
        GameSystem.wiiu => "Nintendo_-_Wii_U",
        GameSystem.ps1 => "Sony_-_PlayStation",
        GameSystem.ps2 => "Sony_-_PlayStation_2",
        GameSystem.ps3 => "Sony_-_PlayStation_3",
        GameSystem.xbox360 => "Microsoft_-_Xbox_360",
        GameSystem.xbox => "Microsoft_-_Xbox",
        GameSystem.psp => "Sony_-_PlayStation_Portable",
        GameSystem.vita => "Sony_-_PlayStation_Vita",
        GameSystem.pcEngine => "NEC_-_PC_Engine_-_TurboGrafx_16",
        GameSystem.atari2600 => "Atari_-_2600",
        GameSystem.lynx => "Atari_-_Lynx",
        GameSystem.wonderSwan => "Bandai_-_WonderSwan_Color",
        GameSystem.jaguar => "Atari_-_Jaguar",
        GameSystem.virtualBoy => "Nintendo_-_Virtual_Boy",
        GameSystem.ngp => "SNK_-_Neo_Geo_Pocket_Color",
        GameSystem.sg1000 => "Sega_-_SG-1000",
        // Named after MAME's titles ("Street Fighter II_ The World Warrior (World 910522)"), as are the Neo Geo's.
        GameSystem.arcade => "MAME",
        GameSystem.neoGeo => "SNK_-_Neo_Geo",
        GameSystem.neoGeoCD => "SNK_-_Neo_Geo_CD",
        // The later batches' collections (MoreSystems.CoverRepository). No Switch collection in the database (as on iOS).
        _ => MoreSystems.CoverRepository(system),
    };

    private static readonly Dictionary<GameSystem, List<string>> Listings = new();

    /// What a lookup found: a picture, nothing for this name, or no answer (offline, or a service refused), which isn't
    /// remembered as a miss so the next start tries again.
    public enum Outcome { Found, NotFound, Failed }

    /// Looks up and saves box art for one game.
    public static async Task<Outcome> FetchAsync(Game game, CancellationToken cancel = default)
    {
        var data = Repository(game.System) is string repository ? await FromDatabaseAsync(game, repository, cancel) : null;
        var failed = false;
        // Switch has no collection in the database, and it misses some games: SteamGridDB's portrait art then (as on iOS).
        if (data == null)
        {
            foreach (var title in TitleTries(game.Title))
            {
                var (grids, ok) = await SteamGridDBAsync(title, exactOnly: true, limit: 1, cancel);
                failed |= !ok;
                if (grids.FirstOrDefault() is CoverOption first) { data = await DownloadOptionAsync(first, cancel); break; }
            }
        }
        if (data == null || Normalized(data) is not byte[] jpeg) return failed ? Outcome.Failed : Outcome.NotFound;
        await File.WriteAllBytesAsync(FetchedPath(game), jpeg, cancel);
        return Outcome.Found;
    }

    /// The title without region and version tags; then, for SteamGridDB, without a copy number a file name picked up
    /// ("Mario Kart 8 Deluxe 2"). That second try only runs when SteamGridDB knows no game by the whole title, so a
    /// real sequel ("Super Mario Bros. 3") is always found by its own name first; and it still has to be an exact name.
    /// The name to search by: without region tags, version or a leftover extension ("Flappy Bird v1.1" is "Flappy Bird").
    public static string SearchName(string title) => TitleTries(title).FirstOrDefault() ?? title;

    private static IEnumerable<string> TitleTries(string title)
    {
        var clean = Regex.Replace(title, @"\s*[\(\[][^\)\]]*[\)\]]", "").Trim();
        // Names taken from files keep what the file name carried: a version ("Flappy Bird v1.1", "Mario Kart World
        // v1.9.0") or a second extension ("Curious George.xiso"). SteamGridDB knows the game by its name alone.
        clean = Game.WithoutLeftoverExtension(clean) ?? clean;
        clean = Regex.Replace(clean, @"[\s_-]+(v|ver\.?|version\s?|rev\s?)\d+(\.\d+)*[a-z]?$", "", RegexOptions.IgnoreCase).Trim();
        if (clean.Length > 0) yield return clean;
        var shorter = Regex.Replace(clean, @"\s+\d$", "");
        if (shorter != clean && shorter.Length > 0) yield return shorter;
    }

    /// A picture a player can pick in the cover picker.
    public sealed record CoverOption(string Source, string Name, string Url, string? Thumb);

    /// Every cover the box art database and SteamGridDB have for a name, box scans first. `failed`: a service didn't
    /// answer, so an empty list may not mean there's nothing.
    /// `wide`: landscape tiles are on, so SteamGridDB's landscape pictures come first (Source "Landscape"; choosing one
    /// sets the game's landscape tile, not its box art).
    public static async Task<(List<CoverOption> options, bool failed)> SearchAsync(Game game, string title, CancellationToken cancel = default, bool wide = false)
    {
        var options = new List<CoverOption>();
        var wideFailed = false;
        if (wide)
        {
            var (landscape, wideOk) = await SteamGridDBAsync(title, exactOnly: false, limit: 12, cancel, "920x430,460x215");
            options.AddRange(landscape.Select(o => o with { Source = "Landscape" }));
            wideFailed = !wideOk;
        }
        if (Repository(game.System) is string repository)
        {
            var wanted = Key(title);
            var names = await ListingAsync(game.System, repository, cancel);
            static int Rank(string name) => name.Contains("(USA") ? 0 : name.Contains("(World") ? 1 : name.Contains("(Europe") ? 2 : 3;
            if (wanted.Length >= 2)
                foreach (var name in names.Where(n => Key(n) is var k && (k == wanted || (wanted.Length >= 4 && k.Contains(wanted, StringComparison.Ordinal))))
                             .OrderBy(n => Key(n) == wanted ? 0 : 1).ThenBy(Rank).ThenBy(n => n.Length).Take(8))
                    options.Add(new CoverOption("Box art", name, BoxArtUrl(repository, name), null));
        }
        var (grids, ok) = await SteamGridDBAsync(title, exactOnly: false, limit: 16, cancel);
        options.AddRange(grids);
        return (options, !ok || wideFailed);
    }

    /// Downloads a picked cover and makes it the game's box art (it wins over a found one, as a chosen file does).
    public static async Task<bool> ChooseAsync(Game game, CoverOption option, CancellationToken cancel = default)
    {
        if (await DownloadOptionAsync(option, cancel) is not byte[] data || Normalized(data) is not byte[] jpeg) return false;
        if (option.Source == "Landscape")
        {
            await File.WriteAllBytesAsync(WidePath(game), jpeg, cancel);
            File.Delete(WideMissPath(game));
            return true;
        }
        await File.WriteAllBytesAsync(ChosenPath(game), jpeg, cancel);
        File.Delete(DeclinedPath(game));
        return true;
    }

    public static async Task<byte[]?> DownloadOptionAsync(CoverOption option, CancellationToken cancel = default, bool thumb = false)
    {
        var url = thumb && option.Thumb != null ? option.Thumb : option.Url;
        if (option.Source == "Box art" && url.StartsWith("https://raw.githubusercontent.com/libretro-thumbnails/", StringComparison.Ordinal))
        {
            var parts = url.Split('/');
            return await DownloadAsync(parts[4], Uri.UnescapeDataString(parts[^1][..^4]), cancel);
        }
        try { return await Http.GetByteArrayAsync(url, cancel); }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException) { return null; }
    }

    private static string BoxArtUrl(string repository, string name) =>
        $"https://raw.githubusercontent.com/libretro-thumbnails/{repository}/master/Named_Boxarts/{Uri.EscapeDataString(name)}.png";

    private static async Task<byte[]?> FromDatabaseAsync(Game game, string repository, CancellationToken cancel)
    {
        // Arcade pictures are filed under MAME's whole title, not the set's name.
        var original = ArcadeSets.FullTitle(game.Path, game.System) ?? Path.GetFileNameWithoutExtension(game.Path);
        // The database replaces these characters in file names.
        var direct = string.Concat(original.Select(c => "&*/:`<>?\\|\"".Contains(c) ? '_' : c));
        // A game No-Intro or Redump identified by its checksum: the database's own name, which the thumbnails use.
        byte[]? data = null;
        if (GameVerification.For(game) is { Status: VerifyStatus.verified, DatabaseName: string verified } && !verified.Contains(" | "))
        {
            var named = string.Concat(verified.Select(c => "&*/:`<>?\\|\"".Contains(c) ? '_' : c));
            if (named != direct) data = await DownloadAsync(repository, named, cancel);
        }
        data ??= await DownloadAsync(repository, direct, cancel);
        if (data == null && BestMatch(game.Title, await ListingAsync(game.System, repository, cancel), exact: true) is string name)
            data = await DownloadAsync(repository, name, cancel);
        return data;
    }

    /// Portrait covers (600×900) from SteamGridDB for a title: the game it knows by that name; with `exactOnly` off,
    /// else one whose name starts the same way, else its nearest guess. `ok`: the service answered.
    private static async Task<(List<CoverOption> grids, bool ok)> SteamGridDBAsync(string title, bool exactOnly, int limit, CancellationToken cancel, string dimensions = "600x900", bool heroes = false)
    {
        var none = new List<CoverOption>();
        if (AppVersion.SteamGridDBKey is not string key) return (none, true);
        var clean = Regex.Replace(title, @"\s*[\(\[][^\)\]]*[\)\]]", "").Trim();
        if (clean.Length == 0) return (none, true);
        try
        {
            async Task<JsonElement?> Get(string path)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "https://www.steamgriddb.com/api/v2/" + path);
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
                using var response = await Http.SendAsync(request, cancel);
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return default(JsonElement);
                response.EnsureSuccessStatusCode();
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
                return json.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array ? data.Clone() : default(JsonElement);
            }
            if (await Get("search/autocomplete/" + Uri.EscapeDataString(clean)) is not { ValueKind: JsonValueKind.Array } found) return (none, true);
            var wanted = Key(clean);
            var games = found.EnumerateArray().Select(g => (Id: g.GetProperty("id").GetInt64(), Name: g.GetProperty("name").GetString() ?? "")).ToList();
            var match = games.FirstOrDefault(g => Key(g.Name) == wanted);
            // Taken by itself (exactOnly): only the game with this very name, never one whose name starts the same.
            if ((match.Name == null || match.Name.Length == 0) && !exactOnly)
                match = games.FirstOrDefault(g => Key(g.Name) is var k && k.Length > 0 && (k.StartsWith(wanted, StringComparison.Ordinal) || wanted.StartsWith(k, StringComparison.Ordinal)));
            if ((match.Name == null || match.Name.Length == 0) && !exactOnly && games.Count > 0) match = games[0];
            if (match.Name == null || match.Name.Length == 0) return (none, true);
            var path = heroes ? $"heroes/game/{match.Id}?types=static&nsfw=false&humor=false"
                : $"grids/game/{match.Id}?dimensions={dimensions}&types=static&nsfw=false&humor=false";
            if (await Get(path) is not { ValueKind: JsonValueKind.Array } grids) return (none, true);
            return (grids.EnumerateArray().Take(limit)
                .Select(g => new CoverOption("SteamGridDB", match.Name, g.GetProperty("url").GetString() ?? "", g.TryGetProperty("thumb", out var t) ? t.GetString() : null))
                .Where(o => o.Url.Length > 0).ToList(), true);
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            Log.Write("covers: SteamGridDB: " + error.Message);
            return (none, false);
        }
    }

    private static async Task<byte[]?> DownloadAsync(string repository, string name, CancellationToken cancel, int followLinks = 2)
    {
        var url = $"https://raw.githubusercontent.com/libretro-thumbnails/{repository}/master/Named_Boxarts/{Uri.EscapeDataString(name)}.png";
        try
        {
            using var response = await Http.GetAsync(url, cancel);
            if (!response.IsSuccessStatusCode) return null;
            var data = await response.Content.ReadAsByteArrayAsync(cancel);
            // Some names are symbolic links: GitHub serves the target's file name instead of the picture.
            if (data.Length < 512 && followLinks > 0)
            {
                var target = System.Text.Encoding.UTF8.GetString(data).Trim();
                if (target.EndsWith(".png", StringComparison.Ordinal) && !target.Contains('/'))
                    return await DownloadAsync(repository, target[..^4], cancel, followLinks - 1);
            }
            return data;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException) { return null; }
    }

    /// Scales a picture to at most 960 pixels on its long side, as JPEG (iOS CoverFiles.normalized).
    private static byte[]? Normalized(byte[] data, int longest = 960)
    {
        using var source = SKBitmap.Decode(data);
        if (source == null) return null;
        var scale = Math.Min(1, (double)longest / Math.Max(source.Width, source.Height));
        using var scaled = scale < 1
            ? source.Resize(new SKImageInfo((int)(source.Width * scale), (int)(source.Height * scale)), SKFilterQuality.High)
            : source.Copy();
        using var image = SKImage.FromBitmap(scaled);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 86);
        return jpeg?.ToArray();
    }

    /// Names of every box scan for a console, cached on disk for two weeks. Only the box art folder is listed:
    /// the whole tree is too large for GitHub to answer for the biggest consoles.
    private static async Task<List<string>> ListingAsync(GameSystem system, string repository, CancellationToken cancel)
    {
        lock (Listings) if (Listings.TryGetValue(system, out var cached)) return cached;
        var file = Path.Combine(IndexFolder, system.RawValue() + ".json");
        List<string>? names = null;
        try
        {
            if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromDays(14))
                names = JsonSerializer.Deserialize<List<string>>(await File.ReadAllTextAsync(file, cancel));
        }
        catch (Exception) { names = null; }
        if (names == null)
        {
            names = new List<string>();
            var root = await TreeAsync(repository, "master", cancel);
            var folder = root?.FirstOrDefault(entry => entry.path == "Named_Boxarts");
            if (folder != null && await TreeAsync(repository, folder.sha, cancel) is { } boxes)
                names = boxes.Where(entry => entry.path.EndsWith(".png", StringComparison.Ordinal)).Select(entry => entry.path[..^4]).ToList();
            if (names.Count > 0) await File.WriteAllTextAsync(file, JsonSerializer.Serialize(names), cancel);
        }
        lock (Listings) Listings[system] = names;
        return names;
    }

    private sealed record TreeEntry(string path, string sha);
    private sealed record Tree(List<TreeEntry> tree);

    private static async Task<List<TreeEntry>?> TreeAsync(string repository, string reference, CancellationToken cancel)
    {
        try
        {
            var json = await Http.GetStringAsync($"https://api.github.com/repos/libretro-thumbnails/{repository}/git/trees/{reference}", cancel);
            return JsonSerializer.Deserialize<Tree>(json)?.tree;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException) { return null; }
    }

    // MARK: Matching (iOS CoverArt.key / bestMatch)

    /// A name reduced to comparable words: no region tags, punctuation, articles, accents or case.
    public static string Key(string name)
    {
        var untagged = Regex.Replace(name, @"\s*[\(\[][^\)\]]*[\)\]]", "");
        var folded = string.Concat(untagged.Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark));
        var words = Regex.Split(folded.ToLowerInvariant(), "[^a-z0-9]+").Where(w => w.Length > 0 && w != "the" && w != "and");
        return string.Concat(words);
    }

    /// The database name for a title: the same name once region tags, punctuation, articles and case are set aside;
    /// unless `exact`, else a name that starts with the title.
    public static string? BestMatch(string title, List<string> names, bool exact = false)
    {
        var wanted = Key(title);
        if (wanted.Length < 3) return null;
        var candidates = names.Where(name => Key(name) == wanted).ToList();
        if (candidates.Count == 0 && !exact && wanted.Length >= 6) candidates = names.Where(name => Key(name).StartsWith(wanted, StringComparison.Ordinal)).ToList();
        static int Rank(string name) => name.Contains("(USA") ? 0 : name.Contains("(World") ? 1 : name.Contains("(Europe") ? 2 : 3;
        return candidates.OrderBy(Rank).ThenBy(name => name.Length).FirstOrDefault();
    }
}
