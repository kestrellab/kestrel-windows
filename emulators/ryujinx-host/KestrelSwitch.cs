using LibHac.Tools.FsSystem;
using Ryujinx.Audio.Backends.Dummy;
using Ryujinx.Audio.Backends.OpenAL;
using Ryujinx.Audio.Integration;
using Ryujinx.Common.Configuration;
using Ryujinx.Common.Configuration.Hid;
using Ryujinx.Common.Configuration.Multiplayer;
using Ryujinx.Common.GraphicsDriver;
using Ryujinx.Common.Logging;
using Ryujinx.Common.Logging.Targets;
using Ryujinx.Cpu;
using Ryujinx.Graphics.GAL;
using Ryujinx.Graphics.GAL.Multithreading;
using Ryujinx.Graphics.Gpu;
using Ryujinx.Graphics.Vulkan;
using Ryujinx.HLE;
using Ryujinx.HLE.HOS;
using Ryujinx.HLE.HOS.Applets;
using Ryujinx.HLE.HOS.Applets.Controller;
using Ryujinx.HLE.HOS.Applets.SoftwareKeyboard;
using Ryujinx.HLE.UI;
using Ryujinx.Horizon.Common;
using Ryujinx.Horizon.Kernel.Memory;
using Ryujinx.Horizon.Sdk.Account.Impl;
using Ryujinx.Horizon.Sdk.Account.Types;
using Ryujinx.Horizon.Sdk.Am;
using Ryujinx.Horizon.Sdk.Am.Types;
using Ryujinx.Horizon.Sdk.Fssrv.Impl;
using Ryujinx.Horizon.Sdk.Hid.Types;
using Ryujinx.Horizon.Sdk.Hid.Types.Npad;
using Ryujinx.Horizon.Sdk.Hid.Types.SharedMemory.TouchScreen;
using Ryujinx.Horizon.Sdk.Ncm.Types;
using Ryujinx.Horizon.Sdk.Settings.Types;
using Ryujinx.Horizon.Services.Account;
using Ryujinx.Horizon.Services.AppletManager;
using Ryujinx.Horizon.Services.Hid;
using Ryujinx.Horizon.Services.Ncm;
using Ryujinx.Horizon.Services.NvnFlinger;
using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.KHR;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using ConfigPlayerIndex = Ryujinx.Common.Configuration.Hid.PlayerIndex;
using HidPlayerIndex = Ryujinx.Horizon.Sdk.Hid.Types.Npad.PlayerIndex;
using ControllerType = Ryujinx.Common.Configuration.Hid.ControllerType;

namespace Kestrel.RyujinxHost
{
    /// <summary>
    /// A Switch game run by Ryujinx's own libraries inside Kestrel Lab's process: the picture goes to a window Kestrel Lab
    /// made (a child of its game window), the controllers are Kestrel Lab's (it hands over each player's buttons and sticks),
    /// and anything Ryujinx would show in a window of its own (errors, the software keyboard) goes back to Kestrel Lab as a
    /// callback. Kestrel Lab calls this class by reflection, so its public surface uses only .NET's own types.
    ///
    /// Lifetime: Setup once per process, then for each game: new, Start (loads the game; throws with a message for the
    /// player), Pause/Resume, Resize, Stop. One game at a time, as Ryujinx itself allows.
    /// </summary>
    public sealed partial class KestrelSwitch : IHostUIHandler, IDisposable
    {
        private static VirtualFileSystem _fileSystem;
        private static readonly object _setupLock = new();
        private static Action<string> _log = _ => { };
        private static ILogTarget _logTarget;

        // MARK: Process-wide setup

        /// <summary>Points Ryujinx at Kestrel Lab's folder for it (keys, firmware, saves, caches) and starts its services.</summary>
        public static void Setup(string dataFolder, Action<string> log)
        {
            lock (_setupLock)
            {
                if (log != null) _log = log;
                if (_fileSystem != null) return;
                AppDataManager.Initialize(dataFolder);
                // Ryujinx's own app keeps its log beside its exe and makes that folder at start; Kestrel Lab's goes in the
                // data folder (below), so the empty one beside KestrelLab.exe goes again.
                try
                {
                    string besideExe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");
                    if (Directory.Exists(besideExe) && Directory.GetFileSystemEntries(besideExe).Length == 0) Directory.Delete(besideExe);
                }
                catch (Exception) { }
                Logger.SetEnable(LogLevel.Debug, false);
                Logger.SetEnable(LogLevel.Stub, false);
                Logger.SetEnable(LogLevel.Trace, false);
                Logger.SetEnable(LogLevel.AccessLog, false);
                Logger.SetEnable(LogLevel.NetLog, false);
                try
                {
                    // In Kestrel Lab's folder for Ryujinx, not beside the exe (where Ryujinx's own app keeps it on Windows).
                    FileStream file = FileLogTarget.PrepareLogFile(Path.Combine(dataFolder, "Logs"));
                    if (file != null) Logger.AddTarget(new AsyncLogTargetWrapper(new FileLogTarget("file", file), 1000));
                }
                catch (Exception error) { _log("Ryujinx log file: " + error.Message); }
                _logTarget = new ForwardTarget();
                Logger.AddTarget(_logTarget);

                _fileSystem = VirtualFileSystem.CreateInstance(new ModLoader());
                LibHacHorizonManager.Initialize(_fileSystem);
                NcmService.InitContentManager(_fileSystem);
                AccountService.AccountManager = new AccountManager(LibHacHorizonManager.RyujinxClient);
                AmService.UserChannelPersistence = new UserChannelPersistence();

                GraphicsConfig.EnableShaderCache = true;
                GraphicsConfig.EnableTextureRecompression = false;
                GraphicsConfig.EnableMacroHLE = true;
                GraphicsConfig.MaxAnisotropy = -1;
                DriverUtilities.InitDriverConfig(false);
            }
        }

        /// <summary>The installed firmware's version ("19.0.1"), or null when there is none.</summary>
        public static string FirmwareVersion()
        {
            try
            {
                _fileSystem?.ReloadKeySet();
                return NcmService.ContentManager?.GetCurrentFirmwareVersion()?.VersionString;
            }
            catch (Exception error)
            {
                _log("firmware version: " + error.Message);
                return null;
            }
        }

        /// <summary>
        /// Installs firmware (a ZIP or folder of .nca files, or a game card's update) the way File › Install Firmware does,
        /// checking it with the keys first. Returns the version; throws InvalidDataException when it isn't firmware these keys can read.
        /// </summary>
        public static string InstallFirmware(string source)
        {
            _fileSystem.ReloadKeySet();
            SystemVersion version;
            try { version = NcmService.ContentManager.VerifyFirmwarePackage(source); }
            catch (Exception error) when (error.GetType().Name is "MissingKeyException" or "InvalidFirmwarePackageException")
            {
                throw new InvalidDataException(error.Message);
            }
            if (version == null) throw new InvalidDataException("No firmware was found in this file.");
            NcmService.ContentManager.InstallFirmware(source);
            return version.VersionString;
        }

        /// <summary>Ryujinx's warnings and errors also go to Kestrel Lab's log.</summary>
        private sealed class ForwardTarget : ILogTarget
        {
            public string Name => "kestrel";
            public void Log(object sender, LogEventArgs args)
            {
                if (args.Level is LogLevel.Error or LogLevel.Warning) _log($"Ryujinx {args.Level}: {args.Message}");
            }
            public void Dispose() { }
        }

        // MARK: One game

        private readonly IntPtr _hwnd;
        private readonly string _path;
        private readonly Func<int, (long buttons, int lx, int ly, int rx, int ry)> _readPad;
        private readonly Func<int> _players;
        private readonly Action<string, bool> _message;
        private readonly Func<string, string, string, string> _askText;
        private readonly Action<int, float, float> _rumble;
        private readonly Action _firstFrame;

        private IRenderer _renderer;
        private Thread _renderThread, _inputThread;
        private readonly CancellationTokenSource _gpuCancel = new();
        private readonly ManualResetEvent _gpuDone = new(false);
        private volatile bool _active;
        private volatile bool _renderingStarted;
        private int _width = 1280, _height = 720;
        private AspectRatio _aspect = AspectRatio.Fixed16x9;
        // The touch screen, from the mouse (Touch): where the pointer is in the picture's window, and whether it's down.
        private volatile bool _touchDown;
        private volatile int _touchX, _touchY;
        private bool _wasTouching;
        private int _configuredPlayers = -1;
        private object _configuredHid;
        // The game's Switch controller (auto, pro, handheld, pair); player 1 is the console in handheld mode while
        // _handheldPlayerOne is set. _docked is the console mode Kestrel Lab asked for.
        private string _controller = "auto";
        private bool _handheldPlayerOne;
        private bool _docked = true;
        private int _inputErrors;
        private bool _disposed;
        private Action<int, int, byte[]> _capture;

        /// <param name="hwnd">The window the picture goes to (Vulkan presents to it).</param>
        /// <param name="path">The game: .nsp, .xci, .nca, .nro/.nso, or an unpacked folder.</param>
        /// <param name="readPad">Player n's buttons (Ryujinx's ControllerKeys bits) and sticks (-32768..32767, up positive).</param>
        /// <param name="players">How many players have a controller (at least 1).</param>
        /// <param name="message">Something to tell the player (text, fatal: the game can't go on).</param>
        /// <param name="askText">The software keyboard: (header, sub text, initial text) to the text typed, or null for Cancel. Blocks.</param>
        /// <param name="rumble">Player, low and high motor amplitude 0..1.</param>
        /// <param name="firstFrame">The game drew its first picture.</param>
        public KestrelSwitch(IntPtr hwnd, string path, Func<int, (long, int, int, int, int)> readPad, Func<int> players,
            Action<string, bool> message, Func<string, string, string, string> askText, Action<int, float, float> rumble, Action firstFrame)
        {
            _hwnd = hwnd;
            _path = path;
            _readPad = player => readPad(player);
            _players = players;
            _message = message;
            _askText = askText;
            _rumble = rumble;
            _firstFrame = firstFrame;
        }

        /// <summary>Loads the game and starts it with Kestrel Lab's Game settings for it (Kestrel Lab names the keys:
        /// docked, resolution, aspect, vsync, anisotropy, textureRecompression, shaderCache, macroHle, pptc, memory,
        /// memoryManager, threading, region, ignoreMissingServices, language, ldnServer, ldnPassphrase, controller, playerName).
        /// Throws with a message
        /// for the player when it can't.</summary>
        public void Start(Dictionary<string, string> options)
        {
            if (Switch.Current != null) throw new InvalidOperationException("Another Switch game is still closing. Try again in a moment.");
            options ??= new Dictionary<string, string>();
            string Option(string key, string standard) => options.TryGetValue(key, out string value) && !string.IsNullOrEmpty(value) ? value : standard;
            bool On(string key, bool standard) => Option(key, standard ? "on" : "off") == "on";
            T Choice<T>(string key, T standard) where T : struct, Enum => Enum.TryParse(Option(key, standard.ToString()), true, out T parsed) ? parsed : standard;

            _fileSystem.ReloadKeySet();
            GraphicsConfig.ResScale = Math.Clamp(int.TryParse(Option("resolution", "1"), out int scale) ? scale : 1, 1, 4);
            GraphicsConfig.MaxAnisotropy = float.TryParse(Option("anisotropy", "-1"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float anisotropy) ? anisotropy : -1;
            GraphicsConfig.EnableTextureRecompression = On("textureRecompression", false);
            GraphicsConfig.EnableShaderCache = On("shaderCache", true);
            GraphicsConfig.EnableMacroHLE = On("macroHle", true);
            _docked = Option("docked", "docked") != "handheld";
            _controller = Option("controller", "auto") is "pro" or "handheld" or "pair" ? Option("controller", "auto") : "auto";
            // A Handheld controller is the console in your hands: Ryujinx drops it while docked.
            _handheldPlayerOne = _controller == "handheld";
            bool docked = _docked && !_handheldPlayerOne;
            // The name games call the player (Kestrel Lab's Settings), written into the profile; its user ID stays, so do saves.
            try
            {
                string playerName = Option("playerName", "Player");
                UserProfile user = AccountService.AccountManager.LastOpenedUser;
                if (user != null && user.Name != playerName) AccountService.AccountManager.SetUserName(user.UserId, playerName);
            }
            catch (Exception error) { _log("Switch player name: " + error.Message); }
            string language = Option("language", "AmericanEnglish");

            // Local wireless over internet (Kestrel Lab's Settings > Online): Ryujinx's LDN client with the server and
            // optional passphrase Kestrel Lab passes, only when the player turned it on for the game. Peer-to-peer
            // hosting stays off (it opens ports with UPnP), so every packet goes through the server.
            string ldnServer = Option("ldnServer", string.Empty).Trim();
            bool ldn = ldnServer.Length > 0;
            string ldnPassphrase = ldn ? Option("ldnPassphrase", string.Empty).Trim() : string.Empty;
            if (ldn) _log("Ryujinx: local wireless over internet is on.");

            _renderer = new VulkanRenderer(Vk.GetApi(), CreateSurface, () => new[] { KhrSurface.ExtensionName, KhrWin32Surface.ExtensionName }, string.Empty);

            DeviceConfig device = new(
                Choice("memory", MemoryConfiguration.MemoryConfiguration4GiB),
                Choice("memoryManager", MemoryManagerMode.HostMappedUnsafe),
                On("pptc", true),   // PPTC: the translated-code cache
                false, 0,
                false,  // no hypervisor (macOS only)
                IntegrityCheckLevel.ErrorOnInvalid,
                false,  // guest internet access: off
                ldn ? MultiplayerMode.LdnRyu : MultiplayerMode.Disabled, ldn ? ldnServer : string.Empty,
                "UTC", 0,
                ParseLanguage(language), Choice("region", RegionCode.USA),
                docked,
                0,
                new DirtyHacks(Array.Empty<ulong>()));
            HorizonConfig horizon = new(
                On("ignoreMissingServices", false), false, "0", ldnPassphrase, true,
                _aspect = Choice("aspect", AspectRatio.Fixed16x9), Choice("vsync", VSyncMode.Switch), 120,
                TickSource.RealityTickScalar, 1f);

            new Switch(device, horizon, _fileSystem, _renderer.TryMakeThreaded(Choice("threading", BackendThreading.Auto)), this, CreateAudio(),
                crash => { if (!_disposed) _message($"The game stopped: {crash}", true); });

            bool loaded;
            try { loaded = Load(_path); }
            catch (Exception error)
            {
                Switch.Current?.Dispose();
                throw new InvalidOperationException(Explain(error), error);
            }
            if (!loaded)
            {
                Switch.Current?.Dispose();
                throw new InvalidOperationException("Ryujinx couldn't open this game. Its log is in the data folder, under Emulators\\Ryujinx\\Logs.");
            }

            Switch.Current.RefreshInputConfig = () => ConfigurePlayers(force: true);

            _active = true;
            _renderThread = new Thread(RenderLoop) { Name = "Kestrel Switch render", IsBackground = true };
            _renderThread.Start();
            _inputThread = new Thread(InputLoop) { Name = "Kestrel Switch input", IsBackground = true };
            _inputThread.Start();
            Switch.Current.TogglePauseEmulation(false);
        }

        private static bool Load(string path)
        {
            if (Directory.Exists(path))
            {
                string[] romFs = Directory.GetFiles(path, "*.istorage");
                if (romFs.Length == 0) romFs = Directory.GetFiles(path, "*.romfs");
                return romFs.Length > 0 ? Switch.Current.LoadCart(path, romFs[0]) : Switch.Current.LoadCart(path);
            }
            return Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".xci" => Switch.Current.LoadXci(path),
                ".nca" => Switch.Current.LoadNca(path),
                ".nsp" or ".pfs0" => Switch.Current.LoadNsp(path),
                _ => Switch.Current.LoadProgram(path),
            };
        }

        private static string Explain(Exception error)
        {
            string name = error.GetType().Name;
            if (name.Contains("MissingKey") || name.Contains("KeySet"))
                return "Your prod.keys can't open this game: it may need keys from a newer Switch system update. Add up-to-date keys from your own Switch in Settings › System files.";
            if (name.Contains("TitleKey") || error.Message.Contains("title key", StringComparison.OrdinalIgnoreCase))
                return "This game needs its title key. Add title.keys from your own Switch in Settings › System files.";
            return "Ryujinx couldn't open this game: " + error.Message;
        }

        private static Language ParseLanguage(string language) =>
            Enum.TryParse(language, true, out Language parsed) ? parsed : Language.AmericanEnglish;

        private static IHardwareDeviceDriver CreateAudio()
        {
            try
            {
                if (OpenALHardwareDeviceDriver.IsSupported) return new OpenALHardwareDeviceDriver();
            }
            catch (Exception error) { _log("OpenAL: " + error.Message); }
            _log("Switch: no OpenAL output; the game plays without sound");
            return new DummyHardwareDeviceDriver();
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandleW(string name);

        private unsafe SurfaceKHR CreateSurface(Instance instance, Vk api)
        {
            if (!api.TryGetInstanceExtension(instance, out KhrWin32Surface win32))
                throw new InvalidOperationException("The graphics driver has no Vulkan Win32 surface.");
            Win32SurfaceCreateInfoKHR info = new()
            {
                SType = StructureType.Win32SurfaceCreateInfoKhr,
                Hinstance = GetModuleHandleW(null),
                Hwnd = _hwnd,
            };
            SurfaceKHR surface;
            Result result = win32.CreateWin32Surface(instance, &info, null, &surface);
            if (result != Result.Success) throw new InvalidOperationException("Vulkan couldn't use the game window: " + result);
            return surface;
        }

        // MARK: Threads

        private void RenderLoop()
        {
            try
            {
                IRenderer baseRenderer = Switch.Current.Gpu.Renderer is ThreadedRenderer threaded ? threaded.BaseRenderer : Switch.Current.Gpu.Renderer;
                baseRenderer.ScreenCaptured += OnScreenCaptured;
                Switch.Current.Gpu.Renderer.Initialize(GraphicsDebugLevel.None);
                baseRenderer.Window.SetSize(_width, _height);

                Switch.Current.Gpu.Renderer.RunLoop(() =>
                {
                    try
                    {
                        Switch.Current.Gpu.SetGpuThread();
                        Switch.Current.Gpu.InitializeShaderCache(_gpuCancel.Token);
                        baseRenderer.Window.ChangeVSyncMode(NvnFlingerService.SurfaceFlinger?.VSyncMode ?? VSyncMode.Switch);
                        while (_active)
                        {
                            if (Switch.Current.WaitFifo())
                            {
                                Switch.Current.Statistics.RecordFifoStart();
                                Switch.Current.ProcessFrame();
                                Switch.Current.Statistics.RecordFifoEnd();
                            }
                            while (Switch.Current.ConsumeFrameAvailable())
                            {
                                if (!_renderingStarted)
                                {
                                    _renderingStarted = true;
                                    _firstFrame?.Invoke();
                                }
                                Switch.Current.PresentFrame(() => { });
                            }
                        }
                    }
                    finally
                    {
                        if (Switch.Current?.Gpu.Renderer is ThreadedRenderer threadedRenderer) threadedRenderer.FlushThreadedCommands();
                        _gpuDone.Set();
                    }
                });
            }
            catch (Exception error)
            {
                _log("Switch render: " + error);
                _gpuDone.Set();
                if (_active) _message("The game's graphics stopped: " + error.Message, true);
            }
        }

        private readonly List<GamepadInput> _states = new();
        private readonly List<SixAxisInput> _motion = new();

        private void InputLoop()
        {
            while (_active)
            {
                try
                {
                    // HID starts on a service thread of its own: wait for it, and set the players up again if it restarts.
                    if (HidService.HidImpl == null || HidService.HidProcess == null) { Thread.Sleep(5); continue; }
                    // Signalling HID's events from this (host) thread needs HID's process as the current one.
                    if (Ryujinx.Horizon.Horizon.CurrentProcessBackup != HidService.HidProcess)
                        Ryujinx.Horizon.Horizon.CurrentProcessBackup = HidService.HidProcess;
                    ConfigurePlayers(force: false);
                    int count = Math.Max(0, _configuredPlayers);
                    _states.Clear();
                    _motion.Clear();
                    for (int player = 0; player < count; player++)
                    {
                        (long buttons, int lx, int ly, int rx, int ry) = _readPad(player);
                        HidPlayerIndex index = player == 0 && _handheldPlayerOne ? HidPlayerIndex.Handheld : (HidPlayerIndex)player;
                        GamepadInput state = new()
                        {
                            PlayerId = index,
                            Buttons = (ControllerKeys)buttons,
                            LStick = new AnalogStickState { X = lx, Y = ly },
                            RStick = new AnalogStickState { X = rx, Y = ry },
                        };
                        state.Buttons |= HidService.HidImpl.UpdateStickButtons(state.LStick, state.RStick);
                        _states.Add(state);
                        _motion.Add(new SixAxisInput { PlayerId = index, Orientation = new float[9] });
                        ForwardRumble(player, index);
                    }
                    HidService.HidImpl.Npads.Update(_states);
                    HidService.HidImpl.Npads.UpdateSixAxis(_motion);
                    HidService.HidImpl.Mouse.Update(0, 0);
                    UpdateTouch();
                    HidService.HidImpl.DebugPad.Update();
                    Switch.Current?.TamperMachine?.UpdateInput(_states);
                }
                catch (Exception error) when (_active)
                {
                    if (_inputErrors++ < 3) _log("Switch input: " + error);
                    Thread.Sleep(100);
                }
                Thread.Sleep(1);
            }
        }

        /// <summary>One controller per player with a controller (player 1 always), of the game's Switch controller type:
        /// a Pro Controller or a Joy-Con pair, or player 1 as the console in handheld mode. Automatic is a Pro Controller,
        /// or handheld once the game says it takes neither a Pro Controller nor a Joy-Con pair.</summary>
        private void ConfigurePlayers(bool force)
        {
            int count = Math.Clamp(_players?.Invoke() ?? 1, 1, 8);
            var hid = HidService.HidImpl;
            if (hid == null) return;
            bool handheld = _controller == "handheld" || (_controller == "auto" && RefusesControllers(hid.Npads.SupportedStyleTag));
            if (!force && count == _configuredPlayers && ReferenceEquals(hid, _configuredHid) && handheld == _handheldPlayerOne) return;
            if (handheld != _handheldPlayerOne)
            {
                _handheldPlayerOne = handheld;
                _log(handheld ? "Switch: the game takes no Pro Controller, so player 1 is handheld." : "Switch: player 1 is a controller again.");
                Switch.Current?.ChangeDockedModeState(_docked && !handheld);
            }
            ControllerType type = _controller == "pair" ? ControllerType.JoyconPair : ControllerType.ProController;
            List<InputConfig> configs = new();
            for (int player = 0; player < count; player++)
            {
                bool inHand = player == 0 && handheld;
                configs.Add(new InputConfig
                {
                    PlayerIndex = inHand ? ConfigPlayerIndex.Handheld : (ConfigPlayerIndex)player,
                    ControllerType = inHand ? ControllerType.Handheld : type,
                    Id = "kestrel-" + player,
                    Name = "Kestrel Lab",
                });
            }
            hid.RefreshInputConfig(configs);
            _configuredPlayers = count;
            _configuredHid = hid;
        }

        /// <summary>A game that takes handheld play but neither a Pro Controller nor a Joy-Con pair.</summary>
        private static bool RefusesControllers(NpadStyleTag supported) =>
            supported != NpadStyleTag.None && (supported & (NpadStyleTag.FullKey | NpadStyleTag.JoyDual)) == 0 && (supported & NpadStyleTag.Handheld) != 0;

        private void ForwardRumble(int player, HidPlayerIndex index)
        {
            var queue = HidService.HidImpl?.Npads.GetRumbleQueue(index);
            if (queue == null) return;
            (Ryujinx.Horizon.Sdk.Hid.Types.Vibration.VibrationValue left, Ryujinx.Horizon.Sdk.Hid.Types.Vibration.VibrationValue right) last = default;
            bool any = false;
            while (queue.TryDequeue(out var value)) { last = value; any = true; }
            if (!any || _rumble == null) return;
            float low = Math.Max(last.left.AmplitudeLow, last.right.AmplitudeLow);
            float high = Math.Max(last.left.AmplitudeHigh, last.right.AmplitudeHigh);
            _rumble(player, Math.Clamp(low, 0, 1), Math.Clamp(high, 0, 1));
        }

        // MARK: Control

        public bool Paused => Switch.Current?.IsPaused ?? false;

        public void Pause() => Switch.Current?.TogglePauseEmulation(true);

        public void Resume() => Switch.Current?.TogglePauseEmulation(false);

        public void SetVolume(float volume) => Switch.Current?.SetVolume(volume);

        /// <summary>Docked (TV) or handheld, while the game runs, as undocking a Switch does.</summary>
        /// A Handheld controller keeps the console in handheld mode (Ryujinx drops it while docked).
        public void SetDocked(bool docked)
        {
            _docked = docked;
            Switch.Current?.ChangeDockedModeState(docked && !_handheldPlayerOne);
        }

        /// <summary>
        /// The mouse as the Switch's touch screen (after Texel 1.0.6's touch-screen mode): `x`, `y` are the pointer's
        /// position in the child window's client area, in pixels, and `down` whether the button is held. A press outside
        /// the picture (in the bars around it) doesn't touch.
        /// </summary>
        public void Touch(bool down, int x, int y)
        {
            _touchX = x;
            _touchY = y;
            _touchDown = down;
        }

        /// One touch point, or none, for HID: Start when the press begins, End when it lifts, as Ryujinx's own
        /// TouchScreenManager sends them. Coordinates are the Switch screen's (1280 x 720), letterboxed as the picture is.
        private void UpdateTouch()
        {
            bool down = _touchDown;
            if (!down && !_wasTouching)
            {
                HidService.HidImpl.Touchscreen.Update();
                return;
            }
            int width = _width, height = _height;
            float left = 0, top = 0, shownWidth = width, shownHeight = height;
            if (_aspect != AspectRatio.Stretched)
            {
                float aspect = _aspect.ToFloat();
                if (width > height * aspect) { shownWidth = height * aspect; left = (width - shownWidth) / 2; }
                else { shownHeight = width / aspect; top = (height - shownHeight) / 2; }
            }
            float u = (_touchX - left) / shownWidth, v = (_touchY - top) / shownHeight;
            bool inside = u >= 0 && u < 1 && v >= 0 && v < 1;
            if (!_wasTouching && !inside)
            {
                HidService.HidImpl.Touchscreen.Update();
                return;
            }
            TouchAttribute attribute = !_wasTouching ? TouchAttribute.Start : !down ? TouchAttribute.End : TouchAttribute.None;
            HidService.HidImpl.Touchscreen.Update(new TouchPoint
            {
                Attribute = attribute,
                X = (uint)Math.Clamp(u * 1280, 0, 1279),
                Y = (uint)Math.Clamp(v * 720, 0, 719),
                DiameterX = 10,
                DiameterY = 10,
                Angle = 90,
            });
            _wasTouching = down;
        }

        /// <summary>The picture's size in pixels (the child window's client size).</summary>
        public void Resize(int width, int height)
        {
            if (width <= 0 || height <= 0) return;
            _width = width;
            _height = height;
            IRenderer renderer = Switch.Current?.Gpu.Renderer is ThreadedRenderer threaded ? threaded.BaseRenderer : Switch.Current?.Gpu.Renderer;
            renderer?.Window?.SetSize(width, height);
        }

        /// <summary>The next picture as RGBA (width, height, pixels top row first), for the pause card's backdrop and screenshots.</summary>
        public void Capture(Action<int, int, byte[]> done)
        {
            IRenderer renderer = Switch.Current?.Gpu.Renderer is ThreadedRenderer threaded ? threaded.BaseRenderer : Switch.Current?.Gpu.Renderer;
            if (renderer == null || !_renderingStarted) { done(0, 0, null); return; }
            _capture = done;
            renderer.Screenshot();
        }

        private void OnScreenCaptured(object sender, ScreenCaptureImageInfo info)
        {
            Action<int, int, byte[]> done = Interlocked.Exchange(ref _capture, null);
            if (done == null) return;
            if (info.Data == null || info.Width <= 0 || info.Height <= 0) { done(0, 0, null); return; }
            byte[] pixels = new byte[info.Width * info.Height * 4];
            int row = info.Width * 4;
            for (int y = 0; y < info.Height; y++)
            {
                int from = (info.FlipY ? info.Height - 1 - y : y) * row;
                for (int x = 0; x < info.Width; x++)
                {
                    int source = from + (info.FlipX ? info.Width - 1 - x : x) * 4, target = y * row + x * 4;
                    if (info.IsBgra)
                    {
                        pixels[target] = info.Data[source + 2];
                        pixels[target + 1] = info.Data[source + 1];
                        pixels[target + 2] = info.Data[source];
                    }
                    else
                    {
                        pixels[target] = info.Data[source];
                        pixels[target + 1] = info.Data[source + 1];
                        pixels[target + 2] = info.Data[source + 2];
                    }
                    pixels[target + 3] = 255;
                }
            }
            done(info.Width, info.Height, pixels);
        }

        /// <summary>The running game's title and ID, for the log.</summary>
        public string Title => Switch.Current?.Processes?.ActiveApplication?.Name;

        /// <summary>Ends the game and frees Ryujinx's device. Call before the window goes.</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            bool wasActive = _active;
            _active = false;
            _gpuCancel.Cancel();
            try
            {
                GpuContext gpu = Switch.Current?.Gpu;
                if (Switch.Current?.IsPaused == true) Switch.Current.TogglePauseEmulation(false);
                Switch.Current?.Dispose();
                if (wasActive) WaitHandle.WaitAny(new[] { _gpuDone, _gpuCancel.Token.WaitHandle }, TimeSpan.FromSeconds(10));
                if (_renderingStarted) gpu?.WaitUntilGpuReady();
                gpu?.Dispose();
            }
            catch (Exception error) { _log("Switch stop: " + error); }
            _renderThread?.Join(TimeSpan.FromSeconds(5));
            _inputThread?.Join(TimeSpan.FromSeconds(2));
        }

        // MARK: IHostUIHandler (Ryujinx's own windows, answered by Kestrel Lab)

        public IHostUITheme HostUITheme { get; } = new Theme();

        public bool DisplayInputDialog(SoftwareKeyboardUIArgs args, out string userText)
        {
            string typed = null;
            try { typed = _askText?.Invoke(args.HeaderText ?? args.GuideText ?? "", args.SubtitleText ?? "", args.InitialText ?? ""); }
            catch (Exception error) { _log("software keyboard: " + error.Message); }
            userText = typed ?? args.InitialText ?? "";
            return typed != null;
        }

        public bool DisplayMessageDialog(string title, string message)
        {
            _message(string.IsNullOrWhiteSpace(title) ? message : $"{title}: {message}", false);
            return true;
        }

        /// <summary>The game asks for controllers: Kestrel Lab's players are already set up.</summary>
        public bool DisplayMessageDialog(ControllerAppletUIArgs args) => true;

        public bool DisplayCabinetDialog(out string userText)
        {
            userText = "Kestrel";
            return true;
        }

        public void DisplayCabinetMessageDialog() => _message("Amiibo aren't supported yet.", false);

        public bool DisplayErrorAppletDialog(string title, string message, string[] buttonsText, (uint Module, uint Description)? errorCode = null)
        {
            string code = errorCode is { } c ? $" (error {2000 + c.Module:0000}-{c.Description:0000})" : "";
            _message($"{(string.IsNullOrWhiteSpace(title) ? "The game reported an error" : title)}{code}: {message}", false);
            return false;
        }

        public IDynamicTextInputHandler CreateDynamicTextInputHandler() => new NoTextInput();

        public UserProfile ShowPlayerSelectDialog() => AccountService.AccountManager.LastOpenedUser;

        public void ExecuteProgram(ProgramSpecifyKind kind, ulong value)
        {
            AmService.UserChannelPersistence.ExecuteProgram(kind, value);
            _message("This game started another of its programs, which Kestrel Lab can't follow yet. Start the game again.", true);
        }

        public void TakeScreenshot() { }

        private sealed class Theme : IHostUITheme
        {
            public string FontFamily => "Segoe UI";
            public ThemeColor DefaultBackgroundColor => new(1, 0.06f, 0.06f, 0.08f);
            public ThemeColor DefaultForegroundColor => new(1, 1, 1, 1);
            public ThemeColor DefaultBorderColor => new(1, 0.6f, 0.55f, 1);
            public ThemeColor SelectionBackgroundColor => new(1, 0.6f, 0.55f, 1);
            public ThemeColor SelectionForegroundColor => new(1, 0, 0, 0);
        }

        private sealed class NoTextInput : IDynamicTextInputHandler
        {
            public event DynamicTextChangedHandler TextChangedEvent { add { } remove { } }
            public event KeyPressedHandler KeyPressedEvent { add { } remove { } }
            public event KeyReleasedHandler KeyReleasedEvent { add { } remove { } }
            public bool TextProcessingEnabled { get; set; }
            public void SetText(string text, int cursorBegin) { }
            public void SetText(string text, int cursorBegin, int cursorEnd) { }
            public void Dispose() { }
        }
    }
}
