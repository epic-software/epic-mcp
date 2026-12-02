# Apple Silicon package check

Download the `epic-osx-arm64-<commit>-<attempt>` artifact from a successful **Apple Silicon package check** run for the commit you want to test. The artifact requires repository access and expires after 14 days. Unpack the outer ZIP to get `epic-osx-arm64.tar.gz` and its SHA-256 checksum. The inner archive targets Apple Silicon and includes its own .NET runtime.

## Install and verify

On the Mac, open a terminal in the directory containing the inner archive and checksum.

```sh
(
  set -e
  architecture=$(uname -m)
  if [ "$architecture" != arm64 ]; then
    printf '%s\n' 'Open a native arm64 terminal on an Apple Silicon Mac. If your terminal is running under Rosetta, reopen it with Open using Rosetta disabled.' >&2
    exit 1
  fi
  sw_vers
  printf '%s\n' "$architecture"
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

Start a new Codex session and ask, “Call `workspace_catalog` on the `epic-macos-check` MCP server and report the result.” Confirm the tool call shows `epic-macos-check` as its server. Record the commit, macOS version, architecture, install method, and result. When reproducing an installation failure, include the original method and error if available.

The package has no Apple Developer ID signature or notarization. The checksum verifies the archive bytes. If macOS blocks an executable, record the exact Gatekeeper message.

## Build locally if the runner is unavailable

The GitHub workflow checks the extracted package on an Apple Silicon runner. The job has a 25-minute execution limit once assigned, and runner availability governs queue time.

Check out the commit to test on an Apple Silicon Mac and install the [source prerequisites](../ONBOARDING.md#build-from-source). Run these commands from the repository root. Each run publishes to a fresh directory and uses that package for both the smoke test and client registration.

```sh
(
  set -e
  if [ "$(uname -m)" != arm64 ]; then
    printf '%s\n' 'Open a native arm64 terminal on an Apple Silicon Mac. If your terminal is running under Rosetta, reopen it with Open using Rosetta disabled.' >&2
    exit 1
  fi
  npm ci --prefix src/index-app
  mkdir -p artifacts
  output=$(mktemp -d artifacts/macos-local.XXXXXX)
  install_dir="$(pwd -P)/$output"
  pwsh -File ./epic.ps1 publish -Runtime osx-arm64 -SelfContained -Output "$output"
  node scripts/release/smoke-package.mjs "$install_dir"
  "$install_dir/Epic.Database.Migrations" prepare "$install_dir/epic.db"
  codex mcp add epic-macos-check --env "EPIC_DATABASE=$install_dir/epic.db" \
    --env MCP_MODULES=reviews,index,workspace-catalog -- "$install_dir/Epic.Mcp.Host"
)
```

Run the `workspace_catalog` check above on `epic-macos-check` and record that the source-build route was used.
