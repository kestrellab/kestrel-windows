# Builds Xenia Canary (Xbox 360, BSD-3-Clause, github.com/xenia-canary/xenia-canary) from source at a pinned
# revision, the way its own Windows CI does (xenia-build.py, Visual Studio). Kestrel Lab starts it as a separate
# program on the player's own games; it gets no network access from Kestrel Lab (Discord presence is switched off
# on its command line). Output: build/emulators/xenia (xenia_canary.exe, LICENSE, SOURCE.txt).
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot/.."
$repo = 'xenia-canary/xenia-canary'
$rev = '47c5fe5dc793e91ad6dc0f319a50705bae994b6b'
$src = "$root/build/src-xenia"
$out = "$root/build/emulators/xenia"
if (-not (Test-Path "$src/.git")) {
  git init -q $src
  git -C $src remote add origin "https://github.com/$repo.git"
}
git -C $src fetch -q --depth=1 origin $rev
git -C $src -c advice.detachedHead=false checkout -q --detach $rev
if ($LASTEXITCODE -ne 0) { throw 'checkout' }
# Every submodule but the ARM64 assembler (as upstream's CI).
Push-Location $src
$modules = (Select-String -CaseSensitive '(?<=path = )(?!third_party\/xbyak_aarch64).+' .gitmodules).Matches.Value
git submodule update --init --depth=1 -j $env:NUMBER_OF_PROCESSORS $modules
if ($LASTEXITCODE -ne 0) { throw 'submodules' }
python xenia-build.py build --config=Release --target=xenia-app
if ($LASTEXITCODE -ne 0) { throw 'build' }
Pop-Location
$exe = "$src/build/bin/Windows/Release/xenia_canary.exe"
if (-not (Test-Path $exe) -or (Get-Item $exe).Length -le 100000) { throw 'xenia_canary.exe is missing or too small' }
New-Item -ItemType Directory -Force $out | Out-Null
Copy-Item $exe $out
Copy-Item "$src/LICENSE" "$out/LICENSE.txt"
"https://github.com/$repo/tree/$rev" | Set-Content "$out/SOURCE.txt"
Get-ChildItem $out | Format-Table Name, Length
