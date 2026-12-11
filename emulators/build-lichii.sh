#!/usr/bin/env bash
# Builds Lichii (Nintendo Switch 2, GPL-3.0-or-later, github.com/zortos293/Lichii, an experimental fork of Eden,
# yuzu and Sudachi) from source at a pinned revision: MSYS2 clang64 with MSYS2's SDL 3, FFmpeg, OpenSSL and Boost,
# the command-line frontend only (lichii-cmd: one game in an SDL window, no Qt). Left out: web services, rooms, the
# update checker, Discord, and the optional frame-generation / DLSS add-ons; no prebuilt library is downloaded (the
# bundled SDL, FFmpeg, OpenSSL and sirit options are off). Online play stays off: Lichii starts in airplane mode and
# its Nextendo redirect is off by default. Kestrel Lab starts it on the player's own games, keys and firmware.
# Output: build/emulators/lichii (lichii-cmd.exe and the libraries it needs, LICENSE.txt, SOURCE.txt).
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/.." && pwd)
repo=zortos293/Lichii
rev=4c0e80cc9aa08c643a92ddb6eb5ec3df748049df
src="$root/build/src-lichii"
out="$root/build/emulators/lichii"
git config --global --add safe.directory '*'
if [[ ! -d "$src/.git" ]]; then
  git init -q "$src"
  git -C "$src" config core.autocrlf false
  git -C "$src" remote add origin "https://github.com/$repo.git"
fi
git -C "$src" fetch -q --depth=1 origin "$rev"
git -C "$src" -c advice.detachedHead=false checkout -q --force --detach "$rev"
for patch in "$here"/patches/lichii-*.patch; do
  [[ -e "$patch" ]] || continue
  git -C "$src" apply --ignore-whitespace "$patch"
done
cd "$src"
cmake -S . -B build -G Ninja \
  -DCMAKE_BUILD_TYPE=Release \
  -DCMAKE_C_COMPILER=clang -DCMAKE_CXX_COMPILER=clang++ \
  -DCMAKE_PREFIX_PATH=/clang64 \
  -DENABLE_QT=OFF -DLICHII_CMD=ON \
  -DENABLE_WEB_SERVICE=OFF -DENABLE_UPDATE_CHECKER=OFF -DUSE_DISCORD_PRESENCE=OFF \
  -DLICHII_ROOM=OFF -DLICHII_ROOM_STANDALONE=OFF -DLICHII_TESTS=OFF -DENABLE_WERROR=OFF \
  -DENABLE_LSFG=OFF -DENABLE_RESHADE=OFF -DENABLE_FLYHIGH=OFF -DENABLE_NVIDIA_DLSS=OFF \
  -DLICHII_USE_BUNDLED_SDL3=OFF -DLICHII_USE_BUNDLED_FFMPEG=OFF -DLICHII_USE_BUNDLED_OPENSSL=OFF \
  -DLICHII_USE_BUNDLED_SIRIT=OFF -DLICHII_DISABLE_LLVM=ON -DLICHII_CRASH_DUMPS=OFF
ninja -C build lichii-cmd
# The lichii-cmd target is named eden-cli.exe upstream (it is an Eden fork); Kestrel Lab runs it as lichii-cmd.exe.
exe=$(find build/bin \( -name 'lichii-cmd.exe' -o -name 'eden-cli.exe' \) | head -1)
[[ -n "$exe" ]] || { echo "lichii-cmd.exe (eden-cli.exe) is missing"; exit 1; }
rm -rf "$out" && mkdir -p "$out"
cp "$exe" "$out/lichii-cmd.exe"
# The MSYS2 libraries it loads, found the way ldd sees them.
ldd "$exe" | awk '/\/clang64\/bin\// { print $3 }' | sort -u | xargs -r -I{} cp {} "$out/"
cp LICENSE.txt "$out/LICENSE.txt"
echo "https://github.com/$repo/tree/$rev (built with emulators/build-lichii.sh from Kestrel Lab)" > "$out/SOURCE.txt"
ls -la "$out"
"$out/lichii-cmd.exe" --version || true
