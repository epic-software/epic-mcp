#!/usr/bin/env bash
set -euo pipefail

scripts=$(cd "$(dirname "$0")" && pwd)
scratch=$(mktemp -d)
trap 'rm -rf -- "$scratch"' EXIT
export GH_REPO=epic-software/epic-mcp
export SHA=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
export BETA_TAG=v1.0.0-beta.1 BETA_BASE=2.0.0
export other=bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb
export annotation=cccccccccccccccccccccccccccccccccccccccc

# Writes the checksum file of $1 in format $2: the sha256sum line, a bare hash (releases before #101) or another file's name.
sidecar() {
  local hash
  hash=$(sha256sum "$1" | cut -d' ' -f1)
  case "$2" in
    sha256sum) printf '%s  %s\n' "$hash" "${1##*/}" > "$1.sha256" ;;
    bare) printf '%s' "$hash" > "$1.sha256" ;;
    misnamed) printf '%s  %s\n' "$hash" other.tar.gz > "$1.sha256" ;;
  esac
}

# Keep these checks local: every GitHub and Git call goes through one of these fixtures.
gh() {
  case "$1/$2" in
    api/--paginate)
      case "$scenario" in
        newer-beta) printf 'true\tv2.0.0-beta.1\n' ;;
        override-ancestry|older-stable) printf 'false\tv1.1.0\n' ;;
        repeat-stable|repeat-bare-stable|different-assets) printf 'false\tv1.0.0\n' ;;
      esac ;;
    api/--method)
      [[ "$scenario" == tag-mismatch ]] && return 1
      return 0 ;;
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
      case "$scenario" in
        promote-with-mac|repeat-stable|different-assets)
          echo '{"draft":false,"prerelease":true,"immutable":true,"assets":[{"name":"epic-osx-arm64.tar.gz"},{"name":"epic-osx-arm64.tar.gz.sha256"}]}' ;;
        partial-mac-pair)
          echo '{"draft":false,"prerelease":true,"immutable":true,"assets":[{"name":"epic-osx-arm64.tar.gz"}]}' ;;
        promote-with-installers)
          echo '{"draft":false,"prerelease":true,"immutable":true,"assets":[{"name":"install.ps1"},{"name":"install.ps1.sha256"},{"name":"install.sh"},{"name":"install.sh.sha256"}]}' ;;
        partial-installers)
          echo '{"draft":false,"prerelease":true,"immutable":true,"assets":[{"name":"install.ps1"},{"name":"install.ps1.sha256"}]}' ;;
        *) echo '{"draft":false,"prerelease":true,"immutable":true,"assets":[]}' ;;
      esac ;;
    "api/repos/$GH_REPO/releases/tags/v1.0.0")
      echo '{"draft":false,"prerelease":false,"immutable":true}' ;;
    release/download)
      local tag=$3 directory=. asset format=sha256sum
      shift 3
      if [[ "$1" == --dir ]]; then directory=$2; shift 2; fi
      asset=$2
      case "$scenario/$tag" in
        promote-bare-checksums/*|repeat-bare-stable/v1.0.0) format=bare ;;
        misnamed-checksum/*) format=misnamed ;;
      esac
      if [[ "$scenario" == partial-installers && "$asset" == install.sh ]]; then
        echo 'no assets match the file pattern' >&2
        return 1
      fi
      printf '%s\n' "$asset" > "$directory/$asset"
      if [[ "$scenario" != partial-mac-pair || "$asset" != epic-osx-arm64.tar.gz ]]; then
        sidecar "$directory/$asset" "$format"
      fi
      if [[ "$tag" == v1.0.0 && "$scenario" == different-assets && "$asset" == epic-osx-arm64.tar.gz ]]; then
        echo different > "$directory/$asset"
      fi ;;
    release/create)
      shift 2
      printf '%s\n' "$@" > publish-call ;;
    attestation/verify)
      [[ $# == 12 && "$4" == --repo && "$5" == "$GH_REPO" &&
        "$6" == --signer-workflow && "$7" == "$GH_REPO/.github/workflows/beta-release.yml" &&
        "$8" == --source-ref && "$9" == refs/heads/main &&
        "${10}" == --source-digest && "${11}" == "$SHA" && "${12}" == --deny-self-hosted-runners ]] || return 90
      printf '%s\n' "$3" >> verified-build-assets
      [[ "$3" != "${REJECTED_ASSET:-}" ]] ;;
    *) echo "Unexpected gh fixture call: $*" >&2; return 90 ;;
  esac
}
git() {
  [[ "$scenario" != override-ancestry ]] || return 1
  echo "Unexpected git fixture call: $*" >&2
  return 90
}
export -f gh git sidecar

run_case() (
  export scenario=$1
  mkdir "$scratch/$scenario"
  cd "$scratch/$scenario"
  mkdir -p release/unsigned release/signed
  for archive in release/signed/epic-win-x64.zip release/unsigned/epic-{linux-x64,osx-arm64}.tar.gz; do
    printf '%s\n' "$archive" > "$archive"
    sidecar "$archive" sha256sum
  done
  if [[ "$scenario" == missing-mac-checksum ]]; then
    rm release/unsigned/epic-osx-arm64.tar.gz.sha256
  fi
  if [[ "$scenario" == bare-beta-checksum ]]; then
    sidecar release/unsigned/epic-linux-x64.tar.gz bare
  fi
  local outcome=passed
  bash "$scripts/$2" > output 2>&1 || outcome=failed
  if [[ "$outcome" != "$3" ]] || { [[ -n "$4" ]] && ! grep -Fq -- "$4" output; }; then
    cat output >&2
    echo "$scenario: unexpected result: $outcome" >&2
    exit 1
  fi
  case "$scenario" in
    fresh-beta)
      grep -Fxq -- '--verify-tag' publish-call
      grep -Fxq 'release/signed/epic-win-x64.zip' publish-call
      grep -Fxq 'release/signed/epic-win-x64.zip.sha256' publish-call
      grep -Fxq 'release/unsigned/epic-linux-x64.tar.gz' publish-call
      grep -Fxq 'release/unsigned/epic-linux-x64.tar.gz.sha256' publish-call
      grep -Fxq 'release/unsigned/epic-osx-arm64.tar.gz' publish-call
      grep -Fxq 'release/unsigned/epic-osx-arm64.tar.gz.sha256' publish-call
      (cd release/unsigned && sha256sum --check --strict epic-linux-x64.tar.gz.sha256 epic-osx-arm64.tar.gz.sha256)
      for installer in install.ps1 install.sh; do
        grep -Fxq "release/installers/$installer" publish-call
        grep -Fxq "release/installers/$installer.sha256" publish-call
        cmp -s "release/installers/$installer" "$scripts/../$installer"
      done
      (cd release/installers && sha256sum --check --strict install.ps1.sha256 install.sh.sha256) ;;
    promote-bare-checksums)
      grep -Fxq 'epic-win-x64.zip.sha256' publish-call
      grep -Fxq 'epic-linux-x64.tar.gz.sha256' publish-call
      sha256sum --check --strict epic-win-x64.zip.sha256 epic-linux-x64.tar.gz.sha256 ;;
    promote-with-mac)
      grep -Fxq 'epic-osx-arm64.tar.gz' publish-call
      grep -Fxq 'epic-osx-arm64.tar.gz.sha256' publish-call
      if grep -q '^install\.' publish-call; then echo "$scenario: promoted installers the beta does not carry" >&2; exit 1; fi ;;
    promote-with-installers)
      for installer in install.ps1 install.sh; do
        grep -Fxq "$installer" publish-call
        grep -Fxq "$installer.sha256" publish-call
      done
      sha256sum --check --strict install.ps1.sha256 install.sh.sha256 ;;
    promote-legacy)
      grep -Fxq 'epic-win-x64.zip' publish-call
      grep -Fxq 'epic-linux-x64.tar.gz' publish-call
      if grep -q '^install\.' publish-call; then echo "$scenario: promoted installers the beta does not carry" >&2; exit 1; fi
      ! grep -Fq 'epic-osx-arm64' publish-call ;;
    *) test ! -f publish-call ;;
  esac
)

run_case fresh-beta publish-beta.sh passed ''
run_case missing-mac-checksum publish-beta.sh failed 'Missing release archive or checksum'
run_case bare-beta-checksum publish-beta.sh failed 'Checksum file must hold "<sha256>  epic-linux-x64.tar.gz"'
run_case tag-mismatch publish-beta.sh failed 'points to a different commit'
run_case newer-beta publish-beta.sh passed 'Skipping candidate'
run_case override-ancestry publish-beta.sh failed 'not an ancestor'
run_case off-main promote-stable.sh failed 'not reachable from main'
run_case older-stable promote-stable.sh failed 'Cannot make'
run_case promote-with-mac promote-stable.sh passed ''
run_case promote-legacy promote-stable.sh passed ''
run_case promote-bare-checksums promote-stable.sh passed ''
run_case misnamed-checksum promote-stable.sh failed 'Unexpected checksum file format: epic-win-x64.zip.sha256'
run_case partial-mac-pair promote-stable.sh failed 'epic-osx-arm64.tar.gz.sha256'
run_case promote-with-installers promote-stable.sh passed ''
run_case partial-installers promote-stable.sh failed 'no assets match the file pattern'
run_case repeat-stable promote-stable.sh passed 'already matches'
run_case repeat-bare-stable promote-stable.sh passed 'already matches'
run_case different-assets promote-stable.sh failed 'Existing stable release differs'

(
  cd "$scratch/fresh-beta"
  export GITHUB_REPOSITORY=$GH_REPO GITHUB_SHA=$SHA
  subjects=(release/signed/epic-win-x64.zip release/unsigned/epic-{linux-x64,osx-arm64}.tar.gz scripts/install.{ps1,sh})
  bash "$scripts/verify-build-attestations.sh" "${subjects[@]}"
  diff -u <(printf '%s\n' "${subjects[@]}") verified-build-assets

  : > verified-build-assets
  if REJECTED_ASSET=${subjects[1]} bash "$scripts/verify-build-attestations.sh" "${subjects[@]}"; then
    echo 'Verification accepted a file without a matching attestation.' >&2
    exit 1
  fi
  diff -u <(printf '%s\n' "${subjects[@]:0:2}") verified-build-assets
)
echo 'Release policy checks passed.'
