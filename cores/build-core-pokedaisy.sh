#!/usr/bin/env bash
# Builds PokeDaisy's libretro core, pokedaisy_gbc_libretro, as a Windows x64 DLL from its source: mGBA 0.10.5 unchanged
# (the revision cores/build-core.sh builds), with PokeDaisy's companion for Pokémon games drawn into the core's own
# picture (party, Pokédex, map, bag, battle hints, a widescreen overworld). GPL-3.0 with a section 7(b) attribution
# term (its NOTICE, copied beside the DLL): "Based on PokeDaisy by Lidor Itzhari - https://pokedaisy.com".
# An optional core for Game Boy, Color and Advance Pokémon games only (CoreChoice); mGBA stays the default and online
# rooms keep using it. Only the core is built: none of PokeDaisy's app (its sign-in, co-op relay or downloads).
# Kept apart from the other build-core-*.sh so it never rebuilds those: their cache keys hash them.
# Run in MSYS2's MINGW64 shell. Output: build/cores/pokedaisy_gbc/pokedaisy_gbc_libretro.dll, its LICENSE, NOTICE
# and SOURCE.
set -euo pipefail
cd "$(dirname "$0")/.."
root=$PWD
jobs=${JOBS:-$(nproc)}
url=https://gitlab.com/pokedaisy/pokedaisy
rev=eba351d61272b13efe396ec53064140047343b02 # 1.7.1
# Its third_party/mgba submodule: mGBA's tag 0.10.5, the same revision as our mgba core.
mgba_url=https://github.com/mgba-emu/mgba
mgba_rev=26b7884bc25a5933960f3cdcd98bac1ae14d42e2
name=pokedaisy_gbc_libretro
src="$root/build/src-pokedaisy"
out="$root/build/cores/pokedaisy_gbc"
mkdir -p "$out"

if [[ ! -d "$src/.git" ]]; then
  git init -q "$src"
  git -C "$src" remote add origin "$url.git"
fi
git -C "$src" fetch -q --depth=1 --filter=blob:none origin "$rev"
# Only what the libretro core compiles (libretro/CMakeLists.txt; its test/ folder is source its CMakeLists names), and
# its licence and notice. No game files.
git -C "$src" sparse-checkout set --no-cone '/libretro/' '/3ds/core/' '/3ds/host/' '/linux/' '/shared/src/commonMain/cpp/' \
  '/LICENSE' '/NOTICE' '!*.gb' '!*.gbc' '!*.gba' '!*.nds' '!*.sav'
git -C "$src" -c advice.detachedHead=false checkout -q --detach "$rev"

mgba="$src/third_party/mgba"
if [[ ! -d "$mgba/.git" ]]; then
  mkdir -p "$mgba"
  git init -q "$mgba"
  git -C "$mgba" remote add origin "$mgba_url.git"
fi
git -C "$mgba" fetch -q --depth=1 --filter=blob:none origin "$mgba_rev"
# No game files from the source tree; mGBA's CMakeLists always adds the test runner's folder (source only).
git -C "$mgba" sparse-checkout set --no-cone '/*' '!**/tests/' '!**/test/' '!/cinema/' '/src/platform/test/' \
  '!*.gb' '!*.gbc' '!*.gba' '!*.nds'
git -C "$mgba" -c advice.detachedHead=false checkout -q --detach "$mgba_rev"

for patch in "$root"/cores/patches/pokedaisy-*.patch; do
  [[ -f "$patch" ]] || continue
  if ! git -C "$src" apply --reverse --check "$patch" 2>/dev/null; then
    echo "Applying $(basename "$patch")"
    git -C "$src" apply "$patch"
  fi
done

# Static C runtime and winpthreads, so the DLL needs nothing beyond Windows itself. mGBA's optional libraries stay off,
# as in our mgba build.
ldflags="-static -static-libgcc"
work="$root/build/cmake-pokedaisy"
cmake -S "$src/libretro" -B "$work" -G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_POLICY_VERSION_MINIMUM=3.5 \
  -DCMAKE_SHARED_LINKER_FLAGS="$ldflags" \
  -DBUILD_TEST=OFF -DBUILD_SUITE=OFF -DBUILD_PERF=OFF -DBUILD_EXAMPLE=OFF -DBUILD_PYTHON=OFF -DBUILD_HEADLESS=OFF \
  -DBUILD_UPDATER=OFF -DUSE_ZLIB=OFF -DUSE_MINIZIP=OFF -DUSE_JSON_C=OFF -DUSE_EPOXY=OFF -DUSE_GDB_STUB=OFF \
  -DUSE_EDITLINE=OFF -DENABLE_SCRIPTING=OFF -DSKIP_GIT=ON
cmake --build "$work" --target "$name" -j "$jobs"
dll="$work/$name.dll"
[[ -f $dll ]] || { echo "error: no $name.dll built" >&2; exit 1; }
strip -s "$dll"
cp "$dll" "$out/"
cp "$src/LICENSE" "$out/$name.LICENSE.txt"
# GPL-3 section 7(b): the attribution travels with every copy.
cp "$src/NOTICE" "$out/$name.NOTICE.txt"
echo "$url/-/tree/$rev" > "$out/$name.SOURCE.txt"

echo "Imports of $name.dll:"
objdump -p "$out/$name.dll" | grep "DLL Name" | sort -u
if objdump -p "$out/$name.dll" | grep "DLL Name" | grep -Eiq "libstdc|libgcc|libwinpthread|zlib1|libz|libpng|SDL2"; then
  echo "error: $name.dll still needs a MinGW runtime or library DLL" >&2
  exit 1
fi
objdump -p "$out/$name.dll" | grep -q "retro_load_game" || { echo "error: $name.dll doesn't export retro_load_game" >&2; exit 1; }
ls -la "$out"
