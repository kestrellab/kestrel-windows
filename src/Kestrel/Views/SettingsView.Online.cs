using System.Threading.Tasks;
using Kestrel.Design;
using Kestrel.Emulation;

namespace Kestrel.Views;

/// Settings › Community servers (iOS Settings › Online): the consoles whose own online play goes through servers run by
/// volunteers (OnlinePlay). Everything is off until the player turns it on and has read the note.
public sealed partial class SettingsView
{
    private const string CommunityPage = "Community servers";

    /// The note about community servers, once; false when the player says no.
    public static async Task<bool> AcceptOnlineNoticeAsync(Window owner)
    {
        if (OnlinePlay.Current.NoticeAccepted) return true;
        if (!await TextPrompt.ConfirmAsync(owner, OnlinePlay.NoticeTitle, OnlinePlay.NoticeText, "Turn on", "Not now")) return false;
        OnlinePlay.Current.NoticeAccepted = true;
        OnlinePlay.Save();
        return true;
    }

    private void BuildCommunityServers(StackPanel form)
    {
        var now = OnlinePlay.Current;

        Control Switch(OnlinePlay.Console console)
        {
            var toggle = new ToggleSwitch { IsChecked = now.NoticeAccepted && OnlinePlay.EnabledForAll(console), OnContent = null, OffContent = null };
            toggle.IsCheckedChanged += async (_, _) =>
            {
                var on = toggle.IsChecked == true;
                if (on && !await AcceptOnlineNoticeAsync(_app.Window)) { toggle.IsChecked = false; return; }
                OnlinePlay.SetEnabledForAll(console, on);
            };
            return Row(OnlinePlay.FeatureName(console), toggle, () => toggle.IsChecked = !(toggle.IsChecked == true), Icons.Wifi);
        }

        Control Choice(string title, string[] names, int chosen, Action<int> choose)
        {
            var box = new ComboBox { ItemsSource = names, MinWidth = 190, SelectedIndex = Math.Max(0, chosen) };
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedIndex < 0) return;
                choose(box.SelectedIndex);
                OnlinePlay.Save();
                Build();
            };
            return Row(title, box, () => box.SelectedIndex = (box.SelectedIndex + 1) % names.Length);
        }

        // A typed value, asked for in a prompt (it works with a controller too). `take` returns what is wrong, or null.
        Control Typed(string title, string shown, string label, string initial, Func<string, string?> take) => Row(title, Chevron(shown), async () =>
        {
            if (await TextPrompt.AskAsync(_app.Window, title, label, initial) is not string text) return;
            if (take(text.Trim()) is string wrong) { _app.Window.ShowToast(wrong); return; }
            OnlinePlay.Save();
            Build();
        });

        string? Address(string text, Action<string> keep)
        {
            if (text.Length > 0 && !OnlinePlay.IsIPv4(text)) return "That isn't an address like 203.0.113.5";
            keep(text);
            return null;
        }

        form.Children.Add(KTheme.Body(OnlinePlay.NoticeText + " Changes take effect when a game next starts. A game's page can differ from what's chosen here.", 13, opacity: 0.6)
            .With(t => { t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(4, 0, 4, 6); }));

        form.Children.Add(Section(null, null, Row(OnlineGuidePage, Chevron(""), () => OpenGuide("nds"), Icons.Info)));

        form.Children.Add(Section(OnlinePlay.Title(OnlinePlay.Console.nds),
            OnlinePlay.Help(OnlinePlay.Console.nds) + (OnlinePlay.DsCoreInstalled ? "" : " The second DS core isn't in this copy of Kestrel Lab, so DS games can't go online."),
            Switch(OnlinePlay.Console.nds)));
        form.Children.Add(Section(OnlinePlay.Title(OnlinePlay.Console.wii), OnlinePlay.Help(OnlinePlay.Console.wii), Switch(OnlinePlay.Console.wii)));

        var servers = OnlinePlay.Servers();
        var server = OnlinePlay.ChosenServer();
        var wifi = new List<Control>();
        if (servers.Count > 0)
            wifi.Add(Choice("Server", servers.Select(s => s.Name).ToArray(), servers.ToList().FindIndex(s => s.Id == server?.Id), i => now.WfcServer = servers[i].Id));
        wifi.Add(Row("Update the server list", null, async () =>
        {
            try
            {
                var count = await OnlinePlay.RefreshServersAsync();
                _app.Window.ShowToast($"{count} servers in the list");
                Build();
            }
            catch (Exception error) { Models.Log.Write("online: " + error.Message); _app.Window.ShowToast("Couldn't update the list. The current one is kept."); }
        }, Icons.Sync));
        if (OnlinePlay.HasLoginData)
            wifi.Add(Row("Reset Nintendo Wi-Fi login", null, async () =>
            {
                if (!await TextPrompt.ConfirmAsync(_app.Window, "Reset the Wi-Fi login?", "DS and Wii games make a new login the next time they connect, and your friend codes in them change. Game saves stay.", "Reset", "Cancel")) return;
                OnlinePlay.ResetLoginData();
                _app.Window.ShowToast("The next connection makes a new login");
                Build();
            }));
        form.Children.Add(Section("Nintendo Wi-Fi (DS and Wii)", server == null ? null : $"{server.Name}: {server.BestFor}. {server.Info}", wifi.ToArray()));

        form.Children.Add(Section(OnlinePlay.Title(OnlinePlay.Console.dreamcast), OnlinePlay.Help(OnlinePlay.Console.dreamcast),
            Switch(OnlinePlay.Console.dreamcast),
            Choice("Connects with", new[] { "Modem", "Broadband adapter" }, now.DreamcastBroadband ? 1 : 0, i => now.DreamcastBroadband = i == 1)));

        var xlink = now.GameCubeAdapter == OnlinePlay.Adapter.xlink;
        form.Children.Add(Section(OnlinePlay.Title(OnlinePlay.Console.gamecube), OnlinePlay.Help(OnlinePlay.Console.gamecube),
            Switch(OnlinePlay.Console.gamecube),
            Choice("Adapter", new[] { "Built in", "XLink Kai" }, xlink ? 1 : 0, i => now.GameCubeAdapter = i == 1 ? OnlinePlay.Adapter.xlink : OnlinePlay.Adapter.builtIn),
            xlink ? Typed("XLink Kai address", OnlinePlay.GameCubeXLinkIp() ?? "Not set", "The address of the computer running XLink Kai", now.GameCubeXLinkIp, text => Address(text, t => now.GameCubeXLinkIp = t))
                : Typed("DNS server", now.GameCubeDns.Length > 0 ? now.GameCubeDns : "Schtserv", "An address, or empty for Schtserv's", now.GameCubeDns, text => Address(text, t => now.GameCubeDns = t))));

        form.Children.Add(Section(OnlinePlay.Title(OnlinePlay.Console.nintendoSwitch), OnlinePlay.Help(OnlinePlay.Console.nintendoSwitch),
            Switch(OnlinePlay.Console.nintendoSwitch),
            Typed("Server", OnlinePlay.SwitchServer(), $"A server's name, or empty for {OnlinePlay.DefaultSwitchServer}", now.SwitchServer, text =>
            {
                var host = OnlinePlay.CleanHost(text);
                if (text.Length > 0 && host.Length == 0) return "That isn't a server name";
                now.SwitchServer = host;
                return null;
            }),
            Typed("Room passphrase", now.SwitchPassphrase.Length > 0 ? now.SwitchPassphrase : "Public rooms", "Ryujinx-1a2b3c4d, or empty for public rooms", now.SwitchPassphrase, text =>
            {
                if (text.Length > 0 && !OnlinePlay.IsValidPassphrase(text)) return "A passphrase looks like Ryujinx-1a2b3c4d";
                now.SwitchPassphrase = text;
                return null;
            }),
            Row("Make a private room", null, () =>
            {
                now.SwitchPassphrase = OnlinePlay.NewPassphrase();
                OnlinePlay.Save();
                _app.Window.ShowToast("Give your friends the new passphrase");
                Build();
            }, Icons.Key)));
    }
}
