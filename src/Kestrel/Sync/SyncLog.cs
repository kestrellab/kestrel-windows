using Kestrel.Models;

namespace Kestrel.Sync;

/// A record of each Cloud Sync pass (the iPhone's SyncLog.swift): each step, each file put in or taken from the sync
/// folder with its size and time, and every error, so a sync that stops can be followed. File names, sizes and messages
/// only: never keys, tokens or file contents. Kept in the data folder's CloudSync\sync-log.txt (at most about 2 MB; older
/// lines go first), and sent by the player from Settings › Cloud Sync. Safe from any thread.
public static class SyncLog
{
    private const long Largest = 2L << 20;
    private static readonly object Gate = new();

    public static string File => Path.Combine(AppPaths.Root, "CloudSync", "sync-log.txt");
    public static bool Exists => System.IO.File.Exists(File);

    public static void Write(string message)
    {
        var line = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture) + " " + message.Replace('\n', ' ') + "\n";
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(File)!);
                var info = new FileInfo(File);
                if (info.Exists && info.Length > Largest)
                {
                    // Keep the newer half, from a line start.
                    var bytes = System.IO.File.ReadAllBytes(File);
                    var start = (int)(bytes.Length / 2);
                    var newline = Array.IndexOf(bytes, (byte)'\n', start);
                    System.IO.File.WriteAllBytes(File, newline < 0 ? Array.Empty<byte>() : bytes[(newline + 1)..]);
                }
                System.IO.File.AppendAllText(File, line);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    /// A short description of an error for the log: its message, and its type when it isn't one of sync's own.
    public static string Describe(Exception error) =>
        error is OperationCanceledException ? "cancelled" : error.Message + (error is SyncException ? "" : $" [{error.GetType().Name}]");
}
