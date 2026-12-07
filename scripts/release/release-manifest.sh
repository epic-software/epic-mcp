# Shared release asset inventory and manifest checks. Shell installers embed their own public pins.
release_scripts=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
release_payload=(epic-win-x64.zip epic-linux-x64.tar.gz epic-osx-arm64.tar.gz install.ps1 install.sh)
beta_payload=(
  release/signed/"${release_payload[0]}"
  release/unsigned/"${release_payload[1]}"
  release/unsigned/"${release_payload[2]}"
  release/installers/"${release_payload[3]}"
  release/installers/"${release_payload[4]}"
)
manifest_name=epic-release.json
signature_name=$manifest_name.sig
beta_tag_pattern='^v(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){2}-beta\.[1-9][0-9]*$'

asset_hash() {
  local digest
  # Hash stdin so filenames and backslash escaping cannot change the digest field.
  digest=$(sha256sum < "$1") || return 1
  printf '%s\n' "${digest%% *}"
}

release_assets() {
  local file
  for file in "$@"; do printf '%s\n' "$file" "$file.sha256"; done
}

check_sidecars() {
  local file hash
  for file in "$@"; do
    if [[ ! -s "$file" || ! -s "$file.sha256" ]]; then
      echo "Missing release asset or checksum: $file" >&2
      return 1
    fi
    hash=$(asset_hash "$file") || return 1
    if ! printf '%s  %s\n' "$hash" "${file##*/}" | cmp -s - "$file.sha256"; then
      echo "Checksum file must hold \"<sha256>  ${file##*/}\" for the asset: $file.sha256" >&2
      return 1
    fi
  done
}

manifest_assets() {
  local file hash
  local -a arguments=()
  for file in "$@"; do
    [[ -s "$file" ]] || { echo "Missing release asset: $file" >&2; return 1; }
    hash=$(asset_hash "$file") || return 1
    arguments+=(--arg "${file##*/}" "$hash")
  done
  jq -n "${arguments[@]}" '$ARGS.named'
}

verify_manifest_signature() (
  local manifest=$1 signature=$2 line key
  key=$(mktemp)
  trap 'rm -f -- "$key"' EXIT
  # Read the same pins users get. An empty set cannot authorize a signature.
  while IFS= read -r line; do
    printf '%s\n' "$line" >> "$key"
    if [[ "$line" == '-----END PUBLIC KEY-----' ]]; then
      if openssl dgst -sha256 -verify "$key" -signature "$signature" "$manifest" >/dev/null 2>&1; then
        return 0
      fi
      : > "$key"
    fi
  done < <(awk '
    {sub(/\r$/, "")}
    /^# END EPIC RELEASE KEYS$/ {exit}
    /^# BEGIN EPIC RELEASE KEYS$/ {pinned=1; next}
    pinned {print}
  ' "$release_scripts/../install.sh")
  echo 'Signature verification failed: no pinned Epic release key verifies the manifest.' >&2
  return 1
)

check_manifest_identity() {
  local manifest=$1 tag=$2 sha=$3
  if ! jq -e --arg tag "$tag" --arg sha "$sha" \
    '.schema == 1 and .version == $tag and .commit == $sha and (.assets | type == "object")' "$manifest" >/dev/null; then
    echo "Signed manifest does not describe $tag at $sha." >&2
    return 1
  fi
}

check_manifest_assets() {
  local manifest=$1 expected
  shift
  expected=$(manifest_assets "$@") || return 1
  if ! jq -e --argjson expected "$expected" '.assets == $expected' "$manifest" >/dev/null; then
    echo 'Release assets differ from the signed manifest.' >&2
    return 1
  fi
}
