#!/usr/bin/env bash
set -euo pipefail

scripts=$(cd "$(dirname "$0")" && pwd)
scratch=$(mktemp -d)
trap 'rm -rf -- "$scratch"' EXIT
export GH_REPO=epic-software/epic-mcp
export SHA=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
export other=bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb
export annotation=cccccccccccccccccccccccccccccccccccccccc
export BETA_BASE=2.0.0
export RELEASE_KEY_ID=https://fixture.vault.azure.net/keys/release/12345678901234567890123456789012
export fixture_key=$scratch/key.pem foreign_key=$scratch/foreign.pem
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -out "$fixture_key" 2>/dev/null
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -out "$foreign_key" 2>/dev/null
fixture_scripts=$scratch/scripts/release
mkdir -p "$fixture_scripts"
cp "$scripts/"*.sh "$fixture_scripts"
public_key=$(openssl pkey -in "$fixture_key" -pubout)
awk -v key="$public_key" '
  {sub(/\r$/, "")}
  /^# END EPIC RELEASE KEYS$/ {pinned=0}
  !pinned {print}
  /^# BEGIN EPIC RELEASE KEYS$/ {print key; pinned=1}
' "$scripts/../install.sh" > "$fixture_scripts/../install.sh"
cp "$scripts/../install.ps1" "$fixture_scripts/../install.ps1"
source "$fixture_scripts/release-manifest.sh"

sidecar() {
  local hash
  hash=$(asset_hash "$1")
  printf '%s  %s\n' "$hash" "${1##*/}" > "$1.sha256"
}

# The fake Vault signs the digest the caller sends, with the same encoding as the API.
az() {
  local key=$fixture_key body= digest
  case "$scenario" in
    sandbox-sign-only) echo 'ForbiddenByRbac' >&2; return 1 ;;
    sandbox-too-wide) printf 'operation allowed\n'; return 0 ;;
    sandbox-no-network) echo 'connection refused' >&2; return 1 ;;
  esac
  [[ "$1" == rest && "$*" == *"$RELEASE_KEY_ID/sign?api-version=7.4"* && ! -e tag-call ]] || return 90
  case "$scenario" in
    denied-signature) echo 'Key Vault denied signing.' >&2; return 1 ;;
    wrong-signing-key) key=$foreign_key ;;
    invalid-vault-output) echo bad_response; return 0 ;;
  esac
  while [[ "$#" -gt 0 ]]; do
    if [[ "$1" == --body ]]; then body=$2; break; fi
    shift
  done
  digest=$(jq -er 'select(.alg == "RS256") | .value | select(test("^[0-9A-Za-z_-]{43}$"))' <<<"$body") || return 1
  printf '%s=' "$digest" | tr '_-' '/+' | openssl base64 -A -d |
    openssl pkeyutl -sign -inkey "$key" -pkeyopt digest:sha256 |
    openssl base64 -A | tr '/+' '_-'
}

gh() {
  case "$1/$2" in
    api/--paginate)
      case "$scenario" in
        newer-beta) printf 'true\tv2.0.0-beta.1\n' ;;
        override-ancestry|older-stable) printf 'false\tv1.1.0\n' ;;
        repeat-stable|different-stable-assets|different-stable-pair) printf 'false\tv1.0.0\n' ;;
      esac ;;
    api/--method)
      printf '%s\n' "$@" > tag-call
      [[ "$scenario" != tag-mismatch ]] ;;
    "api/repos/$GH_REPO/git/ref/tags/v2.0.0-beta.1")
      case "$scenario" in
        newer-beta|tag-mismatch) printf 'commit\t%s\n' "$other" ;;
        *) printf 'commit\t%s\n' "$SHA" ;;
      esac ;;
    "api/repos/$GH_REPO/git/ref/tags/v1.0.0-beta.1")
      printf 'tag\t%s\n' "$annotation" ;;
    "api/repos/$GH_REPO/git/tags/$annotation"|"api/repos/$GH_REPO/git/ref/tags/v1.0.0")
      printf 'commit\t%s\n' "$SHA" ;;
    "api/repos/$GH_REPO/compare/$SHA...$other") echo ahead ;;
    "api/repos/$GH_REPO/compare/$SHA...main")
      if [[ "$scenario" == off-main ]]; then echo diverged; else echo ahead; fi ;;
    "api/repos/$GH_REPO/releases/tags/v1.0.0-beta.1")
      echo '{"draft":false,"prerelease":true,"immutable":true,"assets":[]}' ;;
    "api/repos/$GH_REPO/releases/tags/v1.0.0")
      echo '{"draft":false,"prerelease":false,"immutable":true}' ;;
    release/download)
      local tag=$3 directory=. asset
      shift 3
      if [[ "$1" == --dir ]]; then directory=$2; shift 2; fi
      while [[ "$#" -gt 0 ]]; do
        [[ "$1" == --pattern ]] || return 90
        asset=$2
        if [[ -f "$tag/$asset" ]]; then cp "$tag/$asset" "$directory/$asset"; fi
        shift 2
      done ;;
    release/create)
      shift 2
      printf '%s\n' "$@" > publish-call ;;
    *) echo "Unexpected gh fixture call: $*" >&2; return 90 ;;
  esac
}
git() {
  [[ "$scenario" != override-ancestry ]] || return 1
  echo "Unexpected git fixture call: $*" >&2
  return 90
}
export -f az gh git

prepare_and_publish() {
  bash "$fixture_scripts/prepare-beta.sh" || return 1
  [[ -s "$GITHUB_OUTPUT" ]] || return 0
  [[ ! -e tag-call && ! -e publish-call ]] || return 1
  BETA_TAG=$(sed -n 's/^tag=//p' "$GITHUB_OUTPUT")
  export BETA_TAG
  if [[ "$scenario" == changed-after-prepare ]]; then
    printf changed >> release/signed/epic-win-x64.zip
    sidecar release/signed/epic-win-x64.zip
  fi
  bash "$fixture_scripts/publish-beta.sh"
}

seed_promotion() {
  local tag=$BETA_TAG commit=$SHA asset
  mkdir "$BETA_TAG"
  for asset in "${release_payload[@]}"; do
    printf '%s\n' "$asset" > "$BETA_TAG/$asset"
    sidecar "$BETA_TAG/$asset"
  done
  if [[ "$scenario" == foreign-version ]]; then tag=v1.0.0-beta.2; fi
  if [[ "$scenario" == foreign-commit ]]; then commit=$other; fi
  local -a payload=( "${release_payload[@]/#/$BETA_TAG/}" )
  bash "$fixture_scripts/sign-manifest.sh" "$tag" "$commit" "${payload[@]}"
  cp "release/$manifest_name" "release/$signature_name" "$BETA_TAG"
  case "$scenario" in
    missing-manifest) rm "$BETA_TAG/$manifest_name" ;;
    missing-signature) rm "$BETA_TAG/$signature_name" ;;
    invalid-signature) printf bad > "$BETA_TAG/$signature_name" ;;
    changed-asset)
      printf changed >> "$BETA_TAG/epic-osx-arm64.tar.gz"
      sidecar "$BETA_TAG/epic-osx-arm64.tar.gz" ;;
    missing-mac) rm "$BETA_TAG/epic-osx-arm64.tar.gz" ;;
    missing-installer) rm "$BETA_TAG/install.sh" ;;
    bad-promotion-checksum) printf 'wrong\n' > "$BETA_TAG/install.sh.sha256" ;;
    repeat-stable|different-stable-assets|different-stable-pair)
      cp -r "$BETA_TAG" v1.0.0
      if [[ "$scenario" == different-stable-assets ]]; then printf different >> v1.0.0/epic-osx-arm64.tar.gz; fi
      if [[ "$scenario" == different-stable-pair ]]; then printf different >> "v1.0.0/$signature_name"; fi ;;
  esac
}

run_case() (
  export scenario=$1 BETA_TAG=v1.0.0-beta.1
  mkdir "$scratch/$scenario"
  cd "$scratch/$scenario"
  export GITHUB_OUTPUT=$PWD/github-output
  if [[ "$2" == beta ]]; then
    mkdir -p release/unsigned release/signed
    for archive in "${beta_payload[@]:0:3}"; do
      printf '%s\n' "$archive" > "$archive"
      sidecar "$archive"
    done
    case "$scenario" in
      missing-mac-checksum) rm release/unsigned/epic-osx-arm64.tar.gz.sha256 ;;
      bare-beta-checksum) asset_hash release/unsigned/epic-linux-x64.tar.gz > release/unsigned/epic-linux-x64.tar.gz.sha256 ;;
    esac
  else
    seed_promotion
  fi
  local outcome=passed
  if [[ "$2" == beta ]]; then
    prepare_and_publish > output 2>&1 || outcome=failed
  else
    bash "$fixture_scripts/promote-stable.sh" > output 2>&1 || outcome=failed
  fi
  if [[ "$outcome" != "$3" ]] || { [[ -n "$4" ]] && ! grep -Fq -- "$4" output; }; then
    cat output >&2
    echo "$scenario: unexpected result: $outcome" >&2
    exit 1
  fi
  case "$scenario" in
    fresh-beta)
      grep -Fxq -- '--verify-tag' publish-call
      grep -Fxq 'v2.0.0-beta.1' publish-call
      jq -e --arg sha "$SHA" \
        '.schema == 1 and .version == "v2.0.0-beta.1" and .commit == $sha and (.assets | length == 5)' "release/$manifest_name" >/dev/null
      # The attestation input must cover the exact files the release uploads.
      sed -n '/^assets<<EPIC_ASSETS$/,/^EPIC_ASSETS$/{//!p;}' "$GITHUB_OUTPUT" | sort > attested
      grep '^release/' publish-call | sort | cmp -s - attested
      for asset in "${beta_payload[@]}"; do
        hash=$(asset_hash "$asset")
        jq -e --arg asset "${asset##*/}" --arg hash "$hash" '.assets[$asset] == $hash' "release/$manifest_name" >/dev/null
      done
      for installer in install.sh install.ps1; do
        cmp -s "release/installers/$installer" "$fixture_scripts/../$installer"
      done ;;
    promote)
      grep -Fxq 'v1.0.0' publish-call
      for asset in "${release_payload[@]}" "$manifest_name" "$signature_name"; do
        grep -Fxq "$asset" publish-call
        cmp -s "$asset" "$BETA_TAG/$asset"
      done ;;
    tag-mismatch) test -f tag-call && test ! -f publish-call ;;
    *) test ! -f tag-call && test ! -f publish-call ;;
  esac
)

run_case fresh-beta beta passed ''
run_case missing-mac-checksum beta failed 'Missing release asset or checksum'
run_case bare-beta-checksum beta failed 'Checksum file must hold "<sha256>  epic-linux-x64.tar.gz"'
run_case tag-mismatch beta failed 'points to a different commit'
run_case newer-beta beta passed 'Skipping candidate'
run_case override-ancestry beta failed 'not an ancestor'
run_case denied-signature beta failed 'Key Vault denied signing'
run_case wrong-signing-key beta failed 'no pinned Epic release key verifies'
run_case invalid-vault-output beta failed 'did not return an RSA 3072 signature'
run_case changed-after-prepare beta failed 'assets differ from the signed manifest'
run_case off-main promote failed 'not reachable from main'
run_case older-stable promote failed 'Cannot make'
run_case promote promote passed ''
run_case missing-manifest promote failed 'carries no signed manifest'
run_case missing-signature promote failed 'carries no signed manifest'
run_case invalid-signature promote failed 'no pinned Epic release key verifies'
run_case foreign-version promote failed 'does not describe v1.0.0-beta.1'
run_case foreign-commit promote failed 'does not describe v1.0.0-beta.1'
run_case changed-asset promote failed 'assets differ from the signed manifest'
run_case missing-mac promote failed 'Missing release asset: epic-osx-arm64.tar.gz'
run_case missing-installer promote failed 'Missing release asset: install.sh'
run_case bad-promotion-checksum promote failed 'Checksum file must hold "<sha256>  install.sh"'
run_case repeat-stable promote passed 'already matches'
run_case different-stable-assets promote failed 'Existing stable release differs: epic-osx-arm64.tar.gz'
run_case different-stable-pair promote failed 'Existing stable release differs: epic-release.json.sig'

run_preflight() (
  export scenario=$1
  local expected=$2 result=passed
  shift 2
  cd "$(mktemp -d "$scratch/preflight-$scenario.XXXXXXXX")"
  bash "$fixture_scripts/preflight-signing.sh" "$@" > output 2>&1 || result=failed
  if [[ "$result" != "$expected" ]]; then
    cat output >&2
    exit 1
  fi
  [[ ! -e tag-call && ! -e publish-call && ! -e release ]]
)

run_preflight normal passed
run_preflight wrong-signing-key failed
SANDBOX_RELEASE_PUBLIC_KEY=$(openssl pkey -in "$foreign_key" -pubout) run_preflight wrong-signing-key passed --sandbox
SANDBOX_RELEASE_PUBLIC_KEY=$(openssl pkey -in "$foreign_key" -pubout) run_preflight normal failed --sandbox
SANDBOX_RELEASE_PUBLIC_KEY= run_preflight missing-pin failed --sandbox

export SANDBOX_UNASSIGNED_KEY_ID=https://fixture.vault.azure.net/keys/unassigned/12345678901234567890123456789013
scenario=sandbox-sign-only bash "$fixture_scripts/check-sandbox-signer.sh"
if scenario=sandbox-too-wide bash "$fixture_scripts/check-sandbox-signer.sh" > "$scratch/too-wide" 2>&1; then exit 1; fi
grep -Fq 'unexpectedly succeeded' "$scratch/too-wide"
if scenario=sandbox-no-network bash "$fixture_scripts/check-sandbox-signer.sh" > "$scratch/no-network" 2>&1; then exit 1; fi
grep -Fq 'did not return a Key Vault authorization denial' "$scratch/no-network"
echo 'Release policy checks passed.'
