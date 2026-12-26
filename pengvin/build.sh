#!/usr/bin/env bash
# Builds the tools of vcs-pengvin and of the Linux app into pengvin/bin. Needs Rust and a C compiler.
set -euo pipefail
root=$(cd -- "$(dirname -- "$(readlink -f -- "$0")")/.." && pwd)
target=${CARGO_TARGET_DIR:-$root/pengvin/target}
# the paths of this computer stay out of what is shared
export RUSTFLAGS="${RUSTFLAGS:-} --remap-path-prefix=${CARGO_HOME:-$HOME/.cargo}=cargo --remap-path-prefix=$root=vcs --remap-path-prefix=$HOME=home"
CARGO_TARGET_DIR=$target/vicerpf cargo build --release --locked --manifest-path "$root/third_party/vicerpf/Cargo.toml"
CARGO_TARGET_DIR=$target/loader cargo build --release --locked --manifest-path "$root/pengvin/loader/Cargo.toml"
CARGO_TARGET_DIR=$target/backend cargo build --release --locked --manifest-path "$root/backend/Cargo.toml"
mkdir -p "$root/pengvin/bin"
install -m755 "$target/vicerpf/release/vicerpf" "$target/loader/release/libvice_city_studio.so" "$target/backend/release/gta6ts-core" "$root/pengvin/bin/"
echo "Built. Next: pengvin/vcs-pengvin setup"
