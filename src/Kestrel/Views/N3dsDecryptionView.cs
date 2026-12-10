using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Views;

/// The card shown while Kestrel Lab decrypts an encrypted 3DS game, before it starts (iOS N3DSDecryptionView). It
/// closes by itself once the game is ready; Cancel stops the work, which continues from there next time.
public sealed class N3dsDecryptionView : IPage
{
    private readonly AppModel _app;
    private readonly Game _game;
    private readonly string _source;
    private readonly TaskCompletionSource<bool> _done = new();
    private readonly Grid _root = new();
    private readonly TextBlock _headline;
    private readonly TextBlock _detail;
    private readonly TextBlock _percent;
    private readonly ProgressBar _bar;
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center };
    private volatile bool _cancel;
    private bool _running;

    public Control View => _root;
    /// True once the game is decrypted; false when the player closed the card.
    public Task<bool> Finished => _done.Task;

    public N3dsDecryptionView(AppModel app, Game game, string source)
    {
        _app = app;
        _game = game;
        _source = source;
        _headline = KTheme.Display("", 22).With(t => { t.TextAlignment = TextAlignment.Center; t.TextWrapping = TextWrapping.Wrap; });
        _detail = KTheme.Body("", 13, opacity: 0.7).With(t => { t.TextAlignment = TextAlignment.Center; t.TextWrapping = TextWrapping.Wrap; });
        _percent = KTheme.Mono("", 15, FontWeight.SemiBold).With(t => t.HorizontalAlignment = HorizontalAlignment.Center);
        _bar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 6, Foreground = KTheme.Solid(KTheme.V), Background = KTheme.Tint(0.12), CornerRadius = new CornerRadius(3) };
        var symbol = new Border
        {
            Width = 64, Height = 64, CornerRadius = new CornerRadius(18), Background = KTheme.Tint(0.08), HorizontalAlignment = HorizontalAlignment.Center,
            Child = KTheme.Icon(Icons.Key, 28, KTheme.Brand).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }),
        };
        var card = KTheme.GlassCard(UI.VStack(18, symbol, _headline, UI.VStack(8, _bar, _percent), _detail, _buttons), 28);
        card.Background = KTheme.Solid(KTheme.Substrate.Opacity(0.96));
        card.Padding = new Thickness(24);
        card.Width = 460;
        card.HorizontalAlignment = HorizontalAlignment.Center;
        card.VerticalAlignment = VerticalAlignment.Center;
        card.BoxShadow = KTheme.Shadow(Colors.Black.Opacity(0.45), 30, 14);
        _root.Children.Add(card);
        Start();
    }

    private void Start()
    {
        _cancel = false;
        _running = true;
        Show("Preparing your game", "Kestrel Lab decrypts this 3DS game once with your aes_keys.txt, into its data folder. Your own file isn't changed.", progress: 0);
        SetButtons(("Cancel", () => { _cancel = true; Show("Stopping…", _detail.Text ?? "", null); }));
        Task.Run(() =>
        {
            try
            {
                N3dsDecryption.Run(_game, _source, value => Dispatcher.UIThread.Post(() => Progress(value)), () => _cancel);
                Dispatcher.UIThread.Post(() =>
                {
                    _running = false;
                    Show("Ready to play", "The decrypted copy is kept, so this happens only once.", 1);
                    SetButtons();
                    DispatcherTimer.RunOnce(() => Close(true), TimeSpan.FromSeconds(1.2));
                });
            }
            catch (N3dsDecryption.Failure failure)
            {
                Log.Write($"3ds decryption {_game.Path}: {failure.Status} {failure.Detail}");
                Dispatcher.UIThread.Post(() => Failed(failure));
            }
            catch (Exception error)
            {
                Log.Write($"3ds decryption {_game.Path}: {error}");
                Dispatcher.UIThread.Post(() => Failed(new N3dsDecryption.Failure(N3dsDecryption.IoError, error.Message)));
            }
        });
    }

    private void Failed(N3dsDecryption.Failure failure)
    {
        _running = false;
        var cancelled = failure.Status == N3dsDecryption.Cancelled;
        Show(cancelled ? "Paused" : "This game can't start yet", failure.Message, null);
        var buttons = new List<(string, Action)>();
        if (failure.Status is N3dsDecryption.MissingKey or N3dsDecryption.KeysFileError or N3dsDecryption.NeedsSeed)
            buttons.Add(("System files", () => { Close(false); _app.Window.ShowSheet(new SettingsView(_app, SettingsView.SystemFilesPage)); }));
        else buttons.Add((cancelled ? "Continue" : "Try again", Start));
        buttons.Add(("Close", () => Close(false)));
        SetButtons(buttons.ToArray());
    }

    private void Progress(double value)
    {
        if (!_running) return;
        _bar.Value = value;
        _percent.Text = $"{value:P0}";
    }

    private void Show(string headline, string detail, double? progress)
    {
        _headline.Text = headline;
        _detail.Text = detail;
        _bar.IsVisible = _percent.IsVisible = progress != null || _running;
        if (progress is double value) Progress(value);
    }

    private void SetButtons(params (string title, Action action)[] buttons)
    {
        _buttons.Children.Clear();
        for (var i = 0; i < buttons.Length; i++)
        {
            var (title, action) = buttons[i];
            _buttons.Children.Add(KTheme.Capsule(KTheme.Display(title, 15, FontWeight.SemiBold).With(t => t.VerticalAlignment = VerticalAlignment.Center),
                i == 0 ? KTheme.Brand : KTheme.Tint(0.12), 40, 20).Tap(action));
        }
    }

    private void Close(bool decrypted)
    {
        if (_done.Task.IsCompleted) return;
        _cancel = true;
        _app.Window.CloseSheet();
        _done.TrySetResult(decrypted);
    }

    public void Activate() => _app.Pad.Push("n3dsDecryption", command =>
    {
        if (command is PadCommand.back or PadCommand.menu)
        {
            if (_running) _cancel = true;
            else Close(false);
        }
    }, capturesMenu: true);

    public void Deactivate() => _app.Pad.Pop("n3dsDecryption");

    public void Refresh() { }
}
