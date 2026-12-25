#!/usr/bin/env bash
# Checks the installed loader without starting the game: see vcs_check.rs.
#   run.sh <PengVIn's source, a copy it may add an example to> <game folder> <mods folder>
# Needs what PengVIn needs to build (Rust, a C compiler, glslang).
set -euo pipefail
[ $# -eq 3 ] || { sed -n '2,4p' "$0"; exit 2; }
here=$(cd -- "$(dirname -- "$0")" && pwd)
runtime=$1/crates/pengvin-runtime
mkdir -p "$runtime/examples"
cp -- "$here/vcs_check.rs" "$runtime/examples/"
grep -q '^\[dev-dependencies\]' "$runtime/Cargo.toml" || printf '\n[dev-dependencies]\ntracing-subscriber = "0.3"\n' >> "$runtime/Cargo.toml"
cargo build --manifest-path "$1/Cargo.toml" -p pengvin-runtime --example vcs_check
"${CARGO_TARGET_DIR:-$1/target}/debug/examples/vcs_check" "$2" "$3"
VCS_CHECK_BROKEN=1 "${CARGO_TARGET_DIR:-$1/target}/debug/examples/vcs_check" "$2" "$3"
