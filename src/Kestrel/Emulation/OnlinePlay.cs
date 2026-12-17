using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// Online play through the cores' own network code and community servers run by volunteers (the iPhone's
/// OnlinePlay.swift and NintendoWFC.swift):
/// - Dreamcast (Flycast): the modem or broadband adapter, through Flycast's DCNet service.
/// - GameCube (Dolphin): the broadband adapter, built in (with a DNS server, for Phantasy Star Online servers) or
///   through an XLink Kai engine on a computer on the same network.
/// - DS (melonDS DS, cores/build-core-melondsds.sh) and Wii (Dolphin): Nintendo Wi-Fi Connection through the community servers that replaced it (WiiLink WFC, Wiimmfi,
///   AltWFC, PKMClassic). WiiLink WFC also patches the disc at boot with WiiLink's own codes.
/// - Switch (Ryujinx): local wireless over the internet through a Ryujinx LDN server.
/// Earlier builds kept PSP ad hoc in AppSettings (PspAdHoc.Migrate moves it here).
///
/// Everything is off until the player turns it on, in Settings › Online (every game of a console) or in a game's own
/// settings, and only after they have read the note about community servers (NoticeText). Off means off: the
/// Dreamcast's modem reaches nothing (flycast-0003), the GameCube's adapter is unplugged, and the Wii's lookups of
/// Nintendo names fail (dolphin-0010). Nothing here ever talks to Nintendo or Sony servers, and no core is told about any.
public static class OnlinePlay
{
    public enum Console { dreamcast, psp, gamecube, nds, wii, nintendoSwitch }

    public static Console? ConsoleOf(GameSystem system) => system switch
    {
        GameSystem.dreamcast => Console.dreamcast,
        GameSystem.psp => Console.psp,
        GameSystem.gamecube => Console.gamecube,
        GameSystem.wii => Console.wii,
        GameSystem.nds => Console.nds,
        GameSystem.nintendoSwitch => Console.nintendoSwitch,
        _ => null,
    };

    public static string Title(Console console) => console switch
    {
        Console.dreamcast => "Dreamcast",
        Console.psp => "PlayStation Portable",
        Console.gamecube => "GameCube",
        Console.nds => "Nintendo DS",
        Console.nintendoSwitch => "Nintendo Switch",
        _ => "Wii",
    };

    /// The switch's name, in Settings and in a game's settings.
    public static string FeatureName(Console console) => console switch
    {
        Console.dreamcast => "Online (DCNet)",
        Console.psp => "Online ad hoc and infrastructure",
        Console.gamecube => "Broadband adapter",
        Console.nintendoSwitch => "Local wireless over internet",
        _ => "Nintendo Wi-Fi Connection",
    };

    public static string Help(Console console) => console switch
    {
        Console.dreamcast => "When a game dials out, Flycast's DCNet service connects it to the community servers. Known to work: Phantasy Star Online (ver. 1 and 2), Quake III Arena, ChuChu Rocket!, Alien Front Online, Daytona USA and about 60 more listed at flyca.st. In the game's own network settings, any dial-up login works (DCNet suggests flycast1 / password). Some games ask for their own sign-up on the server.",
        Console.psp => "Ad hoc games (Monster Hunter Freedom Unite, Tekken 6, GTA Liberty City and Vice City Stories, Dissidia, Ridge Racer and more) meet other players on the server you pick; popular servers relay the traffic, so no router setup is needed. Every player must pick the same server. Infrastructure games (WipEout Pure and Pulse, MotorStorm Arctic Edge, Medal of Honor Heroes, SOCOM Fireteam Bravo, Syphon Filter Dark Mirror, Metal Gear Solid Portable Ops, OutRun 2006, EA sports titles) use the revival servers PPSSPP lists for each game. Choose a nickname others won't mistake for someone else.",
        Console.gamecube => "Built in: the game gets its own internet connection, with the DNS server you set. Phantasy Star Online Episode I & II and Episode III, and Homeland, connect to community servers this way (the default is Schtserv's). XLink Kai: the game's LAN traffic goes to an XLink Kai engine on a computer on the same network, which links it with other players. For the LAN games Mario Kart: Double Dash!!, Kirby Air Ride, 1080° Avalanche and Homeland. XLink Kai needs its own free account, made on that computer.",
        Console.nds => "DS games that used Nintendo Wi-Fi Connection (Mario Kart DS, the Pokémon games, Animal Crossing: Wild World, Tetris DS and many more) connect to the community server you pick under Nintendo Wi-Fi. In the game, choose its Nintendo WFC option; the first time, the game makes a new Wi-Fi login and friend code. Online DS games run on a second DS core (melonDS DS), which keeps your game's save but not its save states.",
        Console.nintendoSwitch => "Games' local wireless mode (Mario Kart 8 Deluxe, Super Smash Bros. Ultimate, Splatoon 2 and 3 local play, Animal Crossing: New Horizons, Monster Hunter Rise, Mario Party Superstars and others) reaches players on other Ryujinx-family emulators through an LDN server. Everyone needs the same game version, and a passphrase keeps a room private. Local wireless keeps the console's timing: if the game runs below full speed here, players can lose the connection. This is never Nintendo Switch Online and never connects to Nintendo.",
        _ => "Wii games that used Nintendo Wi-Fi Connection connect to the community server you pick under Nintendo Wi-Fi. With WiiLink WFC, Mario Kart Wii and about 300 other Wii discs are patched with WiiLink's own codes when they start. With the other servers, Wii games only get the DNS server, which may not be enough.",
    };

    public const string NoticeTitle = "Community servers";
    public const string NoticeText = "Online play connects to servers run by volunteers, not by Kestrel Lab and not by Nintendo, Sony or Sega. The server and the other players can see your IP address, and they see the name you play under. Servers have their own rules and can go offline at any time. Cheats, save-state loading, rewind and fast-forward are off while a game plays online.";

    /// Schtserv's Phantasy Star Online server, Dolphin's default for the built-in adapter (MAIN_BBA_BUILTIN_DNS).
    public const string DefaultGameCubeDns = "3.18.217.27";

    public enum Adapter { builtIn, xlink }

    // MARK: Stored settings (online.json in the data folder)

    public sealed class Settings
    {
        public bool NoticeAccepted { get; set; }
        /// On for every game of the console, by console name.
        public Dictionary<string, bool> All { get; set; } = new();
        /// A game's own choice; missing follows the console's.
        public Dictionary<Guid, bool> Games { get; set; } = new();
        /// Dreamcast: the broadband adapter instead of the modem (for the few games that use it).
        public bool DreamcastBroadband { get; set; }
        public Adapter GameCubeAdapter { get; set; } = Adapter.builtIn;
        public string GameCubeDns { get; set; } = "";
        public string GameCubeXLinkIp { get; set; } = "";
        /// The Nintendo Wi-Fi server's id (wfc-servers.json).
        public string WfcServer { get; set; } = DefaultServerId;
        /// DS: a fixed id made once for this PC, from which melonDS DS derives the DS's Wi-Fi address (never shown).
        public string DsId { get; set; } = "";
        /// PSP: the ad hoc server's host from PspServers, or Custom for PspCustomServer. Empty is PPSSPP's default.
        public string PspServer { get; set; } = "";
        public string PspCustomServer { get; set; } = "";
        /// PSP: the nickname other players see (3 to 16 letters, digits, - and _).
        public string PspNickname { get; set; } = "";
        /// PSP: the Wi-Fi address made once for this PC, as 12 hex digits (never shown).
        public string PspMac { get; set; } = "";
        /// Switch: the LDN server's host; empty is the Ryujinx community's.
        public string SwitchServer { get; set; } = "";
        /// Switch: a private room's passphrase (Ryujinx-1a2b3c4d), or empty for public rooms.
        public string SwitchPassphrase { get; set; } = "";
        /// Switch: the name games call the player, online and off (EmulatorOptions.SwitchPlayerName); empty is "Player".
        public string SwitchPlayerName { get; set; } = "";
    }

    private static readonly object Gate = new();
    private static Settings? _settings;
    private static string FilePath => Path.Combine(AppPaths.Root, "online.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    /// The current settings. Change them, then call Save.
    public static Settings Current
    {
        get
        {
            lock (Gate)
            {
                if (_settings != null) return _settings;
                try { if (File.Exists(FilePath)) _settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json); }
                catch (Exception error) { Log.Write("online: " + error.Message); }
                return _settings ??= new Settings();
            }
        }
    }

    public static void Save()
    {
        lock (Gate)
        {
            try { File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, Json)); }
            catch (Exception error) { Log.Write("online: couldn't save: " + error.Message); }
        }
    }

    /// Forgets the loaded settings (another data folder was chosen).
    public static void Reload() { lock (Gate) _settings = null; }

    public static bool EnabledForAll(Console console) => Current.All.TryGetValue(console.ToString(), out var on) && on;

    public static void SetEnabledForAll(Console console, bool on) { Current.All[console.ToString()] = on; Save(); }

    public static bool? GameChoice(Guid game) => Current.Games.TryGetValue(game, out var on) ? on : null;

    public static void SetGameChoice(Guid game, bool? on)
    {
        if (on is bool value) Current.Games[game] = value; else Current.Games.Remove(game);
        Save();
    }

    /// Whether the game starts online: its own choice, else the console's, and only once the note has been read.
    public static bool IsOn(GameSystem system, Guid game)
    {
        if (ConsoleOf(system) is not { } console || !Current.NoticeAccepted) return false;
        return GameChoice(game) ?? EnabledForAll(console);
    }

    public static string GameCubeDns()
    {
        var text = Current.GameCubeDns.Trim();
        return IsIPv4(text) ? text : DefaultGameCubeDns;
    }

    public static string? GameCubeXLinkIp()
    {
        var text = Current.GameCubeXLinkIp.Trim();
        return IsIPv4(text) ? text : null;
    }

    /// The Ryujinx community's LDN server (Ryujinx.Common SharedConstants.DefaultLanPlayHost).
    // MARK: PSP (PPSSPP, ppsspp-0003)

    /// Ad hoc servers from PPSSPP's own list (assets/adhoc-servers.json, shipped beside the core), all relaying, so
    /// no router setup is needed. socom.cc is PPSSPP's default.
    public static readonly IReadOnlyList<PspHost> PspServers = new[]
    {
        new PspHost("socom.cc", "Socom Adhoc Server", "France · PPSSPP's default · relay"),
        new PspHost("psp.mgn.pub", "Madness Gaming Network", "Alaska, USA · relay"),
        new PspHost("psi-hate.com", "Psi-Hate", "Minnesota, USA · relay"),
        new PspHost("eahub.eu", "EA Nation Hub", "France · relay · mostly Medal of Honor Heroes 2 and Need for Speed"),
    };

    /// An ad hoc server row in Settings: its host, name and a line about it.
    public sealed record PspHost(string Host, string Name, string Detail);

    /// PspServer's value for "a server of my own" (PspCustomServer).
    public const string Custom = "custom";
    /// PspServer's value for "host for a friend": this PC runs PPSSPP's own ad hoc server, and friends enter its address.
    public const string HostHere = "host";

    /// The ad hoc server PPSSPP uses: the chosen one from the list, or the player's own.
    public static string PspServer()
    {
        var chosen = Current.PspServer;
        if (chosen == HostHere) return "localhost";
        if (chosen == Custom) return CleanHost(Current.PspCustomServer);
        return PspServers.Any(server => server.Host == chosen) ? chosen : PspServers[0].Host;
    }

    /// PPSSPP takes a nickname of 3 to 16 letters, digits, dashes and underscores; anything else is dropped so the core
    /// never falls back to "PPSSPP", a name many players share.
    public static string CleanPspNickname(string text) =>
        new string(text.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').Take(16).ToArray());

    public static string? PspNickname() => CleanPspNickname(Current.PspNickname) is { Length: >= 3 } name ? name : null;

    /// The PSP's Wi-Fi address, made once for this PC so other players see the same PSP every time: locally
    /// administered and unicast, never a real vendor's. One hex digit per PPSSPP option.
    public static string PspMacDigits()
    {
        lock (Gate)
        {
            var digits = Current.PspMac;
            if (digits.Length != 12 || !digits.All(char.IsAsciiHexDigit))
            {
                var bytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(6);
                bytes[0] = (byte)((bytes[0] & 0xFC) | 0x02);
                digits = Convert.ToHexString(bytes).ToLowerInvariant();
                Current.PspMac = digits;
                Save();
            }
            return digits.ToLowerInvariant();
        }
    }

    public const string DefaultSwitchServer = "ldn.ryujinx.app";

    public static string SwitchServer() => CleanHost(Current.SwitchServer) is { Length: > 0 } host ? host : DefaultSwitchServer;

    /// Ryujinx's private-room passphrases look like "Ryujinx-1a2b3c4d" (Ryujinx.Common Patterns.LdnPassphrase).
    public static bool IsValidPassphrase(string text) => System.Text.RegularExpressions.Regex.IsMatch(text, "^Ryujinx-[0-9a-f]{8}$");

    public static string NewPassphrase() => "Ryujinx-" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();

    public static string SwitchPassphrase() => Current.SwitchPassphrase.Trim() is var text && IsValidPassphrase(text) ? text : "";

    /// A host name or address as typed: no scheme, path, port or spaces; empty when it has anything else.
    public static string CleanHost(string text)
    {
        var host = text.Trim().ToLowerInvariant();
        if (host.IndexOf("://", StringComparison.Ordinal) is var scheme and >= 0) host = host[(scheme + 3)..];
        host = new string(host.TakeWhile(c => c is not ('/' or ':' or ' ')).ToArray());
        return host.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-') ? host : "";
    }

    /// What the Switch emulator starts with (its Start options "ldnServer" and "ldnPassphrase"): both empty unless
    /// the player turned local wireless over internet on for the game.
    public static Dictionary<string, string> SwitchStart(Guid game)
    {
        var on = IsOn(GameSystem.nintendoSwitch, game);
        return new Dictionary<string, string>
        {
            ["ldnServer"] = on ? SwitchServer() : "",
            ["ldnPassphrase"] = on ? SwitchPassphrase() : "",
        };
    }

    public static bool IsIPv4(string text)
    {
        var parts = text.Split('.');
        return parts.Length == 4 && parts.All(part => part.Length is > 0 and <= 3 && part.All(char.IsAsciiDigit) && int.Parse(part) <= 255);
    }

    /// A public IPv4 address: not private, loopback, link-local, shared, multicast or reserved.
    public static bool IsPublicIPv4(string text)
    {
        if (!IsIPv4(text)) return false;
        var parts = text.Split('.').Select(int.Parse).ToArray();
        var (a, b) = (parts[0], parts[1]);
        if (a is 0 or 10 or 127 || a >= 224) return false;
        if (a == 169 && b == 254) return false;
        if (a == 172 && b is >= 16 and <= 31) return false;
        if (a == 192 && b == 168) return false;
        if (a == 100 && b is >= 64 and <= 127) return false;
        return true;
    }

    // MARK: Nintendo Wi-Fi servers

    public sealed record Server(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("dns")] string Dns,
        [property: JsonPropertyName("site")] string Site,
        [property: JsonPropertyName("bestFor")] string BestFor,
        [property: JsonPropertyName("info")] string Info,
        [property: JsonPropertyName("ds")] bool Ds,
        // How Wii games use it: "wiilink" (WiiLink's patch codes at boot), "dns" (the DNS server alone; may not be
        // enough) or "none".
        [property: JsonPropertyName("wii")] string Wii)
    {
        public bool PatchesWiiGames => Wii == "wiilink";
        public bool SupportsWii => Wii is "wiilink" or "dns";
    }

    private sealed record ServerList(
        [property: JsonPropertyName("version")] int Version,
        [property: JsonPropertyName("servers")] List<Server> Servers);

    public const string DefaultServerId = "wiilink";

    /// Kestrel Lab's own copy of the list, the only place a refresh downloads from.
    public const string RefreshUrl = "https://raw.githubusercontent.com/kestrellab/kestrel-iphone/main/Texel/Resources/Online/wfc-servers.json";

    private static string OnlineFolder => Path.Combine(AppPaths.Root, "Online");
    private static string DownloadedListPath => Path.Combine(OnlineFolder, "wfc-servers.json");

    private static byte[]? Resource(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Kestrel.Emulation.Online." + name);
        if (stream == null) return null;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private static ServerList? Decode(byte[]? data)
    {
        if (data == null) return null;
        try { return JsonSerializer.Deserialize<ServerList>(data); } catch { return null; }
    }

    /// The usable entries of a list: public addresses, known Wii modes, no repeated ids.
    private static List<Server> Usable(ServerList list)
    {
        var seen = new HashSet<string>();
        return list.Servers.Where(server => !string.IsNullOrEmpty(server.Id) && !string.IsNullOrEmpty(server.Name)
            && IsPublicIPv4(server.Dns) && server.Wii is "wiilink" or "dns" or "none" && seen.Add(server.Id)).ToList();
    }

    /// The servers to offer: a downloaded list when it is at least as new as the app's own, else the app's own.
    public static IReadOnlyList<Server> Servers()
    {
        var bundled = Decode(Resource("wfc-servers.json"));
        if (File.Exists(DownloadedListPath) && Decode(File.ReadAllBytes(DownloadedListPath)) is { } downloaded
            && downloaded.Version >= (bundled?.Version ?? 0) && Usable(downloaded) is { Count: > 0 } entries)
            return entries;
        return bundled != null ? Usable(bundled) : new List<Server>();
    }

    public static Server? ChosenServer()
    {
        var all = Servers();
        return all.FirstOrDefault(server => server.Id == Current.WfcServer)
            ?? all.FirstOrDefault(server => server.Id == DefaultServerId) ?? all.FirstOrDefault();
    }

    /// Downloads Kestrel Lab's copy of the list and keeps it when it is usable. Returns the number of servers.
    public static async Task<int> RefreshServersAsync()
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("KestrelLab");
        var data = await client.GetByteArrayAsync(RefreshUrl);
        if (Decode(data) is not { } list || Usable(list) is not { Count: > 0 } entries)
            throw new InvalidDataException("The downloaded list had no usable servers. The current list is kept.");
        Directory.CreateDirectory(OnlineFolder);
        File.WriteAllBytes(DownloadedListPath, data);
        return entries.Count;
    }

    /// Where WiiLink's patch codes go for the Dolphin core (<folder>\<ID4>D<revision>.txt).
    private static string WiiLinkFolder => Path.Combine(OnlineFolder, "WiiLink");

    /// Puts WiiLink's patch codes where the Dolphin core reads them, once per version of the app's file. Returns the
    /// folder, or null when there are none.
    public static string? InstallWiiLinkPatches()
    {
        var data = Resource("wiilink-wfc-patches.json");
        if (data == null) return null;
        var folder = WiiLinkFolder;
        var marker = Path.Combine(folder, ".source.json");
        try
        {
            if (File.Exists(marker) && File.ReadAllBytes(marker).AsSpan().SequenceEqual(data)) return folder;
            using var document = JsonDocument.Parse(data);
            if (!document.RootElement.TryGetProperty("patches", out var patches) || patches.ValueKind != JsonValueKind.Object) return null;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.CreateDirectory(folder);
            var count = 0;
            foreach (var entry in patches.EnumerateObject())
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(entry.Name, "^[A-Z0-9]{4}D[0-9]{2}$") || entry.Value.GetString() is not string codes) continue;
                File.WriteAllText(Path.Combine(folder, entry.Name + ".txt"), codes + "\n", new UTF8Encoding(false));
                count++;
            }
            if (count == 0) return null;
            File.WriteAllBytes(marker, data);
            return folder;
        }
        catch (Exception error)
        {
            Log.Write("online: WiiLink's codes couldn't be put in place: " + error.Message);
            return null;
        }
    }

    // MARK: DS (melonDS DS)

    public const string DsCore = "melondsds_libretro";

    /// The DS core with Wi-Fi (melonDS DS) is in this copy.
    public static bool DsCoreInstalled => File.Exists(Path.Combine(AppPaths.Cores, DsCore + ".dll"));

    /// A DS game starts on melonDS DS instead of the usual DS core: Nintendo Wi-Fi is on for it and the core is here.
    public static bool UsesDsCore(Guid game) => DsCoreInstalled && IsOn(GameSystem.nds, game);

    /// The options a DS game starts with on melonDS DS. The picture matches the usual DS core's (one layout, the
    /// game's screen order), the built-in BIOS and firmware keep the Wi-Fi login in wfcsettings.bin, and the Wi-Fi
    /// address comes from this PC's own id (DsUsername), so players don't share the built-in firmware's. Off, the
    /// emulated Wi-Fi has no internet at all.
    public static Dictionary<string, string> DsOptions(bool on, bool swapScreens, string layout = DualScreens.Stacked)
    {
        var options = new Dictionary<string, string>
        {
            ["melonds_console_mode"] = "ds", ["melonds_boot_mode"] = "direct", ["melonds_sysfile_mode"] = "builtin",
            ["melonds_render_mode"] = "software", ["melonds_touch_mode"] = "touch", ["melonds_show_cursor"] = "touching",
            ["melonds_number_of_screen_layouts"] = "1", ["melonds_screen_layout1"] = DualScreens.MelonDsDsLayout(layout, swapScreens),
            ["melonds_hybrid_small_screen"] = "one",
            ["melonds_screen_gap"] = "0", ["melonds_firmware_username"] = "melonDS DS",
            ["melonds_mac_address_mode"] = "from-username",
            ["melonds_network_mode"] = "disabled", ["melonds_firmware_wfc_dns"] = "0.0.0.0",
        };
        if (on && ChosenServer() is { Ds: true } server)
        {
            options["melonds_network_mode"] = "indirect";
            options["melonds_firmware_wfc_dns"] = server.Dns;
        }
        return options;
    }

    /// The name melonDS DS is given (RETRO_ENVIRONMENT_GET_USERNAME): a fixed id made once for this PC.
    public static string DsUsername()
    {
        var id = Current.DsId;
        if (id.Length != 16 || !id.All(char.IsAsciiHexDigit))
        {
            Current.DsId = id = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
            Save();
        }
        return "kestrel-" + id;
    }

    /// The usual DS core keeps a game's save as Saves\<file name>.sav; melonDS DS hands it to the app as battery memory
    /// (EmulatorSession.BatteryFile). EmulatorSession copies the newer one over the other before a game starts, and
    /// melonDS DS's saves to both, so the game continues where it left off on either core.
    public static string DsLegacySave(string content) => Path.Combine(AppPaths.Saves, Path.GetFileNameWithoutExtension(content) + ".sav");

    /// Where the DS keeps its Nintendo Wi-Fi login.
    public static string DsLoginFile => Path.Combine(AppPaths.SystemFiles, "melonDS DS", "wfcsettings.bin");

    /// Where the Wii keeps its Nintendo Wi-Fi login (the WFC user id behind every friend code).
    public static string WiiLoginFile => Path.Combine(WiiNand.Root, "shared2", "DWC_AUTHDATA");

    public static bool HasLoginData => File.Exists(DsLoginFile) || File.Exists(WiiLoginFile);

    /// Clears the DS's and the Wii's saved Nintendo Wi-Fi login (the DS's Wi-Fi settings, which melonDS DS makes again). The next connection makes a new one, and games' friend codes
    /// change. Game saves are left alone. Returns how many files were removed.
    public static int ResetLoginData()
    {
        var removed = 0;
        foreach (var file in new[] { DsLoginFile, WiiLoginFile })
        {
            try { if (File.Exists(file)) { File.Delete(file); removed++; } }
            catch (Exception error) { Log.Write("online: " + error.Message); }
        }
        return removed;
    }

    // MARK: Launch

    /// The variables the patched cores read (flycast-0003, dolphin-0010, dolphin-0011). Every launch sets or clears all
    /// of them, so nothing from an earlier game carries over. KESTREL_NETPLAY_RTC (the host's clock, seconds since 1970)
    /// and KESTREL_NETPLAY_GCI_A (the host's saves as slot A's GCI folder) are for a GameCube match started the
    /// large-console way (docs/online-cores.md section 4, message 20); until then they are always cleared.
    public static readonly string[] EnvironmentNames =
        { "KESTREL_DC_NETWORK", "KESTREL_BBA_DNS", "KESTREL_BBA_XLINK_IP", "KESTREL_WFC_DNS", "KESTREL_WFC_GECKO_DIR", "KESTREL_PPSSPP_ADHOC_SERVER",
          "KESTREL_NETPLAY_RTC", "KESTREL_NETPLAY_GCI_A" };

    /// What one game starts with: core options for its core, and the environment the core reads.
    public sealed record Launch(bool IsOn, Dictionary<string, string> Options, Dictionary<string, string?> Environment, string? Username = null);

    /// The launch for a game on `coreName`. `allowed` is false when the game joins a Kestrel netplay game, which
    /// keeps online services off.
    /// A game started for a Kestrel room (the game page's "Play online with a friend"): this start only, without the
    /// community servers, which a room can't play alongside. The game's own choice stays.
    public static Guid? OffForRoom;

    public static Launch For(GameSystem system, Guid game, string coreName, bool allowed = true)
    {
        if (OffForRoom == game) { allowed = false; OffForRoom = null; }
        var on = allowed && IsOn(system, game);
        var options = new Dictionary<string, string>();
        var environment = EnvironmentNames.ToDictionary(name => name, _ => (string?)null);
        string? username = null;
        switch (coreName)
        {
            case DsCore:
                var prefs = GamePreferences.For(game);
                foreach (var (key, value) in DsOptions(on, prefs.DsSwapScreens, DualScreens.For(prefs, GameSystem.nds))) options[key] = value;
                username = DsUsername();
                on = on && options["melonds_network_mode"] == "indirect";
                break;
            case "flycast_libretro":
                // Off: no DCNet and no direct connection either (flycast-0003). UPnP is never used.
                options["reicast_dcnet"] = on ? "enabled" : "disabled";
                options["reicast_upnp"] = "disabled";
                options["reicast_emulate_bba"] = on && system == GameSystem.dreamcast && Current.DreamcastBroadband ? "enabled" : "disabled";
                if (!on) environment["KESTREL_DC_NETWORK"] = "off";
                break;
            case "ppsspp_libretro":
            {
                // PPSSPP's own WLAN: ad hoc games meet on the chosen server (ppsspp-0003), infrastructure games use the
                // revival servers in its infra-dns.json. The core's own server
                // and UPnP only for a player who hosts for a friend. Off, no WLAN.
                options["ppsspp_enable_wlan"] = on ? "enabled" : "disabled";
                var hosts = on && Current.PspServer == HostHere;
                options["ppsspp_enable_upnp"] = hosts ? "enabled" : "disabled";
                options["ppsspp_enable_builtin_pro_ad_hoc_server"] = hosts ? "enabled" : "disabled";
                if (on)
                {
                    environment["KESTREL_PPSSPP_ADHOC_SERVER"] = PspServer() is { Length: > 0 } server ? server : null;
                    var mac = PspMacDigits();
                    for (var i = 0; i < 12; i++) options[$"ppsspp_change_mac_address{i + 1:00}"] = mac[i].ToString();
                    username = PspNickname();
                }
                break;
            }
            case "dolphin_libretro":
            {
                // The broadband adapter is GameCube only. XLink Kai without an address has nowhere to send the game's
                // traffic: the adapter stays unplugged.
                var adapter = Current.GameCubeAdapter;
                var xlink = GameCubeXLinkIp();
                var plugged = on && system == GameSystem.gamecube && (adapter == Adapter.builtIn || xlink != null);
                options["dolphin_gc_sp1"] = plugged ? (adapter == Adapter.builtIn ? "12" : "10") : "255";
                if (plugged && adapter == Adapter.builtIn) environment["KESTREL_BBA_DNS"] = GameCubeDns();
                if (plugged && adapter == Adapter.xlink) environment["KESTREL_BBA_XLINK_IP"] = xlink;
                // Nintendo Wi-Fi on the Wii (dolphin-0010): the community DNS server and WiiLink's patch codes. Unset
                // for GameCube games and with Nintendo Wi-Fi off, so Nintendo's names stay unresolved.
                if (on && system == GameSystem.wii && ChosenServer() is { SupportsWii: true } server)
                {
                    environment["KESTREL_WFC_DNS"] = server.Dns;
                    // Without the codes the game would still reach WiiLink's DNS, but unpatched: leave the folder unset.
                    if (server.PatchesWiiGames) environment["KESTREL_WFC_GECKO_DIR"] = InstallWiiLinkPatches();
                }
                break;
            }
        }
        return new Launch(on && options.Count > 0, options, environment, username);
    }

    /// Sets the environment before the core loads (the cores read it from the live process environment).
    public static void Apply(Launch launch)
    {
        foreach (var (name, value) in launch.Environment) System.Environment.SetEnvironmentVariable(name, value);
        LibretroCore.Username = launch.Username;
        if (launch.IsOn) Log.Write("online: on (" + string.Join(", ", launch.Environment.Where(item => item.Value != null).Select(item => item.Key)) + ")");
    }

    // MARK: Self-check

    /// `KestrelLab.exe --online-check <report.txt>`: the server list, what each console's games start with on and off,
    /// WiiLink's codes put in place, and the cores built with the online patches. Exit code 0 when every check passed.
    public static int SelfCheck(string reportPath)
    {
        var report = new StringBuilder();
        var failed = 0;
        void Expect(bool ok, string what)
        {
            report.AppendLine((ok ? "ok   " : "FAIL ") + what);
            if (!ok) failed++;
        }
        try
        {
            var servers = Servers();
            Expect(servers.Count >= 4, $"{servers.Count} Nintendo Wi-Fi servers in the app's list");
            Expect(servers.All(server => IsPublicIPv4(server.Dns)), "every server is a public address");
            Expect(ChosenServer()?.Id == DefaultServerId, "WiiLink WFC is the default server");
            Expect(!IsPublicIPv4("192.168.1.1") && !IsPublicIPv4("10.0.0.1") && !IsPublicIPv4("1.2.3") && IsPublicIPv4("167.235.229.36"), "public address check");

            var game = Guid.NewGuid();
            Current.NoticeAccepted = false;
            Current.All[Console.wii.ToString()] = true;
            Expect(!IsOn(GameSystem.wii, game), "nothing is on before the note is read");
            Current.NoticeAccepted = true;
            Expect(IsOn(GameSystem.wii, game), "on for every Wii game once the note is read");
            Current.Games[game] = false;
            Expect(!IsOn(GameSystem.wii, game), "a game's own choice wins");
            Current.Games.Remove(game);
            Expect(!IsOn(GameSystem.nes, game), "consoles without online play stay off");

            // Off: every variable is cleared, the Dreamcast's network is off, the adapter unplugged.
            var off = For(GameSystem.dreamcast, game, "flycast_libretro");
            Expect(!off.IsOn && off.Options["reicast_dcnet"] == "disabled" && off.Environment["KESTREL_DC_NETWORK"] == "off", "Dreamcast off: no DCNet, network off");
            var cubeOff = For(GameSystem.gamecube, game, "dolphin_libretro");
            Expect(cubeOff.Options["dolphin_gc_sp1"] == "255" && cubeOff.Environment.Values.All(value => value == null), "GameCube off: adapter unplugged");

            Current.All[Console.dreamcast.ToString()] = true;
            Current.All[Console.gamecube.ToString()] = true;
            var dc = For(GameSystem.dreamcast, game, "flycast_libretro");
            Expect(dc.IsOn && dc.Options["reicast_dcnet"] == "enabled" && dc.Environment["KESTREL_DC_NETWORK"] == null, "Dreamcast on: DCNet");
            var cube = For(GameSystem.gamecube, game, "dolphin_libretro");
            Expect(cube.Options["dolphin_gc_sp1"] == "12" && cube.Environment["KESTREL_BBA_DNS"] == DefaultGameCubeDns
                && cube.Environment["KESTREL_WFC_DNS"] == null, "GameCube on: built-in adapter with Schtserv's DNS, no Wii Wi-Fi");
            Current.GameCubeAdapter = Adapter.xlink;
            Expect(For(GameSystem.gamecube, game, "dolphin_libretro").Options["dolphin_gc_sp1"] == "255", "XLink Kai without an address stays unplugged");
            Current.GameCubeXLinkIp = "192.168.1.20";
            var xlink = For(GameSystem.gamecube, game, "dolphin_libretro");
            Expect(xlink.Options["dolphin_gc_sp1"] == "10" && xlink.Environment["KESTREL_BBA_XLINK_IP"] == "192.168.1.20", "XLink Kai with an address");
            Current.GameCubeAdapter = Adapter.builtIn;

            var wii = For(GameSystem.wii, game, "dolphin_libretro");
            var wiiLink = servers.First(server => server.Id == DefaultServerId);
            Expect(wii.IsOn && wii.Environment["KESTREL_WFC_DNS"] == wiiLink.Dns && wii.Options["dolphin_gc_sp1"] == "255", "Wii on: WiiLink WFC's DNS server");
            var folder = wii.Environment["KESTREL_WFC_GECKO_DIR"];
            var codes = folder != null && Directory.Exists(folder) ? Directory.GetFiles(folder, "*.txt") : Array.Empty<string>();
            Expect(codes.Length > 100, $"WiiLink's codes in place ({codes.Length} discs)");
            var mkw = folder != null ? Path.Combine(folder, "RMCED00.txt") : "";
            Expect(File.Exists(mkw) && File.ReadAllLines(mkw).Where(line => line.Length > 0).All(line => System.Text.RegularExpressions.Regex.IsMatch(line, "^[0-9A-F]{8} [0-9A-F]{8}$")),
                "Mario Kart Wii's codes are lines Dolphin reads");
            Current.WfcServer = "wiimmfi";
            var dnsOnly = For(GameSystem.wii, game, "dolphin_libretro");
            Expect(dnsOnly.Environment["KESTREL_WFC_DNS"] != null && dnsOnly.Environment["KESTREL_WFC_GECKO_DIR"] == null, "Wiimmfi: the DNS server alone, no codes");
            Expect(For(GameSystem.wii, game, "dolphin_libretro", allowed: false).Environment.Values.All(value => value == null), "joining a netplay game keeps online off");

            Apply(wii);
            Expect(System.Environment.GetEnvironmentVariable("KESTREL_WFC_DNS") != null, "the environment is set for the core");
            Apply(For(GameSystem.wii, Guid.NewGuid(), "dolphin_libretro", allowed: false));
            Expect(EnvironmentNames.All(name => System.Environment.GetEnvironmentVariable(name) == null), "the next game clears it");

            Current.WfcServer = DefaultServerId;
            var dsOff = For(GameSystem.nds, game, DsCore);
            Expect(!dsOff.IsOn && dsOff.Options["melonds_network_mode"] == "disabled" && !UsesDsCore(game), "DS off: no internet, the usual DS core");
            Current.All[Console.nds.ToString()] = true;
            var ds = For(GameSystem.nds, game, DsCore);
            Expect(ds.IsOn && ds.Options["melonds_network_mode"] == "indirect" && ds.Options["melonds_firmware_wfc_dns"] == wiiLink.Dns
                && ds.Username is { Length: 24 } && ds.Username == For(GameSystem.nds, game, DsCore).Username, "DS on: WiiLink WFC's DNS server, the same Wi-Fi id every time");
            Expect(UsesDsCore(game) == DsCoreInstalled && DsCoreInstalled, "DS games online start on melonDS DS");
            Expect(DsOptions(false, false)["melonds_screen_layout1"] == "top-bottom" && DsOptions(false, true, DualScreens.LargeRight)["melonds_screen_layout1"] == "hybrid-bottom"
                && DsOptions(false, false, DualScreens.SideBySide)["melonds_screen_layout1"] == "left-right", "melonDS DS takes the DS screen layout");
            Expect(DsLegacySave(@"C:\Games\Mario Kart DS.nds").EndsWith(@"Saves\Mario Kart DS.sav"), "the usual DS core's save file");

            Expect(SwitchStart(game)["ldnServer"] == "", "Switch local wireless stays off by default");
            Current.All[Console.nintendoSwitch.ToString()] = true;
            Expect(SwitchStart(game)["ldnServer"] == DefaultSwitchServer && SwitchStart(game)["ldnPassphrase"] == "", "Switch on: the Ryujinx community's server, public rooms");
            Current.SwitchServer = "https://My-Server.example:30456/";
            Current.SwitchPassphrase = NewPassphrase();
            Expect(SwitchStart(game)["ldnServer"] == "my-server.example" && IsValidPassphrase(SwitchStart(game)["ldnPassphrase"]), "a server of the player's own and a private room");
            Current.SwitchPassphrase = "letmein";
            Expect(SwitchStart(game)["ldnPassphrase"] == "", "a passphrase Ryujinx wouldn't take is left out");

            var pspOff = For(GameSystem.psp, game, "ppsspp_libretro");
            Expect(!pspOff.IsOn && pspOff.Options["ppsspp_enable_wlan"] == "disabled" && pspOff.Environment["KESTREL_PPSSPP_ADHOC_SERVER"] == null,
                "PSP off: no Wi-Fi");
            Current.All[Console.psp.ToString()] = true;
            Current.PspNickname = "Mario Fan!! 2026 extra long";
            var psp = For(GameSystem.psp, game, "ppsspp_libretro");
            var macDigits = string.Concat(Enumerable.Range(1, 12).Select(i => psp.Options[$"ppsspp_change_mac_address{i:00}"]));
            Expect(psp.IsOn && psp.Options["ppsspp_enable_wlan"] == "enabled" && psp.Environment["KESTREL_PPSSPP_ADHOC_SERVER"] == "socom.cc"
                && psp.Username == "MarioFan2026extr", $"PSP on: PPSSPP's default server, a nickname PPSSPP takes ({psp.Username})");
            Expect((Convert.ToByte(macDigits[..2], 16) & 3) == 2 && macDigits == string.Concat(Enumerable.Range(1, 12).Select(i =>
                For(GameSystem.psp, game, "ppsspp_libretro").Options[$"ppsspp_change_mac_address{i:00}"])), $"the same made-up Wi-Fi address every time ({macDigits[..2]}...)");
            Current.PspServer = Custom;
            Current.PspCustomServer = "http://Adhoc.Example.org/";
            Current.PspNickname = "ab";
            var own = For(GameSystem.psp, game, "ppsspp_libretro");
            Expect(own.Environment["KESTREL_PPSSPP_ADHOC_SERVER"] == "adhoc.example.org" && own.Username == null, "a server of the player's own; a too-short nickname is left out");

            Expect(own.Options["ppsspp_enable_builtin_pro_ad_hoc_server"] == "disabled" && own.Options["ppsspp_enable_upnp"] == "disabled", "no server of its own and no UPnP on a community server");
            Current.PspServer = HostHere;
            var host = For(GameSystem.psp, game, "ppsspp_libretro");
            Expect(host.Environment["KESTREL_PPSSPP_ADHOC_SERVER"] == "localhost" && host.Options["ppsspp_enable_builtin_pro_ad_hoc_server"] == "enabled", "hosting for a friend runs the server here");
            Current.PspServer = "";
            Current.PspMac = "";
            var old = new AppSettings { PspAdHoc = "join", PspAdHocAddress = "203.0.113.5", PspMacAddress = "02AABBCCDDEE" };
            PspAdHoc.Move(old);
            Expect(old.PspAdHoc == "off" && PspServer() == "203.0.113.5" && PspMacDigits() == "02aabbccddee", "an earlier build's PSP settings are kept");

            // The cores in this build carry the online patches (read from the files, without loading the cores).
            var cores = Path.Combine(AppContext.BaseDirectory, "cores");
            Expect(FileHas(Path.Combine(cores, "dolphin_libretro.dll"), "kestrel_dolphin_wfc"), "the Dolphin core has the Nintendo Wi-Fi redirect");
            Expect(FileHas(Path.Combine(cores, "dolphin_libretro.dll"), "KESTREL_BBA_DNS"), "the Dolphin core reads the adapter's addresses");
            Expect(FileHas(Path.Combine(cores, "flycast_libretro.dll"), "KESTREL_DC_NETWORK"), "the Flycast core has the network-off switch");
            Expect(FileHas(Path.Combine(cores, "ppsspp_libretro.dll"), "KESTREL_PPSSPP_ADHOC_SERVER"), "the PPSSPP core takes the chosen ad hoc server");
            foreach (var list in new[] { "adhoc-servers.json", "infra-dns.json" })
                Expect(File.Exists(Path.Combine(cores, "ppsspp_libretro_assets", "PPSSPP", list)), $"PPSSPP's {list} ships with the core");
        }
        catch (Exception error)
        {
            report.AppendLine("FAIL threw: " + error);
            failed++;
        }
        finally
        {
            Reload();
        }
        report.AppendLine(failed == 0 ? "PASS" : $"{failed} failed");
        File.WriteAllText(reportPath, report.ToString());
        return failed == 0 ? 0 : 1;
    }

    /// Whether a file contains the ASCII text (a core's exported name or the variable it reads).
    private static bool FileHas(string path, string text)
    {
        if (!File.Exists(path)) return false;
        var needle = Encoding.ASCII.GetBytes(text);
        var buffer = new byte[1 << 20];
        var carry = 0;
        using var file = File.OpenRead(path);
        int read;
        while ((read = file.Read(buffer, carry, buffer.Length - carry)) > 0)
        {
            var length = carry + read;
            if (buffer.AsSpan(0, length).IndexOf(needle) >= 0) return true;
            carry = Math.Min(needle.Length - 1, length);
            Buffer.BlockCopy(buffer, length - carry, buffer, 0, carry);
        }
        return false;
    }
}
