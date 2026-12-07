#!/usr/bin/env bash
set -euo pipefail

scripts=$(cd "$(dirname "$0")" && pwd)
stage=$(mktemp -d)
trap 'rm -rf -- "$stage"' EXIT

if [[ "${1:-}" == --sandbox ]]; then
  # A sandbox key belongs in the sandbox environment and the temporary checkout.
  : "${SANDBOX_RELEASE_PUBLIC_KEY:?Sandbox preflight requires its public PEM}"
  sandbox_key=$(printf '%s\n' "$SANDBOX_RELEASE_PUBLIC_KEY" | openssl pkey -pubin -outform PEM)
  mkdir -p "$stage/scripts/release"
  cp "$scripts/sign-manifest.sh" "$scripts/release-manifest.sh" "$stage/scripts/release/"
  awk -v key="$sandbox_key" '
    {sub(/\r$/, "")}
    /^# END EPIC RELEASE KEYS$/ {pinned=0}
    !pinned {print}
    /^# BEGIN EPIC RELEASE KEYS$/ {print key; pinned=1}
  ' "$scripts/../install.sh" > "$stage/scripts/install.sh"
  scripts=$stage/scripts/release
elif [[ "$#" -ne 0 ]]; then
  echo 'Usage: preflight-signing.sh [--sandbox]' >&2
  exit 1
fi

cd "$stage"
printf 'Epic release signing preflight\n' > preflight.txt
bash "$scripts/sign-manifest.sh" v0.0.0-beta.1 "$SHA" preflight.txt
echo 'Key Vault signed the manifest and the pinned public key verified it.'
