#!/usr/bin/env bash
# Picks the release a rollback installs and checks that its package is there. With no version,
# picks the release before the newest one (by version number). Needs REPO and GH_TOKEN.
# Usage: resolve-rollback.sh [<version>]
set -euo pipefail

version="${1:-}"
repo="${REPO:?set REPO to owner/name}"
fail() { echo "::error::$*" >&2; exit 1; }

releases="$(gh api "repos/$repo/releases?per_page=100" --paginate \
  --jq '.[] | select(.draft == false and .prerelease == false) | .tag_name' \
  | { grep -E '^v[0-9]+\.[0-9]+\.[0-9]+$' || true; } | sort -V)"
echo "Published releases: $(echo "$releases" | tr '\n' ' ')"

if [ -z "$version" ]; then
  if [ "$(echo "$releases" | grep -c .)" -lt 2 ]; then
    fail "There is no earlier release to go back to. Give the version to install."
  fi
  version="$(echo "$releases" | tail -n 2 | head -n 1)"
  echo "No version given: going back to $version, the release before $(echo "$releases" | tail -n 1)."
elif ! [[ "$version" =~ ^v[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
  fail "Versions look like v1.2.0, not '$version'."
elif ! grep -qx "$version" <<< "$releases"; then
  fail "$version is not a published release of $repo."
fi

assets="$(gh release view "$version" --repo "$repo" --json assets --jq '.assets[].name')"
for asset in "station-terminal-$version.zip" "station-terminal-$version.zip.sha256"; do
  if ! grep -qx "$asset" <<< "$assets"; then
    fail "Release $version has no $asset, so it cannot be installed."
  fi
done

echo "Rolling back to $version."
if [ -n "${GITHUB_OUTPUT:-}" ]; then
  echo "version=$version" >> "$GITHUB_OUTPUT"
fi
