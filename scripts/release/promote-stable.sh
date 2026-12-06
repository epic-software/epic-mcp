#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "$0")/github-release-policy.sh"

if [[ ! "$BETA_TAG" =~ ^v(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){2}-beta\.[1-9][0-9]*$ ]]; then
  echo 'Expected a tag such as v0.0.1-beta.1.' >&2; exit 1
fi
stable_tag=${BETA_TAG%-beta.*}
beta_release=$(gh api "repos/$GH_REPO/releases/tags/$BETA_TAG")
jq -e '(.draft | not) and .prerelease and .immutable and (.assets | type == "array")' <<<"$beta_release" >/dev/null
sha=$(tag_commit "$BETA_TAG")
case "$(compare_status "$sha" main)" in
  ahead|identical) ;;
  *) echo "Beta $BETA_TAG is not reachable from main." >&2; exit 1 ;;
esac
released=$(release_index)
latest=$(latest_stable_tag <<<"$released")
published=$(awk -v tag="$stable_tag" '$1 == "false" && $2 == tag { print $2 }' <<<"$released")
if [[ -z "$published" && -n "$latest" && "$(printf '%s\n' "$latest" "$stable_tag" | sort -V | tail -n 1)" != "$stable_tag" ]]; then
  echo "Cannot make $stable_tag the latest stable release after $latest." >&2; exit 1
fi

# Prints the hash a checksum file records for the archive $1. Releases before #101 hold only the hash.
checksum_hash() {
  local file=$1.sha256 content hash
  content=$(<"$file") || return 1
  hash=${content:0:64}
  if [[ "$hash" =~ ^[0-9a-f]{64}$ ]] && [[ "$content" == "$hash" || "$content" == "$hash  ${1##*/}" ]]; then
    printf '%s\n' "$hash"
  else
    echo "Unexpected checksum file format: $file" >&2
    return 1
  fi
}

archives=(epic-win-x64.zip epic-linux-x64.tar.gz)
# Older immutable betas have no macOS assets. If either is listed, require the pair.
if jq -e 'any(.assets[]; .name == "epic-osx-arm64.tar.gz" or .name == "epic-osx-arm64.tar.gz.sha256")' <<<"$beta_release" >/dev/null; then
  archives+=(epic-osx-arm64.tar.gz)
fi
# Older immutable betas have no installer assets either. If any is listed, require both installers and their checksums.
if jq -e 'any(.assets[]; .name == "install.ps1" or .name == "install.ps1.sha256" or .name == "install.sh" or .name == "install.sh.sha256")' <<<"$beta_release" >/dev/null; then
  archives+=(install.ps1 install.sh)
fi
assets=()
for asset in "${archives[@]}"; do
  gh release download "$BETA_TAG" --pattern "$asset" --pattern "$asset.sha256"
  expected=$(checksum_hash "$asset")
  # Publish the line sha256sum -c reads, also when the beta predates it.
  printf '%s  %s\n' "$expected" "$asset" > "$asset.sha256"
  sha256sum --check --strict "$asset.sha256"
  assets+=("$asset" "$asset.sha256")
done
if [[ -n "$published" ]]; then
  [[ "$(tag_commit "$stable_tag")" == "$sha" ]] || { echo 'Existing stable release points to another commit.' >&2; exit 1; }
  gh api "repos/$GH_REPO/releases/tags/$stable_tag" | jq -e '(.draft or .prerelease | not) and .immutable' >/dev/null
  mkdir existing-stable
  for asset in "${archives[@]}"; do
    gh release download "$stable_tag" --dir existing-stable --pattern "$asset" --pattern "$asset.sha256"
    cmp -s "$asset" "existing-stable/$asset" &&
      [[ "$(checksum_hash "existing-stable/$asset")" == "$(checksum_hash "$asset")" ]] ||
      { echo "Existing stable release differs: $asset." >&2; exit 1; }
  done
  echo "Stable release $stable_tag already matches $BETA_TAG."
  exit 0
fi

ensure_tag "$stable_tag" "$sha"
gh release create "$stable_tag" "${assets[@]}" \
  --verify-tag --title "Epic MCP $stable_tag" --notes "Promoted from $BETA_TAG (commit $sha)." --latest
