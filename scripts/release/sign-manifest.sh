#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "$0")/release-manifest.sh"

tag=$1 sha=$2
shift 2
if [[ ! "$tag" =~ $beta_tag_pattern || ! "$sha" =~ ^[0-9a-f]{40}$ || "$#" -eq 0 ]]; then
  echo 'Expected a beta tag, a commit SHA, and the final payload paths.' >&2
  exit 1
fi
# Use the versioned endpoint so a rotation cannot silently change the signing key.
if [[ ! "${RELEASE_KEY_ID:-}" =~ ^https://[a-zA-Z0-9-]+\.vault\.azure\.net/keys/[a-zA-Z0-9-]+/[0-9a-f]{32}$ ]]; then
  echo 'RELEASE_KEY_ID must name a versioned Azure Key Vault key.' >&2
  exit 1
fi
assets=$(manifest_assets "$@")
mkdir -p release
manifest=release/$manifest_name
signature=release/$signature_name
jq -n --arg version "$tag" --arg commit "$sha" --argjson assets "$assets" \
  '{schema: 1, version: $version, commit: $commit, assets: $assets}' > "$manifest"

# The sign endpoint takes a digest and needs only the key's sign permission.
digest=$(openssl dgst -sha256 -binary "$manifest" | openssl base64 -A | tr '/+' '_-' | tr -d '=')
request=$(jq -n --arg digest "$digest" '{alg: "RS256", value: $digest}')
encoded=$(az rest --method post --resource https://vault.azure.net \
  --url "$RELEASE_KEY_ID/sign?api-version=7.4" --body "$request" --query value --output tsv --only-show-errors)
if [[ ! "$encoded" =~ ^[0-9A-Za-z_-]{512}$ ]]; then
  echo 'Key Vault did not return an RSA 3072 signature.' >&2
  exit 1
fi
printf '%s' "$encoded" | tr '_-' '/+' | openssl base64 -A -d > "$signature"
verify_manifest_signature "$manifest" "$signature"
