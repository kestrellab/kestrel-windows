using System.Threading;
using System.Threading.Tasks;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Kestrel.Netplay;

/// The netplay lobby (server/lobby): a room code, and the few messages two PCs swap to find each other. No game data
/// goes through it.
internal sealed class LobbyClient : IDisposable
{
    /// Where the lobby runs. KESTREL_LOBBY overrides it (tests run a local copy: tools/lobby-test-server.js).
    public static string Address => Environment.GetEnvironmentVariable("KESTREL_LOBBY") is { Length: > 0 } test ? test.TrimEnd('/') : DefaultAddress;
    /// Filled in once the owner's Cloudflare lobby is deployed.
    public const string DefaultAddress = "https://kestrel-lobby.kestrellab.workers.dev";
    public static bool Available => Address.Length > 0;

    private readonly ClientWebSocket _socket = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _sending = new(1, 1);
    public event Action<JsonObject>? Message;
    public event Action? Closed;

    public static async Task<string> NewRoomAsync()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        using var response = await http.PostAsync(Address + "/rooms", null);
        response.EnsureSuccessStatusCode();
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync());
        return json?["code"]?.GetValue<string>() ?? throw new InvalidOperationException("The lobby didn't give a room code");
    }

    public async Task ConnectAsync(string code, string name)
    {
        var url = Address.Replace("https://", "wss://").Replace("http://", "ws://") + "/rooms/" + code;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await _socket.ConnectAsync(new Uri(url), timeout.Token);
        _ = Task.Run(ReceiveLoop);
        await SendAsync(new JsonObject { ["t"] = "hello", ["name"] = name, ["app"] = "kestrel-windows", ["v"] = 1 });
    }

    private async Task ReceiveLoop()
    {
        var buffer = new byte[64 * 1024];
        try
        {
            while (_socket.State == WebSocketState.Open)
            {
                using var message = new MemoryStream();
                WebSocketReceiveResult result;
                do
                {
                    result = await _socket.ReceiveAsync(buffer, _stop.Token);
                    if (result.MessageType == WebSocketMessageType.Close) return;
                    message.Write(buffer, 0, result.Count);
                } while (!result.EndOfMessage);
                if (JsonNode.Parse(message.ToArray()) is JsonObject json) Message?.Invoke(json);
            }
        }
        catch (Exception) { }
        finally { Closed?.Invoke(); }
    }

    public async Task SendAsync(JsonObject message)
    {
        if (_socket.State != WebSocketState.Open) return;
        var bytes = Encoding.UTF8.GetBytes(message.ToJsonString());
        await _sending.WaitAsync();
        try { await _socket.SendAsync(bytes, WebSocketMessageType.Text, true, _stop.Token); }
        catch (Exception) { }
        finally { _sending.Release(); }
    }

    public Task SignalAsync(string to, JsonObject data) => SendAsync(new JsonObject { ["t"] = "signal", ["to"] = to, ["data"] = data });

    public void Dispose()
    {
        try { _stop.Cancel(); } catch (Exception) { }
        try { _socket.Abort(); _socket.Dispose(); } catch (Exception) { }
    }
}
