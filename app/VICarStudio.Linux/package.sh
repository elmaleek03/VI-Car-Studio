#!/usr/bin/env bash
# Packs the Linux app: dist/vi-car-studio-<version>-x64.tar.gz. Run pengvin/build.sh first, and on Windows
# modloader/build-windows.ps1, whose files go into the mods for Windows; needs the .NET 8 SDK.
set -euo pipefail
here=$(cd -- "$(dirname -- "$(readlink -f -- "$0")")" && pwd)
root=$(cd -- "$here/../.." && pwd)
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$here/VICarStudio.Linux.csproj")
work=$(mktemp -d); trap 'rm -rf -- "$work"' EXIT
to=$work/vi-car-studio
dotnet publish "$here" -c Release -r linux-x64 --self-contained -p:DebugType=none -o "$to" --nologo -v q
find "$to" -type f -exec chmod 644 {} +
chmod 755 "$to/vi-car-studio" "$to/tools/vicerpf" "$to/tools/gta6ts-core" "$to/tools/libvice_city_studio.so" "$to/tools/libvice_city_studio_trainer.so"
cp -- "$here/README.md" "$here/CHANGELOG.md" "$root/LICENSE" "$root/THIRD_PARTY_NOTICES.md" "$to/"
cp -- "$root/third_party/pengvin-mod/LICENSE" "$to/LICENSE.pengvin-mod"
cp -- "$root/third_party/vicerpf/LICENSE" "$to/LICENSE.vicerpf"
chmod 644 "$to"/{README.md,CHANGELOG.md,LICENSE*,THIRD_PARTY_NOTICES.md}
# what belongs to the app: an update takes away these files only (Updating.cs)
(cd -- "$to" && find . -type f -printf '%P\n' | LC_ALL=C sort > "$work/files.txt" && echo files.txt >> "$work/files.txt" && mv -- "$work/files.txt" files.txt && chmod 644 files.txt)
mkdir -p "$root/dist"
tar -C "$work" --owner=0 --group=0 -czf "$root/dist/vi-car-studio-$version-x64.tar.gz" vi-car-studio
echo "dist/vi-car-studio-$version-x64.tar.gz"
