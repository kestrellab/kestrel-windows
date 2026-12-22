using Avalonia.Platform.Storage;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Views;

/// A game, full screen. Escape, Guide or holding Menu (Start) opens the pause card: Resume, Restart, Exit game,
/// Save state and Load state, laid out and worded as the iOS GamePauseCard.
public sealed class PlayerWindow : Window
{
    private enum PauseItem { resume, restart, exit, save, load, speed, rewind, undoLoad, screenshot, record, disc, settings, cheats, playerOne, achievements, online, keypad, saves, volume, glow, lynxRotation, manual }
    /// The cheats panel (iOS GameCheatsView): three actions, then the game's cheats.
    private List<GameCheat>? _cheats;
    private int _cheatIndex;
    private const int CheatActions = 3;
    /// Where the cheat list was scrolled to: the panel is rebuilt on each change, and keeps its place.
    private Vector _cheatScroll;
    private bool _cheatBusy;
    private TextBox? _cheatName, _cheatCode;
    /// A controller's way around the typed cheat's form.
    private PadWalk? _formWalk;
    private enum SettingRow { aspect, smooth, effect, language, resolution, widescreen, noInterlacing, dsSwap, hdTextures, runAhead, fastSpeed, wiiController, wiiMotionPlus, wiiSwing, wholePixels, picture, fullScreen, graphics, core, coreOptions, controls, profile, soundDelay, screenLayout, lynxRotate, motion, motionPlayer, aimMotion, sensitivity, invert, recenter }
    /// Game settings › Core options: the running core's own options, grouped by its categories, saved for this game.
    private List<LibretroCore.CoreOption>? _coreOptions;
    /// Game settings › Controller layout: what each button does on this console, changeable while playing.
    private bool _controlsOpen;
    private int _controlIndex;
    private int? _capturingKey;
    private Vector _controlsScroll;
    private Vector _settingsScroll;
    /// Where the player dragged the pause card by its top; back to the middle each time the menu opens.
    private Vector _cardOffset;
    private Dictionary<string, string> _coreCategories = new();
    private Dictionary<string, string> _coreValues = new();
    private int _coreIndex;
    private Vector _coreScroll;
    private readonly GamePreferences _prefs;
    /// The sound delay the game started with (it can change only at the next start).
    private readonly int _soundDelayAtStart;
    /// The game's own settings, open in the card (iOS GamePreferencesView).
    private List<SettingRow>? _settingRows;
    private int _settingIndex;
    /// (current, count) when the game has more than one disc.
    private (int current, int count) _discs;
    /// The save picker (iOS "Saves"): the newest states, three across.
    private List<SaveSlot>? _picking;
    /// The keypad key chosen while the pause menu's keypad is open.
    private int? _keypadIndex;
    /// The keypad works in this game; not online, where only the controllers' buttons travel.
    // Online, the keypad goes into the room as buttons (Keypads.Held), on the consoles whose cores read it that way.
    private bool KeypadHere => _session.Netplay == null ? _session.Core.UsesKeypad : _session.Game.System.InButtons();
    private int _pickIndex;
    private const int PickColumns = 4, PickLimit = 60;
    /// Saves marked in the picker (X or Space), for Delete to remove together.
    private readonly HashSet<string> _marked = new();
    private bool _confirmDelete;
    private readonly Dictionary<string, Bitmap?> _pickPictures = new();
    /// The moment before the last load, for Undo load.
    private byte[]? _beforeLoad;
    /// Waiting to go on from the newest save once the game runs (Settings › Resume where you left off).
    private bool _resumePending;

    private readonly AppModel _app;
    private readonly EmulatorSession _session;
    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly AspectPanel _screen = new();
    private readonly ScreenEffectOverlay _effect = new();
    private readonly ShaderScreen _shader = new();
    private readonly BezelPanel? _bezel;
    /// The Delta skin chosen for this console (Settings › Display › Skins), in place of a bezel; null without one.
    private readonly SkinPanel? _skin;
    private readonly Grid _pauseLayer = new() { IsVisible = false };
    private readonly Border _toast;
    private readonly TextBlock _toastText;
    private DispatcherTimer? _toastTimer;
    /// "2x" while fast-forwarding, "Rewinding" while stepping back (iOS: the speed label in the corner).
    private readonly TextBlock _badgeText = KTheme.Body("", 13, FontWeight.SemiBold);
    private readonly Border _badge;
    private WriteableBitmap? _bitmap;
    private readonly GpuScreen? _gpu;
    private readonly GameLoadingView? _loading;
    private long _shownSerial = -1;
    private bool _closing;
    private bool _paused;
    private bool _confirmRestart, _confirmExit;
    private PauseItem _selected = PauseItem.resume;
    private SaveSlot? _latestSlot;
    private SaveSlot? _startSlot;
    private readonly Dictionary<PauseItem, Border> _actionViews = new();

    public PlayerWindow(AppModel app, EmulatorSession session)
    {
        _app = app;
        _session = session;
        session.RecordingEnded += OnRecordingEnded;
        Title = $"{session.Game.DisplayTitle} - Kestrel Lab";
        Icon = app.Window.Icon;
        Background = Brushes.Black;
        Width = 1280;
        Height = 800;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowState = TestScript == null && !app.Settings.WindowedGames ? WindowState.FullScreen : WindowState.Normal;
        _screen.Children.Add(_image);
        _screen.Children.Add(_shader);
        _shader.SetSystem(session.Game.System);
        if (session.Core.UsesGpu && Environment.GetEnvironmentVariable("KESTREL_GPU_PRESENT") != "0")
        {
            // GPU cores: the picture goes straight from the graphics card to the window; the read-back picture stays
            // underneath until the first shared frame arrives, and comes back if sharing fails.
            _gpu = new GpuScreen();
            _gpu.Ready += presenter => session.Core.Presenter = presenter;
            _gpu.FirstFrame += () => { _image.Opacity = 0; _loading?.Finish(); };
            _screen.Children.Add(_gpu);
        }
        _screen.Children.Add(_effect);
        _session.Volume = () => _app.Settings.GameLevel;
        _latestSlot = SaveStateStore.Timeline(session.Game.Id).FirstOrDefault();
        _prefs = GamePreferences.For(session.Game.Id);
        _soundDelayAtStart = _prefs.SoundLatencyMs ?? app.Settings.SoundLatencyMs;
        _session.RunAheadChoice = _prefs.RunAhead ?? _app.Settings.RunAheadFrames;
        ApplyPictureSettings();

        _fps = new Border
        {
            Child = _fpsText, Padding = new Thickness(8, 3), CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromArgb(102, 0, 0, 0)),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(14),
            IsVisible = false, IsHitTestVisible = false,
        };
        _toastText = KTheme.Body("", 14, FontWeight.SemiBold);
        _toast = new Border
        {
            Child = _toastText, Padding = new Thickness(18, 10), CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(KTheme.Substrate.Opacity(0.92)), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 24, 0, 0), Opacity = 0, IsHitTestVisible = false,
            Transitions = new Transitions { new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromSeconds(0.2) } },
        };

        _badge = new Border
        {
            Child = _badgeText, Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(KTheme.Substrate.Opacity(0.8)), HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 20, 20, 0), IsVisible = false, IsHitTestVisible = false,
        };

        var root = new Grid();
        // Ambient glow (iOS AmbientGlow): consoles with a plain picture, drawn from the copied frame, so a GPU core
        // never reads its picture back for it.
        // Built whenever the console has it, shown as Settings or the pause card's Ambient glow says.
        if (GlowSupported)
        {
            _glow = new Image { Stretch = Stretch.Fill, Opacity = 0, IsHitTestVisible = false, Margin = new Thickness(-60), IsVisible = _app.Settings.AmbientGlow };
            RenderOptions.SetBitmapInterpolationMode(_glow, BitmapInterpolationMode.HighQuality);
            root.Children.Add(_glow);
            root.Children.Add(_glowShade = new Border
            {
                IsVisible = _app.Settings.AmbientGlow,
                IsHitTestVisible = false,
                Background = new RadialGradientBrush
                {
                    RadiusX = new RelativeScalar(0.75, RelativeUnit.Relative), RadiusY = new RelativeScalar(0.75, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Color.FromArgb(40, 0, 0, 0), 0), new GradientStop(Color.FromArgb(200, 0, 0, 0), 1) },
                },
            });
        }
        _skin = SkinPanel.For(session.Game, _prefs, _screen, _gpu == null ? new Func<Bitmap?>(() => _bitmap) : null, _prefs.SmoothPixels,
            Screens.Primary?.Bounds.Size ?? new PixelSize(1920, 1080));
        if (_skin != null)
        {
            _skin.SetButton = (id, pressed) => { if (!pressed || !_paused) _app.Pad.SetKeyboardButton(id, pressed); };
            _skin.SetAction = SkinAction;
            root.Children.Add(_skin);
        }
        else
        {
            _bezel = new BezelPanel(_screen);
            _bezel.Load(session.Game);
            root.Children.Add(_bezel);
        }
        // Already showing in the launch window, so it carries on without a blink.
        root.Children.Add(_loading = new GameLoadingView(session.Game, immediate: true));
        root.Children.Add(_badge);
        root.Children.Add(_fps);
        WatchAchievements();
        root.Children.Add(_tracker!);
        root.Children.Add(_challengeRow);
        root.Children.Add(new TvScale(_pauseLayer));
        root.Children.Add(new TvScale(_toast));
        Content = root;

        AddHandler(KeyDownEvent, OnKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnKeyUp, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // A save file or save state dropped on the game goes into it (DropAsync).
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            e.Handled = true;
            if (MainWindow.DroppedPaths(e) is { Count: > 0 } paths) _ = DropAsync(paths[0]);
        });
        var startNote = app.TakeStartNote();
        // Started from a save on the Saves screen: that save, whatever Resume says.
        _startSlot = app.TakeStartSlot(session.Game.Id);
        // A start with a save just dropped in keeps that save, not the state from before it.
        _resumePending = _startSlot != null && !session.PlayedAsGuest
            || startNote == null && app.Settings.ResumeGames && session.Game.System.SupportsSaveStates() && !session.PlayedAsGuest;
        if (startNote is string note) Opened += (_, _) => ShowToast(note);
        else if (_computerKeys) Opened += (_, _) => ShowToast("Keys go to the computer. Hold Esc for the menu.");
        // Started with the game page's "Play online with a friend": a room opens once the game is running.
        if (app.TakeHostOnStart()) Opened += async (_, _) =>
        {
            await Task.Delay(1500);
            if (!_session.SupportsNetplay) ShowToast("This game can't be played online on this emulator");
            else if (_session.Netplay == null) await ToggleOnlineAsync();
        };
        Deactivated += (_, _) => { _skin?.ReleaseAll(); _app.Pad.ClearKeyboard(); LibretroCore.Computer.ReleaseAll(); };
        _session.MenuRequested += () => Dispatcher.UIThread.Post(() => { if (!_paused) Pause(); });
        void Stopped() => Dispatcher.UIThread.Post(() =>
        {
            if (_closing) return;
            Close();
            // The problem card with its crash report (GameProblemView), instead of a toast.
            _app.ShowStoppedProblem(_session.Game, _session.Fault);
        });
        _session.Crashed += _ => Stopped();
        // A large console's match (Arcade): the game starts again from cold with the host's saves and the room's clock.
        // The room stays open while this window closes and AppModel starts the game again.
        _session.MatchRestart += (files, clock, done) => Dispatcher.UIThread.Post(() =>
        {
            if (_closing || _session.Netplay is not { } net || net.Game is not { } room) return;
            _session.Netplay = null;
            _app.RestartForMatch(_session, net, files, clock, room.Options, done);
            Close();
        });
        // A frozen game (EmulationWatchdog): wait for it, or end it with its save kept.
        _session.Stalled += stall => Dispatcher.UIThread.Post(() => { if (stall == EmulationWatchdog.Stall.noFrames) _ = AskFrozenAsync(); });
        _session.Recovered += _ => Dispatcher.UIThread.Post(() => { _frozen = false; _frozenList?.Close(); });
        Closing += (_, e) => { if (_frozen && !_closing) { e.Cancel = true; _ = EndFrozenAsync(); } };
        _session.Recentered += () => Dispatcher.UIThread.Post(() => _app.Window.ShowToast("Recentered"));
        if (_session.Fault != null) Stopped();
        _app.Pad.OnGuide = () => { if (_paused) Resume(); else Pause(); };
        _app.Pad.ActiveSystem = _session.Game.System;
        _app.Pad.GameHasInput = true;
        _app.Pad.Push("player", HandlePaused, capturesMenu: true);
        if (_app.Settings.KeepAwake) KeepAwake.Set(true);
        var autoSaves = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        autoSaves.Tick += (_, _) => { AutoSaveTick(); FrameRateTick(); ResumeTick(); };
        Closed += (_, _) => FrameRateLog.Finish(_session.Game.Id);
        autoSaves.Start();
        Closing += (_, _) => autoSaves.Stop();
        // Consoles with a touch screen or pointer keep the mouse visible: it is the stylus or the Wii Remote (and on the
        // TI-83, a click presses the calculator key under it, as a tap does on iPhone).
        // An arcade light-gun game shows a crosshair: the mouse is the gun (AimGun).
        var gun = _session.Core.UsesLightgun;
        var usesPointer = _session.Game.System is GameSystem.nds or GameSystem.n3ds or GameSystem.wii or GameSystem.wiiu or GameSystem.ti83
            || _computerMouse || gun || _skin is { HasButtons: true };
        Cursor = gun ? new Cursor(StandardCursorType.Cross) : usesPointer ? Cursor.Default : new Cursor(StandardCursorType.None);
        PointerMoved += (_, e) =>
        {
            Cursor = _paused ? Cursor.Default : gun ? new Cursor(StandardCursorType.Cross) : usesPointer ? Cursor.Default : new Cursor(StandardCursorType.None);
            if (gun) AimGun(e.GetPosition(_image), PointerUpdateKind.Other);
            UpdatePointer(PicturePoint(e), null);
            MoveComputerMouse(e.GetPosition(this));
        };
        PointerPressed += (_, e) =>
        {
            if (gun) AimGun(e.GetPosition(_image), e.GetCurrentPoint(this).Properties.PointerUpdateKind);
            UpdatePointer(PicturePoint(e), e.GetCurrentPoint(this).Properties.IsLeftButtonPressed);
            SetComputerMouseButtons(e.GetCurrentPoint(this).Properties);
        };
        PointerReleased += (_, e) =>
        {
            if (gun) AimGun(e.GetPosition(_image), e.GetCurrentPoint(this).Properties.PointerUpdateKind);
            UpdatePointer(PicturePoint(e), false);
            SetComputerMouseButtons(e.GetCurrentPoint(this).Properties);
        };
        PointerExited += (_, _) => { LibretroCore.PointerX = LibretroCore.PointerY = -0x8000; LibretroCore.PointerDown = false; LightGun.Release(); };
        if (gun && startNote == null) Opened += (_, _) => ShowToast("Light gun: aim with the mouse and click to shoot. Right-click to reload.", 4);

        Opened += (_, _) => RequestAnimationFrame(OnFrame);
        if (TestScript != null) Opened += (_, _) => RunTestScript(TestScript);
        Closing += (_, e) => { if (!e.Cancel) Shutdown(); };
    }

    // MARK: Picture

    private void OnFrame(TimeSpan _)
    {
        if (_closing) return;
        RefreshBitmap();
        SettleAspect();
        if (_effect.Effect != ScreenEffect.none)
        {
            var core = _session.Core;
            int w = core.FrameWidth, h = core.FrameHeight;
            if (w <= 0) { w = (int)core.AvInfo.Geometry.BaseWidth; h = (int)core.AvInfo.Geometry.BaseHeight; }
            _effect.SetSource(w, h, _session.Game.System);
        }
        if (_shownSerial >= 0) _loading?.Finish();
        if (_gpu?.Presenter is { Active: false } && _image.Opacity == 0)
        {
            _image.Opacity = 1;
            _gpu.IsVisible = false;
        }
        var badge = _paused ? null : _session.IsRewinding ? "\u25C0\u25C0  Rewinding" : _session.EffectiveSpeed > 1 ? $"\u25B6\u25B6  {_session.EffectiveSpeed}\u00D7" : null;
        _badge.IsVisible = badge != null;
        if (badge != null && _badgeText.Text != badge) _badgeText.Text = badge;
        RequestAnimationFrame(OnFrame);
    }

    /// Copies the core's newest picture into the bitmap the player shows (and thumbnails come from).
    private unsafe void RefreshBitmap()
    {
        var core = _session.Core;
        lock (core.FrameLock)
        {
            if (core.FrameSerial == _shownSerial || core.FrameWidth <= 0) return;
            _shownSerial = core.FrameSerial;
            int width = core.FrameWidth, height = core.FrameHeight;
            _screen.Pixels = _prefs.WholePixels && _gpu == null ? new PixelSize(width, height) : default;
            if (_bitmap == null || _bitmap.PixelSize.Width != width || _bitmap.PixelSize.Height != height)
            {
                _bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
                _image.Source = _bitmap;
            }
            using (var buffer = _bitmap.Lock())
            fixed (uint* frame = core.Frame)
            {
                for (var y = 0; y < height; y++)
                    Buffer.MemoryCopy(frame + y * width, (byte*)buffer.Address + y * buffer.RowBytes, buffer.RowBytes, width * 4);
            }
            if (!SteadyAspect) _screen.Aspect = _prefs.AspectRatio ?? core.AspectRatio;
            _image.InvalidateVisual();
            _skin?.FrameChanged();
            _shader.Push(core.Frame, width, height);
            if (_glow is { IsVisible: true } && DateTime.UtcNow - _glowAt >= TimeSpan.FromMilliseconds(100)) SampleGlow(core.Frame, width, height);
        }
    }

    private Image? _glow;
    private Border? _glowShade;

    /// Consoles with a plain picture, drawn from the copied frame, so a GPU core never reads its picture back for it.
    private bool GlowSupported => _gpu == null && _session.Game.System is GameSystem.nes or GameSystem.snes
        or GameSystem.gb or GameSystem.gbc or GameSystem.gba or GameSystem.n64 or GameSystem.psp;

    /// The pause card's Ambient glow (iOS PlayerView's ambientGlow toggle): the same setting as in Settings, live.
    private void ToggleGlow()
    {
        _app.Settings.AmbientGlow = !_app.Settings.AmbientGlow;
        _app.Settings.Save();
        if (_glow != null) _glow.IsVisible = _app.Settings.AmbientGlow;
        if (_glowShade != null) _glowShade.IsVisible = _app.Settings.AmbientGlow;
    }
    private WriteableBitmap? _glowBitmap;
    private DateTime _glowAt;
    private const int GlowWidth = 32, GlowHeight = 18;

    /// A 32x18 average of the picture, ten times a second; stretched over the window with smooth filtering it is soft
    /// light. About 600 pixels read each time, whatever the game's size.
    private unsafe void SampleGlow(uint[] frame, int width, int height)
    {
        _glowAt = DateTime.UtcNow;
        _glowBitmap ??= new WriteableBitmap(new PixelSize(GlowWidth, GlowHeight), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var buffer = _glowBitmap.Lock())
        {
            for (var gy = 0; gy < GlowHeight; gy++)
            {
                var row = (uint*)((byte*)buffer.Address + gy * buffer.RowBytes);
                for (var gx = 0; gx < GlowWidth; gx++)
                {
                    // Four points inside each cell, averaged.
                    int r = 0, g = 0, b = 0;
                    for (var i = 0; i < 4; i++)
                    {
                        var x = Math.Min(width - 1, (gx * 4 + (i & 1) * 2 + 1) * width / (GlowWidth * 4));
                        var y = Math.Min(height - 1, (gy * 4 + (i >> 1) * 2 + 1) * height / (GlowHeight * 4));
                        var p = frame[y * width + x];
                        r += (int)(p >> 16 & 0xFF); g += (int)(p >> 8 & 0xFF); b += (int)(p & 0xFF);
                    }
                    row[gx] = 0xFF000000u | (uint)(r / 4) << 16 | (uint)(g / 4) << 8 | (uint)(b / 4);
                }
            }
        }
        if (_glow!.Source == null) { _glow.Source = _glowBitmap; _glow.Opacity = 0.7; }
        _glow.InvalidateVisual();
    }

    /// GameCube and Wii: Dolphin can report 4:3 and 16:9 back and forth as its widescreen guess changes, so a new
    /// aspect is taken only once it has held for 2 s (in both picture paths). Other cores follow the core every frame.
    private bool SteadyAspect => _session.Game.System is GameSystem.gamecube or GameSystem.wii;
    private float _aspectSeen;
    private DateTime _aspectSeenAt;

    private void SettleAspect()
    {
        if (!SteadyAspect || _prefs.AspectRatio != null) return;
        var aspect = _session.Core.AspectRatio;
        if (aspect <= 0) return;
        if (Math.Abs(aspect - _aspectSeen) > 0.001f) { _aspectSeen = aspect; _aspectSeenAt = DateTime.UtcNow; return; }
        if (Math.Abs(_screen.Aspect - aspect) > 0.001 && DateTime.UtcNow - _aspectSeenAt >= TimeSpan.FromSeconds(2))
            _screen.Aspect = aspect;
    }

    /// The current picture as a PNG, for a save state's thumbnail.
    /// The game's picture at its own size, as PNG in Pictures\Kestrel Lab (iOS GameScreenshot saves to Photos).
    private async void SaveScreenshot()
    {
        if (_gpu != null) await _session.CaptureAsync();
        var png = Thumbnail();
        if (png == null) { ShowToast("A game picture isn't available yet"); return; }
        try
        {
            var folder = AppPaths.Ensure(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Kestrel Lab"));
            var name = string.Concat(_session.Game.DisplayTitle.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            var path = Path.Combine(folder, $"{name} {DateTime.Now:yyyy-MM-dd HH.mm.ss}.png");
            File.WriteAllBytes(path, png);
            ShowToast("Screenshot saved to Pictures\\Kestrel Lab");
        }
        catch (Exception error) { ShowToast("Couldn't save the screenshot"); Log.Write("screenshot: " + error.Message); }
    }

    /// F9: starts or ends a recording of the game (picture and sound) as an MP4 in the recordings folder.
    private async Task ToggleRecording()
    {
        if (_session.Recording)
        {
            ShowToast("Saving the video…");
            var path = await _session.StopRecordingAsync();
            ShowToast(path != null ? "Video saved to " + Path.GetFileName(Path.GetDirectoryName(path)) : "Couldn't save the video");
            return;
        }
        try
        {
            await _session.StartRecordingAsync();
            _recordedSeconds = 0;
            ShowToast("Recording · F9 to stop");
        }
        catch (Exception error) { ShowToast("Couldn't start recording: " + error.Message); Log.Write("record: " + error.Message); }
    }

    /// Seconds recorded: the recording stands still while the game is paused.
    private int _recordedSeconds;
    private string RecordedTime => $"{_recordedSeconds / 60}:{_recordedSeconds % 60:00}";

    private void OnRecordingEnded(string? path, string why) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        ShowToast(path != null ? $"Recording stopped ({why}); the video is saved" : $"Recording stopped ({why})"));

    private int _playedSeconds;
    private bool _autoSaving;
    // The frame counter: whole frames a second, read once a second.
    private readonly TextBlock _fpsText = new() { FontFamily = new FontFamily("Consolas"), FontSize = 12, FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(Color.FromArgb(217, 255, 255, 255)) };
    private readonly Border _fps;
    private long _fpsFrames = -1;

    private void FrameRateTick()
    {
        var rate = _app.Settings.ShowFrameRate && !_paused && _fpsFrames >= 0;
        var clock = _app.Settings.ShowClock && !_paused;
        var frames = _session.FramesRun;
        var parts = new List<string>();
        // The recording's time, on the screen only: the video has the game's own picture.
        if (_session.Recording && !_paused) { _recordedSeconds++; parts.Add("\u25CF " + RecordedTime); }
        if (clock) parts.Add(DateTime.Now.ToShortTimeString());
        if (rate) parts.Add($"{frames - _fpsFrames} fps");
        // How fast it runs, for "How does it run?" on the game's page (FrameRateLog): at normal speed only.
        if (!_paused && _fpsFrames >= 0 && _session.EffectiveSpeed == 1) FrameRateLog.Add(_session.Game.Id, frames - _fpsFrames);
        if (parts.Count > 0) _fpsText.Text = string.Join("  ·  ", parts);
        _fps.IsVisible = parts.Count > 0;
        _fpsFrames = frames;
        if (_session.TakeRunAheadNotice() is string notice) ShowToast(notice, 3);
    }

    /// Counts seconds of play (not paused, not rewinding) and saves by itself at the chosen interval.
    private async void AutoSaveTick()
    {
        var interval = _app.Settings.AutoSaveSeconds;
        // A joiner's game is the host's: it isn't kept as this PC's auto-save.
        // Nor while a netplay room plays: saving a state on one PC only can move its game on a frame (mupen64plus_next).
        if (interval <= 0 || _paused || _session.Fault != null || _autoSaving || _session.PlayedAsGuest || _session.Netplay is { Active: true }) return;
        if (_playedSeconds < interval) _playedSeconds++;
        if (_playedSeconds < interval) return;
        // 3DS: a state stops the game for a moment (Azahar empties its GPU caches to save one), and in battle that stall
        // could draw the models black. Its timed save waits for the pause menu instead (AutoSaveOnPause).
        if (_session.Game.System == GameSystem.n3ds) return;
        await AutoSaveNow();
    }

    /// The timed save held back while a 3DS game ran, made when the player pauses.
    private async void AutoSaveOnPause()
    {
        var interval = _app.Settings.AutoSaveSeconds;
        if (interval <= 0 || _playedSeconds < interval || _session.Game.System != GameSystem.n3ds || _session.Fault != null || _autoSaving
            || _session.PlayedAsGuest || _session.Netplay is { Active: true }) return;
        await AutoSaveNow();
    }

    private async Task AutoSaveNow()
    {
        _playedSeconds = 0;
        _autoSaving = true;
        try
        {
            var state = await _session.SaveStateAsync();
            var picture = Thumbnail();
            var id = _session.Game.Id;
            if (state != null && await Task.Run(() => SaveStateStore.Write(state, picture, id, "auto")) is SaveSlot slot) _latestSlot ??= slot;
        }
        catch (Exception error) { Log.Write("automatic save: " + error.Message); }
        finally { _autoSaving = false; }
    }

    /// Once the game has run for a moment, its newest save is loaded (it can be undone in the pause menu).
    private async void ResumeTick()
    {
        if (!_resumePending || _paused || _session.FramesRun < 60) return;
        _resumePending = false;
        var chosen = _startSlot;
        _startSlot = null;
        if (chosen != null && (Achievements.BlocksAssists || _session.Netplay != null || SaveStateStore.CoreMismatch(chosen) is string))
        {
            ShowToast(SaveStateStore.CoreMismatch(chosen) ?? "Save states are off in hardcore mode, so the game starts fresh", 5);
            return;
        }
        if (Achievements.BlocksAssists || _session.Netplay != null || (chosen ?? _latestSlot) is not { } slot || SaveStateStore.CoreMismatch(slot) != null) return;
        try
        {
            // An in-game save from well after the state (imported, or synced from the phone) is the newer place: kept.
            var battery = EmulatorSession.BatteryFile(_session.Game);
            if (chosen == null && File.Exists(battery) && File.GetLastWriteTimeUtc(battery) - slot.Date > TimeSpan.FromMinutes(3)) return;
            var data = await Task.Run(() => SaveStateStore.Read(slot));
            if (data == null || _closing) return;
            var before = await _session.SaveStateAsync();
            if (!await _session.LoadStateAsync(data)) return;
            _beforeLoad = before;
            ShowToast(chosen != null ? "Started from your save. Undo load in the menu goes back." : "Back where you left off. To start fresh, choose Undo load in the menu.", 4);
        }
        catch (Exception error) { Log.Write("resume: " + error.Message); }
    }

    /// Leaves the game; with Resume where you left off, its place is saved first.
    private bool _leaving;
    private async Task LeaveAsync()
    {
        if (_leaving) return;
        _leaving = true;
        if (_app.Settings.ResumeGames && !_resumePending && _session.Game.System.SupportsSaveStates() && !_session.PlayedAsGuest && _session.Fault == null)
        {
            try
            {
                var state = await _session.SaveStateAsync();
                var picture = Thumbnail();
                var id = _session.Game.Id;
                if (state != null) await Task.Run(() => SaveStateStore.Write(state, picture, id, "auto"));
            }
            catch (Exception error) { Log.Write("save on leaving: " + error.Message); }
        }
        Close();
    }

    private async Task UndoLoadAsync()
    {
        if (_beforeLoad is not { } before) return;
        if (!await _session.LoadStateAsync(before)) { ShowToast("Couldn't undo the load"); return; }
        _beforeLoad = null;
        ShowToast("Back to before the load");
        Resume();
    }

    /// F11: full screen or a window, kept for the next game.
    private void ToggleFullScreen()
    {
        var windowed = WindowState == WindowState.FullScreen;
        WindowState = windowed ? WindowState.Normal : WindowState.FullScreen;
        _app.Settings.WindowedGames = windowed;
        _app.Settings.Save();
    }

    private byte[]? Thumbnail()
    {
        RefreshBitmap();
        if (_bitmap == null) return null;
        using var stream = new MemoryStream();
        _bitmap.Save(stream);
        return stream.ToArray();
    }

    /// The mouse as libretro's pointer: its place on the picture, and the left button.
    /// Where the mouse is over the game picture; with a DS skin's screens cut apart, over its touch screen (SkinPanel).
    private Point PicturePoint(PointerEventArgs e) => _skin?.PicturePoint(e, _image.Bounds.Size) ?? e.GetPosition(_image);

    /// A Delta skin's own buttons (SkinPanel): the menu, and fast-forward and rewind while held.
    private void SkinAction(DeltaSkin.SkinAction action, bool pressed)
    {
        switch (action)
        {
            case DeltaSkin.SkinAction.menu:
                if (pressed && !_paused) Pause();
                break;
            case DeltaSkin.SkinAction.fastForward:
                _session.FastForwardHeld = pressed && !_paused;
                break;
            case DeltaSkin.SkinAction.toggleFastForward:
                if (pressed && !_paused) _session.FastForwardHeld = !_session.FastForwardHeld;
                break;
            case DeltaSkin.SkinAction.rewind:
                _session.RewindHeld = pressed && !_paused;
                break;
        }
    }

    private void UpdatePointer(Point position, bool? down)
    {
        var size = _image.Bounds.Size;
        if (_paused || size.Width <= 0 || size.Height <= 0) return;
        double x = position.X / size.Width * 2 - 1, y = position.Y / size.Height * 2 - 1;
        var inside = x is >= -1 and <= 1 && y is >= -1 and <= 1;
        LibretroCore.PointerX = inside ? (short)Math.Round(x * 0x7FFF) : (short)-0x8000;
        LibretroCore.PointerY = inside ? (short)Math.Round(y * 0x7FFF) : (short)-0x8000;
        if (down is bool pressed) LibretroCore.PointerDown = pressed && inside;
        // The mouse has the Wii pointer for 1.5 s after it moves; then motion aiming takes over again.
        if (inside) LibretroCore.MouseAimUntil = Environment.TickCount64 + 1500;
    }

    /// Arcade light-gun games (iOS LibretroHost's aimsLightgun): the mouse aims, the left button is the trigger, and the
    /// right button or a shot off the picture reloads (two fingers on iPhone).
    private void AimGun(Point position, PointerUpdateKind kind)
    {
        var size = _image.Bounds.Size;
        if (kind == PointerUpdateKind.LeftButtonReleased) { LightGun.Release(); return; }
        if (_paused || size.Width <= 0 || size.Height <= 0) return;
        double x = position.X / size.Width * 2 - 1, y = position.Y / size.Height * 2 - 1;
        var inside = x is >= -1 and <= 1 && y is >= -1 and <= 1;
        switch (kind)
        {
            case PointerUpdateKind.RightButtonPressed:
                LightGun.Reload();
                break;
            case PointerUpdateKind.LeftButtonPressed when !inside:
                LightGun.Reload();
                break;
            case PointerUpdateKind.LeftButtonPressed:
                LightGun.Aim(x, y, true);
                break;
            default:
                if (inside) LightGun.Aim(x, y, null);
                break;
        }
    }

    // MARK: Keyboard

    /// The keys for this console, from Settings > Controls (standard: arrows, Z X A S, Q W, Return, right Shift).
    private Dictionary<Key, int>? _keys;

    private int? KeyboardButton(Key key)
    {
        _keys ??= _app.Controls.Keys(_session.Game.System);
        return _keys.TryGetValue(key, out var id) ? id : null;
    }

    /// Computers (and ScummVM) take the keyboard: every key goes to the game, except F12 for a screenshot, and Esc held
    /// for a moment opens the menu (a tap is the computer's Esc). Computers with a mouse take the PC's mouse too.
    private bool _computerKeys => _session.Game.System.HasKeyboard();
    private bool _computerMouse => _session.Game.System.UsesMouse();
    private long _escapeDownAt;
    private Point? _lastMouse;

    private bool ComputerKeyDown(Key key)
    {
        if (key == Key.F12) { SaveScreenshot(); return true; }
        if (key == Key.Escape)
        {
            var now = Environment.TickCount64;
            if (_escapeDownAt == 0) _escapeDownAt = now;
            else if (now - _escapeDownAt >= 700) { _escapeDownAt = 0; LibretroCore.Computer.ReleaseAll(); Pause(); return true; }
        }
        LibretroCore.Computer.SetKey(key, true);
        return true;
    }

    private void MoveComputerMouse(Point position)
    {
        if (!_computerMouse || _paused) { _lastMouse = null; return; }
        if (_lastMouse is Point last) LibretroCore.Computer.MoveMouse(position.X - last.X, position.Y - last.Y);
        _lastMouse = position;
    }

    private void SetComputerMouseButtons(PointerPointProperties buttons)
    {
        if (!_computerMouse || _paused) return;
        LibretroCore.Computer.SetMouseButton(right: false, buttons.IsLeftButtonPressed);
        LibretroCore.Computer.SetMouseButton(right: true, buttons.IsRightButtonPressed);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        e.Handled = true;
        // Full screen or a window, in the menu too (a computer's game has F11 itself while it plays).
        if (e.Key == Key.F11 && _capturingKey == null && KeyboardButton(e.Key) == null && (_paused || !_computerKeys))
        {
            ToggleFullScreen();
            if (_settingRows != null) BuildPauseCard();
            return;
        }
        if (_paused)
        {
            if (_placedBefore != null && e.Key is Key.OemPlus or Key.Add or Key.OemMinus or Key.Subtract)
            {
                NudgeAdjust(0, 0, e.Key is Key.OemPlus or Key.Add ? AdjustZoomStep : 1 / AdjustZoomStep);
                return;
            }
            if (_picking != null && e.Key == Key.Delete) { DeletePicked(); return; }
            if (_picking != null && e.Key == Key.Space) { MarkPicked(); return; }
            if (_saveTimeline != null && e.Key == Key.T) { _saveTimeline.Test(); return; }
            if (_capturingKey is int button) { CaptureKey(button, e.Key); return; }
            if (_capturingPad != null) { if (e.Key == Key.Escape) { StopPadCapture(); BuildPauseCard(); } return; }
            if (FocusManager?.GetFocusedElement() is TextBox) { e.Handled = e.Key == Key.Escape && CloseCheatEntry(); return; }
            if (_cheats != null && e.Key == Key.Delete && _cheatIndex >= CheatActions) { RemoveCheat(_cheatIndex - CheatActions); return; }
            _app.Pad.KeyDown(e.Key);
            return;
        }
        if (_computerKeys && ComputerKeyDown(e.Key)) return;
        if (e.Key == Key.Escape) { Pause(); return; }
        if (e.Key == Key.F12 && KeyboardButton(e.Key) == null) { SaveScreenshot(); return; }
        if (e.Key == Key.F9 && KeyboardButton(e.Key) == null) { _ = ToggleRecording(); return; }
        if (WiiMotion.Enabled && e.Key.ToString() == _app.Settings.RecenterKey && KeyboardButton(e.Key) == null)
        {
            WiiMotion.Recenter();
            _app.Window.ShowToast("Recentered");
            return;
        }
        if (KeyboardButton(e.Key) is int id) { _app.Pad.SetKeyboardButton(id, true); return; }
        if (KeypadHere && Keypads.Index(e.Key) is int keypadKey) { Keypads.Set(keypadKey, true); return; }
        // Keys the player hasn't given to a button: Tab fast-forwards, Backspace rewinds, while held.
        if (e.Key == Key.Tab) _session.FastForwardHeld = true;
        if (e.Key == Key.Back) _session.RewindHeld = true;
    }

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) _escapeDownAt = 0;
        if (_computerKeys) { LibretroCore.Computer.SetKey(e.Key, false); _app.Pad.KeyUp(e.Key); return; }
        _app.Pad.KeyUp(e.Key);
        if (KeyboardButton(e.Key) is int id) _app.Pad.SetKeyboardButton(id, false);
        if (KeypadHere && Keypads.Index(e.Key) is int keypadKey) Keypads.Set(keypadKey, false);
        if (e.Key == Key.Tab) _session.FastForwardHeld = false;
        if (e.Key == Key.Back) _session.RewindHeld = false;
    }

    // MARK: Pause card

    private void Pause()
    {
        if (_closing) return;
        _paused = true;
        _session.Paused = true;
        AutoSaveOnPause();
        LibretroCore.Computer.ReleaseAll();
        LightGun.Release();
        _app.Pad.GameHasInput = false;
        _app.Pad.ClearKeyboard();
        _selected = PauseItem.resume;
        _confirmRestart = _confirmExit = false;
        _picking = null;
        _saveTimeline = null;
        _keypadIndex = null;
        _settingRows = null;
        _coreOptions = null;
        _controlsOpen = false;
        _capturingKey = null;
        StopPadCapture();
        _cardOffset = default;
        _cheats = null;
        Cursor = Cursor.Default;
        _session.FastForwardHeld = _session.RewindHeld = false;
        BuildPauseCard();
        _pauseLayer.IsVisible = true;
        _ = ShowDiscsAsync();
    }

    private async Task ShowDiscsAsync()
    {
        var discs = await _session.DiscsAsync();
        if (discs == _discs) return;
        _discs = discs;
        if (_paused && !_confirmRestart && !_confirmExit) BuildPauseCard();
    }

    private void Resume()
    {
        if (_placedBefore != null) FinishAdjust(save: true);
        _paused = false;
        _pauseLayer.IsVisible = false;
        _app.Pad.ResetKeys();
        _app.Pad.GameHasInput = true;
        _session.Paused = false;
        Cursor = new Cursor(_session.Core.UsesLightgun ? StandardCursorType.Cross : StandardCursorType.None);
    }

    /// The pause card's Achievements list while it's open (it takes the card's place and the controller).
    private AchievementsView? _achievementList;
    /// The game's manual while it's open from the pause card (it takes the card's place and the controller).
    private ManualReaderView? _manualReader;

    // MARK: RetroAchievements (the iPhone's pop-ups, trackers and pause card list)

    private readonly TextBlock _trackerText = KTheme.Mono("", 15, FontWeight.Bold);
    private Border? _tracker;
    /// Challenge badges (the iPhone's): the achievements the game is tracking now, top right, until earned or failed.
    private readonly StackPanel _challengeRow = new()
    {
        Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 20, 20, 0), IsHitTestVisible = false,
    };

    private void WatchAchievements()
    {
        _tracker = new Border
        {
            Child = _trackerText, Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(KTheme.Substrate.Opacity(0.8)), HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 20, 20), IsVisible = false, IsHitTestVisible = false,
        };
        Achievements.Unlocked += OnUnlocked;
        Achievements.GameReady += OnGameReady;
        Achievements.EventRaised += OnAchievementEvent;
        Achievements.IndicatorsChanged += OnIndicators;
    }

    private void StopWatchingAchievements()
    {
        Achievements.Unlocked -= OnUnlocked;
        Achievements.GameReady -= OnGameReady;
        Achievements.EventRaised -= OnAchievementEvent;
        Achievements.IndicatorsChanged -= OnIndicators;
    }

    private void OnUnlocked(Achievements.Unlock unlock) =>
        ShowToast($"\u2605 Achievement unlocked: {unlock.Title} · {unlock.Points} points{(unlock.Hardcore ? " (hardcore)" : "")}", 4);

    private void OnGameReady(Guid game, Achievements.GameRecord record)
    {
        if (game != _session.Game.Id || record.Achievements.Count == 0) return;
        ShowToast($"{record.Achievements.Count(a => a.Unlocked)} of {record.Achievements.Count} achievements unlocked"
            + (Achievements.IsHardcore ? " · hardcore" : ""), 3);
    }

    private void OnAchievementEvent(Achievements.AchievementEvent e)
    {
        var message = e.Kind switch
        {
            Achievements.EventKind.GameCompleted => $"\u2605 Every achievement in {e.Title} unlocked!",
            Achievements.EventKind.SubsetCompleted => $"\u2605 {e.Title} complete",
            Achievements.EventKind.LeaderboardStarted => $"Leaderboard attempt: {e.Title}",
            Achievements.EventKind.LeaderboardFailed => $"Leaderboard attempt over: {e.Title}",
            Achievements.EventKind.LeaderboardSubmitted => $"Submitted {e.Detail} to {e.Title}",
            Achievements.EventKind.Scoreboard => e.Points > 0 ? $"Leaderboard rank #{e.Points} (best {e.Detail})" : null,
            Achievements.EventKind.ProgressShown or Achievements.EventKind.ProgressUpdated when e.Detail.Length > 0 => $"{e.Title}: {e.Detail}",
            Achievements.EventKind.Disconnected => "RetroAchievements is offline: unlocks are sent when it's back",
            Achievements.EventKind.Reconnected => "RetroAchievements is back online",
            Achievements.EventKind.ServerError => "RetroAchievements: " + e.Detail,
            Achievements.EventKind.Reset => "Hardcore is on: the game started again",
            _ => null,
        };
        if (message != null) ShowToast(message, 3);
    }

    private void OnIndicators()
    {
        if (_tracker == null) return;
        var trackers = Achievements.Trackers;
        _trackerText.Text = string.Join("   ", trackers.Select(t => t.Value));
        _tracker.IsVisible = trackers.Count > 0;
        _challengeRow.Children.Clear();
        if (_app.Settings.ShowChallengeBadges)
            foreach (var challenge in Achievements.Challenges)
                _challengeRow.Children.Add(new Border
                {
                    Child = AchievementBadges.Badge(challenge.BadgeUrl, 44), Padding = new Thickness(3), CornerRadius = new CornerRadius(10),
                    Background = new SolidColorBrush(KTheme.Substrate.Opacity(0.8)),
                });
    }

    private void BuildPauseCard()
    {
        _actionViews.Clear();
        if (_placedBefore != null) { ShowAdjust(); return; }
        if (_timeline != null)
        {
            _pauseLayer.Children.Clear();
            _pauseLayer.Children.Add(_timeline.View);
            return;
        }
        if (_saveTimeline != null)
        {
            _pauseLayer.Children.Clear();
            _pauseLayer.Children.Add(_saveTimeline.View);
            return;
        }
        if (_achievementList != null)
        {
            _pauseLayer.Children.Clear();
            _pauseLayer.Children.Add(new Border { Background = KTheme.Black(0.55) });
            _pauseLayer.Children.Add(_achievementList.View);
            return;
        }
        if (_manualReader != null)
        {
            _pauseLayer.Children.Clear();
            _pauseLayer.Children.Add(new Border { Background = KTheme.Black(0.7) });
            _pauseLayer.Children.Add(_manualReader.View);
            return;
        }
        var game = _session.Game;
        var header = new DockPanel();
        var status = UI.HStack(10, new ControllerSeatsBadge(_app.Pad, capsules: false) { Narrow = true }, new StatusCluster());
        DockPanel.SetDock(status, Dock.Right);
        header.Children.Add(status);
        header.Children.Add(UI.HStack(6, MainWindow.MarkImage(22), KTheme.Display("Paused", 16, FontWeight.SemiBold).With(t => t.VerticalAlignment = VerticalAlignment.Center)));

        var system = KTheme.Mono(game.System.Name() + (_session.IsOnline ? " · Community servers" : ""), 12, FontWeight.Bold);
        system.Foreground = new SolidColorBrush(KTheme.V);
        var title = KTheme.Display(game.DisplayTitle, 20);
        title.TextWrapping = TextWrapping.Wrap;
        var cover = new Border
        {
            Width = 50, Height = 64, CornerRadius = new CornerRadius(8), ClipToBounds = true,
            Child = new GameArtwork(game, showsTitle: false),
        };
        var identity = UI.HStack(12, cover, UI.VStack(3, system, title).With(s => s.VerticalAlignment = VerticalAlignment.Center));

        Control actions;
        if (_keypadIndex is int chosenKey)
        {
            actions = KeypadPanel(chosenKey);
        }
        else if (_cheats != null)
        {
            actions = CheatsPanel();
        }
        else if (_coreOptions != null)
        {
            actions = CoreOptionsPanel();
        }
        else if (_controlsOpen)
        {
            actions = ControlsPanel();
        }
        else if (_settingRows != null)
        {
            var rows = new List<Control>();
            for (var i = 0; i < _settingRows.Count; i++)
            {
                var row = _settingRows[i];
                var index = i;
                var focused = i == _settingIndex;
                var value = KTheme.Body(SettingValue(row), 13.5, FontWeight.SemiBold).With(t => t.Foreground = new SolidColorBrush(KTheme.V));
                DockPanel.SetDock(value, Dock.Right);
                var line = new DockPanel();
                line.Children.Add(value);
                line.Children.Add(KTheme.Body((focused ? "\u2039 " : "") + SettingTitle(row), 13.5, FontWeight.SemiBold).With(t => t.VerticalAlignment = VerticalAlignment.Center));
                var border = new Border
                {
                    Child = line, Padding = new Thickness(12, 10), CornerRadius = new CornerRadius(10),
                    Background = KTheme.Tint(focused ? 0.12 : 0.045), BorderThickness = new Thickness(focused ? 2 : 1),
                    BorderBrush = focused ? new SolidColorBrush(KTheme.V) : KTheme.Tint(0.075),
                };
                border.Tap(() => { _settingIndex = index; ChangeSetting(1); });
                rows.Add(border);
            }
            var heading = KTheme.Display("Game settings", 17, FontWeight.SemiBold);
            var help = KTheme.Body("For this game only. Click or use left and right to change a setting; Back, Esc or B returns. A new resolution or HD textures may need a restart; add a texture pack on the game's page or by dropping it on the window.", 11.5, opacity: 0.5);
            help.TextWrapping = TextWrapping.Wrap;
            var back = BackRow(() => { _settingRows = null; _selected = PauseItem.settings; BuildPauseCard(); });
            // The list scrolls in the space the window has (a Wii game has some twenty rows), and stays where it was when
            // the card is built again after a change.
            var list = new ScrollViewer { MaxHeight = Math.Max(200, Bounds.Height / TvScale.For(this) - 330), Content = UI.VStack(6, rows.ToArray()) };
            var saved = _settingsScroll;
            var focusedRow = _settingIndex < rows.Count ? rows[_settingIndex] : null;
            Dispatcher.UIThread.Post(() =>
            {
                list.Offset = saved;
                list.ScrollChanged += (_, _) => _settingsScroll = list.Offset;
                focusedRow?.BringIntoView();
            }, DispatcherPriority.Loaded);
            actions = UI.VStack(6, heading, list, back, help);
        }
        else if (_picking != null)
        {
            var grid = new UniformGrid { Columns = PickColumns };
            for (var i = 0; i < _picking.Count; i++)
            {
                var slot = _picking[i];
                var index = i;
                // Kept while the picker is open: it is rebuilt on every move.
                if (!_pickPictures.TryGetValue(slot.Id, out var picture))
                {
                    try { if (File.Exists(slot.ThumbnailPath)) using (var file = File.OpenRead(slot.ThumbnailPath)) picture = Bitmap.DecodeToWidth(file, 220); }
                    catch (Exception) { }
                    _pickPictures[slot.Id] = picture;
                }
                var marked = _marked.Contains(slot.Id);
                var shot = new Border
                {
                    Height = 64, CornerRadius = new CornerRadius(7), ClipToBounds = true, Background = KTheme.Black(0.5),
                    Child = new Panel
                    {
                        Children =
                        {
                            new Image { Source = picture, Stretch = Stretch.UniformToFill },
                            new Border
                            {
                                IsVisible = marked, Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = new SolidColorBrush(KTheme.V), Margin = new Thickness(4),
                                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Child = KTheme.Icon(Icons.Check, 11),
                            },
                        },
                    },
                };
                var when = KTheme.Body((slot.Kind == "auto" ? "Auto · " : "") + Ago(slot.Date), 11, FontWeight.SemiBold, 0.75).With(t => t.HorizontalAlignment = HorizontalAlignment.Center);
                var tile = new Border
                {
                    Child = UI.VStack(4, shot, when), Padding = new Thickness(5), Margin = new Thickness(3),
                    CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(i == _pickIndex ? 2 : 1),
                    BorderBrush = i == _pickIndex ? new SolidColorBrush(KTheme.V) : KTheme.Tint(0.075),
                    Background = KTheme.Tint(i == _pickIndex ? 0.12 : 0.045),
                };
                // A state made by another core can't load here: dimmed, and its reason shows when it's picked.
                if (SaveStateStore.CoreMismatch(slot) != null) tile.Opacity = 0.4;
                tile.Tap(() => { _pickIndex = index; if (_marked.Count > 0) MarkPicked(); else LoadPicked(); });
                tile.PointerPressed += (_, e) =>
                {
                    if (!e.GetCurrentPoint(tile).Properties.IsRightButtonPressed) return;
                    e.Handled = true;
                    _pickIndex = index;
                    MarkPicked();
                };
                if (i == _pickIndex) Dispatcher.UIThread.Post(() => tile.BringIntoView(), DispatcherPriority.Loaded);
                grid.Children.Add(tile);
            }
            var heading = KTheme.Display("Load a save or an automatic save", 17, FontWeight.SemiBold);
            var help = KTheme.Body("Enter or A loads. To delete several, mark them with Space, X or a right-click, then press Delete or Y. Esc or B returns.", 11.5, opacity: 0.5);
            help.TextWrapping = TextWrapping.Wrap;
            var delete = new Border
            {
                Child = KTheme.Body(_confirmDelete ? $"Delete {Math.Max(1, _marked.Count)} for good? Choose again to delete" : _marked.Count > 1 ? $"Delete {_marked.Count} saves" : "Delete this save", 13, FontWeight.SemiBold)
                    .With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Foreground = new SolidColorBrush(KTheme.Rose); }),
                Padding = new Thickness(12, 10), CornerRadius = new CornerRadius(10), Background = KTheme.Tint(_confirmDelete ? 0.12 : 0.045),
            }.Tap(DeletePicked);
            var back = BackRow(ClosePicker);
            actions = UI.VStack(8, heading, new ScrollViewer { Content = grid, MaxHeight = 420, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, delete, back, help);
        }
        else if (_confirmExit)
        {
            var question = KTheme.Display("Exit this game?", 17, FontWeight.SemiBold);
            var row = new UniformGrid { Columns = 2 };
            row.Children.Add(ActionTile(PauseItem.exit, "Exit game", Icons.Close, destructive: true).Pad(0, 0, 3, 0));
            row.Children.Add(ActionTile(PauseItem.resume, "Cancel", Icons.Restart).Pad(3, 0, 0, 0));
            actions = UI.VStack(10, question, row);
        }
        else if (_confirmRestart)
        {
            var question = KTheme.Display("Restart this game?", 17, FontWeight.SemiBold);
            var row = new UniformGrid { Columns = 2 };
            row.Children.Add(ActionTile(PauseItem.restart, "Restart", Icons.Restart, destructive: true).Pad(0, 0, 3, 0));
            row.Children.Add(ActionTile(PauseItem.resume, "Cancel", Icons.Close).Pad(3, 0, 0, 0));
            actions = UI.VStack(10, question, row);
        }
        else
        {
            var resume = ActionRow(PauseItem.resume, "Resume", Icons.Play);
            var top = new UniformGrid { Columns = Access.LargeText ? 1 : 2, RowSpacing = Access.LargeText ? 6 : 0 };
            top.Children.Add(ActionTile(PauseItem.restart, "Restart", Icons.Restart).Pad(0, 0, 3, 0));
            top.Children.Add(ActionTile(PauseItem.exit, "Exit game", Icons.Close, destructive: true).Pad(3, 0, 0, 0));
            var saves = new UniformGrid { Columns = Access.LargeText ? 1 : 2, RowSpacing = Access.LargeText ? 6 : 0 };
            saves.Children.Add(ActionTile(PauseItem.save, "Save state", Icons.SaveState).Pad(0, 0, 3, 0));
            var load = ActionTile(PauseItem.load, _session.IsOnline ? "Load state · off on servers" : Achievements.BlocksAssists ? "Load state · not in hardcore" : "Load state", Icons.LoadState);
            if (_latestSlot == null || Achievements.BlocksAssists || _session.IsOnline) load.Opacity = 0.45;
            saves.Children.Add(load.Pad(3, 0, 0, 0));
            var time = new UniformGrid { Columns = Access.LargeText ? 1 : 2, RowSpacing = Access.LargeText ? 6 : 0 };
            var speed = _session.Speed;
            var fast = ActionTile(PauseItem.speed, _session.IsOnline ? "Fast forward · off on servers" : speed == 1 ? "Fast forward" : $"Fast forward · {speed}×", Icons.FastForward);
            if (_session.IsOnline) fast.Opacity = 0.45;
            time.Children.Add(fast.Pad(0, 0, 3, 0));
            var rewind = ActionTile(PauseItem.rewind, "Rewind", Icons.Rewind);
            if (!_session.CanRewind) rewind.Opacity = 0.45;
            time.Children.Add(rewind.Pad(3, 0, 0, 0));
            Control? undoRow = _beforeLoad != null && !Achievements.BlocksAssists ? ActionRow(PauseItem.undoLoad, "Undo load", Icons.History).With(b =>
            {
                b.Background = KTheme.Tint(0.045);
                b.Tag = "plain";
            }) : null;
            // Saves (iOS "Saves"): every save on a timeline ending at Now, beside Undo load when that shows.
            if (game.System.SupportsSaveStates())
            {
                var savesTile = ActionTile(PauseItem.saves, "Saves", Icons.Clock);
                if (Achievements.BlocksAssists || _session.IsOnline) savesTile.Opacity = 0.45;
                var row = new UniformGrid { Columns = undoRow != null ? 2 : 1 };
                if (undoRow != null) row.Children.Add(undoRow.Pad(0, 0, 3, 0));
                row.Children.Add(savesTile.Pad(undoRow != null ? 3 : 0, 0, 0, 0));
                undoRow = row;
            }
            var capture = new UniformGrid { Columns = Access.LargeText ? 1 : 2, RowSpacing = Access.LargeText ? 6 : 0 };
            capture.Children.Add(ActionTile(PauseItem.screenshot, "Screenshot", Icons.Camera).Pad(0, 0, 3, 0));
            capture.Children.Add(ActionTile(PauseItem.record, _session.Recording ? $"Stop recording · {RecordedTime}" : "Record", Icons.Video, destructive: _session.Recording).Pad(3, 0, 0, 0));
            var heading = KTheme.Body("Game controls", 13, FontWeight.SemiBold, 0.6);
            Control? discRow = _discs.count > 1 ? ActionRow(PauseItem.disc, $"Change disc · disc {_discs.current} of {_discs.count}", Icons.Sync).With(b =>
            {
                b.Background = KTheme.Tint(0.045);
                b.Tag = "plain";
            }) : null;
            // Windows' Text size from 150%: the pairs stack in one column (Access.LargeText).
            var settingsRow = new UniformGrid { Columns = GameCheats.Supports(game.System) && !Access.LargeText ? 2 : 1, RowSpacing = Access.LargeText ? 6 : 0 };
            settingsRow.Children.Add(ActionTile(PauseItem.settings, "Game settings", Icons.Sliders).Pad(0, 0, GameCheats.Supports(game.System) ? 3 : 0, 0));
            if (GameCheats.Supports(game.System))
            {
                var on = GameCheats.For(game.Id).Count(cheat => cheat.Enabled);
                var cheats = ActionTile(PauseItem.cheats, _session.IsOnline ? "Cheats · off on servers" : Achievements.BlocksAssists ? "Cheats · off in hardcore" : on > 0 ? $"Cheats · {on} on" : "Cheats", Icons.Code);
                if (Achievements.BlocksAssists || _session.IsOnline) cheats.Opacity = 0.45;
                settingsRow.Children.Add(cheats.Pad(3, 0, 0, 0));
            }
            var hint = KTheme.Body(_session.CanRewind
                ? "Hold Tab to fast-forward. Hold Backspace" + (_session.TriggerRewind ? " or L2 + R2" : "") + " to rewind. F12 saves a screenshot, F9 records, F11 is full screen or a window."
                : "Hold Tab to fast-forward. F12 saves a screenshot, F9 records, F11 is full screen or a window.", 11.5, opacity: 0.5);
            hint.TextWrapping = TextWrapping.Wrap;
            // More than one controller: pass Player 1 to the next one, round all of them (iOS's pause menu row).
            var seats = _app.Pad.Seats;
            Control? playerRow = seats.Count > 1 ? ActionRow(PauseItem.playerOne, $"Player 1 · {seats[0].Name} · pass to the next", Icons.Controller).With(b =>
            {
                b.Background = KTheme.Tint(0.045);
                b.Tag = "plain";
            }) : null;
            var record = Achievements.CurrentGame;
            Control? achievementsRow = record is { Achievements.Count: > 0 } ? ActionRow(PauseItem.achievements,
                $"Achievements · {record.Achievements.Count(a => a.Unlocked)} of {record.Achievements.Count}" + (Achievements.IsHardcore ? " · hardcore" : ""), Icons.StarFill).With(b =>
            {
                b.Background = KTheme.Tint(0.045);
                b.Tag = "plain";
            }) : null;
            // Kestrel netplay: host this game for friends with a code, or leave.
            var net = _session.Netplay;
            // Shown with the community servers on too: choosing it then says how to play with a friend instead.
            Control? onlineRow = net != null || (_session.SupportsNetplay && Netplay.LobbyClient.Available && !_session.PlayedAsGuest)
                ? ActionRow(PauseItem.online, net == null ? "Play online · friends join with a code"
                    : net.IsHost ? $"Online · room {net.Code} · {net.Players} playing · lobby" : "Online · leave the game", Icons.Wifi).With(b =>
                {
                    b.Background = KTheme.Tint(0.045);
                    b.Tag = "plain";
                }) : null;
            Control? keypadRow = KeypadHere ? ActionRow(PauseItem.keypad, "Keypad", Icons.Grid).With(b =>
            {
                b.Background = KTheme.Tint(0.045);
                b.Tag = "plain";
            }) : null;
            // The game's manual, in the reader over the game (the iPhone's pause menu Manual).
            Control? manualRow = Manuals.Find(game) != null ? ActionRow(PauseItem.manual, "Manual", Icons.Document).With(b =>
            {
                b.Background = KTheme.Tint(0.045);
                b.Tag = "plain";
            }) : null;
            actions = UI.VStack(6, resume, heading, top, saves, undoRow, time, capture, keypadRow, discRow, settingsRow, achievementsRow, onlineRow, playerRow, manualRow,
                VolumeRow(), GlowSupported ? PlainRow(PauseItem.glow, "Ambient glow · " + (_app.Settings.AmbientGlow ? "On" : "Off"), Icons.Sparkle) : null,
                LynxRotation.Here(_session.Game, _prefs) ? PlainRow(PauseItem.lynxRotation, "Rotate screen · " + LynxRotation.Title(LynxRotation.Of(_prefs)), Icons.Sync) : null,
                hint);
        }

        var content = UI.VStack(12, header, new Border { Height = 1, Background = KTheme.Tint(0.09) }, identity, actions);
        var card = new Border
        {
            Child = content,
            Padding = new Thickness(16),
            Width = 480,
            CornerRadius = new CornerRadius(24),
            Background = KTheme.Linear(new RelativePoint(0, 0, RelativeUnit.Relative), new RelativePoint(1, 1, RelativeUnit.Relative),
                (Blend(KTheme.Violet, 0.18), 0), (KTheme.Substrate, 0.5), (Blend(KTheme.U, 0.09), 1)),
            BorderBrush = KTheme.Tint(0.16),
            BorderThickness = new Thickness(1),
            BoxShadow = KTheme.SheetShadow,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        // Drag the card by its top (the Paused row) to see the game under it.
        card.RenderTransform = new TranslateTransform(_cardOffset.X, _cardOffset.Y);
        header.Background = Brushes.Transparent;
        header.Cursor = new Cursor(StandardCursorType.SizeAll);
        Point? grab = null;
        header.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(header).Properties.IsLeftButtonPressed) return;
            grab = e.GetPosition(_pauseLayer) - _cardOffset;
            e.Pointer.Capture(header);
        };
        header.PointerMoved += (_, e) =>
        {
            if (grab is not Point start) return;
            var at = e.GetPosition(_pauseLayer) - start;
            // Keep a part of the card on screen to grab it again.
            var maxX = Math.Max(0, _pauseLayer.Bounds.Width / 2 + card.Bounds.Width / 2 - 80);
            var maxY = Math.Max(0, _pauseLayer.Bounds.Height / 2 + card.Bounds.Height / 2 - 60);
            _cardOffset = new Vector(Math.Clamp(at.X, -maxX, maxX), Math.Clamp(at.Y, -maxY, maxY));
            card.RenderTransform = new TranslateTransform(_cardOffset.X, _cardOffset.Y);
        };
        header.PointerReleased += (_, e) => { grab = null; e.Pointer.Capture(null); };
        _pauseLayer.Children.Clear();
        _pauseLayer.Children.Add(new Border { Background = KTheme.Black(0.45) });
        // The full list of controls is drawn smaller in a window too short for it.
        _pauseLayer.Children.Add(_actionViews.ContainsKey(PauseItem.exit)
            ? new Viewbox { Child = card, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(0, 12) } : card);
        UpdateSelection();
    }

    /// A colour at `opacity` over graphite, as the card's layered fills composite.
    private static Color Blend(Color color, double opacity)
    {
        var g = KTheme.Graphite;
        byte Mix(byte c, byte b) => (byte)Math.Round(c * opacity + b * (1 - opacity));
        return Color.FromRgb(Mix(color.R, g.R), Mix(color.G, g.G), Mix(color.B, g.B));
    }

    private Border ActionRow(PauseItem action, string title, string glyph)
    {
        var label = UI.HStack(9, KTheme.Icon(glyph, 14), KTheme.Display(title, 15, FontWeight.SemiBold).With(t => t.VerticalAlignment = VerticalAlignment.Center));
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Center;
        var border = new Border { Child = label, MinHeight = 44, CornerRadius = new CornerRadius(11), Background = KTheme.PrimaryAction, Tag = "primary" }.Glowing();
        border.Tap(() => Run(action));
        _actionViews[action] = border;
        return border;
    }

    private Border ActionTile(PauseItem action, string title, string glyph, bool destructive = false)
    {
        var icon = KTheme.Icon(glyph, 16, new SolidColorBrush(destructive ? KTheme.Rose : KTheme.V));
        var text = KTheme.Body(title, 11.5, FontWeight.SemiBold).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.TextWrapping = TextWrapping.NoWrap; });
        var stack = UI.VStack(4, icon, text);
        stack.VerticalAlignment = VerticalAlignment.Center;
        var border = new Border
        {
            Child = stack, MinHeight = 54, CornerRadius = new CornerRadius(11), Padding = new Thickness(4, 6),
            Tag = destructive ? "destructive" : "plain",
        };
        border.Tap(() => Run(action));
        _actionViews[action] = border;
        return border;
    }

    private Border PlainRow(PauseItem action, string title, string glyph) => ActionRow(action, title, glyph).With(b =>
    {
        b.Background = KTheme.Tint(0.045);
        b.Tag = "plain";
    });

    /// Game volume on the card (iOS GamePauseCard's sound sheet): the same level as the Quick menu's Game slider.
    private Border VolumeRow()
    {
        var level = _app.Settings.GameLevel;
        var percent = KTheme.Mono($"{level * 100:0}%", 13, FontWeight.Bold).With(t => { t.Width = 44; t.TextAlignment = TextAlignment.Right; t.VerticalAlignment = VerticalAlignment.Center; });
        var slider = new Slider { Minimum = 0, Maximum = 1, Value = level, Margin = new Thickness(10, 0), VerticalAlignment = VerticalAlignment.Center, Focusable = false };
        slider.ValueChanged += (_, e) =>
        {
            _app.Settings.GameLevel = Math.Round(e.NewValue, 2);
            _app.Settings.Save();
            percent.Text = $"{_app.Settings.GameLevel * 100:0}%";
        };
        var label = UI.HStack(9, KTheme.Icon(Icons.Volume, 14), KTheme.Display("Game volume", 15, FontWeight.SemiBold)).With(s =>
        {
            s.VerticalAlignment = VerticalAlignment.Center;
            foreach (var child in s.Children) child.VerticalAlignment = VerticalAlignment.Center;
        });
        var line = new DockPanel { Margin = new Thickness(14, 0) };
        DockPanel.SetDock(label, Dock.Left);
        DockPanel.SetDock(percent, Dock.Right);
        line.Children.Add(label);
        line.Children.Add(percent);
        line.Children.Add(slider);
        var border = new Border { Child = line, MinHeight = 44, CornerRadius = new CornerRadius(11), Tag = "plain" };
        _actionViews[PauseItem.volume] = border;
        return border;
    }

    /// Left and right on the Game volume row: a tenth at a time.
    private void ChangeVolume(double step)
    {
        _app.Settings.GameLevel = Math.Clamp(Math.Round((_app.Settings.GameLevel + step) * 10) / 10, 0, 1);
        _app.Settings.Save();
        BuildPauseCard();
    }

    private void UpdateSelection()
    {
        foreach (var (action, view) in _actionViews)
        {
            var focused = action == _selected;
            var kind = view.Tag as string;
            if (kind != "primary")
                view.Background = kind == "destructive" ? new SolidColorBrush(KTheme.Rose.Opacity(focused ? 0.22 : 0.12)) : KTheme.Tint(focused ? 0.12 : 0.045);
            view.BorderBrush = focused ? new SolidColorBrush(KTheme.V) : KTheme.Tint(kind == "primary" ? 0.22 : 0.075);
            view.BorderThickness = new Thickness(focused ? 2 : 1);
        }
    }

    // MARK: Test script

    /// KESTREL_TEST_SCRIPT, for testing the player without a person or keyboard focus: steps separated by ";":
    /// "wait 2.5", "key Escape" (pressed and released, as the keyboard would), "shot name" (the window as PNG in
    /// KESTREL_TEST_OUT), "close". The window opens at 1280x800 instead of full screen.
    private static string? TestScript => TestScripts.Script;

    private void RunTestScript(string script) => TestScripts.Run(this, script, OnKeyDown, OnKeyUp, other: async (step, argument) =>
    {
        if (step == "host" && _session.Netplay == null) await ToggleOnlineAsync();
        if (step == "lobby" && _session.Netplay is { IsHost: true } room) { var shown = ShowLobbyAsync(room); }
        if (step == "start" && _session.Netplay is { IsHost: true } starting) await StartRoomAsync(starting);
        // "loadstate": the newest manual save state. "frame name": the game's picture as name.png in KESTREL_TEST_OUT.
        if (step == "loadstate" && SaveStateStore.Slots(_session.Game.Id).FirstOrDefault() is { } slot && SaveStateStore.Read(slot) is { } state)
            Log.Write("test: load state " + (await _session.LoadStateAsync(state) ? "ok" : "failed"));
        if (step == "frame")
        {
            if (_gpu != null) await _session.CaptureAsync();
            if (Thumbnail() is { } png)
                File.WriteAllBytes(Path.Combine(Environment.GetEnvironmentVariable("KESTREL_TEST_OUT") ?? ".", argument + ".png"), png);
        }
    });

    // MARK: Core options

    private async System.Threading.Tasks.Task OpenCoreOptions()
    {
        var (options, categories, values) = await _session.CoreOptionsAsync();
        var managed = GamePreferences.ManagedKeys(_session.Game.System);
        // In the core's category order, then its own order within each.
        var order = options.Select(o => o.Category).Distinct().ToList();
        _coreOptions = options.Where(o => !managed.Contains(o.Key)).OrderBy(o => order.IndexOf(o.Category)).ToList();
        _coreCategories = categories;
        _coreValues = values;
        _coreIndex = 0;
        _coreScroll = default;
        BuildPauseCard();
    }

    private void CloseCoreOptions()
    {
        _coreOptions = null;
        BuildPauseCard();
    }

    /// The options shown: the ones the core marks visible.
    private List<LibretroCore.CoreOption> ShownCoreOptions() => _coreOptions?.Where(o => o.Visible).ToList() ?? new();

    private string CoreValueLabel(LibretroCore.CoreOption option)
    {
        var value = _coreValues.TryGetValue(option.Key, out var v) ? v : option.Default;
        var label = option.Values.FirstOrDefault(p => p.Value == value).Label ?? value;
        return label.Length > 0 ? char.ToUpperInvariant(label[0]) + label[1..] : label;
    }

    private async void ChangeCoreOption(int index, int step)
    {
        var shown = ShownCoreOptions();
        var game = _session.Game;
        if (index == 0)
        {
            // Reset: every option this game changed goes back to Kestrel Lab's choice or the core's default.
            if (_prefs.OwnCoreOptions.Count == 0) return;
            var reset = new Dictionary<string, string>();
            foreach (var key in _prefs.OwnCoreOptions.Keys)
                if (_coreOptions!.FirstOrDefault(o => o.Key == key) is { } option)
                    reset[key] = LibretroCore.OptionOverrides.TryGetValue(key, out var preset) && option.Values.Any(p => p.Value == preset) ? preset : option.Default;
            _prefs.OwnCoreOptions.Clear();
            _prefs.Save(game.Id);
            foreach (var (key, value) in reset) _coreValues[key] = value;
            BuildPauseCard();
            await _session.ApplyOptionsAsync(reset);
            _app.Window.ShowToast("Core options reset. Some take effect after a restart.");
            return;
        }
        if (index - 1 >= shown.Count) return;
        var chosen = shown[index - 1];
        var current = _coreValues.TryGetValue(chosen.Key, out var now) ? now : chosen.Default;
        var at = Array.FindIndex(chosen.Values, p => p.Value == current);
        var next = chosen.Values[((at < 0 ? 0 : at) + step + chosen.Values.Length) % chosen.Values.Length].Value;
        _coreValues[chosen.Key] = next;
        _prefs.OwnCoreOptions[chosen.Key] = next;
        _prefs.Save(game.Id);
        BuildPauseCard();
        await _session.ApplyOptionsAsync(new Dictionary<string, string> { [chosen.Key] = next });
    }

    private Control CoreOptionsPanel()
    {
        var heading = KTheme.Display("Core options", 17, FontWeight.SemiBold);
        var shown = ShownCoreOptions();
        _coreIndex = Math.Clamp(_coreIndex, 0, shown.Count);
        var rows = new List<Control>();
        Control? focusedRow = null;
        string? category = null;
        for (var i = 0; i <= shown.Count; i++)
        {
            var index = i;
            var focused = i == _coreIndex;
            Control content;
            if (i == 0)
            {
                content = UI.HStack(9, KTheme.Icon(Icons.Restart, 13), KTheme.Body(_prefs.OwnCoreOptions.Count == 0
                    ? "All at their defaults" : $"Reset {_prefs.OwnCoreOptions.Count} changed option{(_prefs.OwnCoreOptions.Count == 1 ? "" : "s")}", 13.5, FontWeight.SemiBold).With(t => t.VerticalAlignment = VerticalAlignment.Center));
            }
            else
            {
                var option = shown[i - 1];
                if (option.Category != category)
                {
                    category = option.Category;
                    if (category.Length > 0)
                        rows.Add(KTheme.Body(_coreCategories.TryGetValue(category, out var title) ? title : category, 12, FontWeight.SemiBold, 0.55).Pad(4, 8, 0, 0));
                }
                var changed = _prefs.OwnCoreOptions.ContainsKey(option.Key);
                var value = KTheme.Body((focused ? "‹ " : "") + CoreValueLabel(option) + (focused ? " ›" : ""), 13, FontWeight.SemiBold).With(t =>
                    t.Foreground = changed ? new SolidColorBrush(KTheme.V) : KTheme.Tint(0.7));
                DockPanel.SetDock(value, Dock.Right);
                var name = KTheme.Body(option.Title, 13.5).With(t => { t.TextTrimming = TextTrimming.CharacterEllipsis; t.Margin = new Thickness(0, 0, 10, 0); });
                var line = new DockPanel();
                line.Children.Add(value);
                line.Children.Add(name);
                content = line;
            }
            var border = new Border
            {
                Child = content, Padding = new Thickness(12, 8), CornerRadius = new CornerRadius(10),
                Background = KTheme.Tint(focused ? 0.12 : 0.045), BorderThickness = new Thickness(focused ? 2 : 1),
                BorderBrush = focused ? new SolidColorBrush(KTheme.V) : KTheme.Tint(0.075),
            };
            border.Tap(() => { _coreIndex = index; ChangeCoreOption(index, 1); });
            rows.Add(border);
            if (focused) focusedRow = border;
        }
        var list = new ScrollViewer { MaxHeight = 360, Content = UI.VStack(5, rows.ToArray()) };
        var saved = _coreScroll;
        Dispatcher.UIThread.Post(() =>
        {
            list.Offset = saved;
            list.ScrollChanged += (_, _) => _coreScroll = list.Offset;
            focusedRow?.BringIntoView();
        }, DispatcherPriority.Loaded);
        var info = _coreIndex > 0 && _coreIndex <= shown.Count && shown[_coreIndex - 1].Info.Length > 0 ? shown[_coreIndex - 1].Info
            : "This game's own choices of the emulator's options. Left and right or a click change one; Back, Esc or B returns. Some take effect after a restart.";
        var help = KTheme.Body(info, 11.5, opacity: 0.5);
        help.TextWrapping = TextWrapping.Wrap;
        help.MaxHeight = 60;
        var back = BackRow(CloseCoreOptions);
        return UI.VStack(8, heading, list, back, help);
    }

    // MARK: Controller layout

    private PadKind ControlsKind => _app.Pad.IsConnected ? _app.Pad.Kind : PadKind.xbox;

    /// The controller's buttons in the order printed: the A button first on Nintendo pads.
    private PadSource[] ControlSources() => ControlsKind.ConfirmsWithA()
        ? new[] { PadSource.east, PadSource.south, PadSource.north, PadSource.west }.Concat(ControlMappings.Sources.Skip(4)).ToArray()
        : ControlMappings.Sources;

    private (int id, string name)[] KeyButtons() => ControlMappings.Directions.Concat(_session.Game.System.PadButtons()).ToArray();

    /// Rows above the controller buttons: this game's profile, New profile, Rumble.
    private const int ControlTopRows = 3;

    /// Rows: the profile rows, each controller button, each console button to press-assign, each console button's key,
    /// then Back to standard.
    private int ControlCount() => ControlTopRows + ControlSources().Length + _session.Game.System.PadButtons().Length + KeyButtons().Length + 1;

    /// The console button waiting for a controller button press (press to assign), and when that wait ends.
    private int? _capturingPad;
    private DispatcherTimer? _padCaptureTimer;

    private Control ControlsPanel()
    {
        var system = _session.Game.System;
        var game = _session.Game.Id;
        var controls = _app.Controls;
        var kind = ControlsKind;
        var sources = ControlSources();
        var padButtons = system.PadButtons();
        var keyButtons = KeyButtons();
        var keys = controls.Keys(system);
        _controlIndex = Math.Clamp(_controlIndex, 0, ControlCount() - 1);
        var rows = new List<Control>();
        Control? focusedRow = null;
        Control Line(int index, string name, string value, bool changed)
        {
            var focused = index == _controlIndex;
            var valueText = KTheme.Body((focused ? "‹ " : "") + value + (focused ? " ›" : ""), 13, FontWeight.SemiBold).With(t =>
                t.Foreground = changed ? new SolidColorBrush(KTheme.V) : KTheme.Tint(0.75));
            DockPanel.SetDock(valueText, Dock.Right);
            var line = new DockPanel();
            line.Children.Add(valueText);
            line.Children.Add(KTheme.Body(name, 13.5).With(t => { t.TextTrimming = TextTrimming.CharacterEllipsis; t.Margin = new Thickness(0, 0, 10, 0); }));
            var border = new Border
            {
                Child = line, Padding = new Thickness(12, 7), CornerRadius = new CornerRadius(10),
                Background = KTheme.Tint(focused ? 0.12 : 0.045), BorderThickness = new Thickness(focused ? 2 : 1),
                BorderBrush = focused ? new SolidColorBrush(KTheme.V) : KTheme.Tint(0.075),
            };
            border.Tap(() => { _controlIndex = index; ChangeControl(index, 1); });
            if (focused) focusedRow = border;
            return border;
        }
        Control Heading(string text) => KTheme.Body(text, 12, FontWeight.SemiBold, 0.55).Pad(4, 8, 0, 0);
        // The profile this game uses (iOS ControllerButtonsSheet), a new one, and rumble for this game.
        var chosen = controls.GameChoice(system, game);
        rows.Add(Heading("Profile for this game"));
        rows.Add(Line(0, "Profile", chosen?.Name ?? $"Console default ({controls.ConsoleProfile(system)?.Name ?? "Standard layout"})", chosen != null));
        rows.Add(Line(1, "New profile", "Make", false));
        rows.Add(Line(2, "Rumble", ControllerManager.RumbleScale <= 0 ? "Off in Settings" : _prefs.RumbleOff == true ? "Off" : "On", _prefs.RumbleOff == true));
        rows.Add(KTheme.Body((_app.Pad.IsConnected ? _app.Pad.Name : "No controller · shown for an Xbox controller") + $" → {system.Name()}", 12, FontWeight.SemiBold, 0.55).Pad(4, 8, 0, 0));
        rows.Add(PadDiagram.Build(system, controls, kind, 410, game).Pad(0, 4, 0, 6));
        rows.Add(KTheme.Body("D-pad and left stick: the d-pad and stick" + (system.HasExtendedPad() ? "; right stick: the right stick" : "")
            + (system == GameSystem.n64 ? " (the C buttons)" : "") + ". Start is Start.", 11.5, opacity: 0.55).With(t => { t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(4, 0, 0, 2); }));
        for (var i = 0; i < sources.Length; i++)
        {
            var target = controls.Target(system, sources[i], game);
            rows.Add(Line(ControlTopRows + i, sources[i].Label(kind), system.ButtonName(target), target != sources[i].StandardTarget(system)));
        }
        rows.Add(Heading($"{system.Name()} button · pressed by"));
        var assignStart = ControlTopRows + sources.Length;
        for (var i = 0; i < padButtons.Length; i++)
        {
            var (id, name) = padButtons[i];
            var pressedBy = controls.SourcesFor(system, id, game).Select(source => source.Label(kind)).ToList();
            var text = _capturingPad == id ? "Press a button…" : pressedBy.Count == 0 ? "—" : string.Join(", ", pressedBy);
            rows.Add(Line(assignStart + i, name, text, false));
        }
        rows.Add(Heading("Keyboard"));
        var keyStart = assignStart + padButtons.Length;
        var standardKeys = ControlMappings.StandardKeys(system);
        for (var i = 0; i < keyButtons.Length; i++)
        {
            var (id, name) = keyButtons[i];
            var assigned = keys.Where(pair => pair.Value == id).Select(pair => ControlMappings.KeyName(pair.Key)).ToList();
            var text = _capturingKey == id ? "Press a key…" : assigned.Count == 0 ? "None" : string.Join(", ", assigned);
            var standard = standardKeys.Where(pair => pair.Value == id).Select(pair => ControlMappings.KeyName(pair.Key));
            rows.Add(Line(keyStart + i, name, text, !assigned.SequenceEqual(standard)));
        }
        var resetIndex = keyStart + keyButtons.Length;
        var active = controls.Active(system, game);
        var reset = new Border
        {
            Child = UI.HStack(9, KTheme.Icon(Icons.Restart, 13), KTheme.Body(controls.IsChanged(system, game)
                    ? active is { Pad.Count: > 0 } ? $"Reset {active.Name} to the standard layout" : $"Back to standard keys for every {system.Name()} game"
                    : "All standard", 13.5, FontWeight.SemiBold)
                .With(t => t.VerticalAlignment = VerticalAlignment.Center)),
            Padding = new Thickness(12, 8), CornerRadius = new CornerRadius(10),
            Background = KTheme.Tint(resetIndex == _controlIndex ? 0.12 : 0.045), BorderThickness = new Thickness(resetIndex == _controlIndex ? 2 : 1),
            BorderBrush = resetIndex == _controlIndex ? new SolidColorBrush(KTheme.V) : KTheme.Tint(0.075),
        };
        reset.Tap(() => { _controlIndex = resetIndex; ChangeControl(resetIndex, 1); });
        if (resetIndex == _controlIndex) focusedRow = reset;
        rows.Add(reset);

        var heading = KTheme.Display("Controller layout", 17, FontWeight.SemiBold);
        var list = new ScrollViewer { MaxHeight = 380, Content = UI.VStack(5, rows.ToArray()) };
        var saved = _controlsScroll;
        Dispatcher.UIThread.Post(() =>
        {
            list.Offset = saved;
            list.ScrollChanged += (_, _) => _controlsScroll = list.Offset;
            focusedRow?.BringIntoView();
        }, DispatcherPriority.Loaded);
        var help = KTheme.Body(_capturingKey != null ? "Press the key for it. Esc cancels; Delete clears it."
            : _capturingPad is int waiting ? $"Press the controller button for {system.ButtonName(waiting)}. Esc or a click cancels."
            : $"Left and right or a click change what a button does. On a {system.Name()} button, A or Enter then a controller button assigns it; on a keyboard row, A or Enter then a key. "
              + (active != null ? $"Changes go into the profile {active.Name}" : "A change makes a profile") + " and apply at once. Profiles are shared by every game on this console.", 11.5, opacity: 0.5);
        help.TextWrapping = TextWrapping.Wrap;
        var back = BackRow(CloseControls);
        return UI.VStack(8, heading, list, back, help);
    }

    private void ChangeControl(int index, int step)
    {
        var system = _session.Game.System;
        var game = _session.Game.Id;
        var controls = _app.Controls;
        var sources = ControlSources();
        var padButtons = system.PadButtons();
        var keyButtons = KeyButtons();
        if (_capturingPad != null) { StopPadCapture(); BuildPauseCard(); return; }
        if (index == 0)
        {
            var options = new List<ControlProfiles.Named?> { null };
            options.AddRange(controls.ProfilesFor(system));
            var chosen = controls.GameChoice(system, game);
            var at = Math.Max(0, options.FindIndex(option => option?.Id == chosen?.Id));
            ControlProfiles.ChooseForGame(game, options[(at + step + options.Count) % options.Count], _prefs);
        }
        else if (index == 1)
        {
            if (step < 0) return;
            var made = controls.Add(system, controls.Active(system, game));
            // The console's first profile becomes its own; a later one is this game's.
            if (controls.ConsoleProfile(system)?.Id != made.Id) ControlProfiles.ChooseForGame(game, made, _prefs);
            ShowToast($"Made {made.Name}");
        }
        else if (index == 2)
        {
            _prefs.RumbleOff = _prefs.RumbleOff == true ? null : true;
            _prefs.Save(game);
            ControllerManager.GameRumbleOff = _prefs.RumbleOff == true;
            if (_prefs.RumbleOff == true) _app.Pad.StopRumble();
            BuildPauseCard();
            return;
        }
        else if (index < ControlTopRows + sources.Length)
        {
            var source = sources[index - ControlTopRows];
            var options = new List<int?> { null };
            options.AddRange(padButtons.Select(button => (int?)button.id));
            var at = Math.Max(0, options.IndexOf(controls.Target(system, source, game)));
            controls.SetTarget(system, source, options[(at + step + options.Count) % options.Count], game);
        }
        else if (index < ControlTopRows + sources.Length + padButtons.Length)
        {
            if (step < 0) return;
            StartPadCapture(padButtons[index - ControlTopRows - sources.Length].id);
            return;
        }
        else if (index < ControlTopRows + sources.Length + padButtons.Length + keyButtons.Length)
        {
            if (step < 0) return;
            _capturingKey = keyButtons[index - ControlTopRows - sources.Length - padButtons.Length].id;
            BuildPauseCard();
            return;
        }
        else
        {
            if (!controls.IsChanged(system, game)) return;
            controls.Reset(system, game);
            ShowToast($"{system.Name()} controls are back to standard");
        }
        ApplyControls();
    }

    /// Press to assign: the next controller button pressed presses `button` (iOS ControllerButtonsSheet). Ends after
    /// 8 seconds without a press.
    private void StartPadCapture(int button)
    {
        StopPadCapture();
        _capturingPad = button;
        _app.Pad.CaptureSource = source =>
        {
            if (_capturingPad != button) return;
            StopPadCapture();
            _app.Controls.Capture(_session.Game.System, source, button, _session.Game.Id);
            ApplyControls();
        };
        _padCaptureTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _padCaptureTimer.Tick += (_, _) => { StopPadCapture(); BuildPauseCard(); };
        _padCaptureTimer.Start();
        BuildPauseCard();
    }

    private void StopPadCapture()
    {
        _padCaptureTimer?.Stop();
        _padCaptureTimer = null;
        _capturingPad = null;
        _app.Pad.CaptureSource = null;
    }

    private void CaptureKey(int button, Key key)
    {
        if (key == Key.Escape) { _capturingKey = null; BuildPauseCard(); return; }
        if (ControlMappings.IsReservedKey(key)) return;
        _app.Controls.SetKey(_session.Game.System, button, key is Key.Delete or Key.Back ? null : key);
        _capturingKey = null;
        ApplyControls();
    }

    /// Saves the change and hands the game the new layout at once.
    private void ApplyControls()
    {
        _app.Controls.Save();
        // A change can make a profile for this game alone, saved in its preferences: this window's copy keeps it.
        _prefs.ControlProfile = GamePreferences.For(_session.Game.Id).ControlProfile;
        _session.SetPadTable(_app.Controls.PadTable(_session.Game.System, _session.Game.Id));
        _keys = null;
        BuildPauseCard();
    }

    private void CloseControls()
    {
        StopPadCapture();
        _controlsOpen = false;
        _capturingKey = null;
        _selected = PauseItem.settings;
        BuildPauseCard();
    }

    // MARK: Cheats

    private Control CheatsPanel()
    {
        var heading = KTheme.Display("Cheats", 17, FontWeight.SemiBold);
        if (_cheatName != null && _cheatCode != null)
        {
            var addButton = new Button { Content = "Add cheat", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
            addButton.Click += (_, _) => AddTypedCheat();
            var cancel = new Button { Content = "Cancel", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
            cancel.Click += (_, _) => CloseCheatEntry();
            var buttons = new UniformGrid { Columns = 2 };
            buttons.Children.Add(addButton.Pad(0, 0, 3, 0));
            buttons.Children.Add(cancel.Pad(3, 0, 0, 0));
            var note = KTheme.Body("One code per line, as Game Genie, Action Replay, GameShark or Code Breaker codes are written.", 11.5, opacity: 0.5);
            note.TextWrapping = TextWrapping.Wrap;
            Dispatcher.UIThread.Post(() => _cheatName?.Focus());
            return UI.VStack(8, heading, _cheatName, _cheatCode, note, buttons);
        }
        var rows = new List<Control> { heading };
        Control? focusedRow = null;
        string[] actionTitles = { _cheatBusy ? "Looking for cheats…" : "Find cheats for this game", "Add from a .cht file", "Type a code" };
        for (var i = 0; i < CheatActions + _cheats!.Count; i++)
        {
            var index = i;
            var focused = i == _cheatIndex;
            Control content;
            if (i < CheatActions)
            {
                var glyph = i == 0 ? Icons.Search : i == 1 ? Icons.Folder : Icons.Pencil;
                content = UI.HStack(9, KTheme.Icon(glyph, 13), KTheme.Body(actionTitles[i], 13.5, FontWeight.SemiBold).With(t => t.VerticalAlignment = VerticalAlignment.Center));
            }
            else
            {
                var cheat = _cheats[i - CheatActions];
                var state = KTheme.Body(cheat.Enabled ? "On" : "Off", 13, FontWeight.SemiBold).With(t =>
                    t.Foreground = cheat.Enabled ? new SolidColorBrush(KTheme.V) : KTheme.Tint(0.5));
                DockPanel.SetDock(state, Dock.Right);
                var name = KTheme.Body(cheat.DisplayName, 13.5).With(t => { t.TextTrimming = TextTrimming.CharacterEllipsis; t.Margin = new Thickness(0, 0, 10, 0); });
                var line = new DockPanel();
                line.Children.Add(state);
                line.Children.Add(name);
                content = line;
            }
            var border = new Border
            {
                Child = content, Padding = new Thickness(12, 8), CornerRadius = new CornerRadius(10),
                Background = KTheme.Tint(focused ? 0.12 : 0.045), BorderThickness = new Thickness(focused ? 2 : 1),
                BorderBrush = focused ? new SolidColorBrush(KTheme.V) : KTheme.Tint(0.075),
            };
            border.Tap(() => { _cheatIndex = index; CheatRow(index); });
            rows.Add(border);
            if (focused) focusedRow = border;
        }
        var list = new ScrollViewer { MaxHeight = 360, Content = UI.VStack(5, rows.Skip(1).ToArray()) };
        // Back to the same place once laid out, then just far enough to show the row a pad or arrow keys moved to.
        var saved = _cheatScroll;
        Dispatcher.UIThread.Post(() =>
        {
            list.Offset = saved;
            list.ScrollChanged += (_, _) => _cheatScroll = list.Offset;
            focusedRow?.BringIntoView();
        }, DispatcherPriority.Loaded);
        var help = KTheme.Body(_cheats.Count == 0
            ? "Cheats come from the libretro database on GitHub (only the game's name is sent), a .cht file, or codes you type. Game settings › Cheats lists the other matching files. " + GameCheats.FreezeWarning
            : "Enter or A turns a cheat on or off · Delete removes it · Back, Esc or B returns. Some cheats need a restart. Community codes can freeze a game: if it freezes, turn cheats off one at a time.", 11.5, opacity: 0.5);
        help.TextWrapping = TextWrapping.Wrap;
        var back = BackRow(() => { _cheats = null; _selected = PauseItem.cheats; BuildPauseCard(); });
        return UI.VStack(8, heading, list, back, help);
    }

    /// The way out of a pause-card page for a mouse: Esc or B do the same.
    private static Control BackRow(Action back)
    {
        var label = KTheme.Body("\u2039  Back", 13.5, FontWeight.SemiBold);
        var row = new Border
        {
            Child = label, Padding = new Thickness(12, 9), CornerRadius = new CornerRadius(10),
            Background = KTheme.Tint(0.045), BorderThickness = new Thickness(1), BorderBrush = KTheme.Tint(0.075),
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
        };
        row.Tap(back);
        return row;
    }

    private async void CheatRow(int index)
    {
        if (_cheats == null || _cheatBusy) return;
        var game = _session.Game;
        switch (index)
        {
            case 0:
                _cheatBusy = true;
                BuildPauseCard();
                try
                {
                    var identity = await _session.CheatIdentityAsync();
                    if (await GameCheats.FindAsync(game, identity) is not { } result) { ShowToast("No cheats found for this game"); break; }
                    var (found, source) = result;
                    var added = GameCheats.Merge(_cheats, found);
                    ShowToast(added == 0 ? "No new cheats" : $"Added {added} cheats from {source}");
                    SaveCheats();
                }
                catch (Exception error) { ShowToast("Couldn't reach the cheat catalog"); Log.Write("cheats: " + error.Message); }
                finally { _cheatBusy = false; }
                break;
            case 1:
                var files = await Pick.FilesAsync(this, new Avalonia.Platform.Storage.FilePickerOpenOptions
                {
                    Title = "Choose a cheat file",
                    FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("Cheat files") { Patterns = new[] { "*.cht" } } },
                });
                if (files.Count == 0 || files[0].TryGetLocalPath() is not string path) return;
                var parsed = GameCheats.Parse(await File.ReadAllTextAsync(path), game.System, (await _session.CheatIdentityAsync()).DiscId);
                var merged = GameCheats.Merge(_cheats, parsed);
                ShowToast(merged == 0 ? "No cheats this game's core can use in that file" : $"Added {merged} cheats");
                SaveCheats();
                break;
            case 2:
                _cheatName = new TextBox { Watermark = "Name (optional)", Tag = "field" };
                _cheatCode = new TextBox { Tag = "field", Watermark = "Code", AcceptsReturn = true, MinHeight = 70, FontFamily = new FontFamily("Consolas") };
                break;
            default:
                var cheat = _cheats[index - CheatActions];
                cheat.Enabled = !cheat.Enabled;
                SaveCheats();
                break;
        }
        BuildPauseCard();
    }

    private void AddTypedCheat()
    {
        if (_cheats == null || _cheatCode == null) return;
        if (GameCheats.Normalize(_session.Game.System, _cheatCode.Text ?? "") is not string code) { ShowToast("That isn't a code this game's core can use"); return; }
        var name = string.IsNullOrWhiteSpace(_cheatName?.Text) ? $"Cheat {_cheats.Count + 1}" : _cheatName!.Text!.Trim();
        _cheats.Add(new GameCheat { Name = name, Code = code, Enabled = true });
        _cheatIndex = CheatActions + _cheats.Count - 1;
        SaveCheats();
        CloseCheatEntry();
    }

    private bool CloseCheatEntry()
    {
        if (_cheatName == null) return false;
        _formWalk?.Clear();
        _cheatName = _cheatCode = null;
        Focus();
        BuildPauseCard();
        return true;
    }

    private void RemoveCheat(int index)
    {
        if (_cheats == null || index < 0 || index >= _cheats.Count) return;
        _cheats.RemoveAt(index);
        _cheatIndex = Math.Min(_cheatIndex, CheatActions + _cheats.Count - 1);
        SaveCheats();
        BuildPauseCard();
    }

    private void SaveCheats()
    {
        if (_cheats == null) return;
        var game = _session.Game;
        GameCheats.Save(game.Id, _cheats);
        _ = _session.ApplyCheatsAsync(_cheats);
    }

    // MARK: Game settings

    private void OpenSettings()
    {
        var system = _session.Game.System;
        _settingRows = new List<SettingRow> { SettingRow.controls, SettingRow.fullScreen, SettingRow.aspect, SettingRow.picture, SettingRow.smooth };
        if (_gpu == null) _settingRows.Add(SettingRow.wholePixels);
        if (ScreenEffects.Supports(system)) _settingRows.Add(SettingRow.effect);
        if (GameLanguages.Supports(system)) _settingRows.Add(SettingRow.language);
        if (GamePreferences.Resolutions(_session.Game, _prefs) != null) _settingRows.Add(SettingRow.resolution);
        if (system is GameSystem.gamecube or GameSystem.wii) _settingRows.Add(SettingRow.widescreen);
        if (GamePreferences.OnPcsx2(_session.Game, _prefs)) _settingRows.AddRange(new[] { SettingRow.widescreen, SettingRow.noInterlacing });
        if (system == GameSystem.wii) _settingRows.AddRange(new[] { SettingRow.wiiController, SettingRow.wiiMotionPlus, SettingRow.wiiSwing });
        if (DualScreens.Supports(system)) _settingRows.AddRange(new[] { SettingRow.screenLayout, SettingRow.dsSwap });
        if (LynxRotation.Here(_session.Game, _prefs)) _settingRows.Add(SettingRow.lynxRotate);
        if (TexturePacks.Option(system) != null) _settingRows.Add(SettingRow.hdTextures);
        if (_session.SupportsRunAhead) _settingRows.Add(SettingRow.runAhead);
        _settingRows.Add(SettingRow.fastSpeed);
        if (GamePreferences.Resolutions(_session.Game, _prefs) != null) _settingRows.Add(SettingRow.profile);
        _settingRows.Add(SettingRow.soundDelay);
        if (system is GameSystem.gamecube or GameSystem.wii or GameSystem.psp or GameSystem.n3ds) _settingRows.Add(SettingRow.graphics);
        if (Emulation.CoreChoice.Supports(system)) _settingRows.Add(SettingRow.core);
        if (_session.Core.OptionList().Options.Count > 0) _settingRows.Add(SettingRow.coreOptions);
        AddMotionRows();
        _settingIndex = 0;
        _settingsScroll = default;
        BuildPauseCard();
    }

    /// Wii: motion, and once it's on, how it aims.
    private void AddMotionRows()
    {
        if (_settingRows == null || _session.Game.System is not (GameSystem.wii or GameSystem.n3ds)) return;
        _settingRows.RemoveAll(row => row >= SettingRow.motion);
        _settingRows.Add(SettingRow.motion);
        // The 3DS: tilt only, from player 1.
        if (_prefs.Motion == GamePreferences.MotionSource.off || _session.Game.System == GameSystem.n3ds) return;
        _settingRows.Add(SettingRow.motionPlayer);
        _settingRows.Add(SettingRow.aimMotion);
        if (_prefs.AimWithMotion) _settingRows.AddRange(new[] { SettingRow.sensitivity, SettingRow.invert, SettingRow.recenter });
    }

    private static string SettingTitle(SettingRow row) => row switch
    {
        SettingRow.motion => "Motion controls",
        SettingRow.motionPlayer => "Motion goes to",
        SettingRow.aimMotion => "Aim with motion",
        SettingRow.sensitivity => "Aim sensitivity",
        SettingRow.invert => "Invert aim",
        SettingRow.recenter => "Recenter (point at the middle, then press)",
        SettingRow.aspect => "Aspect ratio",
        SettingRow.smooth => "Smooth pixels",
        SettingRow.wholePixels => "Whole-number size",
        SettingRow.picture => "Adjust picture",
        SettingRow.fullScreen => "Full screen",
        SettingRow.resolution => "Internal resolution",
        SettingRow.widescreen => "Widescreen",
        SettingRow.noInterlacing => "Sharper picture (no interlacing)",
        SettingRow.wiiController => "Wii controller",
        SettingRow.wiiMotionPlus => "MotionPlus",
        SettingRow.wiiSwing => "Swing with the right stick",
        SettingRow.hdTextures => "HD textures",
        SettingRow.core => "Core",
        SettingRow.coreOptions => "Core options",
        SettingRow.controls => "Controller layout",
        SettingRow.effect => "Screen effect",
        SettingRow.language => "Language",
        SettingRow.runAhead => "Run-ahead",
        SettingRow.fastSpeed => "Fast-forward speed",
        SettingRow.graphics => "Graphics",
        SettingRow.profile => "Performance profile",
        SettingRow.soundDelay => "Sound delay",
        SettingRow.screenLayout => "Screen layout",
        SettingRow.lynxRotate => "Rotate screen",
        _ => "Swap screens",
    };

    private string SettingValue(SettingRow row)
    {
        var system = _session.Game.System;
        static string OnOff(bool on) => on ? "On" : "Off";
        return row switch
        {
            SettingRow.aspect => GamePreferences.AspectTitle(_prefs.Aspect),
            SettingRow.smooth => OnOff(_prefs.SmoothPixels),
            SettingRow.wholePixels => OnOff(_prefs.WholePixels),
            SettingRow.picture => Placement == (0, 0, 1) ? "Usual place" : $"Moved · {_prefs.PictureZoom * 100:0}%",
            SettingRow.fullScreen => OnOff(WindowState == WindowState.FullScreen),
            SettingRow.fastSpeed => $"{_prefs.FastForwardSpeedFor()}x" + (_prefs.FastForwardSpeed == null ? " (default)" : ""),
            SettingRow.runAhead => RunAheadTitle(_prefs.RunAhead ?? _app.Settings.RunAheadFrames) + (_prefs.RunAhead == null ? " (default)" : ""),
            SettingRow.language => GameLanguages.Resolve(_prefs.Language, system, _app.Settings.GameLanguage)?.Title() + (_prefs.Language == null ? " (default)" : ""),
            SettingRow.effect => _prefs.EffectFor(system, _app.Settings).Title() + (_prefs.Effect == null ? " (default)" : ""),
            SettingRow.resolution => GamePreferences.Resolutions(system) is { } r
                ? GamePreferences.ResolutionTitle(system, _prefs.Resolution.Length > 0 ? _prefs.Resolution : r.standard) : "",
            SettingRow.widescreen => OnOff(_prefs.Widescreen),
            SettingRow.noInterlacing => OnOff(_prefs.NoInterlacing),
            SettingRow.wiiController => _prefs.WiiController is { } chosen ? chosen.Title()
                : "Suggested: " + WiiControls.Suggested(_session.Game.MediaId).Title(),
            SettingRow.wiiMotionPlus => OnOff(_prefs.MotionPlusFor()) + (_prefs.WiiMotionPlus == null ? " (default)" : ""),
            SettingRow.wiiSwing => OnOff(_prefs.StickSwingFor()) + (_prefs.WiiStickSwing == null ? " (default)" : ""),
            SettingRow.graphics => (_prefs.OwnCoreOptions.GetValueOrDefault("kestrel_renderer") == "vulkan" ? "Vulkan" : "OpenGL")
                + (_prefs.OwnCoreOptions.GetValueOrDefault("kestrel_renderer", "opengl") != (_session.Core.GameOptions.GetValueOrDefault("kestrel_renderer") ?? "opengl") ? " · next start" : ""),
            SettingRow.hdTextures => !TexturePacks.HasPack(_session.Game) ? "No pack" : OnOff(_prefs.HdTextures),
            SettingRow.motion => GamePreferences.MotionTitle(_prefs.Motion)
                + (_prefs.Motion == GamePreferences.MotionSource.off || WiiMotion.Receiving ? ""
                    : _prefs.Motion == GamePreferences.MotionSource.dsu ? " · no server" : " · no gyro"),
            SettingRow.motionPlayer => $"Player {Math.Clamp(_prefs.MotionPlayer, 1, 4)}",
            SettingRow.aimMotion => OnOff(_prefs.AimWithMotion),
            SettingRow.sensitivity => $"{_prefs.MotionSensitivity:0.##}×",
            SettingRow.invert => OnOff(_prefs.MotionInvert),
            SettingRow.recenter => "Recenter",
            SettingRow.core => _prefs.Core is string own && Emulation.CoreChoice.Options(_session.Game).Any(o => o.Core == own)
                ? Emulation.CoreChoice.Name(own, system) : $"Use default ({Emulation.CoreChoice.DefaultTitle(system)})",
            SettingRow.controls => _app.Controls.ActiveName(_session.Game.System, _session.Game.Id) + " · " + (_app.Pad.IsConnected ? _app.Pad.Kind.Title() : "Keyboard"),
            SettingRow.coreOptions => _prefs.OwnCoreOptions.Count == 0 ? "Defaults" : $"{_prefs.OwnCoreOptions.Count} changed",
            SettingRow.profile => GameSettingsView.ProfileTitle(_prefs.ProfileFor()) + (_prefs.PerformanceProfile == null ? " (default)" : ""),
            SettingRow.soundDelay => GameSettingsView.SoundDelayTitle(_prefs.SoundLatencyMs ?? _app.Settings.SoundLatencyMs)
                + (_prefs.SoundLatencyMs == null ? " (default)" : "") + ((_prefs.SoundLatencyMs ?? _app.Settings.SoundLatencyMs) != _soundDelayAtStart ? " · next start" : ""),
            SettingRow.screenLayout => DualScreens.Title(system, DualScreens.For(_prefs, system)) + (_prefs.ScreenLayout == null ? " (default)" : ""),
            SettingRow.lynxRotate => LynxRotation.Title(LynxRotation.Of(_prefs)),
            _ => OnOff(_prefs.DsSwapScreens),
        };
    }

    private async void ChangeSetting(int step)
    {
        if (_settingRows == null) return;
        var system = _session.Game.System;
        switch (_settingRows[_settingIndex])
        {
            case SettingRow.aspect:
                // The 3DS's two screens have a layout of their own to fill the window with.
                var modes = Enum.GetValues<GamePreferences.AspectMode>().OrderBy(m => m != GamePreferences.AspectMode.automatic).Where(m => m != GamePreferences.AspectMode.fill || system != GameSystem.n3ds).ToArray();
                _prefs.Aspect = modes[(Array.IndexOf(modes, _prefs.Aspect) + step + modes.Length) % modes.Length];
                break;
            case SettingRow.smooth: _prefs.SmoothPixels = !_prefs.SmoothPixels; break;
            case SettingRow.wholePixels: _prefs.WholePixels = !_prefs.WholePixels; break;
            case SettingRow.picture: BeginAdjust(); return;
            case SettingRow.fullScreen: ToggleFullScreen(); break;
            case SettingRow.core:
            {
                // The default, then each core this copy has; the game starts on the new one next time.
                var cores = new string?[] { null }.Concat(Emulation.CoreChoice.Options(_session.Game).Select(o => (string?)o.Core)).ToArray();
                var current = Math.Max(0, Array.IndexOf(cores, _prefs.Core));
                _prefs.Core = cores[(current + step + cores.Length) % cores.Length];
                // For falls back to a core that can run the game, so compare it with what was asked for.
                var wanted = Emulation.CoreChoice.Requested(_session.Game, _prefs);
                var actual = Emulation.CoreChoice.For(_session.Game, _prefs);
                _app.Window.ShowToast(wanted != null && actual != null && wanted != actual
                    ? $"{Emulation.CoreChoice.Name(wanted, system)} can't open this game, so it will start on {Emulation.CoreChoice.Name(actual, system)}"
                    : "Restart the game to play it on this core. Save states from the other core won't load.");
                break;
            }
            case SettingRow.language when GameLanguages.For(system) is { } console:
                // The console's languages, then back to following Settings.
                var spoken = console.Languages.Select(l => (GameLanguage?)l).Append(null).ToArray();
                var was = Array.IndexOf(spoken, _prefs.Language);
                _prefs.Language = spoken[(was + step + spoken.Length) % spoken.Length];
                _app.Window.ShowToast("Most games read the language when they start: restart the game to see it");
                break;
            case SettingRow.effect:
                // Each effect in turn, then back to following Settings' default.
                var choices = ScreenEffects.ChoicesFor(system).Select(e => (ScreenEffect?)e).Append(null).ToArray();
                var now = Array.IndexOf(choices, _prefs.Effect);
                _prefs.Effect = choices[(now + step + choices.Length) % choices.Length];
                break;
            case SettingRow.widescreen:
                _prefs.Widescreen = !_prefs.Widescreen;
                // PCSX2 applies its patches as the game starts; Dolphin's hack takes effect at once.
                if (system == GameSystem.ps2) ShowToast("Restart the game to see it. Not every game has a widescreen patch", 3);
                break;
            case SettingRow.noInterlacing:
                _prefs.NoInterlacing = !_prefs.NoInterlacing;
                ShowToast("Restart the game to see it. Not every game has this patch", 3);
                break;
            case SettingRow.wiiController:
            {
                // Each controller, then back to the game's suggestion.
                var controllers = Enum.GetValues<WiiController>().Select(c => (WiiController?)c).Append(null).ToArray();
                var controllerAt = Array.IndexOf(controllers, _prefs.WiiController);
                _prefs.WiiController = controllers[(controllerAt + step + controllers.Length) % controllers.Length];
                _prefs.Save(_session.Game.Id);
                ShowToast(_prefs.WiiControllerFor(_session.Game).Summary(), 3.5);
                await _session.RefreshWiiControllerAsync();
                break;
            }
            case SettingRow.wiiMotionPlus:
                // On, off, then following Settings.
                _prefs.WiiMotionPlus = _prefs.WiiMotionPlus switch { null => !(_app.Settings.WiiMotionPlus), true => false, false => null };
                _prefs.Save(_session.Game.Id);
                await _session.RefreshWiiControllerAsync();
                break;
            case SettingRow.wiiSwing:
                _prefs.WiiStickSwing = _prefs.WiiStickSwing switch { null => !(_app.Settings.WiiStickSwing), true => false, false => null };
                _prefs.Save(_session.Game.Id);
                await _session.RefreshWiiControllerAsync();
                break;
            case SettingRow.dsSwap: _prefs.DsSwapScreens = !_prefs.DsSwapScreens; break;
            case SettingRow.screenLayout:
            {
                // Each layout, then back to following Settings.
                var layouts = DualScreens.Choices(system).Select(c => (string?)c.Value).Append(null).ToArray();
                var layoutAt = Array.IndexOf(layouts, _prefs.ScreenLayout);
                _prefs.ScreenLayout = layouts[(layoutAt + step + layouts.Length) % layouts.Length];
                break;
            }
            case SettingRow.lynxRotate:
            {
                var turns = LynxRotation.Values;
                var turn = turns[(Array.IndexOf(turns, LynxRotation.Of(_prefs)) + step + turns.Length) % turns.Length];
                LynxRotation.Set(_prefs, turn);
                _prefs.Save(_session.Game.Id);
                BuildPauseCard();
                // Said outright, so Automatic reaches the core too (it isn't one of the game's own options then).
                await _session.ApplyOptionsAsync(new Dictionary<string, string> { [LynxRotation.Key] = turn });
                return;
            }
            case SettingRow.profile:
            {
                // Each profile, then back to following Settings. The resolution follows it unless the game chose one.
                var profiles = GameSettingsView.Profiles.Select(p => (string?)p.value).Append(null).ToArray();
                var profileAt = Array.IndexOf(profiles, _prefs.PerformanceProfile);
                _prefs.PerformanceProfile = profiles[(profileAt + step + profiles.Length) % profiles.Length];
                break;
            }
            case SettingRow.soundDelay:
            {
                var delays = GameSettingsView.SoundDelays.Select(d => (int?)d.ms).Append(null).ToArray();
                var delayAt = Array.IndexOf(delays, _prefs.SoundLatencyMs);
                _prefs.SoundLatencyMs = delays[(delayAt + step + delays.Length) % delays.Length];
                break;
            }
            case SettingRow.runAhead:
            {
                // Off, 1 frame, 2 frames, then back to following Settings.
                var picks = new int?[] { 0, 1, 2, null };
                var aheadAt = Array.IndexOf(picks, _prefs.RunAhead);
                _prefs.RunAhead = picks[(aheadAt + step + picks.Length) % picks.Length];
                _session.RunAheadChoice = _prefs.RunAhead ?? _app.Settings.RunAheadFrames;
                break;
            }
            case SettingRow.fastSpeed:
            {
                // Each speed, then back to following Settings.
                var picks = EmulatorSession.FastForwardChoices.Select(s => (int?)s).Append(null).ToArray();
                var speedAt = Array.IndexOf(picks, _prefs.FastForwardSpeed);
                _prefs.FastForwardSpeed = picks[(speedAt + step + picks.Length) % picks.Length];
                _prefs.Save(_session.Game.Id);
                _session.RefreshFastSpeed();
                break;
            }
            case SettingRow.hdTextures: _prefs.HdTextures = !_prefs.HdTextures; break;
            case SettingRow.graphics:
                // OpenGL or Vulkan, kept in the game's own core options; the host falls back to OpenGL without Vulkan.
                if (_prefs.OwnCoreOptions.GetValueOrDefault("kestrel_renderer") == "vulkan") _prefs.OwnCoreOptions.Remove("kestrel_renderer");
                else _prefs.OwnCoreOptions["kestrel_renderer"] = "vulkan";
                ShowToast("The graphics change takes effect when the game restarts", 3);
                break;
            case SettingRow.motion:
                var sources = Enum.GetValues<GamePreferences.MotionSource>();
                _prefs.Motion = sources[(Array.IndexOf(sources, _prefs.Motion) + step + sources.Length) % sources.Length];
                _prefs.Save(_session.Game.Id);
                WiiMotion.Configure(_session.Game, _prefs);
                AddMotionRows();
                BuildPauseCard();
                // Dolphin asks again whether the remote has sensors; Azahar keeps what it asked for at load.
                if (_session.Game.System == GameSystem.wii) await _session.RefreshMotionAsync();
                return;
            case SettingRow.motionPlayer: _prefs.MotionPlayer = (Math.Clamp(_prefs.MotionPlayer, 1, 4) - 1 + step + 4) % 4 + 1; break;
            case SettingRow.aimMotion: _prefs.AimWithMotion = !_prefs.AimWithMotion; break;
            case SettingRow.invert: _prefs.MotionInvert = !_prefs.MotionInvert; break;
            case SettingRow.sensitivity:
                var levels = GamePreferences.Sensitivities;
                var level = Array.IndexOf(levels, _prefs.MotionSensitivity);
                _prefs.MotionSensitivity = levels[(Math.Max(0, level < 0 ? 2 : level) + step + levels.Length) % levels.Length];
                break;
            case SettingRow.coreOptions:
                await OpenCoreOptions();
                return;
            case SettingRow.controls:
                _controlsOpen = true;
                _controlIndex = 0;
                _controlsScroll = default;
                BuildPauseCard();
                return;
            case SettingRow.recenter:
                WiiMotion.Recenter();
                _app.Window.ShowToast("Recentered: where you point now is the middle of the screen");
                return;
            case SettingRow.resolution when GamePreferences.Resolutions(system) is { } r:
                var at = Array.IndexOf(r.values, _prefs.Resolution.Length > 0 ? _prefs.Resolution : r.standard);
                _prefs.Resolution = r.values[(Math.Max(0, at) + step + r.values.Length) % r.values.Length];
                break;
        }
        _prefs.Save(_session.Game.Id);
        if (_settingRows[_settingIndex] is SettingRow.motionPlayer or SettingRow.aimMotion or SettingRow.sensitivity or SettingRow.invert)
        {
            WiiMotion.Configure(_session.Game, _prefs);
            AddMotionRows();
            _settingIndex = Math.Min(_settingIndex, _settingRows.Count - 1);
        }
        ApplyPictureSettings();
        BuildPauseCard();
        await _session.ApplyOptionsAsync(_prefs.CoreOptions(_session.Game));
    }

    // MARK: Adjust picture (the iPhone's PictureAdjustOverlay): the game stays paused while the picture is moved and zoomed

    private const double AdjustStep = 0.02, AdjustZoomStep = 1.06;
    /// Where the picture was when Adjust picture opened; null while it's closed.
    private (double X, double Y, double Zoom)? _placedBefore;
    private TextBlock? _adjustZoom;

    private (double X, double Y, double Zoom) Placement => (_prefs.PictureX, _prefs.PictureY, _prefs.PictureZoom);

    private void BeginAdjust()
    {
        _placedBefore = Placement;
        BuildPauseCard();
    }

    private void FinishAdjust(bool save)
    {
        if (_placedBefore is not { } before) return;
        _placedBefore = null;
        if (save) _prefs.Save(_session.Game.Id);
        else Place(before.X, before.Y, before.Zoom);
        BuildPauseCard();
    }

    /// Moves the picture there, keeping some of it on screen, and settling on the middle, the usual size and the size
    /// that fills the window when close to them.
    private void Place(double x, double y, double zoom)
    {
        zoom = Math.Clamp(zoom, 0.5, 3);
        var fill = _screen.FillZoom;
        if (Math.Abs(zoom - 1) < 0.02) zoom = 1;
        else if (fill is > 1.01 and <= 3 && Math.Abs(zoom - fill) < 0.02 * fill) zoom = fill;
        var reach = 0.4 + zoom / 2;
        _prefs.PictureX = Math.Abs(x) < 0.005 ? 0 : Math.Clamp(x, -reach, reach);
        _prefs.PictureY = Math.Abs(y) < 0.005 ? 0 : Math.Clamp(y, -reach, reach);
        _prefs.PictureZoom = zoom;
        _screen.Placement = Placement;
        if (_adjustZoom != null) _adjustZoom.Text = $"{zoom * 100:0}%";
    }

    private void NudgeAdjust(double dx, double dy, double zoom = 1) => Place(_prefs.PictureX + dx, _prefs.PictureY + dy, _prefs.PictureZoom * zoom);

    private void HandleAdjust(PadCommand command)
    {
        switch (command)
        {
            case PadCommand.up: NudgeAdjust(0, -AdjustStep); break;
            case PadCommand.down: NudgeAdjust(0, AdjustStep); break;
            case PadCommand.left: NudgeAdjust(-AdjustStep, 0); break;
            case PadCommand.right: NudgeAdjust(AdjustStep, 0); break;
            case PadCommand.previousTab: NudgeAdjust(0, 0, 1 / AdjustZoomStep); break;
            case PadCommand.nextTab: NudgeAdjust(0, 0, AdjustZoomStep); break;
            case PadCommand.confirm or PadCommand.menu: FinishAdjust(save: true); break;
            case PadCommand.back: FinishAdjust(save: false); break;
            case PadCommand.favorite: Place(0, 0, 1); break;
        }
    }

    private void ShowAdjust()
    {
        // The whole window takes the mouse: drag to move, wheel to zoom.
        var surface = new Border { Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeAll) };
        Point? grabbed = null;
        (double X, double Y) from = default;
        surface.PointerPressed += (_, e) => { grabbed = e.GetPosition(surface); from = (_prefs.PictureX, _prefs.PictureY); e.Pointer.Capture(surface); };
        surface.PointerMoved += (_, e) =>
        {
            if (grabbed is not Point start || _screen.Bounds.Width < 1 || _screen.Bounds.Height < 1) return;
            var moved = e.GetPosition(surface) - start;
            Place(from.X + moved.X / _screen.Bounds.Width, from.Y + moved.Y / _screen.Bounds.Height, _prefs.PictureZoom);
        };
        surface.PointerReleased += (_, e) => { grabbed = null; e.Pointer.Capture(null); };
        surface.PointerWheelChanged += (_, e) => { if (e.Delta.Y != 0) NudgeAdjust(0, 0, e.Delta.Y > 0 ? AdjustZoomStep : 1 / AdjustZoomStep); };

        Border Choice(string title, bool main, Action action)
        {
            var button = new Border
            {
                Child = KTheme.Body(title, 14, FontWeight.SemiBold), Padding = new Thickness(18, 8), CornerRadius = new CornerRadius(16),
                Background = new SolidColorBrush(main ? KTheme.V.Opacity(0.55) : Color.FromArgb(40, 255, 255, 255)), Cursor = new Cursor(StandardCursorType.Hand),
            };
            button.PointerPressed += (_, e) => { e.Handled = true; action(); };
            return button;
        }
        _adjustZoom = KTheme.Mono($"{_prefs.PictureZoom * 100:0}%", 13, FontWeight.Bold);
        _adjustZoom.HorizontalAlignment = HorizontalAlignment.Center;
        var hint = KTheme.Body(_app.Pad.IsConnected ? "Stick or D-pad moves · L and R zoom · A saves · B cancels · Y resets"
            : "Arrow keys move · + and - zoom · Enter saves · Esc cancels · F resets", 12.5);
        var bar = new Border
        {
            Padding = new Thickness(20, 14), CornerRadius = new CornerRadius(22), Background = new SolidColorBrush(KTheme.Substrate.Opacity(0.88)),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 20, 16, 0),
            Child = UI.VStack(8, KTheme.Display("Drag to move the picture, scroll to zoom", 15, FontWeight.SemiBold).With(t => t.HorizontalAlignment = HorizontalAlignment.Center),
                hint.With(t => { t.Opacity = 0.75; t.HorizontalAlignment = HorizontalAlignment.Center; }), _adjustZoom,
                UI.HStack(10, Choice("Reset", false, () => Place(0, 0, 1)), Choice("Cancel", false, () => FinishAdjust(save: false)), Choice("Save", true, () => FinishAdjust(save: true)))
                    .With(s => s.HorizontalAlignment = HorizontalAlignment.Center)),
        };
        _pauseLayer.Children.Clear();
        _pauseLayer.Children.Add(surface);
        _pauseLayer.Children.Add(bar);
    }

    private static string RunAheadTitle(int frames) => frames switch { 1 => "1 frame", 2 => "2 frames", _ => "Off" };

    private void ApplyPictureSettings()
    {
        // CRT and LCD as shaders over the copied picture; GPU cores (and the other looks) keep the overlay.
        var effect = _prefs.EffectFor(_session.Game.System, _app.Settings);
        var shaded = _gpu == null && ShaderScreen.Handles(effect) && ShaderScreen.Available;
        _shader.Look = shaded ? effect : ScreenEffect.none;
        _effect.Effect = shaded ? ScreenEffect.none : effect;
        RenderOptions.SetBitmapInterpolationMode(_image, _prefs.SmoothPixels ? BitmapInterpolationMode.HighQuality : BitmapInterpolationMode.None);
        _screen.Pixels = _prefs.WholePixels && _gpu == null && _bitmap != null ? _bitmap.PixelSize : default;
        _screen.Placement = Placement;
        _screen.Fill = _prefs.EffectiveAspect == GamePreferences.AspectMode.fill && _session.Game.System != GameSystem.n3ds;
        if (_prefs.AspectRatio is double ratio) _screen.Aspect = ratio;
        else if (_session.Core.AspectRatio > 0) _screen.Aspect = _session.Core.AspectRatio;
    }

    private static string Ago(DateTime utc)
    {
        var age = DateTime.UtcNow - utc;
        if (age.TotalMinutes < 1) return "Just now";
        if (age.TotalHours < 1) return $"{(int)age.TotalMinutes} min ago";
        if (age.TotalDays < 1) return $"{(int)age.TotalHours} h ago";
        return utc.ToLocalTime().ToString("d MMM, HH:mm");
    }

    private void OpenPicker()
    {
        _picking = SaveStateStore.Timeline(_session.Game.Id).Take(PickLimit).ToList();
        if (_picking.Count == 0) { _picking = null; return; }
        _pickIndex = 0;
        ForgetPicker();
        BuildPauseCard();
    }

    private void ForgetPicker()
    {
        _marked.Clear();
        _pickPictures.Clear();
        _confirmDelete = false;
    }

    private void MarkPicked()
    {
        if (_picking == null || _pickIndex >= _picking.Count) return;
        var id = _picking[_pickIndex].Id;
        if (!_marked.Remove(id)) _marked.Add(id);
        _confirmDelete = false;
        BuildPauseCard();
    }

    /// The console's keypad, for a controller or the mouse: the chosen key is pressed as the game goes on.
    private Control KeypadPanel(int chosen)
    {
        var grid = new UniformGrid { Columns = 3, HorizontalAlignment = HorizontalAlignment.Center };
        var labels = Keypads.Labels(_session.Game.System);
        for (var i = 0; i < labels.Length; i++)
        {
            var index = i;
            grid.Children.Add(new Border
            {
                Width = 84, Height = 52, Margin = new Thickness(3), CornerRadius = new CornerRadius(10),
                Background = KTheme.Tint(i == chosen ? 0.12 : 0.045), BorderThickness = new Thickness(i == chosen ? 2 : 1),
                BorderBrush = i == chosen ? new SolidColorBrush(KTheme.V) : KTheme.Tint(0.075),
                Child = KTheme.Display(labels[i], labels[i].Length > 1 ? 14 : 19, FontWeight.Bold).With(t =>
                {
                    t.HorizontalAlignment = HorizontalAlignment.Center;
                    t.VerticalAlignment = VerticalAlignment.Center;
                }),
            }.Tap(() => PressKeypad(index)));
        }
        var help = KTheme.Body($"Pick a key to press it and go back to the game. While you play, the keyboard's number keys press it too: - is {labels[9]} and = is {labels[11]}.", 11.5, opacity: 0.5);
        help.TextWrapping = TextWrapping.Wrap;
        return UI.VStack(8, KTheme.Display("Keypad", 17, FontWeight.SemiBold), grid, BackRow(CloseKeypad), help);
    }

    private void CloseKeypad()
    {
        _keypadIndex = null;
        _selected = PauseItem.keypad;
        BuildPauseCard();
    }

    private void PressKeypad(int index)
    {
        _keypadIndex = null;
        Resume();
        Keypads.Set(index, true);
        // Held for a few frames, as a finger would.
        DispatcherTimer.RunOnce(() => Keypads.Set(index, false), TimeSpan.FromMilliseconds(180));
    }

    private void ClosePicker()
    {
        ForgetPicker();
        _picking = null;
        _selected = PauseItem.load;
        BuildPauseCard();
    }

    private async void LoadPicked()
    {
        if (_picking == null || _pickIndex >= _picking.Count) return;
        var slot = _picking[_pickIndex];
        var data = SaveStateStore.Read(slot);
        var before = data != null ? await _session.SaveStateAsync() : null;
        var loaded = data != null && await _session.LoadStateAsync(data);
        if (loaded) _beforeLoad = before;
        ShowToast(loaded ? "Loaded" : SaveStateStore.CoreMismatch(slot) ?? (data == null ? "This save is in a format a PC can't read yet" : "Couldn't load"));
        if (!loaded) return;
        ForgetPicker();
        _picking = null;
        Resume();
    }

    private void DeletePicked()
    {
        if (_picking == null || _pickIndex >= _picking.Count) return;
        // Deleting asks once more (the same button or key again); moving away forgets it.
        if (!_confirmDelete) { _confirmDelete = true; BuildPauseCard(); return; }
        _confirmDelete = false;
        var gone = _marked.Count > 0 ? _picking.Where(s => _marked.Contains(s.Id)).ToList() : new List<SaveSlot> { _picking[_pickIndex] };
        foreach (var slot in gone) SaveStateStore.Delete(slot);
        _marked.Clear();
        _latestSlot = SaveStateStore.Timeline(_session.Game.Id).FirstOrDefault();
        _picking.RemoveAll(gone.Contains);
        if (_picking.Count == 0) { ClosePicker(); return; }
        _pickIndex = Math.Min(_pickIndex, _picking.Count - 1);
        BuildPauseCard();
    }

    private void HandlePaused(PadCommand command)
    {
        if (!_paused) return;
        if (_placedBefore != null) { HandleAdjust(command); return; }
        if (_timeline != null) { _timeline.Handle(command); return; }
        if (_saveTimeline != null) { _saveTimeline.Handle(command); return; }
        if (_achievementList != null) { _achievementList.Handle(command); return; }
        if (_manualReader != null) { _manualReader.Handle(command); return; }
        if (_keypadIndex is int key)
        {
            switch (command)
            {
                case PadCommand.left: if (key % 3 > 0) key--; break;
                case PadCommand.right: if (key % 3 < 2) key++; break;
                case PadCommand.up: if (key >= 3) key -= 3; break;
                case PadCommand.down: if (key < 9) key += 3; break;
                case PadCommand.confirm: PressKeypad(key); return;
                case PadCommand.back or PadCommand.menu: CloseKeypad(); return;
                default: return;
            }
            _keypadIndex = key;
            BuildPauseCard();
            return;
        }
        if (_controlsOpen)
        {
            if (_capturingKey != null || _capturingPad != null) return;
            var count = ControlCount();
            switch (command)
            {
                case PadCommand.up: if (_controlIndex > 0) _controlIndex--; break;
                case PadCommand.down: if (_controlIndex < count - 1) _controlIndex++; break;
                case PadCommand.left: ChangeControl(_controlIndex, -1); return;
                case PadCommand.right or PadCommand.confirm: ChangeControl(_controlIndex, 1); return;
                case PadCommand.back or PadCommand.menu: CloseControls(); return;
                default: return;
            }
            BuildPauseCard();
            return;
        }
        if (_coreOptions != null)
        {
            var count = 1 + ShownCoreOptions().Count;
            switch (command)
            {
                case PadCommand.up: if (_coreIndex > 0) _coreIndex--; break;
                case PadCommand.down: if (_coreIndex < count - 1) _coreIndex++; break;
                case PadCommand.left: ChangeCoreOption(_coreIndex, -1); return;
                case PadCommand.right or PadCommand.confirm: ChangeCoreOption(_coreIndex, 1); return;
                case PadCommand.back or PadCommand.menu: CloseCoreOptions(); return;
                default: return;
            }
            BuildPauseCard();
            return;
        }
        if (_cheats != null)
        {
            if (_cheatName != null) { if (command is PadCommand.back or PadCommand.menu) { _formWalk?.Clear(); _cheatName = _cheatCode = null; BuildPauseCard(); } else (_formWalk ??= new PadWalk(() => _pauseLayer)).Handle(command); return; }
            var count = CheatActions + _cheats.Count;
            switch (command)
            {
                case PadCommand.up: if (_cheatIndex > 0) _cheatIndex--; break;
                case PadCommand.down: if (_cheatIndex < count - 1) _cheatIndex++; break;
                case PadCommand.confirm: CheatRow(_cheatIndex); return;
                case PadCommand.back or PadCommand.menu: _cheats = null; _selected = PauseItem.cheats; BuildPauseCard(); return;
                default: return;
            }
            BuildPauseCard();
            return;
        }
        if (_settingRows != null)
        {
            switch (command)
            {
                case PadCommand.up: if (_settingIndex > 0) _settingIndex--; break;
                case PadCommand.down: if (_settingIndex < _settingRows.Count - 1) _settingIndex++; break;
                case PadCommand.left: ChangeSetting(-1); return;
                case PadCommand.right or PadCommand.confirm: ChangeSetting(1); return;
                case PadCommand.back or PadCommand.menu: _settingRows = null; _selected = PauseItem.settings; BuildPauseCard(); return;
                default: return;
            }
            BuildPauseCard();
            return;
        }
        if (_picking != null)
        {
            var count = _picking.Count;
            if (command != PadCommand.favorite) _confirmDelete = false;
            switch (command)
            {
                case PadCommand.secondary: MarkPicked(); return;
                case PadCommand.favorite: DeletePicked(); return;
                case PadCommand.left: if (_pickIndex % PickColumns > 0) _pickIndex--; break;
                case PadCommand.right: if (_pickIndex % PickColumns < PickColumns - 1 && _pickIndex + 1 < count) _pickIndex++; break;
                case PadCommand.up: if (_pickIndex >= PickColumns) _pickIndex -= PickColumns; break;
                case PadCommand.down: if (_pickIndex + PickColumns < count) _pickIndex += PickColumns; break;
                case PadCommand.confirm: LoadPicked(); return;
                case PadCommand.back or PadCommand.menu: ClosePicker(); return;
                default: return;
            }
            BuildPauseCard();
            return;
        }
        // The card's places: Resume on top, then Restart | Exit game, then Save state | Load state.
        (int row, int column) Place(PauseItem a) => a switch
        {
            PauseItem.resume => _confirmRestart || _confirmExit ? (0, 1) : (0, 0),
            PauseItem.restart => _confirmRestart ? (0, 0) : (1, 0),
            PauseItem.exit => _confirmExit ? (0, 0) : (1, 1),
            PauseItem.save => (2, 0),
            PauseItem.load => (2, 1),
            PauseItem.undoLoad => (3, 0),
            PauseItem.saves => (3, 1),
            PauseItem.volume => (13, 0),
            PauseItem.glow => (14, 0),
            PauseItem.lynxRotation => (15, 0),
            PauseItem.speed => (4, 0),
            PauseItem.rewind => (4, 1),
            PauseItem.screenshot => (5, 0),
            PauseItem.record => (5, 1),
            PauseItem.keypad => (6, 0),
            PauseItem.disc => (7, 0),
            PauseItem.settings => (8, 0),
            PauseItem.achievements => (9, 0),
            PauseItem.online => (10, 0),
            PauseItem.playerOne => (11, 0),
            PauseItem.manual => (12, 0),
            _ => (8, 1),
        };
        var places = _actionViews.Keys.ToList();
        var (r, c) = Place(_selected);
        PauseItem? Find(int row, int column) => places.Where(a => Place(a).row == row)
            .OrderBy(a => Math.Abs(Place(a).column - column)).Cast<PauseItem?>().FirstOrDefault();
        switch (command)
        {
            // Rows that aren't shown (no second disc) are passed over.
            case PadCommand.up:
                for (var row = r - 1; row >= 0; row--) if (Find(row, c) is PauseItem up) { _selected = up; break; }
                break;
            case PadCommand.down:
                for (var row = r + 1; row <= 20; row++) if (Find(row, c) is PauseItem down) { _selected = down; break; }
                break;
            case PadCommand.left or PadCommand.right when _selected == PauseItem.volume:
                ChangeVolume(command == PadCommand.left ? -0.1 : 0.1);
                return;
            case PadCommand.left: if (Find(r, c - 1) is PauseItem left && Place(left).column < c) _selected = left; break;
            case PadCommand.right: if (Find(r, c + 1) is PauseItem right && Place(right).column > c) _selected = right; break;
            case PadCommand.confirm:
                // Exit asks first with a controller or the keyboard (one wrong press ends the game); a click on it doesn't.
                if (_selected == PauseItem.exit && !_confirmExit) { _confirmExit = true; _selected = PauseItem.resume; BuildPauseCard(); return; }
                Run(_selected);
                return;
            case PadCommand.back or PadCommand.menu:
                if (_confirmExit) { _confirmExit = false; _selected = PauseItem.exit; BuildPauseCard(); }
                else if (_confirmRestart) { _confirmRestart = false; BuildPauseCard(); }
                else Resume();
                return;
        }
        UpdateSelection();
    }

    private async void Run(PauseItem action)
    {
        switch (action)
        {
            case PauseItem.resume:
                if (_confirmExit) { _confirmExit = false; _selected = PauseItem.exit; BuildPauseCard(); }
                else if (_confirmRestart) { _confirmRestart = false; _selected = PauseItem.restart; BuildPauseCard(); }
                else Resume();
                break;
            case PauseItem.restart:
                if (!_confirmRestart) { _confirmRestart = true; _selected = PauseItem.resume; BuildPauseCard(); return; }
                await _session.RestartAsync();
                Resume();
                break;
            case PauseItem.exit:
                await LeaveAsync();
                break;
            case PauseItem.save:
                var state = await _session.SaveStateAsync();
                var picture = Thumbnail();
                var gameId = _session.Game.Id;
                var slot = state == null ? null : await Task.Run(() => SaveStateStore.Write(state, picture, gameId));
                if (slot != null) _latestSlot = slot;
                ShowToast(slot != null ? "Saved" : "Couldn't save");
                Resume();
                break;
            case PauseItem.achievements:
                _achievementList = new AchievementsView(_session.Game, () => { _achievementList = null; _selected = PauseItem.achievements; BuildPauseCard(); }, live: true);
                BuildPauseCard();
                break;
            case PauseItem.manual:
                if (Manuals.Find(_session.Game) is not string manual) return;
                if (!Manuals.ReadsInApp(manual)) { Manuals.Open(_session.Game); return; }
                _manualReader = new ManualReaderView(_session.Game, manual, () => { _manualReader = null; _selected = PauseItem.manual; BuildPauseCard(); });
                BuildPauseCard();
                break;
            case PauseItem.keypad:
                _keypadIndex = 4;
                BuildPauseCard();
                break;
            case PauseItem.cheats:
                if (_app.Locked) { ShowToast("Kid mode is on"); return; }
                if (_session.IsOnline) { ShowToast("Cheats are off while a game plays online"); return; }
                if (Achievements.BlocksAssists) { ShowToast("Cheats are off in RetroAchievements hardcore"); return; }
                _cheats = GameCheats.For(_session.Game.Id);
                _cheatScroll = default;
                _cheatIndex = 0;
                BuildPauseCard();
                break;
            case PauseItem.settings:
                if (_app.Locked) { ShowToast("Kid mode is on"); return; }
                OpenSettings();
                break;
            case PauseItem.online:
                if (_app.Locked) { ShowToast("Kid mode is on"); return; }
                await ToggleOnlineAsync();
                break;
            case PauseItem.playerOne:
                _app.Pad.PassPlayerOne();
                // The seats change on the controller thread; the card shows the new Player 1 once they have.
                DispatcherTimer.RunOnce(() => { if (_paused) BuildPauseCard(); }, TimeSpan.FromMilliseconds(150));
                break;
            case PauseItem.undoLoad:
                await UndoLoadAsync();
                break;
            case PauseItem.screenshot:
                SaveScreenshot();
                break;
            case PauseItem.record:
                // Starting goes back to the game; stopping stays here.
                var recording = _session.Recording;
                await ToggleRecording();
                if (!recording && _session.Recording) Resume();
                else if (_paused) BuildPauseCard();
                break;
            case PauseItem.disc:
                var disc = await _session.NextDiscAsync();
                ShowToast(disc > 0 ? $"Disc {disc} is in" : "Couldn't change the disc");
                _discs = await _session.DiscsAsync();
                BuildPauseCard();
                break;
            case PauseItem.speed:
                if (_session.IsOnline) { ShowToast("Fast-forward is off while a game plays online"); return; }
                // 1x, then up to the game's fast-forward speed (Game settings); the card stays open to pick.
                _session.Speed = _session.NextSpeed(_session.Speed);
                BuildPauseCard();
                break;
            case PauseItem.rewind:
                await OpenTimeline();
                break;
            case PauseItem.saves:
                await OpenSaves();
                break;
            case PauseItem.glow:
                ToggleGlow();
                BuildPauseCard();
                break;
            case PauseItem.lynxRotation:
            {
                var turns = LynxRotation.Values; var next = turns[(Math.Max(0, Array.IndexOf(turns, LynxRotation.Of(_prefs))) + 1) % turns.Length];
                LynxRotation.Set(_prefs, next);
                _prefs.Save(_session.Game.Id);
                await _session.ApplyOptionsAsync(new Dictionary<string, string> { [LynxRotation.Key] = next });
                ShowToast("Screen rotation: " + LynxRotation.Title(next));
                BuildPauseCard();
                break;
            }
            case PauseItem.load:
                if (_session.IsOnline) { ShowToast("Save states can't be loaded while a game plays online"); return; }
                if (Achievements.BlocksAssists) { ShowToast("Save states can't be loaded in RetroAchievements hardcore"); return; }
                if (_latestSlot == null) return;
                OpenPicker();
                break;
        }
    }

    /// The rewind timeline while it's open (it takes the whole window and the controller).
    private RewindTimelineView? _timeline;
    private bool _timelineOpening;

    private async Task OpenTimeline()
    {
        if (_session.IsOnline) { ShowToast("Rewind is off while a game plays online"); return; }
        if (!_session.CanRewind || _timelineOpening) return;
        if (_session.Netplay != null) { ShowToast("Rewind is off while you play online"); return; }
        _timelineOpening = true;
        try
        {
            if (_gpu != null) await _session.CaptureAsync();
            Bitmap? now = null;
            if (Thumbnail() is { } png) using (var stream = new MemoryStream(png)) now = new Bitmap(stream);
            _timeline = await RewindTimelineView.OpenAsync(_session, _screen.Aspect, now, async (ok, before, back) =>
            {
                _timeline = null;
                if (before != null) _beforeLoad = before;
                if (!ok) ShowToast("Couldn't go back to that moment");
                else if (back > 0) ShowToast($"Back {back:0.#} seconds. Undo load in the menu returns you.", 3);
                if (ok && back >= 0) Resume();
                else BuildPauseCard();
                await Task.CompletedTask;
            });
            if (_timeline == null) { ShowToast("Nothing to rewind to yet"); return; }
            BuildPauseCard();
        }
        catch (Exception error) { Log.Write("rewind timeline: " + error.Message); ShowToast("Couldn't open Rewind"); }
        finally { _timelineOpening = false; }
    }

    /// The saves timeline while it's open (iOS RewindTimelineView; it takes the whole window and the controller).
    private SaveTimelineView? _saveTimeline;

    private async Task OpenSaves()
    {
        if (_session.IsOnline) { ShowToast("Save states can't be loaded while a game plays online"); return; }
        if (Achievements.BlocksAssists) { ShowToast("Save states can't be loaded in RetroAchievements hardcore"); return; }
        try
        {
            if (_gpu != null) await _session.CaptureAsync();
            Bitmap? now = null;
            if (Thumbnail() is { } png) using (var stream = new MemoryStream(png)) now = new Bitmap(stream);
            _saveTimeline = new SaveTimelineView(_session.Game, _app.Settings, now, _screen.Aspect, PlaySaveAsync, TestSaveAsync, () =>
            {
                _saveTimeline = null;
                _selected = PauseItem.saves;
                BuildPauseCard();
            });
            BuildPauseCard();
        }
        catch (Exception error) { Log.Write("saves timeline: " + error.Message); ShowToast("Couldn't open Saves"); }
    }

    /// Plays on from a save (null: Now, back to the game as it was).
    private async Task PlaySaveAsync(SaveSlot? slot)
    {
        if (slot == null) { _saveTimeline = null; Resume(); return; }
        var data = SaveStateStore.Read(slot);
        var before = data != null ? await _session.SaveStateAsync() : null;
        if (data == null || !await _session.LoadStateAsync(data))
        {
            ShowToast(SaveStateStore.CoreMismatch(slot) ?? (data == null ? "This save is in a format a PC can't read yet" : "Couldn't load that moment"), 3);
            return;
        }
        _beforeLoad = before;
        _saveTimeline = null;
        Resume();
        ShowToast($"Rewound to {slot.Date.ToLocalTime():HH:mm:ss}");
    }

    /// Tests a save: where you are is saved first (an automatic save, so it stays on the timeline), then the save loads.
    private async Task TestSaveAsync(SaveSlot slot)
    {
        var data = SaveStateStore.Read(slot);
        if (data == null) { ShowToast(SaveStateStore.CoreMismatch(slot) ?? "This save is in a format a PC can't read yet", 3); return; }
        var state = await _session.SaveStateAsync();
        var picture = Thumbnail();
        var id = _session.Game.Id;
        var saved = state == null ? null : await Task.Run(() => SaveStateStore.Write(state, picture, id, "auto"));
        if (saved == null) { ShowToast("Couldn't save your current place"); return; }
        _latestSlot = SaveStateStore.Timeline(id).FirstOrDefault();
        if (!await _session.LoadStateAsync(data)) { ShowToast("Couldn't load that moment"); return; }
        _beforeLoad = state;
        _saveTimeline = null;
        Resume();
        ShowToast("Testing this moment. Your place is saved in Saves.", 3);
    }

    internal void ShowToast(string message, double seconds = 1.6)
    {
        if (TestScript != null) Log.Write("toast: " + message);
        _toastText.Text = message;
        _toast.Opacity = 1;
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        _toastTimer.Tick += (_, _) => { _toast.Opacity = 0; _toastTimer?.Stop(); };
        _toastTimer.Start();
    }

    /// A file dropped on the game: a save state loads at once (and is kept with the game's saves); an in-game save
    /// (.srm, .sav, a PlayStation card, a GameCube .gci…) replaces the game's own, which needs the game to start again,
    /// since the emulator reads it as the game starts and would write its own over it.
    private async Task DropAsync(string path)
    {
        if (_closing) return;
        var game = _session.Game;
        if (!File.Exists(path) || !SaveImport.Handles(path)) { ShowToast("Drop a save file (.sav, .srm, .gci…) or a save state on the game to load it"); return; }
        if (SaveImport.IsState(path))
        {
            if (!game.System.SupportsSaveStates()) { ShowToast("This console's games don't have save states"); return; }
            if (Achievements.BlocksAssists) { ShowToast("Save states can't be loaded in RetroAchievements hardcore"); return; }
            var state = await Task.Run(() => SaveImport.ReadState(path));
            if (state == null || !await _session.LoadStateAsync(state)) { ShowToast("Couldn't load that save state"); return; }
            var slot = await Task.Run(() => SaveStateStore.Write(state, null, game.Id));
            if (slot != null) _latestSlot = slot;
            ShowToast("Loaded the save state");
            return;
        }
        if (SaveImport.Problem(game, path) is string problem) { ShowToast(problem); return; }
        ShowToast("Loading the save: the game starts again");
        _app.RestartWithSave(_session, path);
        Close();
    }

    /// Hosts this game in a new room (the code is copied for the player to send), or leaves netplay.
    private async Task ToggleOnlineAsync()
    {
        // Hosting: the room's lobby, where Start and Close the room are.
        if (_session.Netplay is { IsHost: true } room) { _ = ShowLobbyAsync(room); return; }
        if (_session.Netplay is { } current)
        {
            _session.Netplay = null;
            current.Dispose();
            ShowToast(current.IsHost ? "Stopped playing online" : "Left the online game");
            BuildPauseCard();
            return;
        }
        // Playing on the community servers (the game page's Community servers · on): a room can't run alongside them.
        if (_session.IsOnline)
        {
            ShowToast("This game is set to use community servers. Close it and choose Play online with a friend on its page: it starts without them, just this time.", 7);
            return;
        }
        if (Achievements.IsHardcore) { ShowToast("Online play isn't available in RetroAchievements hardcore"); return; }
        if (_session.Game.System == GameSystem.arcade && !ArcadeSets.CanKeepPlace(_session.Game))
        {
            ShowToast("MAME can't keep this game's place, so it can't be played online.", 4);
            return;
        }
        ShowToast("Opening a room…");
        var game = _session.Game;
        try
        {
            var info = OnlineGame();
            var net = await Netplay.NetplaySession.HostAsync(info, _app.Settings.NetplayName);
            AttachNetplay(net);
            _session.Netplay = net;
            try { if (Clipboard is { } clipboard) await clipboard.SetTextAsync(net.Code); } catch (Exception) { }
            ShowToast($"Room {net.Code} (copied). Friends choose Join a friend's game and enter it.", 6);
            // Everyone joins first, then the host presses Start (the room lobby).
            if (TestScript == null) _ = ShowLobbyAsync(net);
        }
        catch (Exception error) { ShowToast("Couldn't open a room: " + error.Message, 4); }
        BuildPauseCard();
    }

    /// What this PC is playing, for a room: the game, the core and its build, and every option the core runs with, this
    /// PC's own choices included, so a joiner (a PC, an iPhone or an Android) runs the same.
    public Netplay.NetplayGame OnlineGame()
    {
        var game = _session.Game;
        var options = _session.Core.EffectiveOptions();
        // Arcade (MAME): the room's options, forced and announced as the host's, and the game by its ROMs' CRCs
        // (`mame:<set>:<sha256>`, as Android's ArcadeSets.onlineKey), with no file hash and no BIOS list.
        var arcade = game.System == GameSystem.arcade && _session.CoreName == "mame_libretro";
        if (arcade) foreach (var (key, value) in ArcadeSets.RoomOptions) options[key] = value;
        return new Netplay.NetplayGame(game.Title, game.System.ToString(), arcade ? null : game.Sha256, arcade ? ArcadeSets.OnlineKey(game) : game.ContentKey,
            game.SizeBytes, _session.CoreName, options)
        {
            Build = Netplay.NetplayBuilds.For(_session.CoreName, options),
            Bios = arcade ? new List<(string Name, string Sha256)>() : Netplay.NetplayBios.For(game.System.ToString(), options),
        };
    }

    /// A friend's device has none of this PC's build for the game: the first of this PC's own builds that everyone
    /// asking has, after the player agrees to start again on it. Nobody else may be playing: a game in progress isn't
    /// interrupted.
    private async System.Threading.Tasks.Task OfferCoreAsync(Netplay.NetplaySession net, string name, int slot, IReadOnlyList<HashSet<string>> everyone)
    {
        var console = _session.Game.System.Name();
        var pick = Netplay.NetplayBuilds.Can(_session.Game).FirstOrDefault(build => everyone.All(set => set.Contains(build)));
        if (pick == null)
        {
            Models.Log.Write($"netplay: no build in common with {name} (this PC can: {string.Join(", ", Netplay.NetplayBuilds.Can(_session.Game))})");
            net.RefuseCore(slot, $"Your device and {net.Name}'s have no emulator in common for {console}.");
            ShowToast($"{name} can't join: your devices have no emulator in common for {console}", 4);
            return;
        }
        if (net.Players > 1)
        {
            net.RefuseCore(slot, $"{net.Name} is playing with others on an emulator your device doesn't have. Ask them to open a new room.");
            ShowToast($"{name} can't join: they need another emulator, and others are playing", 4);
            return;
        }
        var core = Netplay.NetplayBuilds.CoreOf(pick);
        var named = CoreChoice.Options(_session.Game.System).FirstOrDefault(option => option.Core == core).Name ?? core;
        // GameCube and Arcade: the match starts every device from cold anyway, so the shared build is taken without asking
        // (only for this room; playing alone keeps the fast one).
        var change = Netplay.NetplaySession.IsLarge(_session.Game.System.ToString())
            || await PadList.ChooseAsync(this, $"{name} needs another emulator for this game", new[] { $"Change to {named}", "Not now" }, -1,
                "The game starts again from its last in-game save, and your friend joins.") == 0;
        if (!change) Models.Log.Write($"netplay: the player kept this emulator; {name} can't join");
        else Models.Log.Write($"netplay: starting again on {pick} for {name}");
        if (!change || _closing || _session.Netplay != net)
        {
            net.RefuseCore(slot, $"{net.Name} didn't change emulator.");
            return;
        }
        // The room stays open while the game starts again; it isn't closed with this window.
        _session.Netplay = null;
        _app.RestartForOnline(_session, net, core, pick == Netplay.NetplayBuilds.ForShared(core) ? Netplay.NetplayBuilds.SharedMode(core) : null);
        Close();
    }

    private PadList? _lobbyList;
    private Action? _lobbyDraw;
    private int _lobbySeen = 1;

    /// The room lobby, for the host (docs/online-cores.md section 7): who has joined, on which device, whether they are
    /// ready; Start (or, for a large console's match under way, Restart with everyone), removing a player before they
    /// play, the room's code, and closing the room. The game goes on behind it.
    private async System.Threading.Tasks.Task ShowLobbyAsync(Netplay.NetplaySession net)
    {
        if (_lobbyList != null || _closing || _session.Netplay != net) return;
        var list = _lobbyList = new PadList(this);
        var large = Netplay.NetplaySession.IsLarge(_session.Game.System.ToString());
        var confirming = false;
        void Draw()
        {
            if (confirming) return;
            if (_session.Netplay != net) { list.Close(); return; }
            var seats = net.Seats;
            _lobbySeen = seats.Count;
            var waiting = net.NotReady();
            var started = net.RoomBuild != null;
            var lines = new List<PadList.Line>();
            if (!started || large)
                lines.Add(new(started ? "Restart with everyone" : "Start",
                    waiting.Count > 0 ? "Waiting for " + string.Join(", ", waiting) : seats.Count < 2 ? "No one has joined yet" : "Everyone is ready",
                    Icons.Play, () => _ = StartRoomAsync(net)));
            foreach (var seat in seats)
            {
                var slot = seat.Seat - 1;
                var name = seat.Name;
                lines.Add(new($"P{seat.Seat} · {name}" + (seat.Seat == 1 ? " (you)" : ""), DeviceText(seat.Device) + StatusText(seat.Status),
                    seat.Status == "ready" ? Icons.Check : null, seat.Seat == 1 ? () => { } : () =>
                    {
                        confirming = true;
                        list.ShowLines($"Remove {name} from the room?", "They can join again with the code.", new List<PadList.Line>
                        {
                            new("Remove", null, Icons.Close, () => { confirming = false; net.Remove(slot); Draw(); }),
                            new("Keep them", null, null, () => { confirming = false; Draw(); }),
                        }, () => { confirming = false; Draw(); });
                    }));
            }
            lines.Add(new($"Copy the room code · {net.Code}", null, null, async () =>
            {
                try { if (Clipboard is { } clipboard) await clipboard.SetTextAsync(net.Code); ShowToast("Copied the room code"); } catch (Exception) { }
            }));
            lines.Add(new("Back to the game", null, null, () => list.Close()));
            lines.Add(new("Close the room", null, Icons.Close, () =>
            {
                list.Close();
                if (_session.Netplay != net) return;
                _session.Netplay = null;
                net.Dispose();
                ShowToast("Closed the room");
                if (_paused) BuildPauseCard();
            }));
            list.ShowLines($"Room {net.Code} · {_session.Game.DisplayTitle}",
                started ? $"Playing on {net.RoomBuild}" : "Friends choose Join a friend's game and enter the code. Start when everyone is ready.",
                lines, () => list.Close(), Math.Min(list.At, lines.Count - 1));
        }
        _lobbyDraw = Draw;
        Draw();
        await list.ShowDialog(this);
        _lobbyList = null;
        _lobbyDraw = null;
        if (_paused && !_closing) BuildPauseCard();
    }

    private static string DeviceText(string device) => device switch { "iphone" => "iPhone · ", "android" => "Android · ", "pc" => "PC · ", _ => "" };

    private static string StatusText(string status) => status switch
    {
        "ready" => "Ready",
        "missing" => "Missing this game",
        "file" => "Different game file",
        "bios" => "Needs the system file (BIOS)",
        "old" => "App too old",
        _ => "Checking…",
    };

    /// Start in the lobby: on this PC's build when everyone has it, else on the first of its builds that everyone has
    /// (the game starts again on it first, for this room only), else it says who has nothing in common with it.
    private async System.Threading.Tasks.Task StartRoomAsync(Netplay.NetplaySession net)
    {
        if (_session.Netplay != net) return;
        var waiting = net.NotReady();
        if (waiting.Count > 0) { ShowToast("Waiting for " + string.Join(", ", waiting), 3); return; }
        if (net.Seats.Count < 2) { ShowToast("No one has joined yet. Send them the code: " + net.Code, 3); return; }
        var mine = await System.Threading.Tasks.Task.Run(() => Netplay.NetplayBuilds.Can(_session.Game));
        var (pick, lacking) = net.PickBuild(mine);
        var console = _session.Game.System.Name();
        if (pick == null)
        {
            Models.Log.Write($"netplay: no build in common with {string.Join(", ", lacking)} (this PC can: {string.Join(", ", mine)})");
            ShowToast($"{string.Join(", ", lacking)} can't play with this PC: no emulator in common for {console}. Remove them to start.", 5);
            return;
        }
        _lobbyList?.Close();
        // The game runs for the match to begin (its state or its saves are taken before the next frame).
        if (pick == net.Game?.Build) { if (_paused) Resume(); net.StartFromLobby(); return; }
        // Another build that everyone has: the game starts again on it, for this room only, then the match begins.
        var core = Netplay.NetplayBuilds.CoreOf(pick);
        Models.Log.Write($"netplay: starting again on {pick} so everyone can play");
        ShowToast("Starting again on the emulator everyone has…", 3);
        net.StartAfterChange();
        _session.Netplay = null;
        _app.RestartForOnline(_session, net, core, pick == Netplay.NetplayBuilds.ForShared(core) ? Netplay.NetplayBuilds.SharedMode(core) : null);
        Close();
    }

    /// Netplay's news as toasts; when it ends, the game goes on alone.
    public void AttachNetplay(Netplay.NetplaySession net)
    {
        // The lobby redraws as players come, go and get ready; a new player opens it, so the host sees them.
        if (net.IsHost) net.LobbyChanged += () => Dispatcher.UIThread.Post(() =>
        {
            if (_closing || _session.Netplay != net) return;
            if (_lobbyDraw != null) { _lobbyDraw(); return; }
            var seats = net.Seats.Count;
            if (seats > _lobbySeen && (net.RoomBuild == null || Netplay.NetplaySession.IsLarge(_session.Game.System.ToString())) && TestScript == null)
                _ = ShowLobbyAsync(net);
            _lobbySeen = seats;
        });
        if (net.IsHost) net.CoreNeeded += (name, slot, everyone) => Dispatcher.UIThread.Post(() =>
        {
            if (_closing || _session.Netplay != net) return;
            _ = OfferCoreAsync(net, name, slot, everyone);
        });
        net.Notice += text => Dispatcher.UIThread.Post(() => { if (!_closing) ShowToast(text, 3); });
        net.Ended += why => Dispatcher.UIThread.Post(() =>
        {
            if (_session.Netplay == net) _session.Netplay = null;
            if (!_closing) { ShowToast(why.EndsWith('.') ? why : why + ". Playing on alone.", 4); if (_paused) BuildPauseCard(); }
        });
    }

    private bool _frozen, _endingFrozen;
    private PadList? _frozenList;

    private async System.Threading.Tasks.Task AskFrozenAsync()
    {
        if (_closing || _frozen) return;
        _frozen = true;
        var cursor = Cursor;
        Cursor = Cursor.Default;
        var end = await PadList.ChooseAsync(this, "The game isn't responding", new[] { "Wait", "End game" }, -1,
            "It may start again by itself. Ending it keeps the game's own save, then Kestrel Lab opens again.", list => _frozenList = list) == 1;
        _frozenList = null;
        if (end && _frozen) { await EndFrozenAsync(); return; }
        if (!_paused) Cursor = cursor;
    }

    private async System.Threading.Tasks.Task EndFrozenAsync()
    {
        if (_endingFrozen) return;
        _endingFrozen = true;
        ShowToast("Ending the game…");
        try { await System.Threading.Tasks.Task.Run(() => _session.EndFrozen()); }
        catch (Exception error) { Log.Write("frozen: " + error); }
        CrashReports.RestartApp();
    }

    private void Shutdown()
    {
        if (_closing) return;
        _closing = true;
        if (_session.Netplay is { } online) { _session.Netplay = null; online.Dispose(); }
        StopWatchingAchievements();
        _app.Pad.GameHasInput = false;
        _app.Pad.ActiveSystem = null;
        _app.Pad.OnGuide = null;
        _app.Pad.Pop("player");
        _app.Pad.ClearKeyboard();
        _app.Pad.ResetKeys();
        KeepAwake.Set(false);
        _session.Dispose();
    }

    /// Fits its child to the game's aspect ratio, centred, as large as the window allows.
    private sealed class AspectPanel : Panel
    {
        private double _aspect = 4.0 / 3.0;

        public double Aspect
        {
            get => _aspect;
            set
            {
                if (Math.Abs(_aspect - value) < 0.0001 || value <= 0) return;
                _aspect = value;
                InvalidateArrange();
            }
        }

        private bool _fill;

        /// The picture takes all of the space, out of shape if it must be ("Fill screen").
        public bool Fill
        {
            get => _fill;
            set { if (_fill != value) { _fill = value; InvalidateArrange(); } }
        }

        private PixelSize _pixels;

        /// The console's own picture size, to show it at a whole number of its lines; empty to fill the window.
        public PixelSize Pixels
        {
            get => _pixels;
            set { if (_pixels != value) { _pixels = value; InvalidateArrange(); } }
        }

        private (double X, double Y, double Zoom) _placement = (0, 0, 1);

        /// Where the player moved the picture, in fractions of this space, and how far they zoomed it.
        public (double X, double Y, double Zoom) Placement
        {
            get => _placement;
            set { if (_placement != value) { _placement = value; InvalidateArrange(); } }
        }

        /// The zoom at which the picture covers the whole space.
        public double FillZoom
        {
            get
            {
                if (_fill || Bounds.Width < 1 || Bounds.Height < 1) return 1;
                var width = Math.Min(Bounds.Width, Bounds.Height * _aspect);
                return Math.Max(Bounds.Width / width, Bounds.Height / (width / _aspect));
            }
        }

        private Rect Placed(Rect usual, Size space)
        {
            if (_placement == (0, 0, 1)) return usual;
            var size = usual.Size * _placement.Zoom;
            return new Rect(usual.Center.X + _placement.X * space.Width - size.Width / 2, usual.Center.Y + _placement.Y * space.Height - size.Height / 2, size.Width, size.Height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            if (_fill)
            {
                foreach (var child in Children) child.Arrange(Placed(new Rect(finalSize), finalSize));
                return finalSize;
            }
            var width = finalSize.Width;
            var height = width / _aspect;
            if (height > finalSize.Height)
            {
                height = finalSize.Height;
                width = height * _aspect;
            }
            var dpi = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            if (_pixels.Height > 0 && Math.Floor(height * dpi / _pixels.Height + 0.001) is >= 1 and var lines)
            {
                var available = finalSize.Width * dpi;
                height = lines * _pixels.Height;
                width = height * _aspect;
                // Whole columns too, when that is close to the right shape (a tenth off at most).
                var columns = Math.Round(width / _pixels.Width);
                if (columns * _pixels.Width > available) columns--;
                if (columns >= 1 && Math.Abs(columns * _pixels.Width / width - 1) <= 0.1) width = columns * _pixels.Width;
                (width, height) = (width / dpi, height / dpi);
                // On the screen's own pixels, so every line is the same height.
                var corner = new Point(Math.Floor((finalSize.Width - width) / 2 * dpi) / dpi, Math.Floor((finalSize.Height - height) / 2 * dpi) / dpi);
                foreach (var child in Children) child.Arrange(Placed(new Rect(corner, new Size(width, height)), finalSize));
                return finalSize;
            }
            var rect = new Rect((finalSize.Width - width) / 2, (finalSize.Height - height) / 2, width, height);
            foreach (var child in Children) child.Arrange(Placed(rect, finalSize));
            return finalSize;
        }
    }
}
