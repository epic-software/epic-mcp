#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "$0")/github-release-policy.sh"

released=$(release_index)
latest=$(latest_stable_tag <<<"$released")
base=${BETA_BASE:-0.0.1}
if [[ -n "$latest" ]]; then
  git merge-base --is-ancestor "$latest" "$SHA" ||
    { echo 'Latest stable tag is not an ancestor of this build.' >&2; exit 1; }
  if [[ -z "$BETA_BASE" ]]; then
    base=$(git log -z --format=%s%x00%b "$latest..$SHA" | node scripts/release/conventional-bump.mjs "${latest#v}")
  fi
fi
if [[ ! "$base" =~ ^(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){2}$ ]]; then
  echo 'EPIC_BETA_BASE must be a version such as 2.0.0.' >&2; exit 1
fi
if [[ -n "$latest" && ( "v$base" == "$latest" || "$(printf '%s\n' "$latest" "v$base" | sort -V | tail -n 1)" != "v$base" ) ]]; then
  echo 'EPIC_BETA_BASE must be newer than the latest stable release.' >&2; exit 1
fi

last=$(awk -v prefix="v$base-beta." '$1 == "true" && index($2, prefix) == 1 {n=substr($2, length(prefix)+1); if (n ~ /^[1-9][0-9]*$/) print n}' <<<"$released" | sort -n | tail -n 1)
if [[ -n "$last" ]]; then
  previous=$(tag_commit "v$base-beta.$last")
  case "$(compare_status "$SHA" "$previous")" in
    ahead|identical) echo "Skipping candidate already covered by v$base-beta.$last."; exit 0 ;;
    behind|diverged) ;;
    *) echo 'Could not verify the ordering of beta candidates.' >&2; exit 1 ;;
  esac
fi

tag="v$base-beta.$(( ${last:-0} + 1 ))"
ensure_tag "$tag" "$SHA"
cp release/signed/* release/unsigned/
gh release create "$tag" release/unsigned/* --verify-tag --title "Epic MCP $tag" \
  --notes "Automated beta build for commit $SHA." --prerelease --latest=false
