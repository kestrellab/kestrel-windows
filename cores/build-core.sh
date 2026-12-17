#!/usr/bin/env bash
# Builds one libretro core as a Windows x64 DLL from its source, at the revision the iOS app pins
# (kestrellab/switch-interp-lab, branch app, Tools/build_core_*.sh), with the iOS app's patches.
# Run in MSYS2's MINGW64 shell. Output: build/cores/<core>/<core>_libretro.dll, LICENSE and SOURCE.
set -euo pipefail
cd "$(dirname "$0")/.."
root=$PWD
keep=()
jobs=${JOBS:-$(nproc)}
case "${1:-}" in
  mesen)  repo=libretro/Mesen;   rev=0102910c39ad1a62bc3f784466f3f67ca9eae335 ;;
  mesens) repo=libretro/Mesen-S; rev=9e4fdeb9b336470bc96beb8765b2e79c86a2da1e ;;
  # Tag 0.10.5, as Tools/build_core_mgba.sh. CMake build with the same switches as on iPhone.
  mgba)   repo=mgba-emu/mgba;    rev=26b7884bc25a5933960f3cdcd98bac1ae14d42e2
          # Test-runner source only (no game files); its CMakeLists always adds the folder.
          keep=('/src/platform/test/') ;;
  # CMake build; its emulator core and shared libraries are git submodules.
  clownmdemu) repo=Clownacy/clownmdemu-libretro; rev=004044c2cee2b3e3c7452145a40f7b5ea648d8c4 ;;
  # PlayStation. iPhone builds the interpreter (no JIT there); a PC can use the Lightrec dynarec.
  pcsx_rearmed) repo=libretro/pcsx_rearmed; rev=7b0e8f8fadfbce3d170d195b9d9eecaabfa08c8e ;;
  # Nintendo DS. Software renderer for now (the OpenGL one comes with the hardware-render path); JIT on.
  melonds) repo=libretro/melonDS; rev=4081e8358e66f1ea11879560be6b813dfeaab75a ;;
  # Nintendo 64. GLideN64 through the host's OpenGL; iPhone runs the cached interpreter, a PC the x86-64 recompiler.
  mupen64plus_next) repo=libretro/mupen64plus-libretro-nx; rev=15bada85906593376e8fd697f1b0b3af3a20f512 ;;
  # The same Nintendo 64 core for online rooms with phones only: built without -ffast-math and with
  # -ffp-contract=off, so its arithmetic is the phones' to the last bit (Android docs/online-cores.md, "Fractions").
  # The usual mupen64plus_next keeps its fast build; a room switches to this copy for that session only.
  mupen64plus_next_online) repo=libretro/mupen64plus-libretro-nx; rev=15bada85906593376e8fd697f1b0b3af3a20f512 ;;
  # Dreamcast. OpenGL renderer; iPhone builds without recompilers (TARGET_NO_REC), a PC keeps them.
  flycast) repo=flyinghead/flycast; rev=105342d53fc181493cd372c8f1ebf5c49621ed1a ;;
  # Classic consoles the iPhone app doesn't have; the cores RetroArch's own Windows builds use for them.
  # Master System, Game Gear, SG-1000.
  gearsystem) repo=drhelius/Gearsystem; rev=82c7ed2319afab047633a9df4a72b18ac03fe1df ;;
  # PC Engine / TurboGrafx-16 (HuCards; CD games need the player's System Card).
  mednafen_pce_fast) repo=libretro/beetle-pce-fast-libretro; rev=2e08e70fdb558ad865b738d48ffab5b03c4716e7 ;;
  # Atari 2600.
  stella) repo=stella-emu/stella; rev=f8fa2f1f10d4495a2fee99ca7a2eb2bf92c247af ;;
  # Atari Lynx (its own replacement BIOS; the original lynxboot.img is optional).
  handy) repo=libretro/libretro-handy; rev=bc55d462f0b2d6b073ea93dc552ebd73cec60fd1 ;;
  mednafen_vb) repo=libretro/beetle-vb-libretro; rev=3d8052cfee21bf3987545edc684c37f150155d4f ;;
  mednafen_ngp) repo=libretro/beetle-ngp-libretro; rev=a50d5ac288a81f2104ddf43195a4efdd15c72227 ;;
  mednafen_wswan) repo=libretro/beetle-wswan-libretro; rev=4b01295838ea89e3f1355bbe4cb5cf98aa6108cd ;;
  # Atari Jaguar.
  virtualjaguar) repo=libretro/virtualjaguar-libretro; rev=cf21e71681b244439e17762811c52b12cd534c64 ;;
  # Sega Saturn (SH-2 and DSP JITs for x86-64); the player's own BIOS.
  mednafen_saturn) repo=libretro/beetle-saturn-libretro; rev=673f3e5bd5f410bb8a824f27fb591c904e365fcf ;;
  *) echo "Usage: $0 {mesen|mesens|mgba|clownmdemu|pcsx_rearmed|melonds|mupen64plus_next|mupen64plus_next_online|flycast|gearsystem|mednafen_pce_fast|stella|handy|mednafen_vb|mednafen_ngp|mednafen_wswan|virtualjaguar|mednafen_saturn}" >&2; exit 2 ;;
esac
core=$1
name=${core}_libretro
src="$root/build/src-$core"
out="$root/build/cores/$core"
mkdir -p "$out"

if [[ ! -d "$src/.git" ]]; then
  git init -q "$src"
  git -C "$src" remote add origin "https://github.com/$repo.git"
fi
git -C "$src" fetch -q --depth=1 --filter=blob:none origin "$rev"
# No game files from the source tree (test ROMs and the like) ever reach a build.
git -C "$src" sparse-checkout set --no-cone '/*' '!**/tests/' '!**/test/' '!**/samples/' '!**/demos/' '!/cinema/' \
  "${keep[@]}" '!*.nes' '!*.sfc' '!*.smc' '!*.gb' '!*.gbc' '!*.gba' '!*.nds' '!*.z64' '!*.n64' '!*.iso' '!*.pbp' '!*.chd' \
  '!*.sms' '!*.gg' '!*.sg' '!*.pce' '!*.a26' '!*.lnx' '!*.vb' '!*.ngp' '!*.ngc' '!*.ws' '!*.wsc' '!*.j64' '!*.jag'
git -C "$src" -c advice.detachedHead=false checkout -q --detach "$rev"
if [[ $core == clownmdemu ]]; then
  git -C "$src" submodule update -q --init --recursive --depth 1
fi
if [[ $core == flycast ]]; then
  git -C "$src" submodule update -q --init --recursive --depth 1 -- core/deps/libchdr core/deps/asio core/deps/libjuice core/deps/tinygettext \
    core/deps/xbyak core/deps/rcheevos
fi

# A core's second copy takes the first one's patches.
patches=$core
[[ $core == mupen64plus_next_online ]] && patches=mupen64plus_next
for patch in "$root"/cores/patches/"$patches"-*.patch; do
  [[ -f "$patch" ]] || continue
  if ! git -C "$src" apply --reverse --check "$patch" 2>/dev/null; then
    echo "Applying $(basename "$patch")"
    git -C "$src" apply "$patch"
  fi
done

# Static C and C++ runtimes and winpthreads, so the DLL needs nothing beyond Windows itself.
export LDFLAGS="-static -static-libgcc -static-libstdc++"
case "$core" in
  mgba)
    work="$root/build/cmake-$core"
    cmake -S "$src" -B "$work" -G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_POLICY_VERSION_MINIMUM=3.5 \
      -DCMAKE_SHARED_LINKER_FLAGS="$LDFLAGS" \
      -DBUILD_LIBRETRO=ON -DBUILD_QT=OFF -DBUILD_SDL=OFF -DBUILD_SHARED=OFF -DBUILD_STATIC=OFF \
      -DBUILD_GL=OFF -DBUILD_GLES2=OFF -DBUILD_GLES3=OFF -DBUILD_TEST=OFF -DBUILD_SUITE=OFF \
      -DBUILD_PERF=OFF -DBUILD_EXAMPLE=OFF -DBUILD_PYTHON=OFF -DBUILD_HEADLESS=OFF -DBUILD_UPDATER=OFF \
      -DUSE_FFMPEG=OFF -DUSE_ZLIB=OFF -DUSE_MINIZIP=OFF -DUSE_PNG=OFF -DUSE_LIBZIP=OFF -DUSE_SQLITE3=OFF \
      -DUSE_ELF=OFF -DUSE_LUA=OFF -DUSE_JSON_C=OFF -DUSE_LZMA=OFF -DUSE_DISCORD_RPC=OFF -DUSE_EPOXY=OFF \
      -DUSE_GDB_STUB=OFF -DUSE_EDITLINE=OFF -DUSE_DEBUGGERS=OFF -DENABLE_SCRIPTING=OFF -DSKIP_GIT=ON \
      -DSKIP_LIBRARY=ON
    cmake --build "$work" --target "$name" -j "$jobs"
    dll="$work/$name.dll"
    ;;
  clownmdemu)
    work="$root/build/cmake-$core"
    cmake -S "$src" -B "$work" -G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_POLICY_VERSION_MINIMUM=3.5 \
      -DCMAKE_SHARED_LINKER_FLAGS="$LDFLAGS" -DUNITY_BUILD=ON
    cmake --build "$work" -j "$jobs"
    dll=$(find "$work" -maxdepth 2 -name "$name.dll" | head -1)
    ;;
  pcsx_rearmed)
    make -C "$src" -f Makefile.libretro -j"$jobs" platform=win DYNAREC=lightrec
    dll="$src/$name.dll"
    ;;
  melonds)
    make -C "$src" -j"$jobs" platform=win HAVE_OPENGL=0 HAVE_THREADS=1
    dll="$src/$name.dll"
    ;;
  mupen64plus_next)
    make -C "$src" -j"$jobs" platform=win WITH_DYNAREC=x86_64 HAVE_PARALLEL_RSP=0 HAVE_PARALLEL_RDP=0 HAVE_THR_AL=1 LLE=0
    dll="$src/$name.dll"
    ;;
  mupen64plus_next_online)
    # CPUOPTS is the makefile's own list without -ffast-math (the only fast-math flag a Windows build gets).
    make -C "$src" -j"$jobs" platform=win WITH_DYNAREC=x86_64 HAVE_PARALLEL_RSP=0 HAVE_PARALLEL_RDP=0 HAVE_THR_AL=1 LLE=0 \
      TARGET_NAME=mupen64plus_next_online \
      CPUOPTS="-O3 -DNDEBUG -fsigned-char -fno-strict-aliasing -fomit-frame-pointer -fvisibility=hidden -fcommon -ffp-contract=off"
    dll="$src/$name.dll"
    ;;
  flycast)
    work="$root/build/cmake-$core"
    cmake -S "$src" -B "$work" -G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_POLICY_VERSION_MINIMUM=3.5 \
      -DCMAKE_SHARED_LINKER_FLAGS="$LDFLAGS" -DLIBRETRO=ON -DUSE_OPENGL=ON -DUSE_GLES=OFF -DUSE_VULKAN=OFF \
      -DUSE_DX9=OFF -DUSE_DX11=OFF -DUSE_BREAKPAD=OFF -DUSE_HOST_LIBZIP=OFF -DUSE_LUA=OFF -DUSE_OPENMP=OFF -DENABLE_CTEST=OFF
    cmake --build "$work" --target "$name" -j "$jobs"
    dll=$(find "$work" -maxdepth 2 -name "$name.dll" | head -1)
    ;;
  gearsystem)
    make -C "$src/platforms/libretro" -j"$jobs" platform=win
    dll="$src/platforms/libretro/$name.dll"
    ;;
  stella)
    make -C "$src/src/os/libretro" -j"$jobs" platform=win
    dll="$src/src/os/libretro/$name.dll"
    ;;
  handy|mednafen_*|virtualjaguar)
    make -C "$src" -j"$jobs" platform=win
    dll="$src/$name.dll"
    ;;
  *)
    make -C "$src/Libretro" -j"$jobs" platform=win
    dll="$src/Libretro/$name.dll"
    ;;
esac
strip -s "$dll"
cp "$dll" "$out/"
for license in LICENSE LICENSE.txt LICENCE.txt COPYING License.txt lynx/license.txt; do
  if [[ -f "$src/$license" ]]; then cp "$src/$license" "$out/$name.LICENSE.txt"; break; fi
done
echo "https://github.com/$repo/tree/$rev" > "$out/$name.SOURCE.txt"

echo "Imports of $name.dll:"
objdump -p "$out/$name.dll" | grep "DLL Name" | sort -u
if objdump -p "$out/$name.dll" | grep "DLL Name" | grep -Eiq "libstdc|libgcc|libwinpthread"; then
  echo "error: $name.dll still needs a MinGW runtime DLL" >&2
  exit 1
fi
