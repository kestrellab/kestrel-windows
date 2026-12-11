#!/usr/bin/env bash
# Builds Vita3K (PS Vita, GPL-2.0, github.com/Vita3K/Vita3K) from source at a pinned revision: MSYS2 clang64 with
# MSYS2's Qt 6, FFmpeg, OpenSSL, curl and Boost (the route of upstream's Windows ARM CI job, here on x64). No prebuilt
# library is downloaded: FFmpeg comes from MSYS2 instead of upstream's prebuilt zip (patch 0002), Discord rich
# presence (and its SDK download) is off, and the Qt translations archive upstream's CI fetches is not used.
# Patches: KESTREL_VITA3K_DATA moves all user data out of the exe folder and %APPDATA% (0001); no update check or
# compatibility-list download at start-up and the emulated HTTP module is off by default (0003).
# Kestrel Lab starts it with --frontend sdl (one app in a plain SDL window, no Qt UI) on the player's own firmware
# and games. Output: build/emulators/vita3k (Vita3K.exe, data/ and the libraries it needs, LICENSE.txt, SOURCE.txt).
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/.." && pwd)
repo=Vita3K/Vita3K
rev=fbbdf078b2c059f17e0824e44834879fcda7dbe7
src="$root/build/src-vita3k"
out="$root/build/emulators/vita3k"
git config --global --add safe.directory '*'
if [[ ! -d "$src/.git" ]]; then
  git init -q "$src"
  git -C "$src" config core.autocrlf false
  git -C "$src" remote add origin "https://github.com/$repo.git"
fi
git -C "$src" fetch -q --depth=1 origin "$rev"
git -C "$src" -c advice.detachedHead=false checkout -q --force --detach "$rev"
git -C "$src" submodule update -q --init --recursive --depth=1 --jobs 8
for patch in "$here"/patches/vita3k-*.patch; do
  [[ -e "$patch" ]] || continue
  git -C "$src" apply --ignore-whitespace "$patch"
done
cd "$src"
export CMAKE_POLICY_VERSION_MINIMUM=3.5
cmake -S . -B build -G Ninja \
  -DCMAKE_BUILD_TYPE=Release \
  -DCMAKE_C_COMPILER=clang -DCMAKE_CXX_COMPILER=clang++ \
  -DCMAKE_PREFIX_PATH=/clang64 \
  -DUSE_DISCORD_RICH_PRESENCE=OFF -DVITA3K_USE_SYSTEM_FFMPEG=ON -DBUILD_TESTING=OFF
ninja -C build -k 0 vita3k
exe=$(find build -name Vita3K.exe -path '*/bin/*' | head -1)
[[ -n "$exe" ]] || { echo "Vita3K.exe is missing"; exit 1; }
bindir=$(dirname "$exe")
rm -rf "$out" && mkdir -p "$out"
cp -R "$bindir/." "$out/"
# Qt: windeployqt (run by Vita3K's build) puts MSYS2 Qt's plugins under share/qt6; qt.conf points Qt at them.
if [[ -d "$out/share/qt6/plugins" && ! -e "$out/qt.conf" ]]; then
  printf '[Paths]\nPrefix=.\nPlugins=share/qt6/plugins\nTranslations=share/qt6/translations\n' > "$out/qt.conf"
fi
if ! find "$out" -iname qwindows.dll | grep -q .; then
  windeployqt6 --no-compiler-runtime --no-opengl-sw --verbose 0 "$out/Vita3K.exe"
fi
find "$out" -iname qwindows.dll | grep -q . || { echo "the Qt platform plugin (qwindows.dll) is missing"; exit 1; }
# The MSYS2 libraries the exe and every bundled library or plugin load, found the way ldd sees them (until none is new).
while :; do
  new=$(find "$out" -iname '*.exe' -o -iname '*.dll' | xargs -d '\n' ldd 2>/dev/null \
    | awk '/\/clang64\/bin\// { print $3 }' | sort -u \
    | while read -r dll; do [[ -e "$out/$(basename "$dll")" ]] || echo "$dll"; done)
  [[ -n "$new" ]] || break
  echo "$new" | xargs -r -I{} cp {} "$out/"
done
cp COPYING.txt "$out/LICENSE.txt"
echo "https://github.com/$repo/tree/$rev (built with emulators/build-vita3k.sh from Kestrel Lab)" > "$out/SOURCE.txt"
# Smoke test: the exe starts, prints its version and exits; its data goes to a scratch folder, not beside the exe.
smoke=$(mktemp -d)
KESTREL_VITA3K_DATA="$(cygpath -w "$smoke")" timeout 60 "$out/Vita3K.exe" --version | tee "$smoke/version.txt"
grep -q 'Vita3K' "$smoke/version.txt" || { echo "Vita3K.exe --version printed nothing"; exit 1; }
ls -A "$smoke"
[[ ! -e "$out/config.yml" ]] || { echo "Vita3K wrote config.yml beside the exe"; exit 1; }
du -sh "$out"
find "$out" -maxdepth 1 -type f -printf '%10s  %f\n' | sort -k2
find "$out" -mindepth 1 -maxdepth 1 -type d -exec du -sh {} +
