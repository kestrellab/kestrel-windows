using System.Runtime.InteropServices;

namespace Kestrel.Models;

/// The games played last in the menu of Kestrel Lab's taskbar button (and its Start entry), as the iPhone app's icon
/// has its quick actions. Each opens its game with --play; an open Kestrel Lab takes it over (SingleInstance).
public static class JumpList
{
    private const int Most = 8;
    private static string? _shown;

    /// Called whenever the library changes; does nothing while the list would be the same.
    public static void Update(AppSettings settings, LibraryStore library)
    {
        // A test's own data folder has no business in the player's taskbar.
        if (Environment.GetEnvironmentVariable("KESTREL_DATA_FOLDER") is { Length: > 0 } && Environment.GetEnvironmentVariable("KESTREL_TEST_JUMPLIST") != "1") return;
        // Kid mode's filter applies here too: RecentGames are the games shown.
        var games = settings.TaskbarRecent ? library.RecentGames.Take(Most).ToList() : new List<Game>();
        var key = string.Join('|', games.Select(g => g.Id + g.DisplayTitle + g.Path));
        if (key == _shown) return;
        _shown = key;
        try { Write(games); }
        catch (Exception error) { Log.Write("taskbar menu: " + error.Message); }
    }

    private static void Write(List<Game> games)
    {
        var list = (ICustomDestinationList)new DestinationList();
        try
        {
            if (games.Count == 0) { list.DeleteList(null); Log.Write("taskbar menu: cleared"); return; }
            var arrayId = typeof(IObjectArray).GUID;
            list.BeginList(out var slots, ref arrayId, out var removed);
            // Windows refuses the whole list if it has a game the player just took off it by hand.
            var taken = Arguments((IObjectArray)removed);
            var items = (IObjectCollection)new ObjectCollection();
            var count = 0;
            foreach (var game in games)
            {
                var arguments = DesktopShortcut.PlayArguments(game);
                if (count >= Math.Max(1, (int)slots) || taken.Contains(arguments)) continue;
                items.AddObject(DesktopShortcut.Link(game, arguments));
                count++;
            }
            if (count > 0)
            {
                var result = list.AppendCategory("Recent games", (IObjectArray)items);
                // Refused while Windows is set not to show recent items in these menus: the player's choice stands.
                if (result < 0) Log.Write($"taskbar menu: Windows said 0x{result:X8}");
            }
            list.CommitList();
            Log.Write($"taskbar menu: {count} games");
        }
        finally { Marshal.ReleaseComObject(list); }
    }

    private static HashSet<string> Arguments(IObjectArray array)
    {
        var found = new HashSet<string>();
        array.GetCount(out var count);
        var id = typeof(DesktopShortcut.IShellLinkW).GUID;
        var text = Marshal.AllocCoTaskMem(4096 * 2);
        try
        {
            for (uint i = 0; i < count; i++)
            {
                array.GetAt(i, ref id, out var item);
                ((DesktopShortcut.IShellLinkW)item).GetArguments(text, 4096);
                found.Add(Marshal.PtrToStringUni(text) ?? "");
            }
        }
        catch (Exception) { }
        finally { Marshal.FreeCoTaskMem(text); }
        return found;
    }

    [ComImport, Guid("77f10cf0-3db5-4966-b520-b7c54fd35ed6")]
    private class DestinationList { }

    [ComImport, Guid("2d3468c1-36a7-43b6-ac24-d3f02fd9607a")]
    private class ObjectCollection { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("6332debf-87b5-4670-90c0-5e57b408a49e")]
    private interface ICustomDestinationList
    {
        void SetAppID([MarshalAs(UnmanagedType.LPWStr)] string id);
        void BeginList(out uint slots, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object removed);
        [PreserveSig] int AppendCategory([MarshalAs(UnmanagedType.LPWStr)] string name, IObjectArray items);
        void AppendKnownCategory(int category);
        void AddUserTasks(IObjectArray items);
        void CommitList();
        void GetRemovedDestinations(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object removed);
        [PreserveSig] int DeleteList([MarshalAs(UnmanagedType.LPWStr)] string? id);
        void AbortList();
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("92CA9DCD-5622-4bba-A805-5E9F541BD8C9")]
    private interface IObjectArray
    {
        void GetCount(out uint count);
        void GetAt(uint index, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object item);
    }

    /// IObjectArray's two come first, as COM lays them out.
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("5632b1a4-e38a-400a-928a-d4cd63230295")]
    private interface IObjectCollection
    {
        void GetCount(out uint count);
        void GetAt(uint index, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object item);
        void AddObject([MarshalAs(UnmanagedType.IUnknown)] object item);
        void AddFromArray(IObjectArray items);
        void RemoveObjectAt(uint index);
        void Clear();
    }
}
