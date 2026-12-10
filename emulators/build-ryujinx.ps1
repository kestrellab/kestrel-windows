# Builds Ryujinx (Nintendo Switch, MIT, the Ryubing project at git.ryujinx.app) from source at a pinned revision,
# the way its own release workflow does (dotnet publish, self-contained, win-x64), with the update checker compiled
# out (DISABLE_UPDATER). Its .NET libraries come from NuGet, as Kestrel Lab's own do. The patch adds a windowless
# firmware install for Kestrel Lab, turns Discord presence and the log console off by default, and stops the
# controller-database download at start. Kestrel Lab starts it as a separate program on the player's own games and
# keys. Output: build/emulators/ryujinx (Ryujinx.exe and its files, LICENSE, SOURCE.txt).
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot/.."
$url = 'https://git.ryujinx.app/ryubing/ryujinx.git'
$rev = 'c2c26dee1a1af592e254baecc0bb7322b2f31ca8'
$src = "$root/build/src-ryujinx"
$out = "$root/build/emulators/ryujinx"
if (-not (Test-Path "$src/.git")) {
  git init -q $src
  git -C $src config core.autocrlf false
  git -C $src remote add origin $url
}
git -C $src fetch -q --depth=1 origin $rev
if ($LASTEXITCODE -ne 0) { throw 'fetch' }
git -C $src -c advice.detachedHead=false checkout -q --force --detach $rev
if ($LASTEXITCODE -ne 0) { throw 'checkout' }
foreach ($patch in Get-ChildItem "$PSScriptRoot/patches/ryujinx-*.patch" | Sort-Object Name) {
  git -C $src apply --ignore-whitespace $patch.FullName
  if ($LASTEXITCODE -ne 0) { throw "patch $($patch.Name)" }
}
Push-Location $src
dotnet publish -c Release -r win-x64 -o "$src/publish" -p:Version=1.3.0-kestrel -p:SourceRevisionId=$($rev.Substring(0, 7)) `
  -p:DebugType=embedded -p:ExtraDefineConstants=DISABLE_UPDATER src/Ryujinx --self-contained
if ($LASTEXITCODE -ne 0) { throw 'build' }
Pop-Location
$exe = "$src/publish/Ryujinx.exe"
if (-not (Test-Path $exe)) { throw 'Ryujinx.exe is missing' }
if (Test-Path $out) { Remove-Item -Recurse -Force $out }
New-Item -ItemType Directory -Force $out | Out-Null
Copy-Item "$src/publish/*" $out -Recurse
Copy-Item "$src/LICENSE.txt" "$out/LICENSE.txt"
Copy-Item "$src/distribution/legal/THIRDPARTY.md" "$out/THIRDPARTY.md"
"$url (Ryubing) at $rev, with emulators/patches/ryujinx-*.patch from Kestrel Lab" | Set-Content "$out/SOURCE.txt"
# A quick check that the windowless installer answers (no firmware: exit code 2).
$p = Start-Process -FilePath $exe -ArgumentList '--kestrel-install-firmware', "$env:RUNNER_TEMP\no-firmware.zip", '-r', "$env:RUNNER_TEMP\ryujinx-check" -PassThru -NoNewWindow
if (-not $p.WaitForExit(120000)) { $p.Kill(); throw 'the windowless firmware install did not exit within 2 minutes' }
Write-Host "firmware check exit code: $($p.ExitCode)"
if ($p.ExitCode -ne 2) { throw 'the windowless firmware install did not answer as expected' }
Get-ChildItem $out | Measure-Object -Sum Length | ForEach-Object { "{0} files, {1:N0} MB" -f $_.Count, ($_.Sum / 1MB) }
