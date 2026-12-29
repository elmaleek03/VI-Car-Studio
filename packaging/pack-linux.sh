#!/usr/bin/env bash
# Packs the Linux app of the last commit into dist, with the tools in pengvin/bin. For release.ps1, which runs it in WSL.
# It works in a folder of WSL's own: what .NET leaves in obj on Windows isn't for Linux.
set -euo pipefail
cd -- "$(dirname -- "$(readlink -f -- "$0")")/.."
work=$(mktemp -d); trap 'rm -rf -- "$work"' EXIT
git -c safe.directory='*' archive HEAD | tar x -C "$work"
cp -r pengvin/bin "$work/pengvin/"
bash "$work/app/VICarStudio.Linux/package.sh"
mkdir -p dist
cp -- "$work"/dist/vi-car-studio-*.tar.gz dist/
