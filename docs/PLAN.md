# Kestrel Lab for Windows: plan

The iPhone app is the specification. Each screen here is a port of its SwiftUI view, with the same words, colours,
sizes and timings, and Design/Theme.cs (class `KTheme`, since `Theme` is a property on every Avalonia control) mirrors Texel/Design/Theme.swift value for value so a look change there
carries over by editing one file.

Rules that hold for every milestone:

- Free, never charges. GPL-3.0; the source of every build (and every core's build script and patches) is public to
  whoever gets the build.
- Kestrel Lab never supplies, downloads or helps obtain games, BIOS, firmware or keys, and builds nothing that fetches
  them. Cores that need system files read the player's own from `%APPDATA%\Kestrel Lab\System`.
- It never connects to Nintendo's or Sony's servers.
- Cores are built in CI from upstream source, pinned to the same revisions and patches as the iPhone app
  (`Tools/build_core_*.sh` and `.github/workflows/cores.yml` in kestrellab/switch-interp-lab, branch `app`). No
  prebuilt binaries from third-party sites.
- A change for one core must not slow another core (the Kestrel Lab rule). Per-core options stay per core.

## Plan to finish (2026-12-10)

Everything left to bring the Windows app level with the iPhone app, in the order it will be done. Each step goes
through the same loop: change, push, CI build, download the package, run it against a test data folder (the
owner's games read-only through KESTREL_DATA_FOLDER), and copy the exe to E:\Kestrel\builds. A step that can only
be finished with the owner's hardware or accounts is taken as far as possible and listed under "Owner to test".
Steps are ordered so each lands on its own and none waits on another: small self-contained ones first, then the
large ones, with the CI-heavy ones (new native builds) started early so their build time overlaps other work.

| # | Step | How | Owner to test |
| --- | --- | --- | --- |
| 1 | Check the current build | Wii motion against a DSU test server (tools/dsu-test-server.py), the loading screen, controller kinds, iCloud search | GameCube pad in Mario Kart; a gyro controller |
| 3 | Switch 2 (Lichii) build | Read the CI log, fix the MSYS2 CLANG64 build until it links, package beside Ryujinx | A Switch 2 game |
| 4a | A readable sync folder (format 2). **Written 2026-12-10**: iPhone branch `sync/format-2` (SyncLayout.swift, engine finds blobs by hash, moves format-1 files into place); Windows reads both (SyncLibrary); spec in docs/sync-format.md | Subfolders and names a person can read: `Read me.txt`, `Devices/<device name>/`, `Games/<console>/<title> [hash].<ext>`, `Saves/<console>/<title>/<what> - <device> - <date> [hash]`, the hash kept in each name so nothing is stored twice; catalogs name each file's path. Both apps read format 1 and 2; the first sync after updating renames the old flat files into place (a rename uploads nothing). Changes the iPhone app's SyncEngine too, in step with this app | Sync on both after updating |
| 4b | Everything to play in the sync folder. **Written 2026-12-10** on the same iPhone branch (SyncExtras.swift, catalog `extras`); Windows parses `extras` | Besides games and saves: `BIOS/<console>/` (the player's own BIOS and firmware files, only ones they added, synced like any other file in their own folder), `Texture packs/<console>/<game>/`, `Manuals/<console>/<game>.pdf`. Each is a blob with a catalog entry, so a new device gets a game ready to play in one sync. Settings has a switch per kind (BIOS and manuals on, texture packs on, since they can be gigabytes) | A fresh device plays a BIOS game with its pack after one sync |
| 4c | Wi-Fi sync. **Written 2026-12-10** (Windows Sync/WifiSyncServer.cs, docs/wifi-sync.md; iPhone WifiSyncStorage.swift on branch sync/format-2) | Phone and PC sync straight to each other on the home network, no cloud: the PC app listens (found by Bonjour/mDNS, paired once with a code shown on screen), the phone connects; same catalog and blob rules as the folder sync, so the merge code is shared. Nothing is stored on C:, no size limit. Needs the iPhone app too | Pair, sync a save each way, sync a game |
| 4d | Cloud folders off C:. **Done 2026-12-10** (Sync/CloudFiles.cs, Settings › Cloud Sync) | The folder sync already works with OneDrive, Google Drive and Dropbox; Settings says how to put each on E: and finds their folders. iCloud: a game is copied straight into the library and its iCloud copy freed (CfDehydratePlaceholder), so iCloud never fills C: | Download a game from iCloud; C: unchanged |
| 4 | Two-way Cloud Sync. **Written 2026-12-10** (Sync/SyncEngine.cs: battery saves and states of games in the cloud library, conflicts, cloud games downloaded from Settings; console storage and uploading the PC's own games not yet) | Port SyncEngine.swift (docs/sync-format.md): publish this PC's catalog, upload and download saves and states by revision, conflicts shown with device names; the iPhone's games appear in the library and download only when played, with "Free up space" after | Sync with the iPhone both ways |
| 5 | Core options. **Written 2026-12-11** (LibretroCore: options v1/v2 and their translated forms, display visibility; Game settings › Core options in the pause card, GamePreferences.OwnCoreOptions) | `SET_CORE_OPTIONS_V2`: each core's own option list under the game's settings, with categories, saved per game. Options that Game settings' own rows set (resolution, widescreen, HD textures, DS screens) stay with those rows | |
| 6 | Screen effects. **Written 2026-12-11** (Models/ScreenEffect.cs, Views/ScreenEffectOverlay.cs: drawn by the window's compositor over either picture, cached as one bitmap, so no core is slowed; no CRT curve) | The iPhone's CRT, scanline and LCD effects as shaders on the GPU presenter (and the software picture), per game | |
| 7 | Game page and pause card extras. **Frame rate and game language written 2026-12-11** (play sessions are the iPhone's App Store rating prompt: not for the PC; PS1 memory cards and other in-game saves export and import from the game page) | Frame-rate display, play sessions (time played per day), game language (the cores' language options), PS1 memory cards (view, import, export) | |
| 8 | RetroAchievements | rcheevos built in CI at the iPhone's pin, memory maps from each core, sign-in with the player's own account (token kept with Windows DPAPI), hardcore mode, the achievement list per game | The owner's account |
| 9 | Wii U and PS Vita. **Built 2026-12-11** (emulators/build-cemu.ps1, build-vita3k.sh): hosted like Xenia; Cemu sets player 1 to the first controller (cemu-0003); a VPK installs on first start, then runs by title ID. Wii U keys.txt and Vita firmware rows are in System files | Hosted emulators like Xbox 360 and PS3: Cemu (Wii U, MPL-2.0; its data kept in Kestrel Lab's data folder by cemu-0001) and Vita3K (Vita, GPL-2.0; its SDL frontend, MSYS2 Qt), built from source in CI at pinned revisions, the player's own keys and firmware | Their games and firmware |
| 10 | PS3 `.pkg` install. **Built 2026-12-11** (Emulation/Ps3Packages.cs): a .pkg added installs with `rpcs3 --headless --installpkg`, its game joins the library; .rap/.edat copied to exdata. Needs a check with the owner's own package | RPCS3's own installer, run windowless from Kestrel Lab like Ryujinx's firmware install | A PS3 .pkg and its .rap |
| 11 | Arcade, and every other iPhone system. **Built 2026-12-11** (cores/build-core-more.sh, Models/MoreSystems.cs) | All of the iPhone's systems in the library (same names, colours and tab order). Cores at the iPhone's pins: MAME 0.289 with its drivers (cores/mame-sources.txt), Geolith (Neo Geo AES/MVS/CD), the second batch (Intellivision, ColecoVision, 5200, 7800, PC-FX, Pokémon Mini), the third and fourth (Channel F to Playdia, NAOMI and Atomiswave on Flycast) and the fantasy consoles. MAME built 2026-12-11. The home computers (keyboard and mouse through the host) and the game engines (cores/build-core-computers.sh, Emulation/ComputerSupport.cs, EngineSupport.cs) built and wired 2026-12-11; free games in Settings › Add files. The extras (Cassette Vision, PC/XT, TI-83, Quake II and its mission packs, Craft, 2048, game music; cores/build-core-extras.sh) built and wired 2026-12-11: every iPhone system now has a core. The alternative cores (cores/build-core-alternates.sh, Emulation/CoreChoice.cs) built 2026-12-11, with their PC recompilers; the Settings and Game settings rows to choose them come next. Atari ST needs the player's own TOS (EmuTOS is prebuilt-only) | Their arcade sets and BIOS |
| 12 | Real Wii Remotes. **Built 2026-12-11** (Emulation/WiiControls.cs): each Wii game starts on its controller (its choice, else the iPhone's suggestion by disc ID), MotionPlus and stick swing with Settings defaults, a real Wii Remote through Dolphin's own reader with continuous scanning; Game settings rows are the app side | Dolphin's own Bluetooth passthrough / hidapi remotes, a "Wii Remote" source per player, a pairing guide | Their remotes and sensor bar |
| 13 | Vulkan for Dolphin, PPSSPP, Azahar. **Built 2026-12-11** (Emulation/VulkanHost.cs): opt-in per game (core option kestrel_renderer = opengl/vulkan), frames into the window's shared Direct3D textures with a keyed mutex; falls back to OpenGL with no Vulkan; Mario Kart Wii at full speed on an RTX 3060 | `retro_hw_render_interface_vulkan` in the host, presented through the same shared-texture path | Speed on their GPU |
| 14 | Installer and updates. **Built 2026-12-11** (installer/KestrelLab.iss, CI job `installer`, attached to each release; Models/UpdateCheck.cs, Settings › About: off until turned on, once a day) | Inno Setup installer from CI, opt-in update check against this repo's releases | Install and uninstall |
| 15 | LZFSE save states (iPhone `TXLZ`). **Built 2026-12-11** (Emulation/AppleLzfse.cs, checked in the app job against the reference encoder built from source) | The iPhone now writes only TXL4 (LZ4, read already); TXLZ is only in states from older iPhone builds. A C# LZFSE decoder | Old iPhone states, if any |
| 16 | Look. **Rounded headings built 2026-12-11** (Nunito, cut in CI); the battery icon was already in the controller badge; Mica left out (the home screen paints the whole window, so it would never show) | A rounded font (OFL), Mica/Acrylic behind cards, the controller battery icon | |

Parity sweep, 2026-12-11: done on PC: manuals.autoDownload, detail.coverStyle (box or wide; no tall-art source), menuMusic.track (all seven tracks), Switch and Wii U options (EmulatorOptions). Since ported: RetroAchievements (app side), run-ahead, the performance profile, the Wii controller rows with MotionPlus and stick-swing defaults. Netplay is Kestrel's own on the PC (room codes through a Cloudflare lobby, direct or relayed; see docs/netplay.md) instead of Game Center. Not for the PC: play-session rating prompts, picture in picture, AirPlay TV mode, Apple's on-device translation, MetalFX. First full pass over the iPhone's settings (2026-12-11) added Wii U Game settings (wiiu.*, language) and Sound delay (sound.latency); rewindInterval is Auto-save already. Candidates for later passes: the home-screen quick actions as a Windows taskbar jump list of recent games; DS online play through the community Wi-Fi Connection servers (online.wfc.*) and PSP ad hoc (online.psp.*), both core-side.

Second pass, 2026-12-11 (the iPhone's Views folder): ported collections with Favorites, genre and Release year (LibraryCollections, GameFacts from the libretro database), and Help and feedback (ContactDeveloper, as a mailto with counts only). Not ported: the compatibility card (its tested list is the iPhone's own results); the grid's Hold A options (on PC a game's page and its right-click menu have them). Candidate, core-side: Settings › System files › Wii, importing the player's own BootMii NAND backup and opening the Mii Channel (Dolphin's NAND importer).

Rules for every step: never supply or download games, BIOS, firmware or keys; never connect to Nintendo or Sony
servers; build third-party code from source at a pinned revision; a change for one core must not slow another
(commit notes say what each change touches); test with a separate data folder, never the owner's own.

## Review steps (2026-12-11)

From the review (a survey of 23 emulators and front ends and an audit of the app). The owner asked for all of it, step by
step. "Emu" steps are the emulators session's (cores, Emulation/*, hosted emulators); "App" steps are the app session's
(views, library, settings, sync). A step marked both has its parts split as shown. Same rules and loop as above.

| # | Step | Who | How |
| --- | --- | --- | --- |
| R1–R5 | Data safety. **Done 2026-12-11** (9552cd3) | App | .bak for library, settings, collections and controls; app-wide error handlers; scan adds on the UI thread; log rotation; README and PLAN brought up to date |
| R6 | Save states record their core. **Done 2026-12-11** (tested: saved on Mesen, refused on FCEUmm with the sentence, loaded on Mesen again) | Emu | The core's name and version in each state; loading one from another core is refused with a sentence, not a crash |
| R7 | Verified updates | App | When updates install themselves: a signature or hash check on what is downloaded |
| Q1 | Save state polish. **Done 2026-12-12** (tested on Super Mario Bros.) | App (Emu: undo buffer) | Undo the last load or save, resume where you left off at launch, a slot count to choose, delete several at once |
| Q2 | Integer scaling and a window. **Done 2026-12-12** (F11, Game settings › Whole-number size) | App | Whole-number scaling as a picture choice; a windowed/full screen toggle for the player |
| Q3 | Fast-forward speed per game. **Done 2026-12-11** (tested: Settings 8x gave 455 fps, the game's own 3x gave 180 fps on Super Mario Bros.) | Emu (App: the row) | 2x to 8x, per game with a Settings default |
| Q4 | Confirm leaving a game. **Done 2026-12-12** | App | As on the iPhone, when leaving with a controller |
| Q5 | Play time and recently played | App | Done 2026-12-12: time per game on its page (pauses not counted), Jump back in and the Recent tab, and play history synced with the iPhone app (SyncPlay.cs) |
| Q6 | Search in Settings. **Done 2026-12-12** | App | Type to find any setting |
| Q7 | Discord "now playing". **Done 2026-12-11** (application 1581065741187293307; tested: Discord accepted the connection and the activity) | Emu (App: the switch) | Opt-in, through Discord's local pipe; game and console, no file names |
| Q8 | Desktop and Steam shortcuts. **Desktop done 2026-12-12**; Steam left | App | A shortcut that starts the game (`--play`), and an entry for Steam |
| B1 | TV mode | App | An on-screen keyboard for every text box, controller file pickers, a big-screen home: no mouse or keyboard needed |
| B2 | One in-game menu for every emulator. **Done 2026-12-11** (tested on Lichii with Mario Kart World: the card's Screenshot tile saves the paused picture; RPCS3 savestates wait for a PS3 game to test) | Emu | The pause menu (save, load, screenshot, settings, quit) over Xenia, RPCS3, Cemu, Vita3K, Ryujinx and Lichii |
| B3 | Controls set once for every emulator. **Lichii done 2026-12-11** (tested: east and south swapped reached Lichii as 0=1,1=0); Ryujinx already follows the mapping; RPCS3, Cemu, Vita3K and Xenia wait for games to test | Emu | The player's mapping written into each hosted emulator's own config before it starts |
| B4 | Save vault. **Done 2026-12-12** (Models/SaveVault.cs; tested on Road Rash 64 and made-up Switch saves) | App (Emu: hosted save paths) | Backups when a game closes, named versions, one-click restore, hosted emulators' saves included |
| B5 | Verified games. **Done 2026-12-11** (Models/GameVerification.cs; tested on the owner's games: Super Mario Bros. and Road Rash 64 verified, Choplifter! verified as 7800, a .chd reported as unchecked) | Emu (App: the badge) | Checksums against No-Intro and Redump; a "verified" mark and a note on bad dumps |
| B6 | One entry per game. **Done 2026-12-12** (Models/DiscSets.cs; discs folded and changed on GameCube and PS1, versions switched on the game page; Dreamcast and Saturn untested for want of games) | App (Emu: shared memory card) | Multi-disc games as one entry with one memory card; regions and revisions grouped as versions |
| B7 | Shaders and bezels. **Done 2026-12-11** (tested on Super Mario Bros.: CRT and LCD drawn by the graphics card; a bezel in Bezels\NES.png framed the picture in its see-through window; GPU cores keep the overlay. App: switches if wanted) | Emu (App: the picker) | CRT and LCD shader presets run on the GPU path, and bezel artwork around the picture |
| B8 | Recording. **Engine done 2026-12-11** (GameRecorder, F9: MP4 H.264 + AAC with Windows' encoders, in Recordings in the data folder or AppSettings.RecordingFolder; stops itself below 1 GB free. Tested: NES Super Mario Bros. 1170x960 with sound, GameCube Super Mario Strikers 1408x1056, both at full speed while recording. App: Record tile, folder setting, video previews) | Emu (App: video previews) | Clips and video of play; short videos in the library |
| B9 | Browse by genre, year and developer. **Done 2026-12-12** | App | From the metadata already fetched |
| B10 | Updates and DLC for hosted emulators | App | In progress (Add updates or DLC) |
| B11 | Convert to RVZ and CHD. **Done 2026-12-11** (engine: DiscShrink and --shrink; chdman and dolphin-tool built from source. Tested on copies of the owner's games: PS2 .iso 5.20 GB to 3.09 GB CHD, boots; GameCube .iso 1.36 GB to 417 MB RVZ, boots; Wii .wbfs 170 MB to 72 MB RVZ, boots. App: the Shrink button) | Emu | Shrink disc images in place, from the game page |
| B12 | Frame pacing. **Done 2026-12-11** (tested on Super Mario Bros. at 144 Hz: late frames 31 per 5 s with sound pacing, 0 with Smooth frame pacing, longest gap 17 ms; App: the Settings switch) | Emu | Follow the display (VSync, VRR) as an option; measure stutter; HDR later |
| B13 | Kid and kiosk modes | App | Hide settings, lock the library |
| P1 | Languages | App | The iPhone's 9 languages (1,393 strings) |
| P2 | Crash reports and a watchdog | Emu (App: the report screen) | A frozen game is caught and ended with its save kept |
| P3 | Rewind everywhere. **Engine done 2026-12-12** (DeltaRewindHistory: the newest state whole, older ones as compressed XOR changes, 256 MB; checkpoints spaced by how long the core takes to save and taken when the frame has time to spare; Wii too. Tested: Star Fox 64, 16 MB states, about 300 KB a checkpoint every quarter second, full speed, Backspace went back 8 s; Mario Kart: Double Dash!!, 83 MB states, 2 to 5 MB a checkpoint about a second apart, 60 fps, back 5.5 s in 7 steps with the picture intact. CI self-test: states come back byte for byte. PSP, Dreamcast and Saturn untested: no games) | Emu (App: the timeline) | Rewind for N64, PSP, Dreamcast, Saturn and GameCube (compressed, on a budget); the iPhone's timeline view |
| P4 | Console-storage saves. **Engine done 2026-12-12** (Emulation/ConsoleSaves.cs: a game's saves found by its own ID (Switch on Ryujinx and Lichii, Wii incl. WBFS, GameCube GCI, PSP, Vita, Wii U, PS3) and from Save History; exported as a ZIP and imported on any PC, Switch folders matched to that PC's, the current saves kept first. Sync/ConsoleStorage.cs: PSP, Wii, Wii U, Vita, GameCube and PS2 saves sync with the iPhone's slot names; Switch saves can't go in the sync list, which the iPhone app would turn down, so they are export only. Tested: --storage-check and --sync-check in CI; real game IDs for Are You Smarter Than a 5th Grader (WBFS), Mario Kart 8 Deluxe and Double Dash!! with made-up saves, exported and imported into a second data folder. App: Export and Import on the game page) | Emu | Export and sync for Switch, Wii, Wii U, PSP and Vita |
| P5 | Online services | Emu | Wii and DS online through replacement servers, Switch local wireless, Dreamcast online |
| P6 | More formats | Emu (App: the picker) | .nsz and .xcz; a console picker for files that can't be placed |
| P7 | Picture adjust, menu music, themes | App | As on the iPhone |

Order for Emu: R6, Q3, Q7, B5, B2, B3, B12, B7, B11, B8, P3, P4, P6, P5, P2.

## Milestone 1 (this version)

- Avalonia app (.NET 9, C#), self-contained win-x64 build from CI.
- Library from folders the player picks; console by file extension (the iPhone app's table, unambiguous extensions).
- Controller grid (All, Recent, per system; opens on Recent; d-pad/stick, A, B, Y, L1/R1, Menu; 0.38 s / 0.11 s
  repeat), touch layout for the mouse, game page, quick menu, settings, menu sounds (same synthesised blips).
- libretro host in C# (function pointers, no wrapper DLL): software frame upload, SDL2 audio paced by the sound
  card, SDL2 controllers (positional mapping as on iPhone), keyboard for player 1.
- NES (Mesen) and Super NES (Mesen-S, with the iPhone app's state patch): picture, sound, controllers, battery
  saves, save states (same file names as iPhone).
- Pause card: Resume, Restart, Exit game, Save state, Load state.
- Cloud Sync: read-only listing of the iPhone's sync folder. Format written down in docs/sync-format.md.

## Milestone 2: more cores (libretro, built from the iPhone pins)

In order of value and effort. Each gets its row in `cores/build-core.sh`, a self-test program and a CoreCatalog entry.

| Systems | Core (as on iPhone) | Notes |
| --- | --- | --- |
| Game Boy, Game Boy Color, Game Boy Advance | mGBA | Done: 0.10.5 with the iPhone patch, self-tested in CI |
| Genesis / Mega Drive, Sega CD | ClownMDEmu | Done: self-tested (blue-screen test program); Sega CD by .cue/.chd sniffing |
| PlayStation | PCSX-ReARMed | Done: Lightrec dynarec on (iPhone: off); HLE BIOS or the player's own; self-tested |
| Nintendo DS | melonDS | Done: software renderer, JIT; the mouse is the stylus; self-tested |
| Nintendo 64 | mupen64plus-next | Done: dynarec, GLideN64 through the OpenGL host; tested on an NVIDIA GPU (CI has no GPU) |
| Dreamcast | Flycast | Built (x86-64 recompiler, OpenGL); needs the player's games to test |
| PSP | PPSSPP | MSVC build in CI, being brought up (x86-64 JIT; FFmpeg off for now) |
| GameCube, Wii | Dolphin (libretro) | MSVC build in CI, being brought up (JIT, Vulkan and OpenGL) |
| PlayStation 2 | PCSX2 (libretro) and Play! | As on iPhone (ARMSX2 or Play!): PCSX2 when the player has added a BIOS, Play! without one. Both MSVC builds with x86-64 recompilers |
| 3DS | Azahar | MSVC build in CI (Dynarmic JIT, OpenGL); encrypted games decrypted once into the data folder with the player's aes_keys.txt (the iPhone's n3ds-crypto library) |
| Master System, Game Gear, SG-1000 | Gearsystem | Done (not on iPhone); self-tested (blue-screen program) |
| PC Engine / TurboGrafx | Beetle PCE Fast | Done (not on iPhone): HuCards; CD games (.cue, .chd) with the player's System Card |
| Atari 2600, Lynx, Jaguar | Stella, Handy, Virtual Jaguar | Done (not on iPhone); 2600 self-tested; Lynx boot ROM optional |
| Virtual Boy, Neo Geo Pocket, WonderSwan | Beetle VB, NGP, WonderSwan | Done (not on iPhone); load-checked in CI |
| Saturn | Beetle Saturn | Built (not on iPhone; SH-2 JIT for x86-64); needs the player's BIOS |
| Arcade, Neo Geo | MAME 0.289 (the iPhone's drivers), Geolith | Started 2026-12-11: sets and BIOS zips from the player's own collection |
| The iPhone's later consoles and fantasy consoles | ProSystem, a5200, Gearcoleco, FreeIntv, Beetle PC-FX and SuperGrafx, PokeMini, FreeChaF, O2EM, gw, vecx, EmuSCV, Potator, SameDuck, zcdi, JollyCV, VeMUlator, HyperScanEmu, PlaydiaEmu; fake-08, TIC-80, WASM-4, LowRes NX, Arduous, Uzem, Vircon32, Lutro, JAXE, MicroW8, GameTank, Uxn | Started 2026-12-11 (cores/build-core-more.sh) |
| Alternative cores (a choice per console and per game, iOS CoreChoice) | FCEUmm, Nestopia UE, bsnes, gpSP, Gambatte, SameBoy, SwanStation, Beetle PSX HW, DeSmuME, Geargrafx, Beetle Lynx, Yabause; JollyCV for the ColecoVision | Built 2026-12-11 (cores/build-core-alternates.sh) with PC speed-ups: gpSP, DeSmuME and SwanStation recompilers, Beetle PSX HW Lightrec and OpenGL; Yabause without its dynarec (System V only). The choice runs through Emulation/CoreChoice.cs; its settings screens are next |

Host work this needs:

- **Hardware rendering**: done for OpenGL (a hidden WGL context on the game's thread, read back each frame).
  Vulkan (`retro_hw_render_interface_vulkan`) for Dolphin, PPSSPP and Azahar's Vulkan renderers: later.
- **Disc import**: done for .cue, .chd, .m3u and .bin (track sniffing, Sega CD vs PlayStation, GD-ROM). Archives
  (.zip, .7z), .pbp, .cso and .rvz identification: next.
- Done since the first version: per-game settings (aspect, smooth pixels, internal resolution, widescreen, DS screen
  swap), disk control (Change disc), rewind and fast-forward, cheats (libretro codes; the catalog by name), box art
  (the libretro-thumbnails collection by name, or the player's own pictures), a save picker, F12 screenshots,
  reading the iPhone's LZ4-compressed states, writing large states LZ4-compressed too (1 GB cap on automatic saves
  per game), presenting OpenGL cores' frames straight from the GPU (Direct3D shared textures, no read-back).
- Still to do: `SET_CORE_OPTIONS_V2` (so a core's own option list can be shown), cheats for GameCube/Wii,
  PSP, 3DS and Dreamcast (their own formats on iPhone), LZFSE states, memory maps (for achievements).

## Requested by the owner (PC only)

- **Real Wii Remotes** (2026-12-10). Pair a Wii Remote with Windows Bluetooth and play Wii games with it, pointer,
  motion and extensions included. Dolphin's libretro core has its own real-Wii-Remote path (hidapi, built in);
  to do: build it on, add a "Wii Remote" source per player (Settings > Controls > Wii), let the core scan for
  remotes, and a pairing guide (the Windows Bluetooth steps, the Sensor Bar or a USB/battery one). Needs the
  owner's remotes to test.
- **Xbox 360 and PlayStation 3** (2026-12-10; started the same day: emulators/build-*.ps1/.sh, ExternalEmulator, ConsoleFolders). No libretro cores exist; the emulators are Xenia (Xbox 360,
  BSD-3-Clause, Windows) and RPCS3 (PS3, GPL-2.0). Plan: an "external emulator" kind of core: Kestrel Lab lists and
  identifies the games (Xbox 360 .iso/.xex/STFS/GoD, PS3 folders/.iso/.pkg), keeps their box art and play time,
  and starts the emulator full screen on the game, built from source in CI at a pinned revision like the other
  cores. Its own menus, saves and controller settings are used instead of the pause card (no save states,
  rewind or cheats from Kestrel Lab). PS3 needs the player's own firmware (PS3UPDAT.PUP, installed through
  RPCS3); Xbox 360 needs none. Both need a strong GPU (Vulkan or Direct3D 12).
  - Since 2026-12-10 Xenia, RPCS3 and Lichii (Switch 2) feel built in until they can run in-process
    (Emulation/HostedGame.cs): started hidden, their game window taken inside Kestrel Lab's game window as a
    disabled child (no menus, title bar or updater shown), Kestrel Lab's loading screen and pause card (Guide, Esc
    or Start + Back held; the emulator's processes are suspended while it is up). An error window, 90 s without a
    picture or 15 s without answering ends the whole process tree (a job object also ends it with Kestrel Lab) and
    says what went wrong, back to the library. Keys and firmware are checked before starting.

- **Wii motion and aiming** (2026-12-10, done; the iPhone's phone motion, from PC sources). Per Wii game (pause card,
  Game settings): Motion controls off / controller gyro / DSU, Aim with motion, sensitivity, invert, Recenter.
  Sources: player 1's gyro through SDL's sensor API (DualSense, DualShock 4, Switch Pro, Joy-Con), or a DSU
  ("cemuhook") server, default 127.0.0.1:26760, set in Settings > Wii motion. Accelerometer and gyro reach Dolphin
  through the libretro sensor interface (Emulation/WiiMotion.cs); aiming integrates the gyro into yaw and pitch from
  the recentred direction (about ±25° by ±15° across the screen at 1×) into the libretro pointer, with the mouse
  taking over for 1.5 s after it moves. Recenter: L3 + R3 (or Select + R3 / Select + L3) and Home on the keyboard,
  both changeable in Settings. Nothing is read, polled or opened while a game has motion off; no other core is
  offered the sensor interface. Not yet: right-stick aiming (the Wii Remote's right stick tilts and swings),
  choosing which player's controller gives motion.
- **Controllers by their labels** (2026-12-10, done): each pad's kind from SDL (Xbox, PlayStation, Nintendo,
  GameCube-shaped, N64, Wii Remote, Wii Remote and Nunchuk); buttons read by label, hints drawn as that pad's
  buttons; SDL's Wii Remote driver on.

## Milestone 3: two-way Cloud Sync

- Port SyncEngine.swift: publish this PC's `device-<UUID>.json`, upload blobs (with 32 MB parts), merge revisions by
  vector clock, show conflicts with device names and dates (as the iPhone's CloudSyncView does), play history.
- Folder storage only (the OneDrive, Dropbox, Google Drive and iCloud desktop apps mirror the folder). Account-based
  storage (the iPhone's AccountSyncStorage) is not needed on Windows.
- Read Apple-compressed states (`TXL4` LZ4 block framing, `TXLZ` LZFSE) or have the iPhone upload states raw.
- Watch the folder for changes while the app is open; sync on launch, after a game, and on demand.

## Milestone 4: the Switch core

- Started 2026-12-10 as a separate program; **in-process since 2026-12-10** (the way the iPhone runs MeloNX): Ryujinx
  (MIT, the Ryubing project at git.ryujinx.app, the family MeloNX comes from) is built from source in CI at its pin
  (emulators/build-ryujinx.ps1) with emulators/patches/ryujinx-*.patch (no updater, no controller-database download,
  Discord off). Kestrel Lab's bridge (emulators/ryujinx-host, Kestrel.RyujinxHost.dll) is built inside Ryujinx's
  source tree and published framework-dependent; no Ryujinx.exe. KestrelLab.exe (.NET 10, as Ryujinx needs) loads it
  and Ryujinx's libraries into their own AssemblyLoadContext (Emulation/SwitchHost.cs; native libraries by full
  path, so Ryujinx's SkiaSharp stays apart from Avalonia's) and calls it through BCL types only.
  - Picture: Ryujinx's Vulkan renderer presents to a child window of the game window (Views/NativeGameView.cs).
  - Sound: Ryujinx's OpenAL backend (OpenAL Soft from its NuGet package); not SDL3, which would open controllers too.
  - Input: Kestrel Lab's controllers, seats and controller settings (Switch layout), fed to Ryujinx's HID every
    millisecond as Pro Controllers; rumble back to the pad. Hold Plus, Guide or Esc for the pause card.
  - Pause card (Views/HostedPlayerWindow.cs): Resume, Restart, Exit game; the native window is hidden behind a
    picture of the last frame while it is up. No save states (Ryujinx has none). Play time, the loading screen,
    F12 screenshots and the software keyboard as for other games.
  - Missing keys or firmware are said before anything starts; errors while starting or playing (Ryujinx's error
    applet, a crash) show on Kestrel Lab's card with Back to library. Firmware is installed in-process too.
    ryujinx-0002 catches an error in any of Ryujinx's services (which would otherwise end Kestrel Lab's whole
    process) and reports it as the game stopping; closing never waits more than 15 s for Ryujinx.
  - CI: `KestrelLab.exe --switch-check` loads the bridge on an empty data folder in the package job.
- The player's own `prod.keys`, `title.keys` and firmware only, added through Settings > System files, never
  downloaded or bundled. No online services: guest internet access is off and Ryujinx blocks Nintendo's hosts
  itself; Kestrel Lab turns nothing on.
- Updates and DLC: before each start, `KestrelSwitch.PrepareAddOns` (emulators/ryujinx-host/KestrelAddOns.cs)
  opens the files added with the game (SwitchContent) with the player's keys, keeps those whose title ID is the
  game's, and writes Ryujinx's own games\<id>\updates.json (newest update selected) and dlc.json (DLC the player
  turned off stays off), which Ryujinx's loader reads.
- Game settings (pause card, Emulation/EmulatorOptions.cs), per game, for the whole emulators only:
  - Ryujinx: console mode (changes at once), resolution 1-4x, aspect ratio, VSync, texture filtering, texture
    recompression, shader cache, macro HLE, graphics threading, PPTC, memory size and mode, region, ignore missing
    services. Passed to the bridge's Start as a string dictionary.
  - Xenia: graphics API, resolution scale, VSync, frame limit, letterbox, FXAA, CAS/FSR, readback, license (full
    game by default), cache partition, as `--name=value` flags.
  - RPCS3: renderer, output resolution, resolution scale, aspect, stretch, frame limit, VSync, upscaling,
    anisotropy, shader mode, write color buffers, strict rendering, ZCULL, SPU block size and threads, RSX
    reservations, as a per-game YAML given with `--config` (applied over its own config).
  - Lichii: console mode, resolution, aspect, VSync, backend, GPU accuracy, scaling filter, AA, anisotropy,
    async shaders, shader cache, as a per-game ini given with `-c`.
  - Where Kestrel Lab has the same setting, Kestrel Lab's wins: Game language (told to Ryujinx, RPCS3 and Lichii
    in their own terms; Xenia has none to set), volume, controllers; no internet or updater settings.
- Later: Joy-Con pairs and motion; a per-game language row on the hosted pause card.
- Shared pieces with the iPhone app (the Kestrel interpreter lab, patches) stay per-core so they don't slow others.

## Milestone 5: RetroAchievements

- rcheevos (the iPhone app's pin), the player's own RetroAchievements account, hardcore mode rules, memory maps
  from each core. Same screens as the iPhone's RetroAchievementsView.

## Milestone 6: installer and signing

- Installer: MSIX (Store-ready, clean uninstall, per-user) or Inno Setup (a classic setup.exe). Recommendation: Inno
  first for a sideloaded build (no certificate needed to install), MSIX when there's a signing certificate.
- Code signing: an OV/EV certificate or Azure Trusted Signing in CI, so SmartScreen stops warning. The secret stays
  in GitHub Actions secrets, never in the repo.
- App updates: a check against this repo's releases (opt-in), no other network use.

## Look differences from the iPhone app (and how to close them)

| iPhone | Windows now | Possible later |
| --- | --- | --- |
| SF Pro Rounded (display), SF Pro | Segoe UI Variable Display / Text | An OFL rounded face (Nunito, M PLUS Rounded) bundled with its licence |
| SF Symbols | Segoe Fluent Icons (Windows 11), Segoe MDL2 Assets (10) | Draw the few key symbols as vector paths |
| Liquid Glass / ultraThinMaterial blur | Translucent plate with a hairline, no blur behind one element | Mica/Acrylic on the window; a blurred snapshot behind cards |
| MeshGradient aurora | The same 9 points and colours interpolated into a small bitmap, smoothed | Close already |
| `.overlay` blend of the cover pattern | Plain white at the same strengths | A custom blend shader (SkSL) |
| Spring animations | The same response/damping evaluated as an easing curve | Close already |
| Box art and wide art | Generated covers only (system gradient, pattern, title) | Milestone 2 |
| Controller battery % | Not shown (SDL reports only coarse levels) | Show SDL's level as an icon |
| Status cluster volume | Not shown | Windows Core Audio endpoint volume |
| Quick menu brightness, volume, menu music | Game and Sounds levels, Keep awake, Layout | Menu music (the same synthesised chord) |
| Game page: artwork, controls, manuals, compatibility, achievements, netplay | Play, Save files, Game file, Favorite, Show file, Remove | With their features |
| Pause card: rewind, saves timeline, settings, music, brightness, discs | Resume, Restart, Exit game, Save state, Load state | With their features |
| Delete removes the imported copy | "Remove" removes it from the library; the file stays in its folder | Intentional: Windows plays files in place |

## Requested: colour themes and app icons (from the iPhone app, exp/reskin)
- Source: switch-interp-lab branch exp/reskin, Texel/Design/Theme.swift (ThemePalette, ThemeStore), ColourThemePicker in Texel/Views/AppViews.swift.
- 7 palettes (Neon default = today's look, Dusk, Crimson, Sakura, Emerald, Arctic, Onyx), saved locally as "appearance.palette", not synced. KTheme colours become properties of the active palette with a ThemeChanged event, and the open page rebuilds in place. Settings › Appearance: a 3-across swatch grid with a 2.5 px white border and a check badge on the selected tile.
- Icons: E:\Kestrel\work\icons\out\<Name>.png (Classic, the 7 themes, Daybreak; skip Graphite.png, a leftover). Downscale to 256 px. "App icon" grid 4 across, and "Icon follows the colour theme" on by default; picking an icon by hand turns it off. Applied to Window.Icon at runtime. The exe icon stays Classic. Classic reference: Texel/Resources/Assets.xcassets/KestrelLab.appiconset/AppIcon.png. Icon colours are independent of the theme gradients.
