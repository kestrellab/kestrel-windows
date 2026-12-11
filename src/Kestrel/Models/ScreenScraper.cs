using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Kestrel.Models;

/// Game manuals from ScreenScraper.fr (iOS ScreenScraper.swift), found by console plus the game file's name, size and
/// MD5. Its API needs the app's developer login (built in from the SCREENSCRAPER_DEV_ID and SCREENSCRAPER_DEV_PASSWORD
/// secrets, or typed in Settings › Manuals for a personal build). The player's own free ScreenScraper account is
/// optional: it gives them their own allowance; without one, searches run on the developer login's. Until the developer
/// login is there nothing is sent anywhere. The logins stay on this PC, encrypted for this Windows user. Only the
/// player's choice of manual is kept; none is bundled.
public static class ScreenScraper
{
    public const string SoftwareName = "KestrelLab";

    public sealed record Login(string User, string Password)
    {
        public bool IsComplete => User.Trim().Length > 0 && Password.Length > 0;
    }

    private static string LoginFile(string name) => Path.Combine(AppPaths.Root, "screenscraper-" + name + ".dat");

    public static Login? BundledDeveloper =>
        AppVersion.Metadata("ScreenScraperDevId") is string id && AppVersion.Metadata("ScreenScraperDevPassword") is string password
            ? new Login(id, password) : null;

    public static Login? Developer => BundledDeveloper ?? Read("developer");
    public static Login? Account => Read("account");
    public static bool IsReady => Developer != null;

    public static void SaveDeveloper(Login? login) => Write("developer", login);
    public static void SaveAccount(Login? login) => Write("account", login);

    private static Login? Read(string name)
    {
        try
        {
            if (!File.Exists(LoginFile(name))) return null;
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(LoginFile(name)), null, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<Login>(plain) is { IsComplete: true } login ? login : null;
        }
        catch (Exception) { return null; }
    }

    private static void Write(string name, Login? login)
    {
        File.Delete(LoginFile(name));
        if (login is not { IsComplete: true }) return;
        var sealed_ = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(login), null, DataProtectionScope.CurrentUser);
        AtomicFile.Write(LoginFile(name), sealed_);
    }

    /// ScreenScraper's console number (`systemeid`); null for a console it has no list for.
    public static int? SystemId(GameSystem system, string fileName)
    {
        var ext = Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant();
        return system switch
        {
        GameSystem.genesis => 1,
        GameSystem.masterSystem => 2,
        GameSystem.nes => 3,
        GameSystem.snes => 4,
        GameSystem.gb => 9,
        GameSystem.gbc => 10,
        GameSystem.virtualBoy => 11,
        GameSystem.gba => 12,
        GameSystem.gamecube => 13,
        GameSystem.n64 => 14,
        GameSystem.nds => 15,
        GameSystem.wii => 16,
        GameSystem.n3ds => 17,
        GameSystem.wiiu => 18,
        GameSystem.segaCD => 20,
        GameSystem.gameGear => 21,
        GameSystem.saturn => 22,
        GameSystem.dreamcast => 23,
        GameSystem.ngp => ext == "ngp" ? 25 : 82,
        GameSystem.atari2600 => 26,
        GameSystem.jaguar => 27,
        GameSystem.lynx => 28,
        GameSystem.pcEngine => 31,
        GameSystem.wonderSwan => ext == "ws" ? 45 : 46,
        GameSystem.ps1 => 57,
        GameSystem.ps2 => 58,
        GameSystem.psp => 61,
        GameSystem.vita => 62,
        GameSystem.neoGeoCD => 70,
        GameSystem.arcade => 75,
        GameSystem.sg1000 => 109,
        GameSystem.neoGeo => 142,
        GameSystem.nintendoSwitch => 225,
            // The later batches (MoreSystems.ScreenScraperId); null for a system ScreenScraper has no list for.
            _ => MoreSystems.ScreenScraperId(system),
        };
    }

    public enum Failure { NotSetUp, UnsupportedConsole, NotFound, NoManual, Login, Busy, Unreachable }

    public sealed record Problem(Failure Kind, string Detail = "")
    {
        public string Message => Kind switch
        {
            Failure.NotSetUp => "Set up online search in Settings › Manuals first.",
            Failure.UnsupportedConsole => "ScreenScraper has no list for this console.",
            Failure.NotFound => "ScreenScraper doesn't know this game file.",
            Failure.NoManual => "ScreenScraper has no manual for this game yet.",
            Failure.Login => "ScreenScraper refused the login: " + Detail,
            Failure.Busy => "ScreenScraper is busy: " + Detail,
            _ => "Couldn't reach ScreenScraper. Check the connection and try again.",
        };
    }

    public sealed record Media(string Url, string Region, long? Size);

    /// The allowance ScreenScraper's answers report (`ssuser`); null fields weren't there.
    public sealed record Limits(int? MaxThreads, int? PerMinute, int? Today, int? PerDay, int? MissesToday, int? MissesPerDay);

    /// The allowance the last answer reported.
    public static Limits? LastLimits { get; private set; }

    /// Files up to this size are hashed (MD5) so ScreenScraper can recognise the exact dump; larger ones (disc images)
    /// are looked up by name and size only, so finding a manual never reads gigabytes.
    private const long HashLimit = 96L << 20;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    /// Finds the manual for a game file and downloads it: the PDF and the region it's for, or why not.
    public static async Task<(byte[]? pdf, string region, Problem? problem)> ManualAsync(Game game, CancellationToken cancel = default)
    {
        var (manuals, problem) = await LookupAsync(game, cancel);
        if (problem != null) return (null, "", problem);
        var last = new Problem(Failure.NoManual);
        foreach (var media in manuals)
        {
            var (data, failure) = await DownloadAsync(media, cancel);
            if (data != null) return (data, media.Region, null);
            last = failure!;
            if (last.Kind == Failure.Busy) break;
        }
        return (null, "", last.Kind is Failure.Busy or Failure.Unreachable ? last : new Problem(Failure.NoManual));
    }

    /// One search (`jeuInfos`) for a game file: its manuals, best region first, without downloading any.
    public static async Task<(List<Media> manuals, Problem? problem)> LookupAsync(Game game, CancellationToken cancel = default)
    {
        var none = new List<Media>();
        if (Developer is not Login developer) return (none, new Problem(Failure.NotSetUp));
        if (SystemId(game.System, game.Path) is not int console) return (none, new Problem(Failure.UnsupportedConsole));
        var isFolder = Directory.Exists(game.Path);
        var size = isFolder || !File.Exists(game.Path) ? 0 : new FileInfo(game.Path).Length;
        var md5 = size > 0 && size <= HashLimit ? await Task.Run(() => Md5(game.Path), cancel) : null;
        var query = new List<(string, string)>
        {
            ("devid", developer.User), ("devpassword", developer.Password), ("softname", SoftwareName), ("output", "json"),
            ("systemeid", console.ToString()), ("romtype", isFolder ? "dossier" : "rom"),
            ("romnom", Path.GetFileName(game.Path.TrimEnd('\\', '/'))), ("romtaille", size.ToString()),
        };
        if (md5 != null) query.Add(("md5", md5));
        if (Account is Login account) { query.Add(("ssid", account.User)); query.Add(("sspassword", account.Password)); }
        var url = "https://api.screenscraper.fr/api2/jeuInfos.php?" + string.Join("&", query.Select(p => p.Item1 + "=" + Uri.EscapeDataString(p.Item2)));
        var (body, status) = await LoadAsync(url, cancel);
        if (body == null) return (none, new Problem(Failure.Unreachable));
        if (ProblemFor(status, body) is Problem refusal) return (none, refusal);
        JsonElement game_;
        try
        {
            using var json = JsonDocument.Parse(body);
            if (!json.RootElement.TryGetProperty("response", out var response)) return (none, new Problem(Failure.NotFound));
            if (response.TryGetProperty("ssuser", out var user))
            {
                int? N(string name) => user.TryGetProperty(name, out var v) && int.TryParse(v.ToString().Trim(), out var n) ? n : null;
                LastLimits = new Limits(N("maxthreads"), N("maxrequestspermin"), N("requeststoday"), N("maxrequestsperday"), N("requestskotoday"), N("maxrequestskoperday"));
            }
            if (!response.TryGetProperty("jeu", out var found)) return (none, new Problem(Failure.NotFound));
            game_ = found.Clone();
        }
        catch (JsonException)
        {
            // A closed or overloaded API can answer 200 with a line of text instead of JSON.
            return (none, ClosedNotice(body) is string closed ? new Problem(Failure.Busy, closed) : new Problem(Failure.NotFound));
        }
        if (!game_.TryGetProperty("medias", out var medias) || medias.ValueKind != JsonValueKind.Array) return (none, new Problem(Failure.NoManual));
        // The player's own region first, then the usual English ones, then whatever there is.
        var own = System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName.ToLowerInvariant();
        var order = new[] { own, "us", "wor", "uk", "eu", "ss", "jp" };
        static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString() : "";
        var manuals = medias.EnumerateArray()
            .Where(m => Text(m, "type") == "manuel" && Text(m, "url").Length > 0)
            .Select(m => new Media(Text(m, "url"), Text(m, "region"), long.TryParse(Text(m, "size"), out var b) && b > 0 ? b : null))
            .OrderBy(m => Array.IndexOf(order, m.Region) is var i && i >= 0 ? i : order.Length).ToList();
        return manuals.Count == 0 ? (none, new Problem(Failure.NoManual)) : (manuals, null);
    }

    /// Downloads one manual. Only a PDF counts.
    public static async Task<(byte[]? pdf, Problem? problem)> DownloadAsync(Media media, CancellationToken cancel = default)
    {
        var (data, status) = await LoadAsync(media.Url, cancel);
        if (data == null) return (null, new Problem(Failure.Unreachable));
        if (ProblemFor(status, data) is Problem refusal) return (null, refusal.Kind == Failure.NotFound ? new Problem(Failure.NoManual) : refusal);
        return data.Length > 4 && data[0] == '%' && data[1] == 'P' && data[2] == 'D' && data[3] == 'F' ? (data, null) : (null, new Problem(Failure.NoManual));
    }

    private static async Task<(byte[]? body, int status)> LoadAsync(string url, CancellationToken cancel)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd(SoftwareName);
            using var response = await Http.SendAsync(request, cancel);
            return (await response.Content.ReadAsByteArrayAsync(cancel), (int)response.StatusCode);
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException) { return (null, 0); }
    }

    /// ScreenScraper's "the API is closed" answers (for everyone, or for non-members while it is overloaded).
    private static string? ClosedNotice(byte[] body)
    {
        var text = System.Text.Encoding.UTF8.GetString(body, 0, Math.Min(300, body.Length)).Trim();
        var lower = text.ToLowerInvariant();
        return new[] { "api closed", "api fermé", "api ferme", "fermée", "closed for", "surcharg", "overload" }.Any(lower.Contains) ? text : null;
    }

    /// ScreenScraper's answers other than a game. 401 is also how it says the API is closed to non-members while the
    /// servers are overloaded; that is "busy", not a bad login.
    private static Problem? ProblemFor(int status, byte[] body)
    {
        var text = System.Text.Encoding.UTF8.GetString(body, 0, Math.Min(300, body.Length)).Trim();
        var detail = text.Length == 0 ? "HTTP " + status : text;
        return status switch
        {
            200 => null,
            404 => new Problem(Failure.NotFound),
            401 => ClosedNotice(body) is string closed ? new Problem(Failure.Busy, closed) : new Problem(Failure.Login, detail),
            403 or 426 => new Problem(Failure.Login, detail),
            423 or 429 or 430 or 431 or 503 => new Problem(Failure.Busy, detail),
            _ => new Problem(Failure.Unreachable),
        };
    }

    private static string? Md5(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(MD5.HashData(stream)).ToLowerInvariant();
        }
        catch (IOException) { return null; }
    }
}
