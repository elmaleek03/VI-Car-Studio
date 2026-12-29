# Builds what a mod exported for Windows holds (app/VICarStudio/Services/ModExport.cs) into pengvin/bin/windows. On Windows, with
# Rust and Visual Studio's C++ tools and CMake. -Work: where to build.
param([string]$Work = "$env:LOCALAPPDATA\vcs-win", [string]$CMake = "cmake")
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot
$cargo = if ($env:CARGO_HOME) { $env:CARGO_HOME } else { "$env:USERPROFILE\.cargo" }
# no Visual C++ runtime is needed on the PC it runs on, and the paths of this one stay out of it. The separator is 0x1f, as paths may hold spaces
$env:CARGO_ENCODED_RUSTFLAGS = @("-Ctarget-feature=+crt-static", "--remap-path-prefix=$env:USERPROFILE=home", "--remap-path-prefix=$root=vcs", "--remap-path-prefix=$cargo=cargo", "-Clink-arg=/PDBALTPATH:%_PDB%") -join [char]0x1f
$env:CARGO_TARGET_DIR = "$Work\vicerpf-static"
cargo build --release --locked --manifest-path "$root\third_party\vicerpf\Cargo.toml"
if ($LASTEXITCODE) { throw "vicerpf was not built" }
& $CMake -S "$root\modloader" -B "$Work\modloader" -A x64
& $CMake --build "$Work\modloader" --config Release
if ($LASTEXITCODE) { throw "the loader was not built" }
$to = New-Item -ItemType Directory -Force "$root\pengvin\bin\windows"
Copy-Item "$Work\vicerpf-static\release\vicerpf.exe", "$Work\modloader\Release\vicerpf_mods.dll" $to
