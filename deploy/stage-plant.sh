#!/usr/bin/env bash
# Builds one plant's installed copy of a release: the package's binaries and stationcheck, and the
# configuration that plant runs (every base station with the plant's overlays from
# config/stations/plants/<plant>/ applied, written by "stationcheck export"). Then replays every
# simulated cycle against that copy, so nothing is installed that fails at its plant.
# Usage: stage-plant.sh <package-dir> <plant> <dest-dir>
set -euo pipefail

package="$1"
plant="$2"
dest="$3"
stationcheck=(dotnet "$package/tools/stationcheck/stationcheck.dll")

mkdir -p "$dest"
cp -a "$package/bin" "$package/tools" "$package/VERSION" "$package/manifest.json" "$dest/"

if ! "${stationcheck[@]}" export --plant "$plant" --out "$dest" --root "$package" > "$dest/export.txt" 2>&1; then
  cat "$dest/export.txt" >&2
  echo "$plant: stationcheck could not build the plant's configuration; nothing was installed." >&2
  exit 1
fi

if ! "${stationcheck[@]}" validate --replay --root "$dest" > "$dest/replay.txt" 2>&1; then
  cat "$dest/replay.txt" >&2
  echo "$plant: the plant's configuration failed stationcheck validate --replay; nothing was installed." >&2
  exit 1
fi

result="$(tail -n 1 "$dest/replay.txt")"
jq \
  --arg result "$result" \
  --argjson stations "$(jq -s 'map({workplace, revision})' "$dest"/config/stations/base/*.json)" \
  '{plant, overlays: [.overlays[] | {workplace, changes}], stations: $stations, stationcheck: $result}' \
  "$dest/config/plant.json" > "$dest/plant.json"

echo "$plant: $result Overlays: $(jq -r '[.overlays[].workplace] | if length == 0 then "none" else join(", ") end' "$dest/plant.json")."
