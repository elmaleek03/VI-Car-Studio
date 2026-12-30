# Builds both apps on this PC and publishes them as a release on GitHub, with the newest entry of CHANGELOG.md as its text.
#
#   powershell -ExecutionPolicy Bypass -File packaging\release.ps1 [-Built] [-Repository owner/name]
#
# The version is the one in VICarStudio.csproj. Everything has to be committed and pushed to main first: the release is of that commit.
# Needs what build.ps1 needs, gh (logged in), and WSL with the .NET 8 SDK. With Rust in WSL too, the Linux tools are built there; without
# it, those in pengvin\bin are used as they are.
# -Built publishes the packages that are in dist already.
param([switch]$Built, [string]$Repository = 'elmaleek03/VI-Car-Studio')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
Set-Location $root
function Test-Exit([string]$What) { if ($LASTEXITCODE -ne 0) { throw "$What failed ($LASTEXITCODE)" } }
function Read-Version([string]$File) { ([regex]'<Version>(.*?)</Version>').Match([IO.File]::ReadAllText("$root\$File")).Groups[1].Value }

$version = Read-Version 'app\VICarStudio\VICarStudio.csproj'
$linux = Read-Version 'app\VICarStudio.Linux\VICarStudio.Linux.csproj'
$tag = "v$version"
$log = [IO.File]::ReadAllText("$root\CHANGELOG.md").Replace("`r`n", "`n")
if (($linux -split '-')[0] -ne $version) { throw "The Linux app is $linux, the Windows app $version" }
if (-not $log.StartsWith("## VICS $version ")) { throw "CHANGELOG.md doesn't start with VICS $version" }
if (git status --porcelain) { throw 'There are changes that are not committed' }
$commit = git rev-parse HEAD
$there = gh api "repos/$Repository/commits/main" -q .sha; Test-Exit 'Asking GitHub for main'
if ($there -ne $commit) { throw "main on GitHub is at $there, this PC at $($commit): push first" }
if ((gh release list -R $Repository --json tagName -q '.[].tagName') -contains $tag) { throw "$tag is released already" }

$setup = "$root\dist\VICS - VI Car Studio Setup.exe"
$package = "$root\dist\vi-car-studio-$linux-x64.tar.gz"
if (-not $Built) {
    # the game's side of the car trainer before both: PengVIn's trainer carries it
    Push-Location "$root\gamelink"
    cargo build --release --locked --config "target.x86_64-pc-windows-msvc.rustflags=['--remap-path-prefix=$env:USERPROFILE=C:\src']"; Test-Exit 'Building gamelink'
    Pop-Location
    # the Linux tools then: the Windows app carries the loader of PengVIn, for a mod as one .so
    wsl -e bash -lc 'command -v cargo' | Out-Null
    if ($LASTEXITCODE -eq 0) { wsl -e bash -lc 'pengvin/build.sh && pengvin/build.sh test'; Test-Exit 'Building the Linux tools' }
    else { Write-Host "No Rust in WSL: the Linux tools of $((Get-Item "$root\pengvin\bin\vicerpf").LastWriteTime) are used" }
    & "$PSScriptRoot\build.ps1" -Test
    & "$root\modloader\test\run.ps1"; Test-Exit 'The test of the mod loader'
    New-Item -ItemType Directory -Force "$root\pengvin\bin\windows" | Out-Null
    Copy-Item "$root\third_party\vicerpf\target\release\vicerpf.exe", "$root\modloader\build\Release\vicerpf_mods.dll" "$root\pengvin\bin\windows"
    wsl -e bash packaging/pack-linux.sh
    Test-Exit 'Packing the Linux app'
}

# a name without spaces, as GitHub changes them; the app takes the file whose name ends in Setup.exe (Services/Updates.cs)
$out = "$PSScriptRoot\out\release-$version"
if (Test-Path $out) { Remove-Item -Recurse -Force $out }
New-Item -ItemType Directory $out | Out-Null
Copy-Item $setup "$out\VI-Car-Studio-$version-Setup.exe"
Copy-Item $package $out
$sums = (Get-ChildItem $out -File | ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower())  $($_.Name)" }) -join "`n"
$plain = New-Object Text.UTF8Encoding $false
[IO.File]::WriteAllText("$out\SHA256SUMS", "$sums`n", $plain)
$entry = ($log.Substring($log.IndexOf("`n") + 1) -split "(?m)^## ")[0].Trim().Replace('](docs/', "](https://github.com/$Repository/blob/$tag/docs/")
$notes = "$PSScriptRoot\out\notes-$version.md"
$fence = '`' * 3
[IO.File]::WriteAllText($notes, (@($entry, '', '**Checksums (SHA-256)**', '', $fence, $sums, $fence, '') -join "`n"), $plain)

# a draft until every file is there, so that nobody gets half a release
gh release create $tag "$out\VI-Car-Studio-$version-Setup.exe" "$out\$(Split-Path $package -Leaf)" "$out\SHA256SUMS" -R $Repository --target $commit --draft --title "VICS $version" --notes-file $notes
Test-Exit 'Making the release'
gh release edit $tag -R $Repository --draft=false; Test-Exit 'Publishing the release'
