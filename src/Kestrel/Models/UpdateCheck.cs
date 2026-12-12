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
    public sealed record Release(int Build, string Title, string Page, string? ZipUrl, long ZipSize, string? ZipSha256);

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
        // The release's zip (the app folder as it is unpacked), for updating in place.
        string? zip = null;
        long zipSize = 0;
        string? zipHash = null;
        if (json.RootElement.TryGetProperty("assets", out var assets))
            foreach (var asset in assets.EnumerateArray())
                if (asset.GetProperty("name").GetString() is string name && name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase))
                {
                    zip = asset.GetProperty("browser_download_url").GetString();
                    zipSize = asset.GetProperty("size").GetInt64();
                    // "sha256:<hex>", which GitHub works out itself when the file is uploaded.
                    zipHash = asset.TryGetProperty("digest", out var d) && d.GetString() is string digest && digest.StartsWith("sha256:", StringComparison.Ordinal) ? digest[7..] : null;
                }
        var mine = int.TryParse(AppVersion.Build, out var b) ? b : (int?)null;
        Available = BuildOf(tag) is int latest && mine is int current && latest > current ? new Release(latest, title, page, zip, zipSize, zipHash) : null;
        return Available;
    }

    /// Downloads the release's zip and unpacks it beside the app (its folder's "_update"), reporting 0 to 1. Returns the
    /// unpacked folder. Only from this project's GitHub releases, and only when the file is exactly the one GitHub lists.
    public static async Task<string> DownloadAsync(Release release, IProgress<double> progress, System.Threading.CancellationToken cancel)
    {
        if (release.ZipUrl is not string url || !url.StartsWith("https://github.com/kestrellab/kestrel-windows/releases/download/", StringComparison.Ordinal))
            throw new InvalidOperationException("This release has no download for Windows");
        if (release.ZipSha256 is not { Length: 64 } expected) throw new InvalidOperationException("GitHub lists no checksum for this release, so it can't be checked. Get it from the release page instead.");
        var app = AppContext.BaseDirectory;
        var staging = Path.Combine(app, "_update");
        if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);
        var zipPath = Path.Combine(staging, "update.zip");
        using (var download = new HttpClient { Timeout = System.Threading.Timeout.InfiniteTimeSpan })
        {
            download.DefaultRequestHeaders.UserAgent.ParseAdd("KestrelLab");
            using var response = await download.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? release.ZipSize;
            await using var input = await response.Content.ReadAsStreamAsync(cancel);
            await using var output = File.Create(zipPath);
            using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            var buffer = new byte[1 << 20];
            long done = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, cancel)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                await output.WriteAsync(buffer.AsMemory(0, read), cancel);
                done += read;
                if (total > 0) progress.Report(0.9 * done / total);
            }
            if (release.ZipSize > 0 && done != release.ZipSize) throw new IOException("The download was cut short");
            if (!Matches(hash.GetHashAndReset(), expected))
            {
                output.Close();
                File.Delete(zipPath);
                throw new InvalidDataException("The download isn't the file GitHub lists, so it wasn't installed. Try again.");
            }
        }
        var folder = Path.Combine(staging, "files");
        await Task.Run(() => System.IO.Compression.ZipFile.ExtractToDirectory(zipPath, folder), cancel);
        File.Delete(zipPath);
        if (!File.Exists(Path.Combine(folder, "KestrelLab.exe"))) throw new InvalidDataException("The download isn't a Kestrel Lab build");
        progress.Report(1);
        return folder;
    }

    private static bool Matches(byte[] hash, string expected) => Convert.ToHexString(hash).Equals(expected, StringComparison.OrdinalIgnoreCase);

    /// `--update-check <report.txt>`: downloads the newest release into this copy's _update folder twice, once with a wrong
    /// checksum, and installs nothing.
    public static int Check(string report)
    {
        var lines = new List<string>();
        try
        {
            using var response = Http.Send(new HttpRequestMessage(HttpMethod.Get, LatestApi));
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(response.Content.ReadAsStream());
            var asset = json.RootElement.GetProperty("assets").EnumerateArray().First(a => a.GetProperty("name").GetString()!.EndsWith("-win-x64.zip", StringComparison.Ordinal));
            var release = new Release(0, "", "", asset.GetProperty("browser_download_url").GetString(), asset.GetProperty("size").GetInt64(), asset.GetProperty("digest").GetString()!["sha256:".Length..]);
            string Try(Release r) { try { return "unpacked " + (Directory.Exists(Task.Run(() => DownloadAsync(r, new Progress<double>(), default)).Result) ? "yes" : "no"); } catch (AggregateException e) { return "refused: " + e.InnerException!.Message; } }
            lines.Add("as listed: " + Try(release));
            lines.Add("wrong checksum: " + Try(release with { ZipSha256 = new string('0', 64) }));
            lines.Add("no checksum: " + Try(release with { ZipSha256 = null }));
            lines.Add("left behind: " + File.Exists(Path.Combine(AppContext.BaseDirectory, "_update", "update.zip")));
        }
        catch (Exception error) { lines.Add("FAIL  " + error); }
        try { Directory.Delete(Path.Combine(AppContext.BaseDirectory, "_update"), recursive: true); } catch (IOException) { }
        File.WriteAllLines(report, lines);
        return 0;
    }

    /// Hands over to a small script that waits for this copy to close, copies the new files over it, deletes the
    /// download and opens the new version. The caller closes the app straight after.
    public static void ApplyAndRestart(string folder)
    {
        var app = AppContext.BaseDirectory.TrimEnd('\\');
        var script = Path.Combine(Path.GetTempPath(), "KestrelLab-update.ps1");
        File.WriteAllText(script, string.Join(Environment.NewLine,
            "param([int]$Id, [string]$From, [string]$To)",
            "Wait-Process -Id $Id -Timeout 60 -ErrorAction SilentlyContinue",
            "Start-Sleep -Milliseconds 800",
            "robocopy $From $To /E /R:10 /W:1 /NFL /NDL /NJH /NJS /XD _update | Out-Null",
            "Start-Process (Join-Path $To 'KestrelLab.exe')",
            "Remove-Item (Join-Path $To '_update') -Recurse -Force -ErrorAction SilentlyContinue"));
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = "powershell.exe",
            ArgumentList = { "-NoProfile", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", script,
                "-Id", Environment.ProcessId.ToString(), "-From", folder, "-To", app },
            UseShellExecute = false,
            CreateNoWindow = true,
        });
    }
}
