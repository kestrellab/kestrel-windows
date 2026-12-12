using Kestrel.Models;

namespace Kestrel.Emulation;

/// PSP ad hoc settings from builds before PSP joined OnlinePlay: moved there once, so a friend's address or the PC's PSP
/// Wi-Fi address isn't lost. The switch itself isn't: OnlinePlay asks about community servers first.
public static class PspAdHoc
{
    public static void Migrate(AppSettings settings)
    {
        if (settings.PspAdHoc == "off") return;
        Move(settings);
        OnlinePlay.Save();
        settings.Save();
    }

    internal static void Move(AppSettings settings)
    {
        var now = OnlinePlay.Current;
        switch (settings.PspAdHoc)
        {
            case "host": now.PspServer = OnlinePlay.HostHere; break;
            case "join" when OnlinePlay.IsIPv4(settings.PspAdHocAddress):
                now.PspServer = OnlinePlay.Custom;
                now.PspCustomServer = settings.PspAdHocAddress.Trim();
                break;
            case "public" when OnlinePlay.PspServers.Any(s => s.Host == settings.PspAdHocServer): now.PspServer = settings.PspAdHocServer; break;
            case "public":
                now.PspServer = OnlinePlay.Custom;
                now.PspCustomServer = settings.PspAdHocServer;
                break;
        }
        if (now.PspMac.Length == 0 && settings.PspMacAddress is { Length: 12 } mac) now.PspMac = mac.ToLowerInvariant();
        settings.PspAdHoc = "off";
    }
}
