using System.Runtime.InteropServices;
using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Models;

namespace Kestrel.Views;

/// The quick menu (iOS QuickPanel): status, the game and interface sound levels, Keep awake and Layout, by mouse or
/// controller. A small panel hanging from the top-right controls.
public sealed class QuickPanel : IPage
{
    private enum Row { game, sounds, music, keepAwake, layout }

    private readonly AppModel _app;
    private readonly Border _root;
    private readonly StackPanel _rows = new() { Spacing = 8 };
    private int _selection;

    public Control View => _root;

    public QuickPanel(AppModel app)
    {
        _app = app;
        var close = new Border
        {
            Child = KTheme.Icon(Icons.Close, 13), Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = KTheme.Tint(0.12),
        }.Tap(() => _app.Window.TogglePanel());
        var header = new DockPanel();
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        if (_app.Pad.IsConnected)
        {
            var pad = UI.HStack(6, KTheme.Icon(Icons.Controller, 13, KTheme.Tint(0.8)), KTheme.Mono("On", 13).With(t => t.Foreground = KTheme.Tint(0.8)));
            pad.Margin = new Thickness(0, 0, 10, 0);
            pad.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(pad, Dock.Right);
            header.Children.Add(pad);
        }
        header.Children.Add(new StatusCluster(large: true));

        var content = UI.VStack(10, header, _rows);
        _root = KTheme.GlassCard(content, 28);
        _root.Background = new SolidColorBrush(KTheme.Substrate.Opacity(0.92));
        _root.Padding = new Thickness(14);
        _root.Width = 344;
        _root.HorizontalAlignment = HorizontalAlignment.Right;
        _root.VerticalAlignment = VerticalAlignment.Top;
        _root.Margin = new Thickness(12, 58, 12, 8);
        _root.BoxShadow = KTheme.Shadow(Colors.Black.Opacity(0.45), 30, 14);
        Build();
    }

    private void Build()
    {
        _rows.Children.Clear();
        _rows.Children.Add(Level(Row.game, "Game", Icons.Controller, _app.Settings.GameLevel, value => _app.Settings.GameLevel = value));
        _rows.Children.Add(Level(Row.sounds, "Sounds", Icons.Waveform, _app.Settings.SoundLevel, value => _app.Settings.SoundLevel = value));
        _rows.Children.Add(Level(Row.music, "Music", Icons.Music, _app.Settings.MusicLevel, value => { _app.Settings.MusicLevel = value; _app.Audio.MusicChanged(); }));
        var toggles = new UniformGrid { Columns = 2 };
        toggles.Children.Add(Toggle(Row.keepAwake, "Keep awake", _app.Settings.KeepAwake ? "On" : "Off", Icons.Moon, ToggleKeepAwake).Pad(0, 0, 5, 0));
        toggles.Children.Add(Toggle(Row.layout, "Layout", AppSettings.LayoutLabel(_app.Settings.Layout), Icons.Grid, () => _app.CycleLayout()).Pad(5, 0, 0, 0));
        _rows.Children.Add(toggles);
    }

    private Border RowBackground(Row row, Control child)
    {
        var selected = _selection == (int)row;
        return new Border
        {
            Child = child,
            CornerRadius = new CornerRadius(14),
            Background = KTheme.Tint(selected ? 0.14 : 0.06),
            BorderBrush = KTheme.Brand,
            BorderThickness = new Thickness(selected && _app.Pad.IsConnected ? 2 : 0),
            Padding = new Thickness(12, 10),
        };
    }

    private Control Level(Row row, string title, string glyph, double value, Action<double> set)
    {
        var slider = new Slider { Minimum = 0, Maximum = 1, Value = value, Margin = new Thickness(0, -6, 0, -10) };
        slider.ValueChanged += (_, e) =>
        {
            set(e.NewValue);
            _app.Settings.Save();
        };
        var label = UI.HStack(12, KTheme.Icon(glyph, 16), KTheme.Body(title, 14, FontWeight.SemiBold).With(t => t.VerticalAlignment = VerticalAlignment.Center));
        var percent = KTheme.Mono($"{Math.Round(value * 100)}%", 12).With(t => { t.Foreground = KTheme.Tint(0.6); t.HorizontalAlignment = HorizontalAlignment.Right; t.VerticalAlignment = VerticalAlignment.Center; });
        slider.ValueChanged += (_, e) => percent.Text = $"{Math.Round(e.NewValue * 100)}%";
        var top = new Grid();
        top.Children.Add(label);
        top.Children.Add(percent);
        return RowBackground(row, UI.VStack(4, top, slider));
    }

    private Control Toggle(Row row, string title, string value, string glyph, Action action)
    {
        var stack = UI.VStack(4, KTheme.Icon(glyph, 18), KTheme.Body(title, 13, FontWeight.SemiBold).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.TextWrapping = TextWrapping.NoWrap; }),
            KTheme.Mono(value, 11).With(t => { t.Foreground = KTheme.Tint(0.6); t.HorizontalAlignment = HorizontalAlignment.Center; }));
        return RowBackground(row, stack).Tap(() =>
        {
            _selection = (int)row;
            action();
            Build();
        });
    }

    private void ToggleKeepAwake()
    {
        _app.Settings.KeepAwake = !_app.Settings.KeepAwake;
        _app.Settings.Save();
    }

    public void Activate() => _app.Pad.Push("panel", Handle, capturesMenu: true);

    public void Deactivate() => _app.Pad.Pop("panel");

    public void Refresh() => Build();

    private void Handle(PadCommand command)
    {
        var rows = Enum.GetValues<Row>().Length;
        switch (command)
        {
            case PadCommand.up:
                _selection = _selection == (int)Row.layout ? (int)Row.music : Math.Max(0, _selection - 1);
                Build();
                break;
            case PadCommand.down:
                _selection = Math.Min(rows - 1, _selection + 1);
                Build();
                break;
            case PadCommand.left or PadCommand.right:
                var step = command == PadCommand.left ? -0.1 : 0.1;
                switch ((Row)_selection)
                {
                    case Row.game: _app.Settings.GameLevel = Math.Clamp(Math.Round((_app.Settings.GameLevel + step) * 10) / 10, 0, 1); break;
                    case Row.sounds: _app.Settings.SoundLevel = Math.Clamp(Math.Round((_app.Settings.SoundLevel + step) * 10) / 10, 0, 1); break;
                    case Row.music:
                        _app.Settings.MusicLevel = Math.Clamp(Math.Round((_app.Settings.MusicLevel + step) * 10) / 10, 0, 1);
                        _app.Audio.MusicChanged();
                        break;
                    case Row.keepAwake when command == PadCommand.right: _selection = (int)Row.layout; break;
                    case Row.layout when command == PadCommand.left: _selection = (int)Row.keepAwake; break;
                }
                _app.Settings.Save();
                Build();
                break;
            case PadCommand.confirm:
                if (_selection == (int)Row.keepAwake) ToggleKeepAwake();
                else if (_selection == (int)Row.layout) _app.CycleLayout();
                Build();
                break;
            case PadCommand.back or PadCommand.menu:
                _app.Window.TogglePanel();
                break;
        }
    }
}

/// Keeps the screen on while a game plays (Keep awake).
public static class KeepAwake
{
    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    private const uint Continuous = 0x80000000, DisplayRequired = 0x00000002, SystemRequired = 0x00000001;

    public static void Set(bool on) => SetThreadExecutionState(on ? Continuous | DisplayRequired | SystemRequired : Continuous);
}
