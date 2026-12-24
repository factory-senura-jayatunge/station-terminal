#!/usr/bin/env bash
# Writes the top of the release notes from a package manifest: the stations in the release, the
# plants that run a station differently, and the order of the rollout.
# Usage: release-notes.sh <station-terminal-vX.Y.Z.manifest.json>
set -euo pipefail

jq -r '
  "## Stations in this release",
  "",
  "| Workplace | Revision | Description |",
  "|---|---|---|",
  (.stations[] | "| \(.workplace) | \(.revision) | \(.description) |"),
  "",
  "## Plants that run a station differently",
  "",
  (if (.plantOverlays | length) == 0 then "None: every plant runs the stations above unchanged."
   else ("| Plant | Workplace | Why |", "|---|---|---|",
         (.plantOverlays[] | "| \(.plant) | \(.workplace) | \(.note) |")) end),
  "",
  "## Rollout",
  "",
  (.rings | map("\(.name) (\(.plants | join(", ")))") | join(" → ")),
  "",
  "Each ring starts after a reviewer approves it in its environment. Package: commit \(.commit[0:7]), built \(.builtAtUtc).",
  ""
' "$1"
