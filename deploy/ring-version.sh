#!/usr/bin/env bash
# Prints the release a ring runs now: the version in the environment URL of the ring's latest
# successful deployment, or nothing if the ring never had one. Needs REPO and GH_TOKEN with
# deployments:read.
# Usage: ring-version.sh <ring>
set -euo pipefail

ring="$1"
repo="${REPO:?set REPO to owner/name}"

for id in $(gh api "repos/$repo/deployments?environment=$ring&per_page=30" --jq '.[].id'); do
  latest="$(gh api "repos/$repo/deployments/$id/statuses?per_page=1" --jq '.[0] | "\(.state) \(.environment_url // "")"')"
  state="${latest%% *}"
  url="${latest#* }"
  if [ "$state" = "success" ] || [ "$state" = "inactive" ]; then
    if [[ "$url" =~ /releases/tag/(v[0-9]+\.[0-9]+\.[0-9]+)$ ]]; then
      echo "${BASH_REMATCH[1]}"
      exit 0
    fi
  fi
done
