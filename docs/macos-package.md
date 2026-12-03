# Install Epic on Apple Silicon

Epic runs on Apple Silicon Macs. The archive includes the .NET runtime. For Windows or Linux, use the [quick start](../README.md#quick-start) instead.

- [First install](#first-install): Set up a new Epic database and register **epic** in Codex.
- [Update an existing install](#update-an-existing-install): Keep your server name and database, even if your existing registration is named **epic-macos-check**.
- [Test an isolated build](#test-an-isolated-build): Use **epic-macos-test** with its own database.

## Extract the package

Download `epic-osx-arm64.tar.gz` and its `.sha256` file from the same [GitHub release](https://github.com/epic-software/epic-mcp/releases). Open a native arm64 terminal in the directory containing both files. Run this block, then continue with your chosen setup in the same terminal.

```sh
install_dir=$(
  set -e
  if [ "$(uname -m)" != arm64 ]; then
    printf '%s\n' 'Open a native arm64 terminal on an Apple Silicon Mac.' >&2
    exit 1
  fi
  archive=epic-osx-arm64.tar.gz
  expected=$(awk 'NR == 1 {print $1}' "$archive.sha256")
  printf '%s  %s\n' "$expected" "$archive" | shasum -a 256 -c - >&2
  mkdir -p "$HOME/.local/share/epic-mcp"
  package_dir=$(mktemp -d "$HOME/.local/share/epic-mcp/macos.XXXXXX")
  tar -xzf "$archive" -C "$package_dir"
  test -x "$package_dir/Epic.Mcp.Host"
  test -x "$package_dir/Epic.Database.Migrations"
  printf '%s\n' "$package_dir"
)
test -n "$install_dir" && printf 'Extracted Epic to %s\n' "$install_dir"
```

The checksum verifies the download. The package is not signed with an Apple Developer ID or notarized.

## First install

If you already use Epic on this Mac, follow [the update instructions](#update-an-existing-install) instead.

```sh
(
  set -e
  test -n "$install_dir"
  command -v codex >/dev/null
  if codex mcp get epic >/dev/null 2>&1 || codex mcp get epic-macos-check >/dev/null 2>&1; then
    printf '%s\n' 'Epic is already registered. Follow the update instructions instead.' >&2
    exit 1
  fi
  mkdir -p "$HOME/.local/share/Epic"
  database="$HOME/.local/share/Epic/epic.db"
  "$install_dir/Epic.Database.Migrations" prepare "$database"
  codex mcp add epic --env "EPIC_DATABASE=$database" \
    --env MCP_MODULES=reviews,index,workspace-catalog -- "$install_dir/Epic.Mcp.Host"
)
```

Start a new Codex session and ask it to call `workspace_catalog` on the `epic` MCP server.

## Update an existing install

Do not run the first-install block. Run `codex mcp list` to find your current server name. Run `codex mcp get --json epic` (substitute your actual server name) and copy `EPIC_DATABASE` from `transport.env`. Note the old host path as well.

1. Quit Codex and any other clients using the database. [Extract the new package](#extract-the-package) into a fresh directory.
2. Replace the example path below with the exact existing `EPIC_DATABASE` value. Back it up and prepare that same database with the new release:

   ```sh
   (
     set -e
     test -n "$install_dir"
     database='/absolute/path/to/your/existing/epic.db'
     test -f "$database"
     "$install_dir/Epic.Database.Migrations" copy "$database" "$install_dir/epic-before-update.db"
     "$install_dir/Epic.Database.Migrations" prepare "$database"
     printf 'New Codex command: %s\n' "$install_dir/Epic.Mcp.Host"
   )
   ```

3. If both commands succeed, update only `command` in the existing Codex MCP server entry to the printed host path. In the default setup this is in `~/.codex/config.toml`, under `[mcp_servers.<your-server-name>]`. Keep the existing server name, arguments, and environment, especially `EPIC_DATABASE`.
4. Start a new Codex session. Call `workspace_catalog` on the same server and confirm your existing workspaces are listed.

Keep the old package and `epic-before-update.db` together. If you have to roll back after a schema upgrade, use the old package with its matching database backup. Simply pointing the old host at the upgraded database may not work.

## Test an isolated build

For a specific commit, download its `epic-osx-arm64-<commit>-<attempt>` artifact from the **Apple Silicon package check** run and unpack the outer ZIP first. The artifact expires after 14 days. [Extract the inner archive](#extract-the-package), then use a scratch database and the dedicated `epic-macos-test` registration:

```sh
(
  set -e
  test -n "$install_dir"
  "$install_dir/Epic.Database.Migrations" prepare "$install_dir/epic-test.db"
  codex mcp add epic-macos-test --env "EPIC_DATABASE=$install_dir/epic-test.db" \
    --env MCP_MODULES=reviews,index,workspace-catalog -- "$install_dir/Epic.Mcp.Host"
)
```

Start a new Codex session and call `workspace_catalog` on `epic-macos-test`. An empty catalog is expected for a fresh test database. For an installation failure, report the commit, macOS version, installation method, and exact error.

### Build a test package locally

If the Apple Silicon package check runner is unavailable, install the [source prerequisites](../ONBOARDING.md#build-from-source) and run this from the checkout on an Apple Silicon Mac. It builds and smoke-tests a fresh package, then uses the same isolated test registration as above.

```sh
(
  set -e
  if [ "$(uname -m)" != arm64 ]; then
    printf '%s\n' 'Open a native arm64 terminal on an Apple Silicon Mac.' >&2
    exit 1
  fi
  npm ci --prefix src/index-app
  mkdir -p artifacts
  output=$(mktemp -d artifacts/macos-local.XXXXXX)
  install_dir="$(pwd -P)/$output"
  pwsh -File ./epic.ps1 publish -Runtime osx-arm64 -SelfContained -Output "$output"
  node scripts/release/smoke-package.mjs "$install_dir"
  "$install_dir/Epic.Database.Migrations" prepare "$install_dir/epic-test.db"
  codex mcp add epic-macos-test --env "EPIC_DATABASE=$install_dir/epic-test.db" \
    --env MCP_MODULES=reviews,index,workspace-catalog -- "$install_dir/Epic.Mcp.Host"
)
```
