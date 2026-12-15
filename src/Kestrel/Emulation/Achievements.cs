using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// <summary>
/// RetroAchievements for the libretro cores: the C# side of the iPhone's RetroAchievements.swift. rcheevos does the
/// checks inside <c>cores\kestrel_ra.dll</c> (rcheevos v12.5.0 and Kestrel Lab's C layer over its rc_client, built in
/// CI); this class does the networking (only to retroachievements.org, only the requests rc_client makes), keeps the
/// sign-in token (protected with Windows DPAPI for the current user, never the password), records each game's list,
/// and raises events for the app's pop-ups.
/// </summary>
/// <remarks>
/// <para>Nothing runs, and the DLL isn't even loaded, until someone signs in; a PC with no saved sign-in pays nothing.</para>
/// <para>Softcore by default, as on the iPhone. <see cref="SetHardcore"/> turns hardcore on; the app must then honour
/// <see cref="BlocksAssists"/> (no save-state loading, rewind, cheats or slow motion).</para>
/// <para>Events (<see cref="Unlocked"/>, <see cref="EventRaised"/>, <see cref="GameReady"/>, <see cref="AccountChanged"/>,
/// <see cref="IndicatorsChanged"/>) are raised on Avalonia's UI thread.</para>
/// </remarks>
public static unsafe partial class Achievements
{
    // MARK: What the app reads

    /// <summary>The signed-in RetroAchievements account.</summary>
    /// <param name="User">The user name, as typed when signing in.</param>
    /// <param name="DisplayName">The name RetroAchievements shows (the user name when it has none of its own).</param>
    /// <param name="SoftcorePoints">The account's softcore score.</param>
    /// <param name="HardcorePoints">The account's hardcore score.</param>
    public sealed record Account(string User, string DisplayName, uint SoftcorePoints, uint HardcorePoints);

    /// <summary>One achievement of a game.</summary>
    /// <param name="Progress">"3/10" or "30%" for an achievement that counts toward a target; null otherwise.</param>
    /// <param name="ProgressPercent">The same as a percentage (0-100); null when there's no target.</param>
    public sealed record Achievement(uint Id, string Title, string Description, uint Points, bool Unlocked, DateTimeOffset? UnlockedAt,
        string? BadgeUrl, string? LockedBadgeUrl, string? Progress, double? ProgressPercent);

    /// <summary>One leaderboard of a game.</summary>
    public sealed record Leaderboard(uint Id, string Title, string Description, bool LowerIsBetter);

    /// <summary>One line of a leaderboard. <paramref name="IsYou"/> marks the signed-in player.</summary>
    public sealed record LeaderboardEntry(uint Rank, string User, string Score, DateTimeOffset? Submitted, bool IsYou);

    /// <summary>A page of a leaderboard: its entries, how many there are on the server, and why it failed (null when it didn't).</summary>
    public sealed record LeaderboardPage(IReadOnlyList<LeaderboardEntry> Entries, int Total, string? Problem);

    /// <summary>
    /// What the game page shows: the game's achievements and leaderboards as they were the last time it was played while
    /// signed in (saved per game in the data folder's RetroAchievements folder, as on the iPhone).
    /// </summary>
    public sealed record GameRecord(uint RaGameId, string RaTitle, List<Achievement> Achievements, List<Leaderboard> Leaderboards,
        DateTimeOffset Updated);

    /// <summary>An unlock, for the pop-up.</summary>
    public sealed record Unlock(uint AchievementId, string Title, string Description, string? BadgeUrl, uint Points, bool Hardcore);

    /// <summary>The counter shown while the player gets closer to an achievement ("3/10"); rcheevos hides it after 2 seconds.</summary>
    public sealed record ProgressIndicator(uint AchievementId, string Title, string Text, string? BadgeUrl);

    /// <summary>An achievement that unlocks if the player keeps it up (a no-damage run): its badge shows meanwhile.</summary>
    public sealed record Challenge(uint AchievementId, string? BadgeUrl);

    /// <summary>A running leaderboard attempt's value ("01:23.45"), shown on screen while it lasts.</summary>
    public sealed record Tracker(uint Id, string Value);

    /// <summary>rc_client's events (RC_CLIENT_EVENT_*), by their numbers.</summary>
    public enum EventKind : uint
    {
        AchievementUnlocked = 1, LeaderboardStarted = 2, LeaderboardFailed = 3, LeaderboardSubmitted = 4,
        ChallengeShown = 5, ChallengeHidden = 6, ProgressShown = 7, ProgressHidden = 8, ProgressUpdated = 9,
        TrackerShown = 10, TrackerHidden = 11, TrackerUpdated = 12, Scoreboard = 13, Reset = 14, GameCompleted = 15,
        ServerError = 16, Disconnected = 17, Reconnected = 18, SubsetCompleted = 19,
    }

    /// <summary>
    /// One rc_client event, as the C layer passes it on (kestrel_ra.h says what each field holds for each kind):
    /// <list type="bullet">
    /// <item>AchievementUnlocked: achievement id, title, description, badge URL, points.</item>
    /// <item>ChallengeShown, ProgressShown, ProgressUpdated: achievement id, title, progress text, badge URL, points.
    /// ChallengeHidden: achievement id. ProgressHidden: nothing.</item>
    /// <item>LeaderboardStarted, LeaderboardFailed: leaderboard id, title, description. LeaderboardSubmitted: leaderboard
    /// id, title, the submitted score.</item>
    /// <item>TrackerShown, TrackerUpdated: tracker id, "", the value. TrackerHidden: tracker id.</item>
    /// <item>Scoreboard: leaderboard id, Title = the submitted score, Detail = the player's best, Points = the new rank.</item>
    /// <item>GameCompleted: Title = the game. SubsetCompleted: subset id, title, badge URL.</item>
    /// <item>ServerError: Title = the API, Detail = the message. Disconnected, Reconnected, Reset: nothing.</item>
    /// </list>
    /// </summary>
    public sealed record AchievementEvent(EventKind Kind, uint Id, string Title, string Detail, string? BadgeUrl, uint Points);

    /// <summary>Whether this copy has <c>cores\kestrel_ra.dll</c> (the full download does). Doesn't load it.</summary>
    public static bool Available => File.Exists(LibraryPath);

    /// <summary>The signed-in account; null when signed out (or while a saved sign-in is still being checked).</summary>
    public static Account? CurrentAccount { get; private set; }

    /// <summary>True while signed in.</summary>
    public static bool SignedIn => CurrentAccount != null;

    /// <summary>True while a sign-in (typed, or the saved one at launch) is on its way.</summary>
    public static bool SigningIn => _signingIn;

    /// <summary>Raised when the account changes: signed in, signed out, or its score after an unlock.</summary>
    public static event Action? AccountChanged;

    /// <summary>Raised for each unlock (the pop-up: badge, title, description, points).</summary>
    public static event Action<Unlock>? Unlocked;

    /// <summary>Raised for every rc_client event, unlocks included, after the indicators below are updated.</summary>
    public static event Action<AchievementEvent>? EventRaised;

    /// <summary>
    /// Raised once a game RetroAchievements knows has loaded, with its list (also saved for <see cref="Record"/>). The
    /// iPhone shows "N of M achievements unlocked" then.
    /// </summary>
    public static event Action<Guid, GameRecord>? GameReady;

    /// <summary>Raised when <see cref="Progress"/>, <see cref="Challenges"/> or <see cref="Trackers"/> change.</summary>
    public static event Action? IndicatorsChanged;

    /// <summary>The progress counter to show now, or null.</summary>
    public static ProgressIndicator? Progress { get; private set; }

    /// <summary>The challenge badges to show now.</summary>
    public static IReadOnlyList<Challenge> Challenges => _challenges;

    /// <summary>The leaderboard trackers to show now.</summary>
    public static IReadOnlyList<Tracker> Trackers => _trackers;

    // MARK: Consoles

    /// <summary>
    /// The RC_CONSOLE_* number rcheevos checks a console's games as, for the consoles whose games rcheevos can identify
    /// and that Kestrel Lab plays with a libretro core; null for the rest. The iPhone's table (Mega Drive 1 … PSP 41),
    /// and the PC's other consoles. Arcade sets (MAME) and Neo Geo cartridges (Geolith) are RetroAchievements' Arcade, 27,
    /// as on the iPhone: rcheevos hashes a set by its name; MAME offers its main RAM block, which matches many boards'
    /// sets (written against FinalBurn Neo), not all; Geolith gives the 68000's RAM. NAOMI and Atomiswave are left out.
    /// The hosted emulators (Xbox 360, PS3, Switch, Wii U, Vita) aren't libretro cores.
    /// </summary>
    public static uint? ConsoleId(GameSystem system) => system switch
    {
        GameSystem.genesis => 1,
        GameSystem.n64 => 2,
        GameSystem.snes => 3,
        GameSystem.gb => 4,
        GameSystem.gba => 5,
        GameSystem.gbc => 6,
        GameSystem.nes => 7,
        GameSystem.pcEngine or GameSystem.superGrafx => 8, // SuperGrafx games are listed under PC Engine
        GameSystem.segaCD => 9,
        GameSystem.masterSystem => 11,
        GameSystem.ps1 => 12,
        GameSystem.lynx => 13,
        GameSystem.ngp => 14,
        GameSystem.gameGear => 15,
        GameSystem.gamecube => 16,
        GameSystem.jaguar => 17,
        GameSystem.nds => 18,
        GameSystem.wii => 19,
        GameSystem.ps2 => 21,
        GameSystem.odyssey2 => 23,
        GameSystem.pokemonMini => 24,
        GameSystem.atari2600 => 25,
        GameSystem.dos => 26,
        GameSystem.virtualBoy => 28,
        GameSystem.msx => 29,
        GameSystem.c64 => 30,
        GameSystem.sg1000 => 33,
        GameSystem.amstradCPC => 37,
        GameSystem.appleII => 38,
        GameSystem.saturn => 39,
        GameSystem.dreamcast => 40,
        GameSystem.psp => 41,
        GameSystem.colecoVision => 44,
        GameSystem.intellivision => 45,
        GameSystem.vectrex => 46,
        GameSystem.pcfx => 49,
        GameSystem.atari7800 => 51,
        GameSystem.wonderSwan => 53,
        GameSystem.superCassetteVision => 55,
        GameSystem.neoGeoCD => 56,
        GameSystem.arcade or GameSystem.neoGeo => 27,
        GameSystem.channelF => 57,
        GameSystem.zxSpectrum => 59,
        GameSystem.n3ds => 62,
        GameSystem.supervision => 63,
        GameSystem.tic80 => 65,
        GameSystem.megaDuck => 69,
        GameSystem.arduboy => 71,
        GameSystem.wasm4 => 72,
        GameSystem.ti83 => 79,
        GameSystem.uzebox => 80,
        _ => null,
    };

    /// <summary>The consoles with achievements, in the library's tab order (for the settings page's "works with" line).</summary>
    public static IReadOnlyList<GameSystem> SupportedSystems => _supported ??= GameSystems.TabOrder.Where(s => ConsoleId(s) != null).ToArray();
    private static GameSystem[]? _supported;

    // MARK: Account

    /// <summary>
    /// Sets up RetroAchievements at launch when a sign-in was saved, so it's ready before the first game. With no saved
    /// sign-in it does nothing (the DLL isn't loaded). Call once, early; Program does.
    /// </summary>
    public static void Start()
    {
        if (_started) return;
        _started = true;
        try
        {
            _saved = SavedLogin();
            if (_saved != null && Ready()) LoginWithToken(_saved.Value.User, _saved.Value.Token);
        }
        catch (Exception error) { Log.Write("retroachievements: " + error.Message); }
    }

    /// <summary>Starts a sign-in with a password; the password's bytes are cleared once rc_client has its request.</summary>
    private static Task<(int Result, string? Message)> BeginPasswordLogin(string user, string password)
    {
        var name = Utf8(user);
        var secret = Utf8(password);
        try
        {
            return Call((done, context) =>
            {
                fixed (byte* u = name, p = secret) Native.LoginPassword(u, p, done, context);
            });
        }
        finally { Array.Clear(secret); }
    }

    /// <summary>Signs out and forgets the saved token. A game running keeps playing, without achievements.</summary>
    public static void SignOut()
    {
        if (_library != IntPtr.Zero) Native.Logout();
        ForgetLogin();
        _saved = null;
        CurrentAccount = null;
        Post(() => AccountChanged?.Invoke());
    }

    // MARK: Hardcore

    /// <summary>
    /// Whether hardcore is on (the player's choice, kept in the data folder). Off by default: unlocks are softcore and
    /// every assist works, as on the iPhone.
    /// </summary>
    public static bool IsHardcore
    {
        get
        {
            ReadPreferences();
            return _hardcore;
        }
    }

    /// <summary>
    /// Turns hardcore on or off. Turning it on while a game with achievements runs restarts that game (rcheevos asks for
    /// it: <see cref="EventKind.Reset"/>; the session does the reset). RetroAchievements may still refuse hardcore unlocks
    /// from an emulator it hasn't approved.
    /// </summary>
    public static void SetHardcore(bool enabled)
    {
        _preferencesRead = true;
        _hardcore = enabled;
        try { SavePreferences(new Preferences { Hardcore = enabled }); }
        catch (Exception error) { Log.Write("retroachievements: " + error.Message); }
        if (_library == IntPtr.Zero) return;
        lock (Gate)
        {
            // rc_client is changed on the game's thread while a game runs (next frame, or next idle tick when paused).
            if (_gameActive) _pendingHardcore = enabled ? 1 : 0;
            else Native.SetHardcore(enabled ? 1 : 0);
        }
    }

    /// <summary>
    /// True while hardcore is on and a game RetroAchievements may know is running: the app must then refuse save-state
    /// loading, rewind, cheats and slow motion (saving a state is fine). False once RetroAchievements says it doesn't
    /// know the game.
    /// </summary>
    public static bool BlocksAssists => _hardcore && _gameActive && !_gameUnknown;

    // MARK: The current game

    /// <summary>The game running now, as RetroAchievements knows it (its achievements as they stand); null when none is.</summary>
    public static GameRecord? CurrentGame => _gameActive ? CurrentRecord() : null;

    /// <summary>The running game's achievements, as they stand now (empty when none is running).</summary>
    public static IReadOnlyList<Achievement> CurrentAchievements() => CurrentGame?.Achievements ?? new List<Achievement>();

    /// <summary>The running game's leaderboards (empty when none is running).</summary>
    public static IReadOnlyList<Leaderboard> CurrentLeaderboards() => CurrentGame?.Leaderboards ?? new List<Leaderboard>();

    /// <summary>The saved list of a game from the library (by <c>Game.Id</c>), from the last time it was played signed in.</summary>
    public static GameRecord? Record(Guid game)
    {
        try
        {
            var file = RecordFile(game);
            return File.Exists(file) ? JsonSerializer.Deserialize<GameRecord>(File.ReadAllBytes(file)) : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// The top <paramref name="count"/> entries of a leaderboard, or the entries around the signed-in player. Needs a
    /// sign-in, not a running game.
    /// </summary>
    public static Task<LeaderboardPage> FetchLeaderboardAsync(uint leaderboardId, bool aroundYou, int count = 50)
    {
        if (!SignedIn || _library == IntPtr.Zero)
            return Task.FromResult(new LeaderboardPage(Array.Empty<LeaderboardEntry>(), 0, "Sign in to RetroAchievements to see leaderboards."));
        var done = new TaskCompletionSource<LeaderboardPage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handle = GCHandle.Alloc(done);
        Native.FetchLeaderboard(leaderboardId, aroundYou ? 1 : 0, (uint)Math.Clamp(count, 1, 500),
            &EntriesDone, GCHandle.ToIntPtr(handle));
        return done.Task;
    }

    // MARK: The libretro host's side (EmulatorSession, LibretroCore)

    /// <summary>Whether the core's memory map is wanted: only when someone is (or is being) signed in.</summary>
    internal static bool WantsMemoryMap => _library != IntPtr.Zero && (CurrentAccount != null || _signingIn || _saved != null);

    /// <summary>The core's RETRO_ENVIRONMENT_SET_MEMORY_MAPS (copied by the C layer); null forgets the last one.</summary>
    internal static void SetMemoryMap(void* map)
    {
        if (_library != IntPtr.Zero) Native.SetMemoryMap(map);
    }

    /// <summary>
    /// On the game's thread, once the core has loaded the game: starts RetroAchievements for it. Returns whether it runs,
    /// so the loop only calls <see cref="Frame"/> when it does.
    /// </summary>
    internal static bool GameStarted(Game game, string path, IntPtr memoryData, IntPtr memorySize)
    {
        if (!WantsMemoryMap || ConsoleId(game.System) is not uint console || memoryData == IntPtr.Zero || memorySize == IntPtr.Zero) return false;
        // A saved sign-in that failed at launch (offline then) is tried again; rc_client waits for it before the game.
        if (CurrentAccount == null && !_signingIn && _saved is { } saved) LoginWithToken(saved.User, saved.Token);
        int generation;
        lock (Gate)
        {
            _gameActive = true;
            _gameUnknown = false;
            _currentGame = game.Id;
            generation = ++_generation;
            ApplyPendingHardcore();
        }
        var id = game.Id;
        // A Neo Geo .neo is identified by its ROM data first; when RetroAchievements doesn't know that, by its file name as
        // an arcade set ("mslug.neo" as "mslug", which rcheevos hashes by name alone), as on the iPhone.
        var names = new Queue<string>();
        names.Enqueue(path);
        if (console == 27 && Path.GetExtension(path).Equals(".neo", StringComparison.OrdinalIgnoreCase)) names.Enqueue(Path.ChangeExtension(path, ".zip"));
        void Load(string name)
        {
            var file = Utf8(name.Replace('\\', '/'));
            _ = Call((done, context) =>
            {
                fixed (byte* p = file)
                    Native.LoadGame(console, p, (delegate* unmanaged<uint, void*>)memoryData, (delegate* unmanaged<uint, nuint>)memorySize, done, context);
            }).ContinueWith(task =>
            {
                var (result, message) = task.Result;
                if (generation != Volatile.Read(ref _generation)) return; // the game stopped meanwhile
                if (result == Ok) Loaded(id);
                else if (result is NoGameLoaded or NotFound && names.Count > 0) Load(names.Dequeue());
                else
                {
                    // RC_NO_GAME_LOADED (not in RetroAchievements' list) and RC_NOT_FOUND: nothing to check, nothing blocked.
                    _gameUnknown = true;
                    if (result is not (NoGameLoaded or NotFound)) Log.Write($"retroachievements: game load failed: {result} {message}");
                }
            }, TaskScheduler.Default);
        }
        Load(names.Dequeue());
        return true;
    }

    /// <summary>After each frame the core runs, on the game's thread.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Frame()
    {
        if (_pendingHardcore >= 0) ApplyPendingHardcoreLocked();
        Native.DoFrame();
    }

    /// <summary>About once a second while the game is paused, on the game's thread: keeps the connection alive.</summary>
    internal static void Idle()
    {
        if (_pendingHardcore >= 0) ApplyPendingHardcoreLocked();
        Native.Idle();
    }

    /// <summary>The game was restarted or a save state loaded (or rewound to): the checks start again. Game's thread.</summary>
    internal static void Reset() => Native.Reset();

    /// <summary>Whether rcheevos asked for a reset (hardcore was turned on mid-game); clears the request.</summary>
    internal static bool TakeResetRequest() => Interlocked.Exchange(ref _resetRequested, 0) != 0;

    /// <summary>On the game's thread, with the core still loaded: saves the list and stops checking.</summary>
    internal static void GameStopped()
    {
        GameRecord? record = null;
        try { record = CurrentRecord(); } catch (Exception) { }
        Native.UnloadGame();
        Guid? game;
        lock (Gate)
        {
            game = _currentGame;
            _gameActive = false;
            _gameUnknown = false;
            _currentGame = null;
            _generation++;
        }
        if (game is Guid id && record != null) SaveRecord(id, record);
        Post(() =>
        {
            Progress = null;
            _challenges = new List<Challenge>();
            _trackers = new List<Tracker>();
            IndicatorsChanged?.Invoke();
        });
    }

    // MARK: Self-test

    /// <summary>
    /// <c>KestrelLab.exe --ra-check &lt;report&gt;</c>: loads kestrel_ra.dll, sets it up and reads its User-Agent clause,
    /// with no network and no sign-in (CI's check). Returns the lines and whether it passed.
    /// </summary>
    public static (bool Ok, List<string> Lines) SelfCheck()
    {
        var lines = new List<string>();
        if (!Available) { lines.Add("missing: " + LibraryPath); return (false, lines); }
        if (!Ready()) { lines.Add("can't load " + LibraryPath); return (false, lines); }
        var clause = UserAgentClause();
        lines.Add("user agent: " + UserAgent);
        var hardcoreOff = Native.Hardcore() == 0;
        Native.SetHardcore(1);
        var hardcoreOn = Native.Hardcore() == 1;
        Native.SetHardcore(0);
        lines.Add($"hardcore off at start: {hardcoreOff}, turns on: {hardcoreOn}");
        var signedOut = ReadUser() == null && CurrentRecord() == null;
        lines.Add("signed out, no game: " + signedOut);
        lines.Add("consoles: " + string.Join(", ", SupportedSystems.Select(s => $"{s}={ConsoleId(s)}")));
        var sealedToken = ProtectedData.Protect(Encoding.UTF8.GetBytes("token"), null, DataProtectionScope.CurrentUser);
        var dpapi = Encoding.UTF8.GetString(ProtectedData.Unprotect(sealedToken, null, DataProtectionScope.CurrentUser)) == "token";
        lines.Add("DPAPI round trip: " + dpapi);
        var ok = clause.StartsWith("rcheevos/12.5", StringComparison.Ordinal) && hardcoreOff && hardcoreOn && signedOut && dpapi
            && _requests == 0;
        lines.Add(ok ? "ok" : "FAILED");
        return (ok, lines);
    }

    // MARK: Internals

    private const int Ok = 0, NoGameLoaded = -29, InvalidCredentials = -34, ExpiredToken = -35, NotFound = -39;
    private static readonly object Gate = new();
    private static bool _started;
    private static volatile bool _signingIn, _gameActive, _gameUnknown, _hardcore, _preferencesRead;
    private static int _pendingHardcore = -1, _resetRequested, _generation, _requests;
    private static Guid? _currentGame;
    private static (string User, string Token)? _saved;
    private static List<Challenge> _challenges = new();
    private static List<Tracker> _trackers = new();

    private static string LibraryPath => Path.Combine(AppPaths.Cores, "kestrel_ra.dll");
    private static string Folder => Path.Combine(AppPaths.Root, "RetroAchievements");
    private static string LoginFile => Path.Combine(Folder, "login.dat");
    private static string PreferencesFile => Path.Combine(Folder, "preferences.json");
    private static string RecordFile(Guid game) => Path.Combine(Folder, game.ToString().ToUpperInvariant() + ".json");

    private static void ApplyPendingHardcore()
    {
        var pending = Interlocked.Exchange(ref _pendingHardcore, -1);
        if (pending >= 0) Native.SetHardcore(pending);
    }

    private static void ApplyPendingHardcoreLocked()
    {
        lock (Gate) ApplyPendingHardcore();
    }

    private static void LoginWithToken(string user, string token)
    {
        _signingIn = true;
        var name = Utf8(user);
        var secret = Utf8(token);
        Call((done, context) =>
        {
            fixed (byte* u = name, t = secret) Native.LoginToken(u, t, done, context);
        }).ContinueWith(task =>
        {
            var (result, message) = task.Result;
            _signingIn = false;
            if (result == Ok) RefreshAccount();
            else
            {
                if (result is InvalidCredentials or ExpiredToken) { ForgetLogin(); _saved = null; }
                else Log.Write($"retroachievements: sign-in with the saved token failed: {result} {message}");
                Post(() => AccountChanged?.Invoke());
            }
        }, TaskScheduler.Default);
    }

    private static (string User, string Token)? SignedInToken() =>
        ReadUser() is { } user && user.Token.Length > 0 ? (user.User, user.Token) : null;

    private static void RefreshAccount()
    {
        var user = ReadUser();
        CurrentAccount = user == null ? null
            : new Account(user.Value.User, user.Value.Display.Length > 0 ? user.Value.Display : user.Value.User, user.Value.Softcore, user.Value.Hardcore);
        Post(() => AccountChanged?.Invoke());
    }

    private static (string User, string Display, string Token, uint Softcore, uint Hardcore)? ReadUser()
    {
        if (_library == IntPtr.Zero) return null;
        var name = stackalloc byte[256];
        var display = stackalloc byte[256];
        var token = stackalloc byte[256];
        uint softcore = 0, hardcore = 0;
        if (Native.User(name, 256, display, 256, token, 256, &softcore) == 0) return null;
        Native.UserHardcoreScore(&hardcore);
        return (Text(name), Text(display), Text(token), softcore, hardcore);
    }

    private static void Loaded(Guid game)
    {
        if (CurrentRecord() is not { } record) return;
        SaveRecord(game, record);
        Post(() => GameReady?.Invoke(game, record));
    }

    private static GameRecord? CurrentRecord()
    {
        if (_library == IntPtr.Zero) return null;
        uint id = 0;
        var title = stackalloc byte[512];
        if (Native.Game(&id, title, 512) == 0) return null;
        var achievements = new List<Achievement>();
        var count = Native.Achievements(null, 0);
        if (count > 0)
        {
            var items = new NativeAchievement[count];
            fixed (NativeAchievement* p = items) count = Math.Min(count, Native.Achievements(p, count));
            for (var i = 0; i < count; i++)
            {
                ref var a = ref items[i];
                fixed (byte* t = a.Title, d = a.Description, b = a.BadgeUrl, l = a.LockedBadgeUrl, g = a.Progress)
                {
                    var progress = Text(g);
                    achievements.Add(new Achievement(a.Id, Text(t), Text(d), a.Points, a.Unlocked != 0,
                        a.UnlockTime > 0 ? DateTimeOffset.FromUnixTimeSeconds(a.UnlockTime) : null, Url(Text(b)), Url(Text(l)),
                        progress.Length > 0 ? progress : null, progress.Length > 0 ? a.ProgressPercent : null));
                }
            }
        }
        var leaderboards = new List<Leaderboard>();
        var boards = Native.Leaderboards(null, 0);
        if (boards > 0)
        {
            var items = new NativeLeaderboard[boards];
            fixed (NativeLeaderboard* p = items) boards = Math.Min(boards, Native.Leaderboards(p, boards));
            for (var i = 0; i < boards; i++)
            {
                ref var l = ref items[i];
                fixed (byte* t = l.Title, d = l.Description) leaderboards.Add(new Leaderboard(l.Id, Text(t), Text(d), l.LowerIsBetter != 0));
            }
        }
        return new GameRecord(id, Text(title), achievements, leaderboards, DateTimeOffset.Now);
    }

    private static void SaveRecord(Guid game, GameRecord record)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            AtomicFile.Write(RecordFile(game), JsonSerializer.SerializeToUtf8Bytes(record));
        }
        catch (Exception error) { Log.Write("retroachievements: " + error.Message); }
    }

    /// <summary>Keeps the game page's list current after an unlock.</summary>
    private static void MarkUnlocked(uint achievement)
    {
        if (_currentGame is not Guid game || Record(game) is not { } record) return;
        var index = record.Achievements.FindIndex(a => a.Id == achievement);
        if (index < 0) return;
        record.Achievements[index] = record.Achievements[index] with { Unlocked = true, UnlockedAt = DateTimeOffset.Now };
        SaveRecord(game, record);
    }

    // MARK: Sign-in token (DPAPI, current user) and preferences

    private sealed class SavedToken
    {
        public string User { get; set; } = "";
        public string Token { get; set; } = "";
    }

    private sealed class Preferences
    {
        public bool Hardcore { get; set; }
    }

    private static (string User, string Token)? SavedLogin()
    {
        try
        {
            if (!File.Exists(LoginFile)) return null;
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(LoginFile), null, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<SavedToken>(plain) is { User.Length: > 0, Token.Length: > 0 } saved ? (saved.User, saved.Token) : null;
        }
        catch (Exception) { return null; }
    }

    private static void SaveLogin(string user, string token)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var plain = JsonSerializer.SerializeToUtf8Bytes(new SavedToken { User = user, Token = token });
            AtomicFile.Write(LoginFile, ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser));
            Array.Clear(plain);
        }
        catch (Exception error) { Log.Write("retroachievements: couldn't keep the sign-in: " + error.Message); }
    }

    private static void ForgetLogin()
    {
        try { File.Delete(LoginFile); } catch (Exception) { }
    }

    /// <summary>The hardcore choice, read from the data folder the first time it's needed.</summary>
    private static void ReadPreferences()
    {
        if (_preferencesRead) return;
        _hardcore = LoadPreferences().Hardcore;
        _preferencesRead = true;
    }

    private static Preferences LoadPreferences()
    {
        try { return File.Exists(PreferencesFile) ? JsonSerializer.Deserialize<Preferences>(File.ReadAllBytes(PreferencesFile)) ?? new() : new(); }
        catch (Exception) { return new(); }
    }

    private static void SavePreferences(Preferences preferences)
    {
        Directory.CreateDirectory(Folder);
        AtomicFile.Write(PreferencesFile, JsonSerializer.SerializeToUtf8Bytes(preferences));
    }

    // MARK: Networking

    private static HttpClient? _client;
    private static HttpClient Client => _client ??= new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    private static string? _userAgent;

    /// <summary>"KestrelLab/0.3.0 rcheevos/12.5.0".</summary>
    private static string UserAgent => _userAgent ??= $"KestrelLab/{AppVersion.Number} {UserAgentClause()}".TrimEnd();

    private static string UserAgentClause()
    {
        var buffer = stackalloc byte[64];
        buffer[0] = 0;
        Native.UserAgentClause(buffer, 64);
        return Text(buffer);
    }

    /// <summary>Only RetroAchievements' own server is ever contacted.</summary>
    private static bool Allowed(Uri uri) => uri.Scheme == Uri.UriSchemeHttps
        && (uri.Host.Equals("retroachievements.org", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".retroachievements.org", StringComparison.OrdinalIgnoreCase));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void Send(byte* url, byte* post, byte* contentType, IntPtr request)
    {
        Interlocked.Increment(ref _requests);
        string? target = null, body = null, type = null;
        try
        {
            target = Text(url);
            body = post == null ? null : Text(post);
            type = contentType == null ? null : Text(contentType);
        }
        catch (Exception) { }
        _ = SendAsync(target, body, type, request);
    }

    /// <summary>Hands rc_client its response (exactly once per request).</summary>
    private static void Complete(IntPtr request, byte[] response, int status)
    {
        fixed (byte* data = response) Native.HttpDone(request, response.Length > 0 ? data : null, (nuint)response.Length, status);
    }

    // MARK: Callbacks from the C layer

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void Event(uint kind, uint id, byte* title, byte* detail, byte* badge, uint points)
    {
        try
        {
            if (kind == (uint)EventKind.Reset) Interlocked.Exchange(ref _resetRequested, 1);
            var badgeUrl = Url(Text(badge));
            var e = new AchievementEvent((EventKind)kind, id, Text(title), Text(detail), badgeUrl, points);
            var hardcore = _hardcore;
            Post(() => Handle(e, hardcore));
        }
        catch (Exception error) { Log.Write("retroachievements: event: " + error.Message); }
    }

    /// <summary>On the UI thread: the indicators, the game page's list, then the events.</summary>
    private static void Handle(AchievementEvent e, bool hardcore)
    {
        var indicators = true;
        switch (e.Kind)
        {
            case EventKind.AchievementUnlocked:
                _challenges = _challenges.Where(c => c.AchievementId != e.Id).ToList();
                if (Progress?.AchievementId == e.Id) Progress = null;
                MarkUnlocked(e.Id);
                RefreshAccount();
                break;
            case EventKind.ChallengeShown:
                if (_challenges.All(c => c.AchievementId != e.Id)) _challenges = _challenges.Append(new Challenge(e.Id, e.BadgeUrl)).ToList();
                break;
            case EventKind.ChallengeHidden:
                _challenges = _challenges.Where(c => c.AchievementId != e.Id).ToList();
                break;
            case EventKind.ProgressShown or EventKind.ProgressUpdated:
                Progress = new ProgressIndicator(e.Id, e.Title, e.Detail, e.BadgeUrl);
                break;
            case EventKind.ProgressHidden:
                Progress = null;
                break;
            case EventKind.TrackerShown or EventKind.TrackerUpdated:
                _trackers = _trackers.Where(t => t.Id != e.Id).Append(new Tracker(e.Id, e.Detail)).ToList();
                break;
            case EventKind.TrackerHidden:
                _trackers = _trackers.Where(t => t.Id != e.Id).ToList();
                break;
            case EventKind.ServerError:
                Log.Write($"retroachievements: server error {e.Title}: {e.Detail}");
                indicators = false;
                break;
            default:
                indicators = false;
                break;
        }
        if (indicators) IndicatorsChanged?.Invoke();
        if (e.Kind == EventKind.AchievementUnlocked)
            Unlocked?.Invoke(new Unlock(e.Id, e.Title, e.Detail, e.BadgeUrl, e.Points, hardcore));
        EventRaised?.Invoke(e);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void ResultDone(int result, byte* message, IntPtr context)
    {
        var handle = GCHandle.FromIntPtr(context);
        var done = (TaskCompletionSource<(int, string?)>)handle.Target!;
        handle.Free();
        string? text = null;
        try { text = message == null ? null : Text(message); } catch (Exception) { }
        done.TrySetResult((result, text));
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void EntriesDone(int result, byte* message, NativeEntry* entries, int count, int total, IntPtr context)
    {
        var handle = GCHandle.FromIntPtr(context);
        var done = (TaskCompletionSource<LeaderboardPage>)handle.Target!;
        handle.Free();
        try
        {
            var list = new List<LeaderboardEntry>();
            for (var i = 0; entries != null && i < count; i++)
            {
                var entry = entries + i;
                list.Add(new LeaderboardEntry(entry->Rank, Text(entry->User), Text(entry->Score),
                    entry->Submitted > 0 ? DateTimeOffset.FromUnixTimeSeconds(entry->Submitted) : null, entry->IsUser != 0));
            }
            var problem = result == Ok ? null : message != null && Text(message) is { Length: > 0 } text ? text : "Couldn't load this leaderboard.";
            done.TrySetResult(new LeaderboardPage(list, total, problem));
        }
        catch (Exception error) { done.TrySetResult(new LeaderboardPage(Array.Empty<LeaderboardEntry>(), 0, error.Message)); }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void LogLine(byte* message)
    {
        try { Log.Write("rcheevos: " + Text(message)); } catch (Exception) { }
    }

    /// <summary>Starts an rc_client call that finishes with a kra_result_fn; the context is a GCHandle to the task.</summary>
    private static Task<(int Result, string? Message)> Call(Action<IntPtr, IntPtr> start)
    {
        var done = new TaskCompletionSource<(int, string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handle = GCHandle.Alloc(done);
        try { start((IntPtr)(delegate* unmanaged[Cdecl]<int, byte*, IntPtr, void>)&ResultDone, GCHandle.ToIntPtr(handle)); }
        catch (Exception)
        {
            if (handle.IsAllocated) handle.Free();
            throw;
        }
        return done.Task;
    }

    private static void Post(Action action)
    {
        try { Dispatcher.UIThread.Post(action); }
        catch (Exception error) { Log.Write("retroachievements: " + error.Message); }
    }

    private static string Text(byte* text) => text == null ? "" : Marshal.PtrToStringUTF8((IntPtr)text) ?? "";

    private static string? Url(string text) => text.Length > 0 ? text : null;

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text + "\0");

    // MARK: kestrel_ra.dll

    private static IntPtr _library;
    private static bool _loadTried;

    /// <summary>Loads and sets up kestrel_ra.dll once; false when it's missing or won't load.</summary>
    private static bool Ready()
    {
        if (_library != IntPtr.Zero) return true;
        lock (Gate)
        {
            if (_library != IntPtr.Zero) return true;
            if (_loadTried) return false;
            _loadTried = true;
            if (!File.Exists(LibraryPath) || !NativeLibrary.TryLoad(LibraryPath, out var library)) return false;
            try { Native.Bind(library); }
            catch (Exception error)
            {
                Log.Write("retroachievements: kestrel_ra.dll: " + error.Message);
                return false;
            }
            Native.Init(&Send, &Event);
            Native.SetLog(&LogLine);
            ReadPreferences();
            Native.SetHardcore(_hardcore ? 1 : 0);
            _library = library;
            return true;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeAchievement
    {
        public uint Id, Points;
        public int Unlocked;
        public long UnlockTime;
        public fixed byte Title[256];
        public fixed byte Description[512];
        public fixed byte BadgeUrl[256];
        public fixed byte LockedBadgeUrl[256];
        public fixed byte Progress[24];
        public float ProgressPercent;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeLeaderboard
    {
        public uint Id;
        public int LowerIsBetter;
        public fixed byte Title[256];
        public fixed byte Description[512];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeEntry
    {
        public uint Rank;
        public long Submitted;
        public int IsUser;
        public fixed byte User[64];
        public fixed byte Score[32];
    }

    /// <summary>kestrel_ra.h's functions, bound once from the DLL.</summary>
    private static class Native
    {
        public static delegate* unmanaged<delegate* unmanaged[Cdecl]<byte*, byte*, byte*, IntPtr, void>,
            delegate* unmanaged[Cdecl]<uint, uint, byte*, byte*, byte*, uint, void>, void> Init;
        public static delegate* unmanaged<IntPtr, byte*, nuint, int, void> HttpDone;
        public static delegate* unmanaged<byte*, nuint, nuint> UserAgentClause;
        public static delegate* unmanaged<delegate* unmanaged[Cdecl]<byte*, void>, void> SetLog;
        public static delegate* unmanaged<int, void> SetHardcore;
        public static delegate* unmanaged<int> Hardcore;
        public static delegate* unmanaged<byte*, byte*, IntPtr, IntPtr, void> LoginPassword;
        public static delegate* unmanaged<byte*, byte*, IntPtr, IntPtr, void> LoginToken;
        public static delegate* unmanaged<void> Logout;
        public static delegate* unmanaged<byte*, nuint, byte*, nuint, byte*, nuint, uint*, int> User;
        public static delegate* unmanaged<uint*, int> UserHardcoreScore;
        public static delegate* unmanaged<void*, void> SetMemoryMap;
        public static delegate* unmanaged<uint, byte*, delegate* unmanaged<uint, void*>, delegate* unmanaged<uint, nuint>, IntPtr, IntPtr, void> LoadGame;
        public static delegate* unmanaged<void> UnloadGame;
        public static delegate* unmanaged<void> DoFrame;
        public static delegate* unmanaged<void> Idle;
        public static delegate* unmanaged<void> Reset;
        public static delegate* unmanaged<NativeAchievement*, int, int> Achievements;
        public static delegate* unmanaged<NativeLeaderboard*, int, int> Leaderboards;
        public static delegate* unmanaged<uint, int, uint, delegate* unmanaged[Cdecl]<int, byte*, NativeEntry*, int, int, IntPtr, void>, IntPtr, void> FetchLeaderboard;
        public static delegate* unmanaged<uint*, byte*, nuint, int> Game;

        public static void Bind(IntPtr library)
        {
            IntPtr Export(string name) => NativeLibrary.GetExport(library, name);
            Init = (delegate* unmanaged<delegate* unmanaged[Cdecl]<byte*, byte*, byte*, IntPtr, void>,
                delegate* unmanaged[Cdecl]<uint, uint, byte*, byte*, byte*, uint, void>, void>)Export("kra_init");
            HttpDone = (delegate* unmanaged<IntPtr, byte*, nuint, int, void>)Export("kra_http_done");
            UserAgentClause = (delegate* unmanaged<byte*, nuint, nuint>)Export("kra_user_agent_clause");
            SetLog = (delegate* unmanaged<delegate* unmanaged[Cdecl]<byte*, void>, void>)Export("kra_set_log");
            SetHardcore = (delegate* unmanaged<int, void>)Export("kra_set_hardcore");
            Hardcore = (delegate* unmanaged<int>)Export("kra_hardcore");
            LoginPassword = (delegate* unmanaged<byte*, byte*, IntPtr, IntPtr, void>)Export("kra_login_password");
            LoginToken = (delegate* unmanaged<byte*, byte*, IntPtr, IntPtr, void>)Export("kra_login_token");
            Logout = (delegate* unmanaged<void>)Export("kra_logout");
            User = (delegate* unmanaged<byte*, nuint, byte*, nuint, byte*, nuint, uint*, int>)Export("kra_user");
            UserHardcoreScore = (delegate* unmanaged<uint*, int>)Export("kra_user_hardcore_score");
            SetMemoryMap = (delegate* unmanaged<void*, void>)Export("kra_set_memory_map");
            LoadGame = (delegate* unmanaged<uint, byte*, delegate* unmanaged<uint, void*>, delegate* unmanaged<uint, nuint>, IntPtr, IntPtr, void>)Export("kra_load_game");
            UnloadGame = (delegate* unmanaged<void>)Export("kra_unload_game");
            DoFrame = (delegate* unmanaged<void>)Export("kra_do_frame");
            Idle = (delegate* unmanaged<void>)Export("kra_idle");
            Reset = (delegate* unmanaged<void>)Export("kra_reset");
            Achievements = (delegate* unmanaged<NativeAchievement*, int, int>)Export("kra_achievements");
            Leaderboards = (delegate* unmanaged<NativeLeaderboard*, int, int>)Export("kra_leaderboards");
            FetchLeaderboard = (delegate* unmanaged<uint, int, uint, delegate* unmanaged[Cdecl]<int, byte*, NativeEntry*, int, int, IntPtr, void>, IntPtr, void>)Export("kra_fetch_leaderboard");
            Game = (delegate* unmanaged<uint*, byte*, nuint, int>)Export("kra_game");
        }
    }
}

/// <summary>The awaiting parts of <see cref="Achievements"/>, outside the unsafe context (an await can't be in one).</summary>
public static partial class Achievements
{
    /// <summary>
    /// Signs in with a user name and password (sent once to retroachievements.org; only the token it returns is kept).
    /// Returns null when signed in, or a sentence for the player.
    /// </summary>
    public static async Task<string?> SignInAsync(string user, string password)
    {
        user = user.Trim();
        if (user.Length == 0 || password.Length == 0) return "Enter your RetroAchievements user name and password.";
        if (!Ready()) return "RetroAchievements isn't in this copy of Kestrel Lab (cores\\kestrel_ra.dll is missing).";
        if (SignedIn) SignOut();
        _signingIn = true;
        (int Result, string? Message) outcome;
        try { outcome = await BeginPasswordLogin(user, password); }
        finally { _signingIn = false; }
        if (outcome.Result != Ok)
        {
            Post(() => AccountChanged?.Invoke());
            return outcome.Result == InvalidCredentials ? "That user name and password didn't work. Check them on retroachievements.org."
                : outcome.Message is { Length: > 0 } message ? message
                : "Couldn't reach RetroAchievements. Check your connection and try again.";
        }
        RefreshAccount();
        if (SignedInToken() is { } signed)
        {
            SaveLogin(signed.User, signed.Token);
            _saved = signed;
        }
        return null;
    }

    private static async Task SendAsync(string? url, string? post, string? contentType, IntPtr request)
    {
        byte[] response = Array.Empty<byte>();
        // -2 (RC_API_SERVER_RESPONSE_RETRYABLE_CLIENT_ERROR): the request never reached the server, so rc_client tries
        // again later. (-1 is a client error it gives up on: an unlock earned offline was lost.)
        const int retry = -2;
        var status = retry;
        try
        {
            if (url == null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || !Allowed(uri))
            {
                Log.Write("retroachievements: refused a request to " + (url ?? "nowhere"));
                status = 403;
            }
            else
            {
                using var message = new HttpRequestMessage(post == null ? HttpMethod.Get : HttpMethod.Post, uri);
                message.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
                if (post != null)
                {
                    message.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(post));
                    message.Content.Headers.TryAddWithoutValidation("Content-Type", contentType ?? "application/x-www-form-urlencoded");
                }
                using var reply = await Client.SendAsync(message).ConfigureAwait(false);
                response = await reply.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                status = (int)reply.StatusCode;
            }
        }
        catch (Exception)
        {
            response = Array.Empty<byte>();
            status = retry;
        }
        finally
        {
            // Exactly once per request, whatever happened.
            Complete(request, response, status);
        }
    }
}
