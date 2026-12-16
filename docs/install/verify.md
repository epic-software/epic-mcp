# Verify an Epic download

Download the archive and its matching `.sha256` file from the **same** [GitHub release](https://github.com/epic-software/epic-mcp/releases). Open a terminal in the download folder before running the command. Do not extract or run a file if its checksum does not match.

For Apple Silicon installs, updates and rollbacks, check the release assets first. The checksum procedure below covers releases distributed with a `.sha256` file alone or with GitHub attestations. If a release includes `epic-release.json` and its signature, follow that release's signed-manifest verification instructions before extracting. If you can't verify the signature with a trusted Epic key, stop.

**Windows x64 · PowerShell**

```powershell
& {
    $archive = 'epic-win-x64.zip'
    $sidecar = Get-Content -LiteralPath "$archive.sha256" -Raw -ErrorAction Stop
    $expected = ([string]$sidecar).Trim() -split '\s+' | Select-Object -First 1
    if ($expected -notmatch '^[0-9a-f]{64}$') { throw 'The Epic checksum file is invalid.' }

    $actual = (Get-FileHash -LiteralPath $archive -Algorithm SHA256 -ErrorAction Stop).Hash
    if ($actual -ne $expected) { throw 'The Epic archive checksum does not match.' }
    'Checksum matches.'
}
```

**Linux or Apple Silicon · Bash**

```bash
(
  set -euo pipefail
  archive='epic-linux-x64.tar.gz'
  # On Apple Silicon use: archive='epic-osx-arm64.tar.gz'
  expected=$(awk 'NR == 1 {print $1}' "$archive.sha256")
  actual=$(shasum -a 256 "$archive" | awk '{print $1}')
  if [[ "$actual" != "$expected" ]]; then
    printf '%s\n' 'The Epic archive checksum does not match.' >&2
    exit 1
  fi
  printf '%s\n' 'Checksum matches.'
)
```

The check reads the first value in the sidecar, so it also works with older public releases that contain only the hash. Use the same asset name as your download. If Linux doesn't have `shasum`, replace `shasum -a 256` with `sha256sum`.

A checksum checks the downloaded bytes. On Windows, prefer the [installer](../../README.md#quick-start), which also verifies Epic's publisher signatures. For a manual Windows install, check the digital signatures of the Epic executables before running them. If your release includes a GitHub build attestation, you can separately [verify where it was built](../release-maintenance.md#verify-build-provenance-manually).
