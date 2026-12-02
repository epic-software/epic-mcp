# Apple Silicon package check

Download the `epic-osx-arm64-<commit>-<attempt>` artifact from a successful **Apple Silicon package check** run for the commit you want to test. The artifact requires repository access and expires after 14 days. Unpack the outer ZIP to get `epic-osx-arm64.tar.gz` and its SHA-256 checksum. The inner archive targets Apple Silicon and includes its own .NET runtime.

## Install and verify

On the Mac, open a terminal in the directory containing the inner archive and checksum.

```sh
(
  set -e
  sw_vers
  uname -m
  test "$(uname -m)" = arm64
  shasum -a 256 -c epic-osx-arm64.tar.gz.sha256
  mkdir -p "$HOME/.local/share/epic-mcp"
  install_dir=$(mktemp -d "$HOME/.local/share/epic-mcp/macos-check.XXXXXX")
  tar -xzf epic-osx-arm64.tar.gz -C "$install_dir"
  test -x "$install_dir/Epic.Mcp.Host"
  test -x "$install_dir/Epic.Database.Migrations"
  "$install_dir/Epic.Database.Migrations" prepare "$install_dir/epic.db"
  codex mcp add epic-macos-check --env "EPIC_DATABASE=$install_dir/epic.db" \
    --env MCP_MODULES=reviews,index,workspace-catalog -- "$install_dir/Epic.Mcp.Host"
)
```

Start a new Codex session and ask Epic to call `workspace_catalog`. Record the commit, macOS version, architecture, install method, and result. When reproducing an installation failure, include the original method and error if available.

The package has no Apple Developer ID signature or notarization. The checksum verifies the archive bytes. If macOS blocks an executable, record the exact Gatekeeper message.

## Build locally if the runner is unavailable

The GitHub workflow checks the extracted package on an Apple Silicon runner. The job has a 25-minute execution limit once assigned, and runner availability governs queue time.

Check out the commit to test on an Apple Silicon Mac and install the [source prerequisites](../README.md#prerequisites). Run these commands from the repository root.

```sh
npm ci --prefix src/index-app
pwsh -File ./epic.ps1 publish -Runtime osx-arm64 -SelfContained -Output artifacts/macos-local
node scripts/release/smoke-package.mjs artifacts/macos-local
```

Use the absolute path of `artifacts/macos-local` as `install_dir` in the database preparation and client registration commands above. Record that the source-build route was used.
