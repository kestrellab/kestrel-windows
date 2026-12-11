#!/usr/bin/env bash
# Builds the iPhone app's home-computer and game-engine libretro cores as Windows x64 DLLs from their source, at the
# revisions the iPhone pins (kestrellab/switch-interp-lab: Tools/build_core_extra.sh on cores/computers,
# Tools/build_core_computers2.sh, Tools/build_core_extras5.sh, Tools/build_core_engines.sh), with their patches.
# Kept apart from build-core-more.sh so adding a core here never rebuilds those (and MAME): their cache keys hash it.
# Run in MSYS2's MINGW64 shell. Output: build/cores/<core>/<name>.dll, its LICENSE and SOURCE, and any files the core
# reads beside it.
set -euo pipefail
cd "$(dirname "$0")/.."
root=$PWD
jobs=${JOBS:-$(nproc)}
# build: make (the core's libretro makefile, platform=win) or cmake.
build=make
makefile=
args=()
license=
# Patches are cores/patches/<patchset>-*.patch, and <patchset>-*.py scripts that take the source folder.
patchset=${1:-}
case "${1:-}" in
  # Home computers. None carries copyrighted firmware it may not share: the players' own ROMs come from the system
  # folder (patches and scripts below), as on iPhone.
  81)         url=https://github.com/libretro/81-libretro;          rev=fa7094910d040baa5fd8b11dbf6a1a618330ecd9; dir=.; makefile=Makefile.libretro ;;
  # Apple II. Only AppleWin's own firmware is built in; Apple's ROMs come from system/applewin.
  # Its resources are turned into C++ by xxd (from MSYS2's vim). Its own STATIC_LINKING ends the link line in
  # -Wl,-Bdynamic, which brings back libstdc++'s DLL: off, and the static link flags here do it.
  applewin)   url=https://github.com/audetto/AppleWin;              rev=6e6df2cb7503af105422a01cfa08a0ebc48486a3; dir=.; build=cmake
              args=(-DBUILD_LIBRETRO=ON -DBUILD_APPLEN=OFF -DBUILD_QAPPLE=OFF -DBUILD_SA2=OFF -DSTATIC_LINKING=OFF) ;;
  atari800)   url=https://github.com/libretro/libretro-atari800;    rev=87ed799f7c7f4366f4253169a1cddc7efb9ab80d; dir=.; license=atari800/COPYING ;;
  # b2's and ep128emu's makefiles call a MinGW build "win64".
  b2)         url=https://github.com/zoltanvb/b2-libretro;          rev=9793f6a8040c416d147003cada29363b955b54e7; dir=src/libretro; license=src/COPYING
              args=(platform=win64) ;;
  bk)         url=https://github.com/libretro/bk-emulator;          rev=92042a753289cedf05e7e6bd8e75849f83e48966; dir=.; makefile=Makefile.libretro ;;
  bluemsx)    url=https://github.com/libretro/blueMSX-libretro;     rev=75de53a3c851e1e951f09add6b59314cdf06b46b; dir=.; license=license.txt ;;
  cap32)      url=https://github.com/libretro/libretro-cap32;       rev=06ad0da5d003ab8f2359300ebce4cf31d4c55b6e; dir=.; license=cap32/COPYING.txt ;;
  # A PC keeps DOSBox Pure's recompiler (the iPhone builds DISABLE_DYNAREC). Its makefile calls MSYS2 "windows" and
  # sets its own link flags, so the static runtimes come in through the compiler driver.
  dosbox_pure) url=https://github.com/libretro/dosbox-pure;         rev=e39497e7c2a32c67c26e6598dd14f6d58c384bfd; dir=.
              args=(platform=windows "CXX=g++ -static") ;;
  ep128emu_core) url=https://github.com/libretro/ep128emu-core;     rev=6af5d03de220e6effcd0ffcd99e0fb8e8c77cc9e; dir=.; args=(platform=win64) ;;
  fuse)       url=https://github.com/libretro/fuse-libretro;        rev=17dc5532aa29448a764a922a1b99f57d5e308dde; dir=.; makefile=Makefile.libretro ;;
  geartowns)  url=https://github.com/drhelius/Geartowns;            rev=edc0495c16b70f970406bf7d3a23b37770f02588; dir=platforms/libretro ;;
  # Atari ST, without the IPF library (not free software). zlib is MSYS2's, linked statically.
  hatari)     url=https://github.com/libretro/hatari;               rev=97182f74909036b99ac898f9fc6b6f420a6a7941; dir=.; build=cmake; license=gpl.txt
              args=(-DENABLE_LIBRETRO=ON -DENABLE_HATARI=OFF -DENABLE_TOOLS=OFF -DZLIB_USE_STATIC_LIBS=ON
                    -DCMAKE_DISABLE_FIND_PACKAGE_CapsImage=ON -DCMAKE_DISABLE_FIND_PACKAGE_PortMidi=ON
                    -DCMAKE_DISABLE_FIND_PACKAGE_Capstone=ON -DCMAKE_DISABLE_FIND_PACKAGE_Udev=ON
                    -DCMAKE_DISABLE_FIND_PACKAGE_X11=ON -DCMAKE_DISABLE_FIND_PACKAGE_Readline=ON
                    -DCMAKE_DISABLE_FIND_PACKAGE_PNG=ON -DCMAKE_DISABLE_FIND_PACKAGE_LibArchive=ON) ;;
  m2000)      url=https://github.com/p2000t/M2000;                  rev=dd0e04b12526e79ffd4dec27ba8969f36a627e9d; dir=src/libretro ;;
  minivmac)   url=https://github.com/libretro/libretro-minivmac;    rev=babdf7b53d361a7225858b68a8a64efe8b06f5e5; dir=.; license=minivmac/COPYING.txt ;;
  # PC-98 without fmgen (its licence forbids commercial use) or MAME's GPL FM code: patch np2kai-0001.
  np2kai)     url=https://github.com/libretro/NP2kai;               rev=1ea561cd7fd62b33f4e7b3f1c2e30fc3e6089f28; dir=sdl; makefile=Makefile.libretro
              args=(SUPPORT_ASYNC_CPU=0 SUPPORT_NET=0) ;;
  puae)       url=https://github.com/libretro/libretro-uae;         rev=f239f06419b39829881cd3b4d4511ea4a54df4a3; dir=. ;;
  # VICE: one source, one core per machine, no Commodore ROMs built in (patches vice-0002 and vice-0003).
  vice_x64sc|vice_x128|vice_xpet|vice_xplus4|vice_xvic)
              url=https://github.com/libretro/vice-libretro;        rev=9dba3735d988a857a596cabcc0281ad20bcc90e4; dir=.; patchset=vice
              args=("EMUTYPE=${1#vice_}") ;;
  x1)         url=https://github.com/libretro/xmil-libretro;        rev=3106aa54ffb244cca4019a6e95dacaa698781bc3; dir=libretro; makefile=Makefile.libretro ;;
  # Its Windows LIBS end in -Wl,-Bdynamic, which would bring back libstdc++'s DLL: winpthreads alone, all static.
  x16emu)     url=https://git.libretro.com/libretro/x16emu-libretro; rev=fee81278d6fad4181bb4e9878368112f0a673437; dir=.; makefile=Makefile.libretro
              args=("CXX=g++ -static" "LIBS=-lpthread") ;;
  # Game engines: each runs the player's own game data.
  # ScummVM 2026.4.0: stable engines only, the classic adventure set (LITE=1), drawn in software, as on iPhone.
  # Its archive and link lines are longer than Windows allows: response files (patch scummvm-0002). Its makefile sets
  # its own link flags, so winpthreads comes in statically through the linker driver.
  scummvm)    url=https://github.com/scummvm/scummvm;               rev=7d2709da5136866589f7602f5f5a7b17de03420e; dir=backends/platform/libretro
              args=(FORCE_OPENGLNONE=1 NO_WIP=1 USE_CLOUD=0 LITE=1 "LD=g++ -static") ;;
  prboom)     url=https://github.com/libretro/libretro-prboom;      rev=ab781e69a8bdb1e8b086df960b09a786f69850f1; dir=. ;;
  tyrquake)   url=https://github.com/libretro/tyrquake;             rev=956701d7ddddeb57f3ace660482c053c78c07418; dir=.; license=LICENSE.txt ;;
  ecwolf)     url=https://github.com/libretro/ecwolf;               rev=0cccd9a85d7ffa33fb695691a8a5db246606518c; dir=src/libretro; license=docs/license-gpl.txt ;;
  nxengine)   url=https://github.com/libretro/nxengine-libretro;    rev=fd1c0686f8b4c0aea9b5addbc077e3ad7da23bb7; dir=.; license=nxengine/LICENSE ;;
  # EasyRPG Player with liblcf (pinned below). Its libraries are MSYS2's static ones (build/static-libs.cmake makes
  # CMake find only .a files); ICU's data is inside the core.
  easyrpg)    url=https://github.com/EasyRPG/Player;                rev=08aa0c56739e88c44016aebc6a89144c8c27880b; dir=.; build=cmake
              args=(-DPLAYER_TARGET_PLATFORM=libretro -DBUILD_SHARED_LIBS=ON -DPLAYER_ENABLE_TESTS=OFF -DPLAYER_BUILD_LIBLCF=ON
                    -DCMAKE_FIND_PACKAGE_PREFER_CONFIG=OFF "-DCMAKE_PROJECT_INCLUDE=$(cygpath -m "$root")/build/static-libs.cmake" -Dfmt_SHARED_LIBS=OFF
                    -DCMAKE_DISABLE_FIND_PACKAGE_expat=ON -DZLIB_USE_STATIC_LIBS=ON
                    "-DCMAKE_C_FLAGS=-DU_STATIC_IMPLEMENTATION -DXML_STATIC" "-DCMAKE_CXX_FLAGS=-DU_STATIC_IMPLEMENTATION -DXML_STATIC"
                    -DPLAYER_WITH_FREETYPE=OFF -DPLAYER_WITH_HARFBUZZ=OFF -DPLAYER_WITH_NLOHMANN_JSON=OFF -DPLAYER_WITH_LHASA=OFF
                    -DPLAYER_WITH_LIBSNDFILE=OFF -DPLAYER_WITH_OPUS=OFF -DPLAYER_WITH_WILDMIDI=OFF -DPLAYER_WITH_FLUIDSYNTH=OFF
                    -DPLAYER_WITH_FLUIDLITE=OFF -DPLAYER_WITH_XMP=OFF -DPLAYER_WITH_SAMPLERATE=OFF
                    -DPLAYER_WITH_MPG123=ON -DPLAYER_WITH_OGGVORBIS=ON -DPLAYER_WITH_SPEEXDSP=ON) ;;
  # Doom 3 through Kestrel Lab's GL host.
  boom3)      url=https://github.com/libretro/boom3;                rev=3e85f7177229c02151334bb21077aef89b4dbef5; dir=neo; license=COPYING.txt ;;
  dice)       url=https://github.com/mittonk/dice-libretro;         rev=b557d861eb9502799b865a98d794fb81da10ba17; dir=.; makefile=Makefile.libretro; license=LICENSE.txt ;;
  jumpnbump)  url=https://github.com/libretro/jumpnbump-libretro;   rev=2cc840155ce4bf42b2e9e0ef3854b32d534e607e; dir=. ;;
  mrboom)     url=https://github.com/libretro/mrboom-libretro;      rev=92d4edc59cfb2ee184c34bc7ebbe97eb3dbbefd2; dir=. ;;
  *) echo "Usage: $0 <core> (see the list in this script)" >&2; exit 2 ;;
esac
core=$1
src="$root/build/src-$core"
out="$root/build/cores/$core"
mkdir -p "$out"

if [[ ! -d "$src/.git" ]]; then
  git init -q "$src"
  git -C "$src" remote add origin "$url.git"
fi
git -C "$src" fetch -q --depth=1 origin "$rev"
# No game files from the source tree (test ROMs and the like) ever reach a build; the cores here build none of them.
git -C "$src" -c advice.detachedHead=false checkout -q --detach "$rev"
git -C "$src" submodule update -q --init --recursive --depth 1 2>/dev/null || git -C "$src" submodule update -q --init --recursive

for patch in "$root"/cores/patches/"$patchset"-*.patch; do
  [[ -f "$patch" ]] || continue
  if ! git -C "$src" apply --reverse --check "$patch" 2>/dev/null; then
    echo "Applying $(basename "$patch")"
    git -C "$src" apply "$patch"
  fi
done
# Scripts that take the built-in ROM images out of a core (each asserts what it changes: run on a fresh checkout).
for script in "$root"/cores/patches/"$patchset"-*.py; do
  [[ -f "$script" ]] || continue
  echo "Running $(basename "$script")"
  python3 "$script" "$src"
done

# Per-core preparation.
case $core in
  easyrpg)
    # liblcf at the iPhone's pin, where the Player's PLAYER_BUILD_LIBLCF looks for it (it clones master otherwise).
    lcf="$src/lib/liblcf"
    if [[ ! -d "$lcf/.git" ]]; then
      git init -q "$lcf"
      git -C "$lcf" remote add origin https://github.com/EasyRPG/liblcf.git
    fi
    git -C "$lcf" fetch -q --depth=1 origin 6854310c3432e553fd4ae672ce861899c80c3bd0
    git -C "$lcf" -c advice.detachedHead=false checkout -q --detach FETCH_HEAD
    # After each project() (CMake's Windows platform files set the suffixes there): static libraries only.
    mkdir -p "$root/build"
    echo 'set(CMAKE_FIND_LIBRARY_SUFFIXES .a)' > "$root/build/static-libs.cmake"
    ;;
esac

# Static C and C++ runtimes and winpthreads, so the DLL needs nothing beyond Windows itself.
export LDFLAGS="-static -static-libgcc -static-libstdc++"
dll=
case "$build" in
  make)
    [[ -n $makefile ]] && args=(-f "$makefile" ${args[@]+"${args[@]}"})
    make -C "$src/$dir" -j"$jobs" platform=win ${args[@]+"${args[@]}"}
    dll=$(find "$src/$dir" -maxdepth 1 -name '*_libretro.dll' | head -1)
    ;;
  cmake)
    work="$root/build/cmake-$core"
    cmake -S "$src/$dir" -B "$work" -G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_POLICY_VERSION_MINIMUM=3.5 \
      -DCMAKE_SHARED_LINKER_FLAGS="$LDFLAGS" -DCMAKE_MODULE_LINKER_FLAGS="$LDFLAGS" -DCMAKE_EXE_LINKER_FLAGS="$LDFLAGS" \
      ${args[@]+"${args[@]}"}
    cmake --build "$work" --target "${core}_libretro" -j "$jobs"
    dll=$(find "$work" -name "${core}_libretro.dll" | head -1)
    ;;
esac
[[ -f $dll ]] || { echo "error: no DLL built for $core" >&2; exit 1; }
name=$(basename "$dll"); name=${name%.*}
strip -s "$dll"
cp "$dll" "$out/$name.dll"
for candidate in $license LICENSE LICENSE.md LICENSE.txt COPYING COPYING.txt License.txt license.txt; do
  if [[ -f "$src/$candidate" ]]; then cp "$src/$candidate" "$out/$name.LICENSE.txt"; break; fi
done
echo "$url/tree/$rev" > "$out/$name.SOURCE.txt"

# Files a core reads beside it (from its own source tree, all under the core's licence), as on iPhone.
case $core in
  scummvm)
    # ScummVM's own bundle of themes and engine data (what its scummvm.zip holds), unpacked, without the data of
    # engines the LITE core leaves out. The app gives it to the core as system/scummvm.
    make -C "$src/$dir" datafiles platform=win ${args[@]+"${args[@]}"} >/dev/null
    rm -rf "$root/build/scummvm-data" "$out/scummvm_assets"
    mkdir -p "$root/build/scummvm-data"
    unzip -q "$src/$dir/scummvm.zip" -d "$root/build/scummvm-data"
    cp -r "$root/build/scummvm-data/scummvm" "$out/scummvm_assets"
    ( cd "$out/scummvm_assets/extra"
      rm -rf shaders access.dat bagel.dat cryo.dat cryomni3d.dat darkseed.dat eem.dat freescape.dat got.aud got.gfx \
        grim-patch.lab hadesch_translations.dat hugo.dat macs2_translation.dat macventure.dat mm.dat monkey4-patch.m4b \
        myst3.dat nancy.dat neverhood.dat prince_translation.dat supernova.dat titanic.dat tony.dat toon.dat \
        ultima.dat ultima8.dat wintermute.zip )
    cp "$src/COPYING" "$out/scummvm_assets/LICENSE-ScummVM.txt"
    du -sh "$out/scummvm_assets" ;;
  prboom)
    # PrBoom's own game data (GPL), which it needs beside any Doom WAD.
    cp "$src/prboom.wad" "$out/prboom.wad" ;;
  jumpnbump)
    # The game's data (GPL-2), packed from its own source package with its own tools (binmode.o: the tools write
    # binary files with "w").
    data="$root/build/jumpnbump-data"
    rm -rf "$data"; mkdir -p "$data"
    tar xzf "$src/jumpnbump_1.60.orig.tar.gz" -C "$data" --strip-components=1
    for tool in gobpack jnbpack; do
      gcc -O2 -I"$data" -o "$data/$tool.exe" "$data/modify/$tool.c" "$(gcc -print-file-name=binmode.o)"
    done
    (cd "$data/data"
     for gob in font numbers objects rabbit; do "$data/gobpack.exe" "$gob"; done
     "$data/jnbpack.exe" -o "$out/jumpbump.dat" bump.mod calib.dat death.smp fly.smp jump.mod jump.smp levelmap.txt \
       level.pcx mask.pcx menu.pcx menumask.pcx font.gob numbers.gob objects.gob rabbit.gob scores.mod splash.smp spring.smp)
    ls -la "$out/jumpbump.dat" ;;
  dice)
    # The launcher files that start DICE's ROM-less games.
    mkdir -p "$out/dice_launchers"
    cp "$src"/dummy_files/*.dmy "$out/dice_launchers/" ;;
esac

echo "Imports of $name.dll:"
objdump -p "$out/$name.dll" | grep "DLL Name" | sort -u
if objdump -p "$out/$name.dll" | grep "DLL Name" | grep -Eiq "libstdc|libgcc|libwinpthread|zlib1|libz|libpng|libicu|libfmt|libexpat|libssp|SDL2"; then
  echo "error: $name.dll still needs a MinGW runtime or library DLL" >&2
  exit 1
fi
ls -la "$out"
