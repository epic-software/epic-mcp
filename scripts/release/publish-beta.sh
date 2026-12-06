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

archives=(
  release/signed/epic-win-x64.zip
  release/unsigned/epic-linux-x64.tar.gz
  release/unsigned/epic-osx-arm64.tar.gz
)
assets=()
for archive in "${archives[@]}"; do
  if [[ ! -s "$archive" || ! -s "$archive.sha256" ]]; then
    echo "Missing release archive or checksum: $archive" >&2
    exit 1
  fi
  # Users verify with sha256sum -c, so require exactly the line it reads (#101).
  if ! printf '%s  %s\n' "$(sha256sum "$archive" | cut -d' ' -f1)" "${archive##*/}" | cmp -s - "$archive.sha256"; then
    echo "Checksum file must hold \"<sha256>  ${archive##*/}\" for the archive: $archive.sha256" >&2
    exit 1
  fi
  assets+=("$archive" "$archive.sha256")
done
# Publish this commit's installers with the packages. A release URL, unlike a branch URL, cannot change later.
mkdir -p release/installers
for installer in install.ps1 install.sh; do
  cp "$(dirname "$0")/../$installer" "release/installers/$installer"
  # The same "<sha256>  <file name>" line as the archives, so sha256sum -c reads it.
  printf '%s  %s\n' "$(sha256sum "release/installers/$installer" | cut -d' ' -f1)" "$installer" > "release/installers/$installer.sha256"
  assets+=("release/installers/$installer" "release/installers/$installer.sha256")
done

tag="v$base-beta.$(( ${last:-0} + 1 ))"
ensure_tag "$tag" "$SHA"
gh release create "$tag" "${assets[@]}" --verify-tag --title "Epic MCP $tag" \
  --notes "Automated main build for commit $SHA." --prerelease --latest=false
