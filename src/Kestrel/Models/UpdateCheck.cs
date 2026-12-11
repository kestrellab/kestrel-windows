using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace Kestrel.Models;

/// The opt-in update check (Settings › About): asks this repository's GitHub releases for the newest one and compares
/// its build number with this copy's. Sends nothing but the request itself; downloading stays with the player, through
/// the release page.
public static class UpdateCheck
{
    public const string ReleasesPage = "https://github.com/kestrellab/kestrel-windows/releases/latest";
    private const string LatestApi = "https://api.github.com/repos/kestrellab/kestrel-windows/releases/latest";

    /// A newer release than this copy: its build number, title and page.
    public sealed record Release(int Build, string Title, string Page);

    /// The newest release found by the last check, when it is newer than this copy.
    public static Release? Available { get; private set; }

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("KestrelLab");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    /// The build number in a release tag ("v0.3.0-build174" -> 174).
    public static int? BuildOf(string tag)
    {
        var at = tag.LastIndexOf("-build", StringComparison.OrdinalIgnoreCase);
        return at >= 0 && int.TryParse(tag[(at + 6)..], out var build) ? build : null;
    }

    /// Asks GitHub for the newest release. Null when there's nothing newer (or a local build, which has no number);
    /// throws when GitHub can't be reached.
    public static async Task<Release?> CheckAsync()
    {
        using var response = await Http.GetAsync(LatestApi);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var tag = json.RootElement.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
        var title = json.RootElement.TryGetProperty("name", out var n) ? n.GetString() ?? tag : tag;
        var page = json.RootElement.TryGetProperty("html_url", out var u) ? u.GetString() ?? ReleasesPage : ReleasesPage;
        var mine = int.TryParse(AppVersion.Build, out var b) ? b : (int?)null;
        Available = BuildOf(tag) is int latest && mine is int current && latest > current ? new Release(latest, title, page) : null;
        return Available;
    }
}
