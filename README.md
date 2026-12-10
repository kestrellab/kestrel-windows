# Kestrel Lab for Windows

The Windows counterpart of Kestrel Lab, the iPhone emulator app. Free software under the GNU GPL, version 3: it is
free and never charges.

It is a modified version of [Texel](https://github.com/hernan0078/Texel) (GPL-3.0), rebuilt for Windows in C# with
[Avalonia UI](https://avaloniaui.net/). It looks and behaves like the iPhone app: the same controller grid, game
pages, pause card and quick menu, the same colours and the same button timings.

## What it does now (milestone 1)

- **Library**: add folders of your own games. Each file is sorted by console from its extension (the iPhone app's
  table) and stays where it is.
- **Controller grid**: tabs All, Recent, then one per console. It opens on Recent. D-pad or left stick moves,
  A opens, B goes back, Y favorites, L1/R1 change tabs, Menu opens the quick menu.
  The keyboard works too: arrows, Return, Escape, [ and ], M.
- **Touch layout** for the mouse: Jump back in and the cover grid. It switches automatically when a controller
  connects or disconnects, or you can pick one in Settings.
- **Game page** with Play, and **full-screen play** with a pause card: Resume, Restart, Exit game, Save state,
  Load state (a picker of the newest saves), fast-forward (2x/4x, or hold Tab), rewind (hold Backspace, or L2 + R2
  where the console has no second triggers), Change disc, Game settings (aspect ratio, smooth pixels, internal
  resolution, widescreen, DS screen swap) and Cheats. F12 saves a screenshot to Pictures\Kestrel Lab. Open the pause
  card with Escape, the Guide button, or by holding Menu (Start).
- **Consoles**: NES (Mesen), Super NES (Mesen-S), Game Boy, Game Boy Color and Game Boy Advance (mGBA), Mega Drive /
  Genesis and Mega CD (ClownMDEmu), PlayStation (PCSX-ReARMed), Nintendo DS (melonDS; the mouse is the stylus),
  Nintendo 64 (mupen64plus-next), Dreamcast (Flycast), PlayStation 2 (Play!); PSP (PPSSPP), GameCube and Wii
  (Dolphin) and 3DS (Azahar) are being brought up. Controllers (XInput, DualShock and DualSense, Switch Pro, and
  others through SDL) and the keyboard, both remappable per console in Settings > Controls; battery saves and save
  states.
- **Box art** found by the game's name in the libretro-thumbnails collection (only the name is sent; it can be
  turned off), or your own pictures. **Cheats** from the libretro database, a .cht file, or typed in.
- **Cloud Sync, read-only**: it finds the iPhone app's iCloud folder in iCloud Drive by itself (with iCloud for
  Windows), or you point it at the folder your iPhone syncs to with OneDrive, Dropbox or Google Drive, and it lists
  the games and saves there.

See [docs/PLAN.md](docs/PLAN.md) for what comes next and [docs/sync-format.md](docs/sync-format.md) for the sync
folder's format.

## No games or system files

Kestrel Lab contains no games, BIOS files, firmware or console keys, never downloads them, and never connects to
Nintendo's or Sony's servers. Play games you own.

## Install

Download `KestrelLab-win-x64` from the latest successful run of the **build** workflow (Actions tab), unzip it
anywhere and run `KestrelLab.exe`. Windows 10 or 11, 64-bit. Nothing else needs installing.

The folder holds `KestrelLab.exe` by itself (the .NET runtime and libraries are inside it), `cores` (the emulator
cores, each with its licence and source link) and `about` (this readme, the licence and the notices). Games are
never copied: Kestrel Lab plays each file where it already is, and keeps only its own saves, states and settings in
`%APPDATA%\Kestrel Lab`.

## Build

- The app: `dotnet publish src/Kestrel/Kestrel.csproj -c Release -r win-x64 --self-contained true -o out/KestrelLab`
  (.NET 9 SDK).
- The cores: `bash cores/build-core.sh mesen` (and `mesens`, `mgba`) in MSYS2's MINGW64 shell (mGBA also needs
  the `mingw-w64-x86_64-cmake` and `mingw-w64-x86_64-ninja` packages). Each is built from its
  upstream source at the revision the iPhone app pins, with the iPhone app's patches (cores/patches). Put the DLLs
  in `out/KestrelLab/cores`.
- CI (`.github/workflows/build.yml`) does both on `windows-latest`, runs each core headless through the app's
  libretro host (`KestrelLab.exe --selftest`) on tiny test programs it writes itself, and uploads the app.

## Credits

- [Texel](https://github.com/hernan0078/Texel), which Kestrel Lab is based on.
- The emulator cores, each built from its own source (see `cores/<core>_libretro.SOURCE.txt` and its licence beside
  it): [Mesen](https://github.com/libretro/Mesen) and [Mesen-S](https://github.com/libretro/Mesen-S) by Sour,
  [mGBA](https://github.com/mgba-emu/mgba) by endrift, [ClownMDEmu](https://github.com/Clownacy/clownmdemu-libretro)
  by Clownacy, [PCSX-ReARMed](https://github.com/libretro/pcsx_rearmed), [melonDS](https://github.com/libretro/melonDS),
  [mupen64plus-next](https://github.com/libretro/mupen64plus-libretro-nx), [Flycast](https://github.com/flyinghead/flycast),
  [PPSSPP](https://github.com/hrydgard/ppsspp), [Dolphin](https://github.com/libretro/dolphin),
  [Play!](https://github.com/jpd002/Play-) and [Azahar](https://github.com/azahar-emu/azahar), with their
  contributors, and the libretro project.
- [Avalonia UI](https://github.com/AvaloniaUI/Avalonia), [SDL](https://libsdl.org) and .NET.

Full notices and licences: [NOTICE](NOTICE), [LICENSE](LICENSE).
