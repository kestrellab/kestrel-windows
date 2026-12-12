# Builds dolphin-tool, Dolphin's command-line disc tool (GPL-2.0+, github.com/libretro/dolphin at the revision the
# Dolphin core pins), from source with Microsoft's compiler: the desktop build (not the libretro one, which turns the
# tool off) with no Qt, no NoGUI player and no tests, and only the dolphin-tool target compiled. Kestrel Lab runs it to
# shrink the player's own GameCube and Wii images to RVZ (convert) and to check them (verify). Run from a Visual Studio
# x64 developer shell. Output: build/emulators/dolphintool (dolphin-tool.exe, LICENSE.txt, SOURCE.txt).
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot/.."
$repo = 'libretro/dolphin'; $rev = '0863ee3700978e826b0d95b72d4742e537a7325b'
$src = "$root/build/src-dolphintool"
$work = "$root/build/cmake-dolphintool"
$out = "$root/build/emulators/dolphintool"
New-Item -ItemType Directory -Force $out | Out-Null

if (-not (Test-Path "$src/.git")) {
  git init -q $src
  git -C $src remote add origin "https://github.com/$repo.git"
}
git -C $src fetch -q --depth=1 origin $rev
git -C $src -c advice.detachedHead=false checkout -q --detach $rev
# The submodules the Dolphin core uses (Externals/Qt and Externals/FFmpeg-bin are prebuilt binaries: left out).
$modules = @('Externals/SFML/SFML', 'Externals/Vulkan-Headers', 'Externals/VulkanMemoryAllocator', 'Externals/bzip2/bzip2',
  'Externals/cpp-optparse/cpp-optparse', 'Externals/curl/curl', 'Externals/enet/enet', 'Externals/fmt/fmt',
  'Externals/glslang/glslang', 'Externals/imgui/imgui', 'Externals/implot/implot', 'Externals/libspng/libspng',
  'Externals/lz4/lz4', 'Externals/mGBA/mgba', 'Externals/minizip-ng/minizip-ng', 'Externals/pugixml/pugixml',
  'Externals/spirv_cross/SPIRV-Cross', 'Externals/tinygltf/tinygltf', 'Externals/xxhash/xxHash',
  'Externals/zlib-ng/zlib-ng', 'Externals/zstd/zstd', 'Externals/cpp-ipc/cpp-ipc', 'Externals/rcheevos/rcheevos',
  'Externals/cubeb/cubeb', 'Externals/hidapi/hidapi-src', 'Externals/libusb/libusb', 'Externals/watcher/watcher',
  'Externals/wil', 'Externals/miniupnpc/miniupnp', 'Externals/SDL/SDL')
git -C $src submodule update -q --init --recursive --depth 1 --jobs 8 -- @modules
if ($LASTEXITCODE -ne 0) { throw 'submodules' }

# The desktop CMake build checks LIBUSB_FOUND, which only a system libusb sets; the bundled one (Externals/libusb)
# defines the LibUSB::LibUSB target instead. Upstream's Windows build uses Visual Studio projects, not this path.
git -C $src checkout -q -- Source
# A command-line tool must never stop on a dialog: Dolphin's alerts (an ASSERT, a warning) would open a message box
# that no one sees when Kestrel Lab runs it hidden, and wait forever. They go to stderr and the tool carries on, as
# the dialog's "Ignore and continue" would (WBFS input, whose size is only an upper bound, raises one in Convert).
$main = "$src/Source/Core/DolphinTool/ToolMain.cpp"
$text = Get-Content $main -Raw
$text = $text.Replace('#include "DolphinTool/ConvertCommand.h"', "#include `"Common/MsgHandler.h`"`n#include `"DolphinTool/ConvertCommand.h`"")
$handler = "`n  Common::RegisterMsgAlertHandler([](const char* caption, const char* text, bool, Common::MsgType) {`n    fmt::print(std::cerr, `"{}: {}\n`", caption, text);`n    return true;`n  });"
$text = $text -replace '(int main\(int argc, char\* argv\[\]\)\r?\n\{)', ('$1' + $handler)
if ($text -notmatch 'RegisterMsgAlertHandler') { throw 'ToolMain.cpp: the alert handler was not added' }
Set-Content $main $text -NoNewline
Get-ChildItem "$src/Source" -Recurse -Filter CMakeLists.txt | ForEach-Object {
  $text = Get-Content $_.FullName -Raw
  if ($text -match 'LIBUSB_FOUND') { $text -replace 'LIBUSB_FOUND', 'TARGET LibUSB::LibUSB' | Set-Content $_.FullName -NoNewline; "libusb check: $($_.FullName)" }
}

$options = @('-G', 'Ninja', '-DCMAKE_BUILD_TYPE=Release', '-DCMAKE_POLICY_VERSION_MINIMUM=3.5',
  '-DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded', '-DCMAKE_POLICY_DEFAULT_CMP0091=NEW', '-DCMAKE_C_COMPILER=cl', '-DCMAKE_CXX_COMPILER=cl',
  '-DLIBRETRO=OFF', '-DENABLE_QT=OFF', '-DENABLE_NOGUI=OFF', '-DENABLE_CLI_TOOL=ON', '-DENABLE_TESTS=OFF',
  '-DUSE_DISCORD_PRESENCE=OFF', '-DENABLE_AUTOUPDATE=OFF', '-DENCODE_FRAMEDUMPS=OFF', '-DENABLE_ANALYTICS=OFF',
  '-DUSE_UPNP=OFF', '-DUSE_MGBA=OFF', '-DUSE_RETRO_ACHIEVEMENTS=OFF', '-DENABLE_LLVM=OFF')
# [[clang::musttail]] is unknown to MSVC (warning C5030), and Dolphin builds with warnings as errors. The libretro
# fork's D3D12 backend asks Common::is_uwp(), which only its libretro build defines: false here (a desktop program).
New-Item -ItemType Directory -Force $work | Out-Null
@('#pragma once', '#ifdef __cplusplus', 'namespace Common { inline bool is_uwp() { return false; } }', '#endif') | Set-Content "$work/kestrel-compat.h"
$env:CXXFLAGS = "/wd5030 /FI$work/kestrel-compat.h"
cmake -S $src -B $work @options
if ($LASTEXITCODE -ne 0) { throw 'configure' }
cmake --build $work --target dolphin-tool --parallel
if ($LASTEXITCODE -ne 0) { throw 'build' }

# Named DolphinTool.exe on Windows (dolphin-tool elsewhere); shipped as dolphin-tool.exe either way.
$exe = Get-ChildItem $work, "$src/Binary" -Recurse -Include 'DolphinTool.exe', 'dolphin-tool.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $exe) { throw 'dolphin-tool.exe not found' }
Copy-Item $exe.FullName "$out/dolphin-tool.exe"
# Any DLLs it was linked against that sit beside it (none expected with the static runtime).
Get-ChildItem $exe.DirectoryName -Filter *.dll -ErrorAction SilentlyContinue | Copy-Item -Destination $out
Copy-Item "$src/COPYING" "$out/LICENSE.txt"
"dolphin-tool from https://github.com/$repo at $rev (built by Kestrel Lab's emulators/build-dolphin-tool.ps1)" | Set-Content "$out/SOURCE.txt"
& "$out/dolphin-tool.exe" 2>&1 | Select-Object -First 5
Get-ChildItem $out | Format-Table Name, Length
# Run with no command, the tool prints its usage and returns 1; the build itself succeeded.
exit 0
