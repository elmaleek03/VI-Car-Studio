#!/usr/bin/env bash
# run.sh <game folder> <empty folder> [files|vehicles|window|convert|newcar|kn5|parts|pieces|tuning|livery|export]: everything is written to the second one; the game folder is only read.
# files: the editors and mods; vehicles: the vehicles, drawn without a display; window: the same in a real window.
# convert: a car model made into a mod for a car of the game; newcar: the same as a new car; kn5: the same from an Assetto Corsa pack, not installed. Convert copies packs.rpf (4.8 GB) and deletes it again.
# parts: the Part Editor used on a car of the game, saved and read back; pieces: a model of one's own cut up, the doors, and the lamps at night.
# tuning: the Car Tuning Shop: runs, sound, sliders and backfire, saved and read back.
# livery: the Livery Editor: pictures, the template, a shop livery and window stickers, built, saved and read back.
# blender: a car exported, edited in Blender and put back; BLENDER: the program (4.5 was used), BLENDER_LIBS: folders of libraries it lacks.
# export: the files to share made of the finished mod in the folder MOD; needs no game (any folder will do).
# LIST=<list.txt of an earlier run's studio/work/files> saves making the list of files again.
set -euo pipefail
here=$(cd -- "$(dirname -- "$(readlink -f -- "$0")")" && pwd)
game=$(readlink -f -- "$1"); out=$(realpath -m -- "$2")
[ ! -e "$out" ] || [ -z "$(ls -A "$out")" ] || { echo "$out is not empty" >&2; exit 2; }
mkdir -p "$out/config/PengVIn" "$out/data/PengVIn/mods" "$out/shots"
printf 'game = "%s"\n\n[title]\nskip = true\n' "$game" > "$out/config/PengVIn/config.toml"
[ -z "${LIST:-}" ] || { mkdir -p "$out/studio/work/files"; cp -p -- "$LIST" "$out/studio/work/files/list.txt"; }
export XDG_CONFIG_HOME=$out/config XDG_DATA_HOME=$out/data VCS_DATA=$out/studio VCS_DOCUMENTS=$out/documents
dotnet run --project "$here" -c Release ${NOBUILD:+--no-build} ${TOOLS:+-p:Tools=$TOOLS} -- "$out" "$here/../ViceCityStudio/Services" "${3:-files}"
