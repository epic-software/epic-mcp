#!/usr/bin/env bash
set -euo pipefail

pattern='^https://[a-zA-Z0-9-]+\.vault\.azure\.net/keys/[a-zA-Z0-9-]+/[0-9a-f]{32}$'
: "${RELEASE_KEY_ID:?Set the sandbox signing key ID}"
: "${SANDBOX_UNASSIGNED_KEY_ID:?Set the sandbox key ID with no signer assignment}"
if [[ ! "$RELEASE_KEY_ID" =~ $pattern || ! "$SANDBOX_UNASSIGNED_KEY_ID" =~ $pattern ||
      "${RELEASE_KEY_ID%%/keys/*}" != "${SANDBOX_UNASSIGNED_KEY_ID%%/keys/*}" ||
      "${RELEASE_KEY_ID%/*}" == "${SANDBOX_UNASSIGNED_KEY_ID%/*}" ]]; then
  echo 'Expected versioned IDs for two different keys in the same sandbox vault.' >&2
  exit 1
fi

expect_forbidden() {
  local check=$1 response
  shift
  if response=$(az rest --resource https://vault.azure.net --only-show-errors "$@" 2>&1); then
    echo "$check unexpectedly succeeded." >&2
    exit 1
  fi
  # Azure CLI wraps the Key Vault response body in the HTTP reason. The inner code distinguishes RBAC from a network denial.
  if ! jq -eRs '
    capture("(?s)Forbidden\\(\\s*(?<body>\\{.*\\})\\s*\\)\\s*$").body
    | fromjson | .error
    | .code == "Forbidden" and .innererror.code == "ForbiddenByRbac"
  ' <<< "$response" >/dev/null; then
    printf '%s did not return a Key Vault RBAC denial.\n' "$check" >&2
    exit 1
  fi
}

# The preflight already proved that Sign works on the assigned key through this endpoint.
expect_forbidden 'Reading the assigned key' --method get --url "$RELEASE_KEY_ID?api-version=7.4"
expect_forbidden 'Listing vault keys' --method get --url "${RELEASE_KEY_ID%%/keys/*}/keys?api-version=7.4"
digest=$(printf 'Epic sandbox authorization fixture' | openssl dgst -sha256 -binary | openssl base64 -A | tr '/+' '_-' | tr -d '=')
request=$(jq -n --arg digest "$digest" '{alg: "RS256", value: $digest}')
expect_forbidden 'Signing with an unassigned key' --method post \
  --url "$SANDBOX_UNASSIGNED_KEY_ID/sign?api-version=7.4" --body "$request"
echo 'The sandbox signer was denied key reads, key listing, and signing with the unrelated key.'
