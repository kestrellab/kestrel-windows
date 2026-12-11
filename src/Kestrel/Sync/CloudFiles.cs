using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Kestrel.Sync;

/// Cloud folders on this PC (OneDrive, Dropbox, Google Drive, iCloud Drive): where they are, and keeping their files
/// off C:. Windows plays games in place, so a game added from iCloud Drive (which can only live in the user folder on
/// C:) is copied into Kestrel Lab's data folder and its iCloud copy freed again, as Explorer's "Free up space" does.
public static class CloudFiles
{
    public sealed record Provider(string Name, string Folder, string HowToMove)
    {
        /// The drive it is on ("C:").
        public string Drive => Path.GetPathRoot(Folder)?.TrimEnd('\\') ?? "";
        public bool OnSystemDrive => string.Equals(Path.GetPathRoot(Folder), Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase);
        /// Its Kestrel Lab Sync folder, if the iPhone (or another PC) has made one there.
        public string? SyncFolder => Directory.Exists(Path.Combine(Folder, SyncLibrary.FolderName)) ? Path.Combine(Folder, SyncLibrary.FolderName) : null;
    }

    /// The cloud folders this PC has, found where each desktop app records them. Nothing is downloaded or opened.
    public static List<Provider> Find()
    {
        var found = new List<Provider>();
        void Add(string name, string? folder, string how)
        {
            if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder) && !found.Any(p => string.Equals(p.Folder, folder, StringComparison.OrdinalIgnoreCase)))
                found.Add(new Provider(name, folder, how));
        }
        const string oneDriveHow = "OneDrive: open OneDrive's Settings › Account › Unlink this PC, sign in again and choose a folder on another drive (E:) when it asks where to keep your files.";
        try
        {
            using var accounts = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive\Accounts");
            foreach (var name in accounts?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                using var account = accounts!.OpenSubKey(name);
                Add(name == "Personal" ? "OneDrive" : "OneDrive (" + name + ")", account?.GetValue("UserFolder") as string, oneDriveHow);
            }
        }
        catch (Exception) { }
        Add("OneDrive", Environment.GetEnvironmentVariable("OneDrive"), oneDriveHow);

        // Dropbox records its folder in info.json, in AppData (Roaming or Local).
        foreach (var root in new[] { Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData })
        {
            try
            {
                var info = Path.Combine(Environment.GetFolderPath(root), "Dropbox", "info.json");
                if (!File.Exists(info)) continue;
                using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(info));
                foreach (var account in json.RootElement.EnumerateObject())
                    if (account.Value.ValueKind == System.Text.Json.JsonValueKind.Object && account.Value.TryGetProperty("path", out var path))
                        Add("Dropbox", path.GetString(), "Dropbox: open Dropbox's Preferences › Sync › Dropbox folder location › Move, and choose a folder on E:.");
            }
            catch (Exception) { }
        }

        // Google Drive for desktop shows My Drive on a drive letter of its own and keeps its cache in AppData on C:.
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                var myDrive = Path.Combine(drive.RootDirectory.FullName, "My Drive");
                if (drive.IsReady && Directory.Exists(myDrive))
                    Add("Google Drive", myDrive, "Google Drive streams files and keeps a cache on C:: open Google Drive's Settings (gear) › Preferences › Local cached files directory, and choose a folder on E:. Or set My Drive to Mirror files into a folder on E:.");
            }
            catch (Exception) { }
        }

        foreach (var drive in SyncLibrary.ICloudDriveFolders())
            Add("iCloud Drive", drive, "iCloud Drive can only be in your user folder on C:. Kestrel Lab copies games from it into its own data folder and frees the iCloud copy, so it doesn't fill C:.");
        return found;
    }

    /// Whether a file is inside iCloud Drive on this PC.
    public static bool InICloudDrive(string file) =>
        SyncLibrary.ICloudDriveFolders().Any(drive => Path.GetFullPath(file).StartsWith(Path.GetFullPath(drive).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));

    /// Copies a game from iCloud Drive into `<data folder>\Games\<console>\` and frees its iCloud copy. Returns the copy,
    /// or the original path if the copy couldn't be made (then nothing is freed).
    public static string TakeFromICloud(string file, string console)
    {
        try
        {
            foreach (var bad in Path.GetInvalidFileNameChars()) console = console.Replace(bad, ' ');
            var folder = Path.Combine(Models.AppPaths.Root, "Games", console.Trim());
            Directory.CreateDirectory(folder);
            var target = Path.Combine(folder, Path.GetFileName(file));
            if (!File.Exists(target) || new FileInfo(target).Length != new FileInfo(file).Length)
            {
                var partial = target + ".part";
                File.Copy(file, partial, overwrite: true); // reading downloads it from iCloud first
                File.Move(partial, target, overwrite: true);
            }
            Free(file);
            Models.Log.Write($"icloud: copied {Path.GetFileName(file)} into the library and freed its iCloud copy");
            return target;
        }
        catch (Exception error)
        {
            Models.Log.Write("icloud: couldn't copy " + Path.GetFileName(file) + ": " + error.Message);
            return file;
        }
    }

    private const uint FileAttributePinned = 0x00080000, FileAttributeUnpinned = 0x00100000;

    /// Frees a cloud file's local copy: unpinned (Explorer's "Free up space") and dehydrated, so only the placeholder
    /// stays. Quietly does nothing for a file that isn't a cloud placeholder.
    public static void Free(string file)
    {
        try
        {
            var attributes = GetFileAttributesW(file);
            if (attributes == uint.MaxValue) return;
            SetFileAttributesW(file, (attributes | FileAttributeUnpinned) & ~FileAttributePinned);
            using var handle = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            CfDehydratePlaceholder(handle, 0, -1, 0, IntPtr.Zero);
        }
        catch (Exception) { } // cldapi.dll missing, not a placeholder, or the provider refuses: the file just stays
    }

    /// Frees every file in a folder that the provider holds a copy of (Explorer's "Free up space"); files not uploaded
    /// yet are only marked, and go once they are. Returns the bytes given back.
    public static long FreeFolder(string folder)
    {
        long freed = 0;
        if (!Directory.Exists(folder)) return 0;
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            var before = OnDisk(file);
            Free(file);
            freed += Math.Max(0, before - OnDisk(file));
        }
        return freed;
    }

    /// Whether a folder's files are cloud placeholders that can be freed. Some iCloud for Windows setups keep ordinary
    /// full copies instead, which nothing can free.
    public static bool HasPlaceholders(string folder)
    {
        const uint ReparsePoint = 0x400, Offline = 0x1000, RecallOnOpen = 0x40000, RecallOnDataAccess = 0x400000;
        try
        {
            return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Take(200).Any(file =>
                GetFileAttributesW(file) is var a && a != uint.MaxValue
                && (a & (ReparsePoint | Offline | RecallOnOpen | RecallOnDataAccess | FileAttributePinned | FileAttributeUnpinned)) != 0);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    /// The bytes a file takes on the drive (0 for a name-only cloud file).
    public static long OnDisk(string file)
    {
        var low = GetCompressedFileSizeW(file, out var high);
        return low == uint.MaxValue && Marshal.GetLastWin32Error() != 0 ? 0 : ((long)high << 32) + low;
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetCompressedFileSizeW(string path, out uint high);

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFileAttributesW(string path);

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetFileAttributesW(string path, uint attributes);

    [DllImport("cldapi.dll")]
    private static extern int CfDehydratePlaceholder(Microsoft.Win32.SafeHandles.SafeFileHandle handle, long startingOffset, long length, int flags, IntPtr overlapped);
}
