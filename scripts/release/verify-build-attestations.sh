#!/usr/bin/env bash
set -euo pipefail

: "${GITHUB_REPOSITORY:?Set the GitHub repository}"
: "${GITHUB_SHA:?Set the source commit}"
if (( $# == 0 )); then
  echo 'Pass the files that received build attestations.' >&2
  exit 1
fi

for file in "$@"; do
  gh attestation verify "$file" --repo "$GITHUB_REPOSITORY" \
    --signer-workflow "$GITHUB_REPOSITORY/.github/workflows/beta-release.yml" \
    --source-ref "${ATTESTATION_SOURCE_REF:-refs/heads/main}" --source-digest "$GITHUB_SHA" --deny-self-hosted-runners
done
