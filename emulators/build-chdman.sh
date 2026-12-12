#!/usr/bin/env bash
# Builds chdman, MAME's CHD tool (BSD-3-Clause/GPL-2.0, github.com/libretro/mame at the revision the MAME core pins),
# from source with MSYS2 MinGW-w64 GCC: only the tools project set (TOOLS=1, EMULATOR=0) is generated, and only
# chdman and the libraries it needs are compiled. Kestrel Lab runs it to shrink the player's own CD and DVD images
# (createcd, createdvd) and to check the result (verify). Output: build/emulators/chdman (chdman.exe, LICENSE.txt,
# SOURCE.txt).
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/.." && pwd)
repo=libretro/mame
rev=cbcc82810e126c0fdb6fbae4ecef66bf71ff3dde
src="$root/build/src-chdman"
out="$root/build/emulators/chdman"
jobs=$(nproc)
git config --global --add safe.directory '*'
if [[ ! -d "$src/.git" ]]; then
  git init -q "$src"
  git -C "$src" remote add origin "https://github.com/$repo.git"
fi
git -C "$src" fetch -q --depth=1 origin "$rev"
git -C "$src" -c advice.detachedHead=false checkout -q --detach "$rev"

unset ANDROID_NDK_HOME ANDROID_NDK_ROOT ANDROID_NDK ANDROID_NDK_LATEST_HOME
export MINGW64=/mingw64
params=(TOOLS=1 EMULATOR=0 NOWERROR=1 PYTHON_EXECUTABLE=python3 PTR64=1 NO_USE_PORTAUDIO=1 NO_USE_PULSEAUDIO=1
  USE_QTDEBUG=0)
# The generated sources (version.cpp and the like) and the tools set's makefile, as the windows_x64 rule makes them;
# then chdman alone from that makefile.
project=build/projects/windows/mame/gmake-mingw64-gcc
make -C "$src" -j"$jobs" "${params[@]}" generate "$project/Makefile"
project="$src/$project"
export LDFLAGS="-static -static-libgcc -static-libstdc++"
make -C "$project" -j"$jobs" config=release64 precompile
make -C "$project" -j"$jobs" config=release64 chdman

exe=$(find "$src" -maxdepth 2 -name 'chdman*.exe' | head -1)
[[ -n $exe ]] || exe=$(find "$src/build" -name 'chdman*.exe' | head -1)
[[ -n $exe ]] || { echo "chdman.exe not found" >&2; exit 1; }
mkdir -p "$out"
cp "$exe" "$out/chdman.exe"
strip "$out/chdman.exe" || true
cp "$src/COPYING" "$out/LICENSE.txt"
printf 'chdman from https://github.com/%s at %s (built by Kestrel Lab'"'"'s emulators/build-chdman.sh)\n' "$repo" "$rev" > "$out/SOURCE.txt"
echo "Libraries chdman.exe needs:"
objdump -p "$out/chdman.exe" | grep 'DLL Name' || true
"$out/chdman.exe" --help 2>&1 | head -3 || true
ls -la "$out"
