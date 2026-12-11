using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kestrel.Models;

namespace Kestrel.Sync;

/// Google Drive straight through Google's API, for players without Google Drive for desktop: sign in once in the
/// browser, browse My Drive and Shared with me, scan the folders chosen for games, and download only the games picked
/// (into the data folder, never C:). Read-only access; the sign-in is kept with Windows DPAPI for this Windows user.
public static class GoogleDrive
{
    // MARK: Set-up

    /// Kestrel Lab's OAuth client (a "Desktop app" client), put in at build time from GitHub secrets.
    private static string? ClientId => AppVersion.Metadata("GoogleClientId");
    private static string? ClientSecret => AppVersion.Metadata("GoogleClientSecret");
    public static bool IsConfigured => ClientId != null;

    private const string Scope = "https://www.googleapis.com/auth/drive.readonly";
    private const string Api = "https://www.googleapis.com/drive/v3/";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private static readonly HttpClient Downloads = new() { Timeout = Timeout.InfiniteTimeSpan };

    private sealed record Saved(string RefreshToken, string? Email);
    private static string SavedFile => Path.Combine(AppPaths.Root, "google-drive.dat");

    private static Saved? Load()
    {
        try
        {
            if (!File.Exists(SavedFile)) return null;
            return JsonSerializer.Deserialize<Saved>(ProtectedData.Unprotect(File.ReadAllBytes(SavedFile), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception error) { Log.Write("google drive: " + error.Message); return null; }
    }

    public static bool Connected => File.Exists(SavedFile);
    /// The account's address, to show which Drive is connected.
    public static string? Email => Load()?.Email;

    private static string? _accessToken;
    private static DateTime _accessUntil;

    // MARK: Sign-in

    /// Opens Google's sign-in in the browser and waits (up to five minutes) for it to come back to a port on this PC
    /// only (127.0.0.1). Returns a message for the player, or null when connected.
    public static async Task<string?> ConnectAsync(CancellationToken cancel = default)
    {
        if (ClientId == null) return "Google Drive isn't set up in this build (it needs Kestrel Lab's Google client ID).";
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));
        var port = FreePort();
        var redirect = $"http://127.0.0.1:{port}/";
        using var listener = new HttpListener();
        listener.Prefixes.Add(redirect);
        listener.Start();
        var url = "https://accounts.google.com/o/oauth2/v2/auth?response_type=code&access_type=offline&prompt=consent"
            + $"&client_id={Uri.EscapeDataString(ClientId)}&redirect_uri={Uri.EscapeDataString(redirect)}&scope={Uri.EscapeDataString(Scope + " email")}"
            + $"&code_challenge={challenge}&code_challenge_method=S256&state={state}";
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        HttpListenerContext context;
        try { context = await listener.GetContextAsync().WaitAsync(timeout.Token); }
        catch (OperationCanceledException) { return "The sign-in didn't finish. Try again."; }
        var query = System.Web.HttpUtility.ParseQueryString(context.Request.Url?.Query ?? "");
        var ok = query["state"] == state && query["code"] is { Length: > 0 };
        var page = Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><title>Kestrel Lab</title><body style=\"font-family:Segoe UI;background:#111;color:#eee;padding:40px\"><h2>"
            + (ok ? "Google Drive is connected." : "Google Drive wasn't connected.") + "</h2><p>You can close this tab and go back to Kestrel Lab.</p>");
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.OutputStream.WriteAsync(page, cancel);
        context.Response.Close();
        if (!ok) return query["error"] == "access_denied" ? "Google Drive access wasn't allowed." : "The sign-in didn't come back right. Try again.";

        var form = new Dictionary<string, string>
        {
            ["code"] = query["code"]!, ["client_id"] = ClientId, ["code_verifier"] = verifier, ["redirect_uri"] = redirect, ["grant_type"] = "authorization_code",
        };
        if (ClientSecret != null) form["client_secret"] = ClientSecret;
        using var answer = await Http.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(form), cancel);
        using var json = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(cancel));
        if (!answer.IsSuccessStatusCode || !json.RootElement.TryGetProperty("refresh_token", out var refresh))
        {
            Log.Write("google drive: token exchange " + (int)answer.StatusCode);
            return "Google didn't accept the sign-in. Try again.";
        }
        _accessToken = json.RootElement.GetProperty("access_token").GetString();
        _accessUntil = DateTime.UtcNow.AddSeconds(json.RootElement.GetProperty("expires_in").GetInt32() - 60);
        string? email = null;
        // The id_token's middle part holds the address; read only to show which account is connected.
        if (json.RootElement.TryGetProperty("id_token", out var id) && id.GetString()?.Split('.') is { Length: 3 } parts)
            try { using var claims = JsonDocument.Parse(Convert.FromBase64String(Pad(parts[1].Replace('-', '+').Replace('_', '/')))); email = claims.RootElement.GetProperty("email").GetString(); }
            catch (Exception) { }
        Directory.CreateDirectory(AppPaths.Root);
        AtomicFile.Write(SavedFile, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(new Saved(refresh.GetString()!, email)), null, DataProtectionScope.CurrentUser));
        return null;
    }

    /// Forgets the sign-in here and asks Google to end it.
    public static async Task DisconnectAsync()
    {
        var saved = Load();
        File.Delete(SavedFile);
        _accessToken = null;
        if (saved == null) return;
        try { using var _ = await Http.PostAsync("https://oauth2.googleapis.com/revoke", new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = saved.RefreshToken })); }
        catch (Exception) { }
    }

    private static async Task<string> AccessTokenAsync(CancellationToken cancel)
    {
        if (_accessToken != null && DateTime.UtcNow < _accessUntil) return _accessToken;
        var saved = Load() ?? throw new DriveException("Google Drive isn't connected.");
        var form = new Dictionary<string, string> { ["refresh_token"] = saved.RefreshToken, ["client_id"] = ClientId!, ["grant_type"] = "refresh_token" };
        if (ClientSecret != null) form["client_secret"] = ClientSecret;
        using var answer = await Http.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(form), cancel);
        if (answer.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
        {
            File.Delete(SavedFile);
            throw new DriveException("Google Drive needs signing in again (Settings › Cloud Sync › Google Drive).");
        }
        answer.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(cancel));
        _accessToken = json.RootElement.GetProperty("access_token").GetString();
        _accessUntil = DateTime.UtcNow.AddSeconds(json.RootElement.GetProperty("expires_in").GetInt32() - 60);
        return _accessToken!;
    }

    public sealed class DriveException(string message) : Exception(message);

    // MARK: Browsing

    public sealed record Item(string Id, string Name, bool IsFolder, long Size)
    {
        /// The console the file's extension always means, or null (a disc image, which is read once downloaded).
        public GameSystem? System => IsFolder ? null : RomIdentifier.FromExtension(Path.GetExtension(Name));
    }

    public const string MyDrive = "root";
    public const string SharedWithMe = "shared";

    /// A folder's folders and files, folders first. `SharedWithMe` lists what others shared with the account.
    public static async Task<List<Item>> ListAsync(string folder, CancellationToken cancel = default)
    {
        var query = folder == SharedWithMe ? "sharedWithMe and trashed = false" : $"'{folder.Replace("'", "\\'")}' in parents and trashed = false";
        var items = new List<Item>();
        string? page = null;
        do
        {
            var url = Api + "files?pageSize=1000&supportsAllDrives=true&includeItemsFromAllDrives=true&fields=nextPageToken,files(id,name,mimeType,size,shortcutDetails)"
                + "&q=" + Uri.EscapeDataString(query) + (page != null ? "&pageToken=" + Uri.EscapeDataString(page) : "");
            using var json = await GetJsonAsync(url, cancel);
            foreach (var file in json.RootElement.GetProperty("files").EnumerateArray())
            {
                var mime = file.GetProperty("mimeType").GetString();
                var id = file.GetProperty("id").GetString()!;
                // A shortcut stands for its target.
                if (mime == "application/vnd.google-apps.shortcut" && file.TryGetProperty("shortcutDetails", out var target))
                {
                    id = target.GetProperty("targetId").GetString()!;
                    mime = target.TryGetProperty("targetMimeType", out var targetMime) ? targetMime.GetString() : mime;
                }
                var isFolder = mime == "application/vnd.google-apps.folder";
                if (!isFolder && mime?.StartsWith("application/vnd.google-apps.", StringComparison.Ordinal) == true) continue; // Docs, Sheets…
                var size = file.TryGetProperty("size", out var s) && long.TryParse(s.GetString(), out var bytes) ? bytes : 0;
                items.Add(new Item(id, file.GetProperty("name").GetString() ?? "", isFolder, size));
            }
            page = json.RootElement.TryGetProperty("nextPageToken", out var next) ? next.GetString() : null;
        } while (page != null);
        return items.OrderBy(i => !i.IsFolder).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// A game found by a scan: its file, the files it needs beside it (a .cue's tracks), and the folder it was in.
    public sealed record Found(Item File, List<Item> Companions, string FolderName)
    {
        public long TotalSize => File.Size + Companions.Sum(c => c.Size);
    }

    /// The games in the chosen folders and files, down through every subfolder. A file counts when its extension is
    /// one Kestrel Lab plays; .bin files count only through the .cue that names them, and .m3u playlists are left to
    /// their discs.
    public static async Task<List<Found>> ScanAsync(IEnumerable<(Item item, string folderName)> chosen, Action<string>? progress, CancellationToken cancel)
    {
        var known = RomIdentifier.KnownExtensions.Select(e => e.ToLowerInvariant()).Where(e => e is not ("bin" or "m3u")).ToHashSet();
        var found = new List<Found>();
        var queue = new Queue<(Item, string)>(chosen);
        var seen = new HashSet<string>();
        var folders = 0;
        while (queue.Count > 0)
        {
            cancel.ThrowIfCancellationRequested();
            var (item, where) = queue.Dequeue();
            if (!seen.Add(item.Id)) continue;
            if (!item.IsFolder)
            {
                if (known.Contains(Path.GetExtension(item.Name).TrimStart('.').ToLowerInvariant())) found.Add(new Found(item, new(), where));
                continue;
            }
            progress?.Invoke($"Looking in {item.Name}… ({++folders} folder{(folders == 1 ? "" : "s")}, {found.Count} game{(found.Count == 1 ? "" : "s")} so far)");
            var inside = await ListAsync(item.Id, cancel);
            foreach (var child in inside)
            {
                if (child.IsFolder) { queue.Enqueue((child, child.Name)); continue; }
                var ext = Path.GetExtension(child.Name).TrimStart('.').ToLowerInvariant();
                if (ext == "cue")
                {
                    // A .cue's tracks are the .bin files beside it whose names start like it.
                    var stem = Path.GetFileNameWithoutExtension(child.Name);
                    var tracks = inside.Where(f => !f.IsFolder && f.Name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)
                        && f.Name.StartsWith(stem, StringComparison.OrdinalIgnoreCase)).ToList();
                    found.Add(new Found(child, tracks, item.Name));
                    seen.Add(child.Id);
                }
                else if (known.Contains(ext) && seen.Add(child.Id)) found.Add(new Found(child, new(), item.Name));
            }
        }
        return found.GroupBy(f => f.File.Id).Select(g => g.First()).OrderBy(f => f.File.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // MARK: Downloading

    /// Where downloaded games go: `<data folder>\Games\Google Drive\<folder>\`.
    public static string FolderFor(Found game)
    {
        var name = game.FolderName;
        foreach (var bad in Path.GetInvalidFileNameChars()) name = name.Replace(bad, ' ');
        return Path.Combine(AppPaths.Root, "Games", "Google Drive", string.IsNullOrWhiteSpace(name) ? "My Drive" : name.Trim());
    }

    /// Downloads a game and its companions (resuming a part-done file) and returns the main file's path.
    public static async Task<string> DownloadAsync(Found game, Action<long, long>? progress, CancellationToken cancel)
    {
        var folder = FolderFor(game);
        Directory.CreateDirectory(folder);
        var total = game.TotalSize;
        long done = 0;
        foreach (var file in game.Companions.Prepend(game.File).Reverse())
        {
            var target = Path.Combine(folder, SafeName(file.Name));
            if (File.Exists(target) && (file.Size == 0 || new FileInfo(target).Length == file.Size)) { done += file.Size; continue; }
            var partial = target + ".part";
            var have = File.Exists(partial) ? new FileInfo(partial).Length : 0;
            if (file.Size > 0 && have > file.Size) { File.Delete(partial); have = 0; }
            using var request = new HttpRequestMessage(HttpMethod.Get, Api + $"files/{file.Id}?alt=media&supportsAllDrives=true&acknowledgeAbuse=true");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await AccessTokenAsync(cancel));
            if (have > 0) request.Headers.Range = new RangeHeaderValue(have, null);
            using var answer = await Downloads.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
            if (answer.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable) { File.Move(partial, target, true); done += file.Size; continue; }
            if (!answer.IsSuccessStatusCode) throw new DriveException(answer.StatusCode == HttpStatusCode.Forbidden
                ? $"Google Drive refused {file.Name} (its download limit for a shared file may be reached; try later)." : $"Google Drive answered {(int)answer.StatusCode} for {file.Name}.");
            if (answer.StatusCode != HttpStatusCode.PartialContent) have = 0;
            await using (var output = new FileStream(partial, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, true))
            await using (var input = await answer.Content.ReadAsStreamAsync(cancel))
            {
                var buffer = new byte[1 << 20];
                int read;
                var written = have;
                while ((read = await input.ReadAsync(buffer, cancel)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), cancel);
                    written += read;
                    progress?.Invoke(done + written, total);
                }
            }
            File.Move(partial, target, true);
            done += file.Size;
        }
        return Path.Combine(folder, SafeName(game.File.Name));
    }

    // MARK: Helpers

    private static async Task<JsonDocument> GetJsonAsync(string url, CancellationToken cancel)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await AccessTokenAsync(cancel));
            using var answer = await Http.SendAsync(request, cancel);
            if (answer.StatusCode == HttpStatusCode.Unauthorized && attempt == 0) { _accessToken = null; continue; }
            if ((int)answer.StatusCode is 429 or >= 500 && attempt < 3) { await Task.Delay(1000 << attempt, cancel); continue; }
            if (!answer.IsSuccessStatusCode) throw new DriveException($"Google Drive answered {(int)answer.StatusCode}.");
            return JsonDocument.Parse(await answer.Content.ReadAsStringAsync(cancel));
        }
    }

    private static string SafeName(string name)
    {
        foreach (var bad in Path.GetInvalidFileNameChars()) name = name.Replace(bad, '_');
        return name;
    }

    private static int FreePort()
    {
        var socket = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        var port = ((IPEndPoint)socket.LocalEndpoint).Port;
        socket.Stop();
        return port;
    }

    private static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string Pad(string text) => text + new string('=', (4 - text.Length % 4) % 4);
}
