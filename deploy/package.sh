#!/usr/bin/env bash
# Builds the release package station-terminal-<version>.zip: the terminal and both servers,
# stationcheck, and config/. The base stations and every plant's overlays must pass
# stationcheck validate --replay before anything is zipped.
# Usage: package.sh <version> <build-dir> <out-dir>
#   <build-dir> holds StationTerminal.*/bin/Release/net462 from "dotnet build -c Release"
#   (in CI: the release-binaries artifact; locally: src).
set -euo pipefail

cd "$(git rev-parse --show-toplevel)"
version="$1"
build="$(cd "$2" && pwd)"
mkdir -p "$3"
out="$(cd "$3" && pwd)"

if ! [[ "$version" =~ ^v[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
  echo "A release version looks like v1.2.0, not '$version'." >&2
  exit 2
fi

name="station-terminal-$version"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
stage="$work/$name"
mkdir -p "$stage/bin"

copy_binaries() {
  local project="$1" target="$2"
  local dir="$build/$project/bin/Release/net462"
  if [ ! -f "$dir/$project.exe" ]; then
    echo "Missing $dir/$project.exe; build the solution with -c Release first." >&2
    exit 1
  fi
  cp -a "$dir" "$stage/bin/$target"
}
copy_binaries StationTerminal.Terminal terminal
copy_binaries StationTerminal.WorkflowServer workflow-server
copy_binaries StationTerminal.DeviceServer device-server

dotnet publish tools/StationTerminal.StationCheck -c Release -o "$stage/tools/stationcheck" -p:UseAppHost=false -v q --nologo > "$work/publish.log" 2>&1 \
  || { cat "$work/publish.log" >&2; exit 1; }
cp -a config "$stage/config"
echo "$version" > "$stage/VERSION"

overlays() {
  local file
  for file in config/stations/plants/*/*.json; do
    [ -f "$file" ] || continue
    jq -c --arg plant "$(basename "$(dirname "$file")")" '{plant: $plant, workplace, note}' "$file"
  done | jq -s .
}

jq -n \
  --arg version "$version" \
  --arg commit "$(git rev-parse HEAD)" \
  --arg built "$(date -u +%Y-%m-%dT%H:%M:%SZ)" \
  --argjson stations "$(jq -s 'map({workplace, revision, description})' config/stations/base/*.json)" \
  --argjson overlays "$(overlays)" \
  --argjson rings "$(jq .rings deploy/rings.json)" \
  '{product: "station-terminal", version: $version, commit: $commit, builtAtUtc: $built, stations: $stations, plantOverlays: $overlays, rings: $rings}' \
  > "$stage/manifest.json"

echo "Checking $name before packaging:"
# Every plant with overlays must belong to a ring, or its overlay would never be installed.
for dir in config/stations/plants/*/; do
  [ -d "$dir" ] || continue
  plant="$(basename "$dir")"
  if ! jq -e --arg plant "$plant" 'any(.rings[].plants[]; . == $plant)' deploy/rings.json > /dev/null; then
    echo "Plant $plant has overlays in config/stations/plants but is in no ring of deploy/rings.json." >&2
    exit 1
  fi
done
if ! dotnet "$stage/tools/stationcheck/stationcheck.dll" validate --replay --root "$stage" > "$work/validate.txt" 2>&1; then
  cat "$work/validate.txt" >&2
  echo "Not packaged: stationcheck validate --replay failed." >&2
  exit 1
fi
tail -n 1 "$work/validate.txt"
for plant in $(jq -r '.rings[].plants[]' deploy/rings.json); do
  bash deploy/stage-plant.sh "$stage" "$plant" "$work/check/$plant"
done
(cd "$work" && zip -qr "$out/$name.zip" "$name")
(cd "$out" && sha256sum "$name.zip" > "$name.zip.sha256")
cp "$stage/manifest.json" "$out/$name.manifest.json"
echo "Packaged $out/$name.zip ($(du -h "$out/$name.zip" | cut -f1)), commit $(git rev-parse --short HEAD)."
