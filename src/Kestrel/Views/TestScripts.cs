using System.Threading.Tasks;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Kestrel.Models;

namespace Kestrel.Views;

/// KESTREL_TEST_SCRIPT, for testing without a person or keyboard focus: steps separated by ";": "wait 2", "key Down"
/// (a key pressed and released), "shot name" (a picture of the window into KESTREL_TEST_OUT), "close". The main window
/// also takes "game Title" (opens that library game's page) and "join CODE" (joins a netplay room); the player takes
/// "host" (opens a netplay room) and "hold Key seconds". Toasts go to the log.
public static class TestScripts
{
    public static readonly string? Script = Environment.GetEnvironmentVariable("KESTREL_TEST_SCRIPT");

    public static async void Run(Window window, string script, Action<object?, KeyEventArgs> down, Action<object?, KeyEventArgs> up,
        Action<string>? openGame = null, Func<string, string, Task>? other = null)
    {
        var output = Environment.GetEnvironmentVariable("KESTREL_TEST_OUT") ?? ".";
        foreach (var raw in script.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = raw.Split(' ', 2, StringSplitOptions.TrimEntries);
            var argument = parts.Length > 1 ? parts[1] : "";
            try
            {
                switch (parts[0])
                {
                    case "wait":
                        await Task.Delay(TimeSpan.FromSeconds(double.Parse(argument, System.Globalization.CultureInfo.InvariantCulture)));
                        break;
                    case "key" when Enum.TryParse<Key>(argument, out var key):
                        down(window, new KeyEventArgs { Key = key, RoutedEvent = InputElement.KeyDownEvent });
                        await Task.Delay(120);
                        up(window, new KeyEventArgs { Key = key, RoutedEvent = InputElement.KeyUpEvent });
                        await Task.Delay(250);
                        break;
                    // A controller's button in the menus ("pad confirm").
                    case "pad" when Enum.TryParse<Kestrel.Controller.PadCommand>(argument, out var button):
                        Kestrel.Controller.ControllerManager.UsingPad = true;
                        Kestrel.Controller.ControllerManager.Current?.Send(button);
                        await Task.Delay(200);
                        break;
                    case "size" when argument.Split(' ') is [var wide, var high]:
                        window.Width = double.Parse(wide);
                        window.Height = double.Parse(high);
                        break;
                    case "game":
                        openGame?.Invoke(argument);
                        break;
                    case "shot":
                        var size = new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height);
                        using (var target = new RenderTargetBitmap(size))
                        {
                            target.Render(window);
                            target.Save(Path.Combine(output, argument + ".png"));
                        }
                        // Its dialogs, and theirs (the on-screen keyboard over a prompt).
                        var dialogs = window.OwnedWindows.SelectMany(w => w.OwnedWindows.Prepend(w)).ToList();
                        for (var i = 0; i < dialogs.Count; i++)
                        {
                            using var picture = new RenderTargetBitmap(new PixelSize((int)dialogs[i].Bounds.Width, (int)dialogs[i].Bounds.Height));
                            picture.Render(dialogs[i]);
                            picture.Save(Path.Combine(output, $"{argument}-{i + 1}.png"));
                        }
                        break;
                    case "close":
                        window.Close();
                        return;
                    case "hold" when argument.Split(' ') is [var name, var seconds] && Enum.TryParse<Key>(name, out var held):
                        down(window, new KeyEventArgs { Key = held, RoutedEvent = InputElement.KeyDownEvent });
                        await Task.Delay(TimeSpan.FromSeconds(double.Parse(seconds, System.Globalization.CultureInfo.InvariantCulture)));
                        up(window, new KeyEventArgs { Key = held, RoutedEvent = InputElement.KeyUpEvent });
                        break;
                    default:
                        // The window's own steps: the player's "host", the main window's "join CODE".
                        if (other != null) await other(parts[0], argument);
                        break;
                }
            }
            catch (Exception error) { Log.Write($"test step {raw}: {error.Message}"); }
        }
    }
}
