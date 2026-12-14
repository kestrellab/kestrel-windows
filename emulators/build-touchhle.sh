#!/usr/bin/env bash
# Builds touchHLE as iDared 32bit ships it (github.com/iDared32bit-emu/iDared32bit, MPL-2.0; old iPhone OS 2-4 apps and
# games) from source at its v1.6.0 release, the App Store build, so the PC, Android and iPhone apps run the same
# emulator. Rust (MSVC) with its bundled SDL2 fork; its crates are fetched as source at the versions its Cargo.lock pins.
# It runs as a program of its own beside Kestrel Lab (not inside it). Kestrel Lab starts it on the player's own
# unencrypted .ipa or .app with the working folder set to the player's data, where touchHLE keeps Saves and Options.txt;
# its dylibs and fonts are found beside touchHLE.exe (touchhle-0001). No games are downloaded or included.
# Guest libraries (32-bit ARM code that the emulated CPU runs):
#   libz, libsqlite3, libxml2: built from source by build-touchhle-guest-libs.sh, read from build/touchhle-guest.
#   libstdc++.6.0.9 and libgcc_s.1: taken as they are from the emulator's source (from Apple's iPhoneOS 4.0 SDK, GPL v2
#   or later; they can't practically be rebuilt). The owner allowed them with their licences and a copy of their
#   source, kept at github.com/kestrellab/kestrel-third-party-source.
# Output: build/emulators/touchhle (touchHLE.exe, dylibs, fonts, default options, licences, SOURCE.txt).
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/.." && pwd)
repo=iDared32bit-emu/iDared32bit
tag=v1.6.0
rev=343b16d607859b9e35c6f89c49e4ea9bd1e38566
src="$root/build/src-touchhle"
guest="$root/build/touchhle-guest"
out="$root/build/emulators/touchhle"
git config --global --add safe.directory '*'
for lib in libz.1.2.3.dylib libsqlite3.dylib libxml2.2.dylib; do
  [[ -s "$guest/$lib" ]] || { echo "$guest/$lib is missing: run build-touchhle-guest-libs.sh first"; exit 1; }
done
if [[ ! -d "$src/.git" ]]; then
  git init -q "$src"
  git -C "$src" config core.autocrlf false
  git -C "$src" remote add origin "https://github.com/$repo.git"
fi
git -C "$src" fetch -q --depth=1 origin "$rev"
git -C "$src" -c advice.detachedHead=false checkout -q --force --detach "$rev"
git -C "$src" submodule update -q --init --depth=1 --recursive
for patch in "$here"/patches/touchhle-*.patch; do
  [[ -e "$patch" ]] || continue
  git -C "$src" apply --ignore-whitespace "$patch"
done
# Git Bash's own /usr/bin/link would be found before Visual Studio's linker: name Visual Studio's.
if [[ -n "${VCToolsInstallDir:-}" ]]; then
  export CARGO_TARGET_X86_64_PC_WINDOWS_MSVC_LINKER="${VCToolsInstallDir}bin\\Hostx64\\x64\\link.exe"
fi
(cd "$src" && cargo build --release --locked --bin touchHLE)
rm -rf "$out" && mkdir -p "$out/dylibs" "$out/fonts" "$out/licenses"
cp "$src/target/release/touchHLE.exe" "$out/"
cp "$src/touchHLE_default_options.txt" "$src/OPTIONS_HELP.txt" "$out/"
cp "$src/fonts/"* "$out/fonts/"
# Apple's two, with their licences and the guide to where each came from.
cp "$src/dylibs/libstdc++.6.0.9.dylib" "$src/dylibs/libgcc_s.1.dylib" "$out/dylibs/"
cp "$src/dylibs/COPYING.libstdcxx" "$src/dylibs/COPYING.libgcc" "$src/dylibs/README.md" "$out/dylibs/"
cp "$guest/"*.dylib "$guest/"COPYING.* "$out/dylibs/"
cp "$guest/SOURCE.txt" "$out/dylibs/SOURCE-built-here.txt"
cp "$src/LICENSE" "$out/LICENSE.txt"
cp "$src/src/licenses/"* "$out/licenses/"
[[ -f "$out/touchHLE.exe" ]] || { echo "touchHLE.exe is missing"; exit 1; }
cat > "$out/SOURCE.txt" <<EOF
touchHLE as iDared 32bit $tag ships it: https://github.com/$repo/tree/$rev
MPL-2.0 (LICENSE.txt). touchHLE (c) touchHLE project contributors; iDared 32bit (c) iDared 32bit project contributors.
Kestrel Lab's changes: emulators/patches/touchhle-*.patch in https://github.com/kestrellab/kestrel-windows
The iDared 32bit name, logo and icon are not used.

Guest libraries in dylibs/:
  libz.1.2.3.dylib, libsqlite3.dylib, libxml2.2.dylib: built from source by Kestrel Lab (SOURCE-built-here.txt).
  libstdc++.6.0.9.dylib (GPL v2 or later, COPYING.libstdcxx): Apple's libstdcxx-39,
    https://github.com/apple-oss-distributions/libstdcxx/tree/libstdcxx-39
  libgcc_s.1.dylib (GPL v2 or later, COPYING.libgcc): Apple's gcc-5664,
    https://github.com/apple-oss-distributions/gcc/tree/gcc-5664
  Kestrel Lab keeps a copy of both sources (libstdcxx-39.tar.gz, gcc-5664.tar.gz):
    https://github.com/kestrellab/kestrel-third-party-source/releases/tag/touchhle-guest-libs
EOF
ls -la "$out" "$out/dylibs"
