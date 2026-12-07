#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "$0")/github-release-policy.sh"
source "$(dirname "$0")/release-manifest.sh"

if [[ ! "$BETA_TAG" =~ $beta_tag_pattern ]]; then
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

# Reject a foreign or incomplete manifest before downloading the packages.
if ! gh release download "$BETA_TAG" --pattern "$manifest_name" --pattern "$signature_name" ||
   [[ ! -s "$manifest_name" || ! -s "$signature_name" ]]; then
  echo "Beta $BETA_TAG carries no signed manifest." >&2
  exit 1
fi
verify_manifest_signature "$manifest_name" "$signature_name"
check_manifest_identity "$manifest_name" "$BETA_TAG" "$sha"

mapfile -t assets < <(release_assets "${release_payload[@]}")
patterns=()
for asset in "${assets[@]}"; do patterns+=(--pattern "$asset"); done
gh release download "$BETA_TAG" "${patterns[@]}"
check_manifest_assets "$manifest_name" "${release_payload[@]}"
check_sidecars "${release_payload[@]}"
assets+=("$manifest_name" "$signature_name")
patterns+=(--pattern "$manifest_name" --pattern "$signature_name")

if [[ -n "$published" ]]; then
  [[ "$(tag_commit "$stable_tag")" == "$sha" ]] || { echo 'Existing stable release points to another commit.' >&2; exit 1; }
  gh api "repos/$GH_REPO/releases/tags/$stable_tag" | jq -e '(.draft or .prerelease | not) and .immutable' >/dev/null
  mkdir existing-stable
  gh release download "$stable_tag" --dir existing-stable "${patterns[@]}"
  for asset in "${assets[@]}"; do
    cmp -s "$asset" "existing-stable/$asset" || { echo "Existing stable release differs: $asset." >&2; exit 1; }
  done
  echo "Stable release $stable_tag already matches $BETA_TAG."
  exit 0
fi

ensure_tag "$stable_tag" "$sha"
gh release create "$stable_tag" "${assets[@]}" \
  --verify-tag --title "Epic MCP $stable_tag" --notes "Promoted from $BETA_TAG (commit $sha)." --latest
