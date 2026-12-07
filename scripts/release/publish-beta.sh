#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "$0")/github-release-policy.sh"
source "$(dirname "$0")/release-manifest.sh"

tag=$BETA_TAG
[[ "$tag" =~ $beta_tag_pattern && "$SHA" =~ ^[0-9a-f]{40}$ ]]
manifest=release/$manifest_name
signature=release/$signature_name
# Check the final bytes again so publication cannot use stale or replaced preparation output.
verify_manifest_signature "$manifest" "$signature"
check_manifest_identity "$manifest" "$tag" "$SHA"
check_manifest_assets "$manifest" "${beta_payload[@]}"
check_sidecars "${beta_payload[@]}"
mapfile -t assets < <(release_assets "${beta_payload[@]}")
assets+=("$manifest" "$signature")

ensure_tag "$tag" "$SHA"
gh release create "$tag" "${assets[@]}" --verify-tag --title "Epic MCP $tag" \
  --notes "Automated main build for commit $SHA." --prerelease --latest=false
