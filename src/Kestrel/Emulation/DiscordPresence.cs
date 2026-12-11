using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// Discord's "Playing" line (Settings › Discord, off until the player turns it on): the game's title, its console and
/// how long it has been played, sent to the Discord app on this PC through its local pipe (\\.\pipe\discord-ipc-N).
/// Nothing goes over the network from Kestrel Lab itself, and no file names or paths are sent. With Discord closed,
/// or the setting off, it does nothing.
public static class DiscordPresence
{
    /// Kestrel Lab's application on Discord's developer portal (the name Discord shows: "Playing Kestrel Lab").
    /// KESTREL_DISCORD_ID overrides it for testing.
    private const string BuiltInApplicationId = "1581065741187293307";
    public static string ApplicationId => Environment.GetEnvironmentVariable("KESTREL_DISCORD_ID") is { Length: > 0 } id ? id : BuiltInApplicationId;

    /// Whether the setting can do anything in this build (an application id is set).
    public static bool Available => ApplicationId.Length > 0;

    private static readonly object Gate = new();
    private static NamedPipeClientStream? _pipe;
    private static Task _work = Task.CompletedTask;

    /// A game started (EmulatorSession, the hosted emulators): shown if the setting is on.
    public static void Playing(Game game)
    {
        if (!Available || AppSettings.Shared?.DiscordPresence != true) return;
        var details = game.DisplayTitle;
        var state = game.System.Name();
        var start = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Queue(() => Send(new
        {
            cmd = "SET_ACTIVITY",
            args = new
            {
                pid = Environment.ProcessId,
                activity = new
                {
                    details = Trim(details),
                    state = Trim(state),
                    timestamps = new { start },
                    assets = new { large_image = "kestrel", large_text = "Kestrel Lab" },
                },
            },
            nonce = Guid.NewGuid().ToString(),
        }));
    }

    /// The game closed, or the setting was turned off: the line goes.
    public static void Stopped()
    {
        if (!Available) return;
        Queue(() =>
        {
            if (_pipe == null) return;
            Send(new { cmd = "SET_ACTIVITY", args = new { pid = Environment.ProcessId, activity = (object?)null }, nonce = Guid.NewGuid().ToString() });
        });
    }

    // Discord limits these fields to 128 characters and needs at least 2.
    private static string Trim(string text) => text.Length > 128 ? text[..127] + "…" : text.Length < 2 ? text + "  " : text;

    private static void Queue(Action step)
    {
        lock (Gate) _work = _work.ContinueWith(_ =>
        {
            try { step(); }
            catch (Exception error) { Log.Write("discord: " + error.Message); Close(); }
        }, TaskScheduler.Default);
    }

    private static void Send(object payload)
    {
        if (_pipe == null && !Connect()) return;
        Write(1, payload);
        var (_, reply) = Read();
        if (reply.Contains("\"evt\":\"ERROR\"")) Log.Write("discord: " + (reply.Length > 300 ? reply[..300] : reply));
        else Log.Write("discord: shown");
    }

    private static bool Connect()
    {
        for (var index = 0; index < 10; index++)
        {
            var pipe = new NamedPipeClientStream(".", $"discord-ipc-{index}", PipeDirection.InOut, PipeOptions.None);
            try { pipe.Connect(150); }
            catch (Exception) { pipe.Dispose(); continue; }
            _pipe = pipe;
            Write(0, new { v = 1, client_id = ApplicationId });
            var (op, reply) = Read();
            if (op == 1 && reply.Contains("\"READY\"")) { Log.Write("discord: connected"); return true; }
            Log.Write("discord: refused: " + (reply.Length > 200 ? reply[..200] : reply));
            Close();
            return false;
        }
        return false;
    }

    private static void Write(int op, object payload)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(payload);
        var frame = new byte[8 + json.Length];
        BitConverter.TryWriteBytes(frame.AsSpan(0, 4), op);
        BitConverter.TryWriteBytes(frame.AsSpan(4, 4), json.Length);
        json.CopyTo(frame, 8);
        _pipe!.Write(frame);
        _pipe.Flush();
    }

    private static (int op, string json) Read()
    {
        var header = new byte[8];
        ReadExactly(header);
        var op = BitConverter.ToInt32(header, 0);
        var length = BitConverter.ToInt32(header, 4);
        if (length is < 0 or > 1 << 20) throw new IOException("bad frame");
        var body = new byte[length];
        ReadExactly(body);
        var json = Encoding.UTF8.GetString(body);
        if (op == 2) throw new IOException("closed by Discord: " + json);
        return (op, json);
    }

    private static void ReadExactly(byte[] buffer)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        _pipe!.ReadExactlyAsync(buffer, timeout.Token).AsTask().GetAwaiter().GetResult();
    }

    private static void Close()
    {
        try { _pipe?.Dispose(); } catch (Exception) { }
        _pipe = null;
    }
}
