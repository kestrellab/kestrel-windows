#!/usr/bin/env bash
# Builds Vita3K (PS Vita, GPL-2.0, github.com/Vita3K/Vita3K) from source at a pinned revision: MSYS2 clang64 with
# MSYS2's Qt 6, OpenSSL, curl and Boost (the route of upstream's Windows ARM CI job, here on x64), and FFmpeg 7.1.2
# built from source (upstream downloads it prebuilt; patch 0002 points the build at the one built here). No prebuilt
# library is downloaded: Discord rich presence (and its SDK download) is off, and the Qt translations archive
# upstream's CI fetches is not used. Patches: KESTREL_VITA3K_DATA moves all user data out of the exe folder and
# %APPDATA% (0001); no update check or compatibility-list download at start-up and the emulated HTTP module is off by
# default (0003); a missing include for clang 23's libc++ (0004).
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
# FFmpeg: upstream links static FFmpeg 7.1.2 libraries (prebuilt by Vita3K/ffmpeg-core with vcpkg) and reads FFmpeg's
# internal AAC decoder struct through the headers ffmpeg-core ships, so the same FFmpeg release is built here from
# source with ffmpeg-core's options (only the decoders, demuxers and parsers Vita3K uses), then linked in statically.
ffrev=f893221c8d89cb798b829bebe71d55e1a3f242fd # n7.1.2
ffsrc="$root/build/src-ffmpeg-vita3k"
ffout="$root/build/ffmpeg-vita3k"
if [[ ! -d "$ffsrc/.git" ]]; then
  git init -q "$ffsrc"
  git -C "$ffsrc" config core.autocrlf false
  git -C "$ffsrc" remote add origin https://github.com/FFmpeg/FFmpeg.git
fi
git -C "$ffsrc" fetch -q --depth=1 origin "$ffrev"
git -C "$ffsrc" -c advice.detachedHead=false checkout -q --force --detach "$ffrev"
rm -rf "$ffout" && mkdir -p "$ffout/build"
(cd "$ffout/build" && "$ffsrc/configure" --prefix="$ffout" \
  --target-os=mingw32 --arch=x86_64 --cc=clang --cxx=clang++ --ar=llvm-ar --nm=llvm-nm --ranlib=llvm-ranlib \
  --strip=llvm-strip --enable-static --disable-shared --disable-programs --disable-doc --disable-debug \
  --enable-pic --enable-runtime-cpudetect --disable-autodetect --enable-w32threads --disable-network \
  --disable-avdevice --disable-postproc --disable-everything \
  --enable-decoder=aac,aac_latm,atrac3,atrac3p,atrac9,mp3,pcm_s16le,pcm_s8,h264,mpeg4,mpeg2video,mjpeg,mjpegb \
  --enable-encoder=pcm_s16le,ffv1,mpeg4,mjpeg --enable-muxer=avi \
  --enable-demuxer=h264,m4v,mp3,mpegvideo,mpegps,mjpeg,mov,avi,aac,pmp,oma,pcm_s16le,pcm_s8,wav \
  --enable-parser=h264,mpeg4video,mpegaudio,mpegvideo,mjpeg,aac,aac_latm \
  --enable-protocol=file --enable-bsf=mjpeg2jpeg)
make -C "$ffout/build" -j"$(nproc)" install
cd "$src"
export CMAKE_POLICY_VERSION_MINIMUM=3.5
cmake -S . -B build -G Ninja \
  -DCMAKE_BUILD_TYPE=Release \
  -DCMAKE_C_COMPILER=clang -DCMAKE_CXX_COMPILER=clang++ \
  -DCMAKE_PREFIX_PATH=/clang64 \
  -DUSE_DISCORD_RICH_PRESENCE=OFF -DVITA3K_FFMPEG_LIB_DIR="$(cygpath -m "$ffout/lib")" -DBUILD_TESTING=OFF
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
# Left out: Qt Multimedia's FFmpeg backend (only the Qt UI's theme music uses Qt Multimedia; the backend brings
# MSYS2's whole FFmpeg 9 with its codecs, about 150 MB) and the GLib network-information plugin.
rm -rf "$out/share/qt6/plugins/multimedia" "$out/share/qt6/plugins/networkinformation/qglib.dll"
rmdir "$out/translations" 2>/dev/null || true
# windeployqt copied every library the deployed plugins load; start again from what is still there.
find "$out" -maxdepth 1 -iname '*.dll' -delete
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
