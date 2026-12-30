#!/usr/bin/env bash
# Packs what build.sh built: dist/vcs-pengvin-linux-x64.tar.gz.
set -euo pipefail
here=$(cd -- "$(dirname -- "$(readlink -f -- "$0")")" && pwd)
root=$here/..
work=$(mktemp -d); trap 'rm -rf -- "$work"' EXIT
to=$work/vcs-pengvin
mkdir -p "$to/bin" "$root/dist"
cp -r -- "$here/README.md" "$here/test" "$to/"
install -m755 "$here/vcs-pengvin" "$to/"
install -m755 "$here/bin/vicerpf" "$here/bin/libvice_city_studio.so" "$here/bin/libvice_city_studio_trainer.so" "$to/bin/"
install -m644 "$here/loader/mod.toml" "$root/data/names.txt" "$to/bin/"
install -Dm644 "$here/trainer/mod.toml" "$to/bin/trainer/mod.toml"
install -m644 "$root/LICENSE" "$root/THIRD_PARTY_NOTICES.md" "$to/"
install -m644 "$root/third_party/pengvin-mod/LICENSE" "$to/LICENSE.pengvin-mod"
install -m644 "$root/third_party/vicerpf/LICENSE" "$to/LICENSE.vicerpf"
tar -C "$work" -czf "$root/dist/vcs-pengvin-linux-x64.tar.gz" vcs-pengvin
echo "dist/vcs-pengvin-linux-x64.tar.gz"
