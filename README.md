# Kestrel Lab for Windows

The Windows counterpart of Kestrel Lab, the iPhone emulator app. Free software under the GNU GPL, version 3: it is
free and never charges.

It is a modified version of [Texel](https://git.intrapixel.com/texel/Texel) (GPL-3.0), rebuilt for Windows in C# with
[Avalonia UI](https://avaloniaui.net/). It looks and behaves like the iPhone app: the same controller grid, game
pages, pause card and quick menu, the same colours and the same button timings.

## What it does

- **Library**: add files or folders of your own games, or drop them on the window; each is sorted by console and
  stays where it is. Box art, game facts and manuals from ScreenScraper and libretro-thumbnails (only the name or a
  hash is sent), collections, favourites, search, and the iPhone app's controller grid and touch layouts.
- **Consoles**: the libretro cores built from source (NES and Super NES through PlayStation 2, PSP, DS, 3DS, GameCube,
  Wii and dozens of others, plus computers and arcade), and Wii U, Xbox 360 and PS3 through
  Cemu, Xenia and RPCS3. Updates, DLC and install discs added with a game go where its emulator looks.
- **Playing**: the pause card (save states with pictures, rewind, fast-forward, run-ahead, discs, cheats, game
  settings and core options per game, shaders), RetroAchievements, HD texture packs, Wii motion and Wii Remotes,
  phones as controllers, and online play with friends by a room code (Kestrel's own netplay; PSP ad hoc too).
- **Controls**: every controller and the keyboard, remappable per console, with a drawing of the console's own
  controller showing which of your buttons presses each one, in Settings and while playing.
- **Sync** with the iPhone app through iCloud Drive, OneDrive, Dropbox or Google Drive: games, saves and states.

See [docs/sync-format.md](docs/sync-format.md) for the sync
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

- [Texel](https://git.intrapixel.com/texel/Texel), which Kestrel Lab is based on (originally at
  github.com/hernan0078/Texel; the released source it started from is also in the history of
  [kestrel-iphone](https://github.com/kestrellab/kestrel-iphone)).
- The emulator cores, each built from its own source (see `cores/<core>_libretro.SOURCE.txt` and its licence beside
  it): [Mesen](https://github.com/libretro/Mesen) and [Mesen-S](https://github.com/libretro/Mesen-S) by Sour,
  [mGBA](https://github.com/mgba-emu/mgba) by endrift, [PokeDaisy](https://gitlab.com/pokedaisy/pokedaisy)'s companion
  core for Pokémon games (Based on PokeDaisy by Lidor Itzhari - https://pokedaisy.com), [ClownMDEmu](https://github.com/Clownacy/clownmdemu-libretro)
  by Clownacy, [PCSX-ReARMed](https://github.com/libretro/pcsx_rearmed), [melonDS](https://github.com/libretro/melonDS),
  [mupen64plus-next](https://github.com/libretro/mupen64plus-libretro-nx), [Flycast](https://github.com/flyinghead/flycast),
  [PPSSPP](https://github.com/hrydgard/ppsspp), [Dolphin](https://github.com/libretro/dolphin),
  [Play!](https://github.com/jpd002/Play-) and [Azahar](https://github.com/azahar-emu/azahar), with their
  contributors, and the libretro project.
- [Avalonia UI](https://github.com/AvaloniaUI/Avalonia), [SDL](https://libsdl.org) and .NET.

Full notices and licences: [NOTICE](NOTICE), [LICENSE](LICENSE).
