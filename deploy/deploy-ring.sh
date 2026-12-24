#!/usr/bin/env bash
# Installs a release package on every plant of one ring and replays each plant's simulated
# cycles against its installed copy. "Installing" is simulated: one folder per plant,
# <installs>/<ring>/<plant>/releases/<version>, and a "current" file naming the active version.
# Usage: deploy-ring.sh <ring> <station-terminal-vX.Y.Z.zip> <installs-dir>
# Optional environment: ACTION (deploy or rollback), REASON, PREVIOUS_VERSION, and the
# GITHUB_* variables Actions sets, which go into the rollout record.
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
ring="$1"
zip="$2"
installs="$3"
action="${ACTION:-deploy}"

plants="$(jq -r --arg ring "$ring" '.rings[] | select(.name == $ring) | .plants[]' "$here/rings.json")"
if [ -z "$plants" ]; then
  echo "Ring '$ring' is not in deploy/rings.json." >&2
  exit 2
fi

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
unzip -q "$zip" -d "$work"
package="$(find "$work" -mindepth 1 -maxdepth 1 -type d | head -n 1)"
version="$(cat "$package/VERSION")"
commit="$(jq -r .commit "$package/manifest.json")"
ring_dir="$installs/$ring"
mkdir -p "$ring_dir"

echo "$action $version to ring $ring: $(echo "$plants" | tr '\n' ' ')"
records="$work/records.jsonl"
: > "$records"
for plant in $plants; do
  plant_dir="$ring_dir/$plant"
  previous="${PREVIOUS_VERSION:-}"
  if [ -z "$previous" ] && [ -f "$plant_dir/current" ]; then
    previous="$(cat "$plant_dir/current")"
  fi
  target="$plant_dir/releases/$version"
  rm -rf "$target"
  bash "$here/stage-plant.sh" "$package" "$plant" "$target"
  echo "$version" > "$plant_dir/current"
  jq --arg previous "$previous" '. + {previous: $previous, now: input}' "$target/plant.json" <(jq -n --arg v "$version" '$v') >> "$records"
done

run_url=""
if [ -n "${GITHUB_RUN_ID:-}" ]; then
  run_url="$GITHUB_SERVER_URL/$GITHUB_REPOSITORY/actions/runs/$GITHUB_RUN_ID"
fi
jq -s \
  --arg ring "$ring" --arg version "$version" --arg commit "$commit" --arg action "$action" \
  --arg reason "${REASON:-}" --arg at "$(date -u +%Y-%m-%dT%H:%M:%SZ)" --arg run "$run_url" \
  '{ring: $ring, version: $version, commit: $commit, action: $action, reason: $reason, finishedAtUtc: $at, run: $run, plants: .}' \
  "$records" > "$ring_dir/rollout-$ring.json"

summary="${GITHUB_STEP_SUMMARY:-/dev/stdout}"
{
  echo "### Ring $ring: $action to $version"
  if [ -n "${REASON:-}" ]; then echo "Reason: ${REASON}"; fi
  echo
  echo "| Plant | Before | Now | Overlays | stationcheck |"
  echo "|---|---|---|---|---|"
  jq -r '"| \(.plant) | \(if .previous == "" then "none" else .previous end) | \(.now) | \(if (.overlays | length) == 0 then "none" else ([.overlays[] | "\(.workplace): \(.changes | join(", "))"] | join("; ")) end) | \(.stationcheck) |"' "$records"
} >> "$summary"
