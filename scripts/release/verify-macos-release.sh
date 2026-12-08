#!/usr/bin/env bash
set -euo pipefail
umask 077

if [[ $# -ne 1 ]]; then
  printf '%s\n' 'Usage: verify-macos-release.sh RELEASE_TAG (run in the download folder)' >&2
  exit 2
fi
tag=$1
release_tag_pattern='^v(0|[1-9][0-9]*)([.](0|[1-9][0-9]*)){2}(-beta[.][1-9][0-9]*)?$'
if [[ ! "$tag" =~ $release_tag_pattern ]]; then
  printf '%s\n' 'Use the exact public release tag, such as v1.2.3-beta.1.' >&2
  exit 2
fi

archive=epic-osx-arm64.tar.gz
manifest=epic-release.json
for file in "$archive" "$manifest" "$manifest.sig"; do
  if [[ ! -s "$file" ]]; then
    printf 'Missing download: %s\n' "$file" >&2
    exit 1
  fi
done
# Keep these public pins in sync with both installer scripts.
key=$(mktemp)
trap 'rm -f "$key"' EXIT
verified=no
while IFS= read -r line; do
  case "$line" in '# '*) continue ;; esac
  printf '%s\n' "$line" >> "$key"
  if [ "$line" = '-----END PUBLIC KEY-----' ]; then
    if openssl dgst -sha256 -verify "$key" -signature "$manifest.sig" "$manifest" >/dev/null 2>&1; then
      verified=yes
      break
    fi
    : > "$key"
  fi
done <<'EPIC_RELEASE_KEYS'
# BEGIN EPIC RELEASE KEYS
# END EPIC RELEASE KEYS
EPIC_RELEASE_KEYS
if [ "$verified" != yes ]; then
  printf '%s\n' 'Signature verification failed for the release manifest.' >&2
  exit 1
fi
if ! jq -e --arg tag "$tag" '
  .schema == 1 and (.version | type == "string") and
  (.version == $tag or
    ($tag | test("^v(0|[1-9][0-9]*)(\\.(0|[1-9][0-9]*)){2}$")) and
    (.version | startswith($tag + "-beta.") and (ltrimstr($tag) | test("^-beta\\.[1-9][0-9]*$"))))
' "$manifest" >/dev/null; then
  printf '%s\n' "The signed manifest does not describe $tag." >&2
  exit 1
fi
expected=$(jq -er --arg asset "$archive" '.assets[$asset] | select(type == "string" and test("^[a-f0-9]{64}$"))' "$manifest")
printf '%s  %s\n' "$expected" "$archive" | shasum -a 256 -c - >&2
