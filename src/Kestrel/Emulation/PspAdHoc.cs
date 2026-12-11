using System.Net;
using System.Security.Cryptography;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// PSP ad hoc play over the internet (Settings › Online): PPSSPP's own networking, with a PRO ad hoc server that
/// introduces the players: a community server, this PC's built-in one (a friend joins its address), or a friend's.
/// Games then talk player to player. Nothing reaches Sony.
public static class PspAdHoc
{
    /// The community servers PPSSPP's core lists.
    public static readonly string[] PublicServers = { "socom.cc", "psp.gameplayer.club", "myneighborsushicat.com" };

    public static Dictionary<string, string> Options(AppSettings? settings)
    {
        var options = new Dictionary<string, string>();
        var mode = settings?.PspAdHoc ?? "off";
        if (settings == null || mode == "off")
        {
            options["ppsspp_enable_wlan"] = "disabled";
            return options;
        }
        options["ppsspp_enable_wlan"] = "enabled";
        // Each player needs a network address of their own (the core's default is the same on every PC).
        if (settings.PspMacAddress is not { Length: 12 } mac)
        {
            mac = "02" + Convert.ToHexString(RandomNumberGenerator.GetBytes(5)).ToLowerInvariant(); // locally administered
            settings.PspMacAddress = mac;
            settings.Save();
        }
        for (var i = 0; i < 12; i++) options[$"ppsspp_change_mac_address{i + 1:00}"] = mac[i].ToString();
        options["ppsspp_enable_upnp"] = "enabled";
        switch (mode)
        {
            case "host":
                // This PC runs the server; the friend joins this PC's internet address.
                options["ppsspp_enable_builtin_pro_ad_hoc_server"] = "enabled";
                options["ppsspp_change_pro_ad_hoc_server_address"] = "localhost";
                break;
            case "join" when Digits(settings.PspAdHocAddress) is string digits:
                options["ppsspp_enable_builtin_pro_ad_hoc_server"] = "disabled";
                options["ppsspp_change_pro_ad_hoc_server_address"] = "IP address";
                for (var i = 0; i < 12; i++) options[$"ppsspp_pro_ad_hoc_server_address{i + 1:00}"] = digits[i].ToString();
                break;
            default:
                options["ppsspp_enable_builtin_pro_ad_hoc_server"] = "disabled";
                options["ppsspp_change_pro_ad_hoc_server_address"] = PublicServers.Contains(settings.PspAdHocServer) ? settings.PspAdHocServer : PublicServers[0];
                break;
        }
        return options;
    }

    /// "203.0.113.5" as the core's twelve digit options ("203000113005"), or null if it isn't an IPv4 address.
    public static string? Digits(string? address)
    {
        if (!IPAddress.TryParse(address?.Trim(), out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return null;
        return string.Concat(ip.GetAddressBytes().Select(b => b.ToString("000")));
    }
}
