#!/usr/bin/env bash
# Decides whether a pushed tag may be released: it looks like v1.2.0, it is not released yet,
# its commit is on main, and CI passed on that commit (build, unit-tests, protected-paths,
# config-validation). Needs REPO (owner/name) and GH_TOKEN with checks:read.
# Usage: preflight.sh <tag> <commit>
set -euo pipefail

tag="$1"
sha="$2"
repo="${REPO:?set REPO to owner/name}"
required=(build unit-tests protected-paths config-validation)
fail() { echo "::error::$*" >&2; exit 1; }

if ! [[ "$tag" =~ ^v[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
  fail "Release tags look like v1.2.0; '$tag' is not released. Delete the tag and push a valid one."
fi

if gh release view "$tag" --repo "$repo" > /dev/null 2>&1; then
  fail "$tag is already released. To install it again, run the Rollback workflow with version $tag."
fi

git fetch -q origin main
if ! git merge-base --is-ancestor "$sha" origin/main; then
  fail "$tag points at $sha, which is not on main. Release only what was merged to main."
fi

runs="$(gh api "repos/$repo/commits/$sha/check-runs?per_page=100" \
  --jq '[.check_runs[] | {name, status, conclusion, completed_at}]')"
problems=()
for name in "${required[@]}"; do
  state="$(jq -r --arg name "$name" '
    [.[] | select(.name == $name)] | sort_by(.completed_at // "9999") | last
    | if . == null then "missing" elif .status != "completed" then .status else .conclusion end' <<< "$runs")"
  echo "CI $name on ${sha:0:7}: $state"
  if [ "$state" != "success" ]; then
    problems+=("$name is $state")
  fi
done
if [ "${#problems[@]}" -gt 0 ]; then
  fail "CI on main has not passed for ${sha:0:7} (${problems[*]}). Wait for CI on main to finish green, then re-run this workflow."
fi

echo "$tag at ${sha:0:7} may be released."
if [ -n "${GITHUB_OUTPUT:-}" ]; then
  echo "version=$tag" >> "$GITHUB_OUTPUT"
fi
