#!/usr/bin/env bash
# Builds xemu (original Xbox, github.com/xemu-project/xemu, QEMU-based: GPL-2.0 as a whole, its files GPL-2.0-or-later
# or more permissive) from source at a pinned release with MSYS2 clang64: its own build.sh, the i386 system emulator
# only. Its other libraries (SDL 3, imgui, glslang, volk and the rest) come as source through its meson wraps, at the
# versions it pins (libslirp too); MSYS2 supplies glib, pixman, libepoxy, libsamplerate, libusb, OpenSSL and curl. It runs
# as a program of its own beside Kestrel Lab (not inside it). Kestrel Lab starts it on the player's own games, BIOS,
# MCPX boot ROM and hard disk image; none of them is downloaded or included.
# Output: build/emulators/xemu (xemu.exe and the libraries it needs, LICENSE.txt, SOURCE.txt).
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/.." && pwd)
repo=xemu-project/xemu
tag=v0.8.140
rev=04ff7fb4a750496e311498550bfb8ce5f54b7534
src="$root/build/src-xemu"
out="$root/build/emulators/xemu"
git config --global --add safe.directory '*'
if [[ ! -d "$src/.git" ]]; then
  git init -q "$src"
  git -C "$src" config core.autocrlf false
  git -C "$src" remote add origin "https://github.com/$repo.git"
fi
# The tag too, so its version script (git describe) names the release.
git -C "$src" fetch -q --depth=1 origin "refs/tags/$tag:refs/tags/$tag"
git -C "$src" -c advice.detachedHead=false checkout -q --force --detach "$rev"
for patch in "$here"/patches/xemu-*.patch; do
  [[ -e "$patch" ]] || continue
  git -C "$src" apply --ignore-whitespace "$patch"
done
# dsp56300 (the MCPX audio DSP, MIT, Rust), which xemu would otherwise download ready-made: built here from its tagged
# source with MSYS2's Rust, its crates fetched as source by cargo at the versions its Cargo.lock pins (xemu-0002).
dsp_tag=v0.1.3
dsp_rev=bde7c233a447d32d558c48cb4438e1425fe0bbcc
dsp_src="$root/build/src-dsp56300"
if [[ ! -d "$dsp_src/.git" ]]; then
  git init -q "$dsp_src"
  git -C "$dsp_src" config core.autocrlf false
  git -C "$dsp_src" remote add origin https://github.com/xemu-project/dsp56300.git
fi
git -C "$dsp_src" fetch -q --depth=1 origin "$dsp_rev"
git -C "$dsp_src" -c advice.detachedHead=false checkout -q --force --detach "$dsp_rev"
(cd "$dsp_src" && rm -f rust-toolchain.toml && cargo build --release --locked -p dsp56300-emu-ffi)
dsp_lib=$(find "$dsp_src/target" -path '*/release/libdsp56300_emu_ffi.a' | head -1)
[[ -n "$dsp_lib" ]] || { echo "libdsp56300_emu_ffi.a is missing"; exit 1; }
dsp_out="$src/subprojects/dsp56300/dsp56300-${dsp_tag#v}-x86_64-pc-windows-gnu"
mkdir -p "$dsp_out/lib" "$dsp_out/include"
cp "$dsp_lib" "$dsp_out/lib/"
cp "$dsp_src/crates/emu-ffi/include/dsp56300.h" "$dsp_out/include/"
cd "$src"
# The version xemu shows, as its own source packages carry it (xemu-0003 reads these first).
printf '%s' "${tag#v}" > XEMU_VERSION
printf '%s' "$rev" > XEMU_COMMIT
# Its build.sh: configure for i386-softmmu with -DXBOX=1, make qemu-system-i386w.exe, and copy it to dist/xemu.exe with
# the DLLs it loads (get_deps.py). Its update check (general.updates.check, on by default) is turned off in the
# xemu.toml Kestrel Lab writes when it starts xemu.
./build.sh --disable-werror
rm -rf "$out" && mkdir -p "$out"
cp -r dist/. "$out/"
[[ -f "$out/xemu.exe" ]] || { echo "xemu.exe is missing"; exit 1; }
# Its get_deps.py looks for libraries in /mingw64/bin only, so with clang64 it copies none. The libraries its own
# subprojects build as DLLs (libslirp) come from the build folder; the MSYS2 libraries the exe and every bundled library
# load are found the way ldd sees them, until none is new (as build-vita3k.sh does).
find build/subprojects -iname '*.dll' -exec cp {} "$out/" \;
while :; do
  new=$(PATH="$out:$PATH" find "$out" -maxdepth 1 \( -iname '*.exe' -o -iname '*.dll' \) -print0 | PATH="$out:$PATH" xargs -0 ldd 2>/dev/null \
    | awk '/\/clang64\/bin\// { print $3 }' | sort -u \
    | while read -r dll; do [[ -e "$out/$(basename "$dll")" ]] || echo "$dll"; done)
  [[ -n "$new" ]] || break
  echo "$new" | xargs -r -I{} cp {} "$out/"
done
if PATH="$out:$PATH" ldd "$out/xemu.exe" | grep -i 'not found'; then echo "xemu.exe loads a library that is missing"; exit 1; fi
# Its debug information (about 100 MB) stays out of the package.
llvm-strip --strip-debug "$out/xemu.exe"
# Its licence with every bundled library's (gen-license.py, as its own Windows packages carry); QEMU's alone if that fails.
# slirp and SDL3 are built from xemu's own subprojects, so pkg-config has no file for them: one each, with the version meson
# found (its log), for the version lines of the list.
pcdir="$PWD/build/kestrel-pc"; mkdir -p "$pcdir"
for dep in slirp sdl3; do
  ver=$(sed -n "s/.*Dependency $dep for host machine.* found: YES \([0-9][0-9.]*\).*/\1/p" build/meson-logs/meson-log.txt | head -1)
  [[ -n $ver ]] && printf 'Name: %s\nDescription: built from its subproject\nVersion: %s\n' "$dep" "$ver" > "$pcdir/$dep.pc"
done
if ! PKG_CONFIG=pkgconf PKG_CONFIG_PATH="$pcdir:${PKG_CONFIG_PATH:-}" python3 ./scripts/gen-license.py --platform windows > "$out/LICENSE.txt"; then
  echo "gen-license.py failed; LICENSE.txt is QEMU's licence only"
  cp LICENSE "$out/LICENSE.txt"
fi
cp COPYING "$out/COPYING.txt"
cp "$dsp_src/LICENSE" "$out/dsp56300.LICENSE.txt"
# The licence of every MSYS2 package a bundled DLL comes from (several are LGPL), from the package's own licence folder.
for dll in "$out"/*.dll; do
  pkg=$(pacman -Qqo "/clang64/bin/$(basename "$dll")" 2>/dev/null) || { echo "no package owns $(basename "$dll")"; continue; }
  name=${pkg#mingw-w64-clang-x86_64-} # its licence folder is named without the prefix
  mkdir -p "$out/licenses"
  if [[ -d "/clang64/share/licenses/$name" ]]; then
    cp -r "/clang64/share/licenses/$name" "$out/licenses/"
  else # no licence files in the package: its licence as the package names it
    pacman -Qi "$pkg" | grep -E '^(Name|Version|Licenses|URL) ' > "$out/licenses/$name.txt"
  fi
done
echo "https://github.com/$repo/tree/$rev ($tag, built with emulators/build-xemu.sh from Kestrel Lab)" > "$out/SOURCE.txt"
ls -la "$out"
du -sh "$out"
find "$out" -maxdepth 1 -type f -printf '%10s  %f\n' | sort -k2
ls "$out/licenses" 2>/dev/null || true
