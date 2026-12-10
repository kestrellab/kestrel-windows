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
| Genesis / Mega Drive, Sega CD | ClownMDEmu | CMake build; needs the disc sniffing below for Sega CD |
| Master System, Game Gear, SG-1000 | Gearsystem | |
| PC Engine / TurboGrafx | Beetle PCE Fast | CD games need the player's System Card |
| PlayStation | PCSX-ReARMed (on iPhone, no dynarec) | On Windows the dynarec can be on. BIOS optional (player's own) |
| Nintendo 64 | mupen64plus-next | Needs the OpenGL hardware-render path (below); dynarec on |
| Nintendo DS | melonDS | OpenGL renderer and JIT on Windows |
| PSP | PPSSPP | Hardware render; its own assets folder ships with the core |
| GameCube, Wii | Dolphin (libretro) | Hardware render, JIT; Windows gets the speed iPhone can't |
| PlayStation 2 | LRPS2 / ARMSX2 lineage (iPhone: ARMSX2) | Player's own BIOS only; hardware render |
| Arcade | MAME (the iPhone's pin) and FBNeo | Sets from the player's own collection; BIOS sets are theirs |
| Saturn, Dreamcast, 3DS, others | Beetle Saturn, Flycast, Azahar | After the hardware-render path is solid |

Host work this needs:

- **Hardware rendering** (`RETRO_ENVIRONMENT_SET_HW_RENDER`): an OpenGL context (Avalonia's OpenGlControlBase, or a
  native child window with WGL) and, for Dolphin/PPSSPP/LRPS2 later, Vulkan (`retro_hw_render_interface_vulkan`).
- **Disc and archive import**: the iPhone importer's sniffing for shared extensions (.bin, .iso, .cue, .chd, .m3u,
  .pbp, .cso, .rvz, .zip, .7z): CUE/CHD track reading, Sega and PlayStation headers, MAME set lists, archive
  extraction.
- Core options per core (the iPhone LibretroHost overrides), `SET_CORE_OPTIONS_V2`, disk control (multi-disc),
  rumble, analog sticks per core, memory maps (for achievements).
- Box art: the iPhone app's artwork sources need its API keys; on Windows the player's own image files first
  (a `Covers` folder matched by name), then the same online lookup once its keys can be configured.

## Milestone 3: two-way Cloud Sync

- Port SyncEngine.swift: publish this PC's `device-<UUID>.json`, upload blobs (with 32 MB parts), merge revisions by
  vector clock, show conflicts with device names and dates (as the iPhone's CloudSyncView does), play history.
- Folder storage only (the OneDrive, Dropbox, Google Drive and iCloud desktop apps mirror the folder). Account-based
  storage (the iPhone's AccountSyncStorage) is not needed on Windows.
- Read Apple-compressed states (`TXL4` LZ4 block framing, `TXLZ` LZFSE) or have the iPhone upload states raw.
- Watch the folder for changes while the app is open; sync on launch, after a game, and on demand.

## Milestone 4: the Switch core

- A Ryujinx-family core with JIT on Windows (the iPhone app uses MeloNX; Ryujinx's own desktop app is Avalonia, so it
  integrates as a library rather than a rewrite). It would run in-process as a second host kind beside libretro.
- The player's own `prod.keys` and firmware only, added through Settings > System files, never downloaded or
  bundled. No online services, no connection to Nintendo servers.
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
