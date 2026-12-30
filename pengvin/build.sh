#!/usr/bin/env bash
# Builds the tools of vcs-pengvin and of the Linux app into pengvin/bin. Needs Rust and a C compiler.
# build.sh test: runs their tests, with what a build before it left.
set -euo pipefail
root=$(cd -- "$(dirname -- "$(readlink -f -- "$0")")/.." && pwd)
target=${CARGO_TARGET_DIR:-$root/pengvin/target}
# the paths of this computer stay out of what is shared
export RUSTFLAGS="${RUSTFLAGS:-} --remap-path-prefix=${CARGO_HOME:-$HOME/.cargo}=cargo --remap-path-prefix=$root=vcs --remap-path-prefix=$HOME=home"
# the car trainer carries the game's side of it, a Windows DLL that Rust makes anywhere
if [ ! -f "$root/gamelink/target/x86_64-pc-windows-msvc/release/vcs_gamelink.dll" ]; then
    echo "gamelink isn't built. On Windows packaging/build.ps1 does it. Here: rustup target add x86_64-pc-windows-msvc, then in gamelink: env -u RUSTFLAGS cargo build --release --locked" >&2
    exit 1
fi
do=build
[ "${1:-}" != test ] || do=test
CARGO_TARGET_DIR=$target/vicerpf cargo $do --release --locked --manifest-path "$root/third_party/vicerpf/Cargo.toml"
CARGO_TARGET_DIR=$target/loader cargo $do --release --locked --manifest-path "$root/pengvin/loader/Cargo.toml"
CARGO_TARGET_DIR=$target/trainer cargo $do --release --locked --manifest-path "$root/pengvin/trainer/Cargo.toml"
CARGO_TARGET_DIR=$target/backend cargo $do --release --locked --manifest-path "$root/backend/Cargo.toml"
[ $do = build ] || exit 0
mkdir -p "$root/pengvin/bin"
install -m755 "$target/vicerpf/release/vicerpf" "$target/loader/release/libvice_city_studio.so" "$target/trainer/release/libvice_city_studio_trainer.so" "$target/backend/release/gta6ts-core" "$root/pengvin/bin/"
echo "Built. Next: pengvin/vcs-pengvin setup"
