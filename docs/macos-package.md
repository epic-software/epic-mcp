# Install Epic on Apple Silicon

Epic runs on Apple Silicon Macs. For Windows or Linux, use the [quick start](../README.md#quick-start) instead.

- [First install](#first-install): Set up a new Epic database and register **epic** in Codex.
- [Update an existing install](#update-an-existing-install): Keep your server name and database, even if your existing registration is named **epic-macos-check**.
- [Test an isolated build](#test-an-isolated-build): Use **epic-macos-test** with its own database.

## Extract the package

For a release published before manifest signing, use the [archived package instructions](https://github.com/epic-software/epic-mcp/blob/301a4d794b75f5e561c89dbed9a9664363669bfa/docs/macos-package.md#extract-the-package) during rollout. Use the signed release check below for the first signed beta and later releases.

Download `epic-osx-arm64.tar.gz`, `epic-release.json` and `epic-release.json.sig` from the same [GitHub release](https://github.com/epic-software/epic-mcp/releases). Use this guide from the trusted main branch for its pinned release keys. Open a native arm64 terminal in the download directory with `openssl` and `jq` available. Set `tag` to the release tag you chose.

```sh
install_dir=$(
  set -e
  umask 077
  if [ "$(uname -m)" != arm64 ]; then
    printf '%s\n' 'Open a native arm64 terminal on an Apple Silicon Mac.' >&2
    exit 1
  fi
  tag='v1.2.3'
  archive=epic-osx-arm64.tar.gz
  manifest=epic-release.json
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
  mkdir -p "$HOME/.local/share/epic-mcp"
  package_dir=$(mktemp -d "$HOME/.local/share/epic-mcp/macos.XXXXXX")
  tar -xzf "$archive" -C "$package_dir"
  test -x "$package_dir/Epic.Mcp.Host"
  test -x "$package_dir/Epic.Database.Migrations"
  printf '%s\n' "$package_dir"
)
test -n "$install_dir" && printf 'Extracted Epic to %s\n' "$install_dir"
```

The signed archive digest covers every packaged file. Apple Developer ID signing and notarization are separate from this release check. The production key must be pinned in this guide before the first signed beta can pass it.

## Check the runtime

If the extracted archive contains `ASP.NET-CORE-RUNTIME`, install or reuse the arm64 [ASP.NET Core Runtime 11](https://dotnet.microsoft.com/download/dotnet/11.0) before continuing. The plain .NET Runtime is not enough. For a runtime installed outside the system location, set `DOTNET_ROOT_ARM64` to its absolute directory in the terminal and in the MCP client environment. Run `"$install_dir/Epic.Database.Migrations" --check-runtime` before setting up or updating your database. Older archives without the marker already include the runtime.

## First install

If you already use Epic on this Mac, follow [the update instructions](#update-an-existing-install) instead. Otherwise, [extract the package](#extract-the-package) and run this in the same terminal.

```sh
(
  set -e
  umask 077
  test -n "$install_dir"
  command -v codex >/dev/null
  if codex mcp get epic >/dev/null 2>&1 || codex mcp get epic-macos-check >/dev/null 2>&1; then
    printf '%s\n' 'Epic is already registered. Follow the update instructions instead.' >&2
    exit 1
  fi
  database="$HOME/.local/share/Epic/epic.db"
  if [ -e "$database" ] || [ -L "$database" ]; then
    printf '%s\n' 'An Epic database already exists. Reconnect it or follow the update instructions.' >&2
    exit 1
  fi
  mkdir -p "$HOME/.local/share/Epic"
  "$install_dir/Epic.Database.Migrations" prepare "$database"
  codex mcp add epic --env "EPIC_DATABASE=$database" \
    --env MCP_MODULES=reviews,index,workspace-catalog -- "$install_dir/Epic.Mcp.Host"
)
```

If database preparation succeeded but Codex registration failed, fix the Codex error and rerun only the `codex mcp add` command in the same terminal. Replace `$database` in that command with `$HOME/.local/share/Epic/epic.db`; do not rerun `prepare`.

Start a new Codex session and ask it to call `workspace_catalog` on the `epic` MCP server.

## Update an existing install

Do not run the first-install block. Run `codex mcp list` to find your current server name. Run `codex mcp get --json epic` (substitute your actual server name) and copy `EPIC_DATABASE` from `transport.env`. Note the old host path as well.

If `EPIC_DATABASE` is listed in `transport.env_vars` instead, check its value in the environment that starts Codex. With no override, Epic defaults to `~/Library/Application Support/Epic/epic.db` on macOS. Confirm which existing file the host uses before continuing; do not create a replacement if the path is unclear.

1. Quit Codex and any other clients using the database. [Extract the new package](#extract-the-package) into a fresh directory.
2. Replace the example path with the absolute path to the database file. If your configured path is a symbolic link, use the final target file in this block and leave the Codex setting unchanged. Back up the database, prepare a separate copy beside the original, and replace the original only after preparation succeeds:

   ```sh
   (
     set -e
     umask 077
     test -n "$install_dir"
     database='/absolute/path/to/your/existing/epic.db'
     if [ -L "$database" ]; then
       printf '%s\n' 'Use the absolute path to the database file, not its symbolic link.' >&2
       exit 1
     fi
     test -f "$database"
     if [ -e "$database-wal" ] || [ -e "$database-shm" ]; then
       printf '%s\n' 'Close all Epic clients before updating. Do not remove SQLite sidecar files.' >&2
       exit 1
     fi

     migrations="$install_dir/Epic.Database.Migrations"
     if [ -f "$install_dir/ASP.NET-CORE-RUNTIME" ]; then
       "$migrations" --check-runtime
     fi
     backup="$install_dir/epic-before-update.db"
     staging_dir=$(mktemp -d "$database.update.XXXXXX")
     candidate="$staging_dir/epic.db"
     "$migrations" copy "$database" "$backup"
     "$migrations" copy "$backup" "$candidate"
     "$migrations" prepare "$candidate"
     test ! -e "$candidate-wal"
     test ! -e "$candidate-shm"
     mv -f "$candidate" "$database"
     rmdir "$staging_dir" || :
     printf 'New Codex command: %s\n' "$install_dir/Epic.Mcp.Host"
   )
   ```

3. If the update block succeeds, update `command` in the existing Codex MCP server entry to the printed host path. In the default setup this is in `~/.codex/config.toml`, under `[mcp_servers.<your-server-name>]`. Keep the existing server name, arguments, and environment, especially `EPIC_DATABASE`. If the new package uses a custom runtime, add or update `DOTNET_ROOT_ARM64` in the server’s `env` with the absolute runtime directory used for the check.
4. Start a new Codex session. Use an already enabled Epic tool to look up something you recognize. If Workspace Catalog is enabled, call `workspace_catalog` and confirm your existing workspaces are listed.

If preparation fails, the existing database stays in place. Retry with a freshly extracted package after resolving the error. Keep `epic-before-update.db` and the old package for rollback. If the live database is inside the old package directory (as in the original `epic-macos-check` setup), leave that directory in place and copy any rollback files separately. To roll back after a schema upgrade, stop all Epic clients and restore the matching pre-upgrade backup before starting the old host.

## Test an isolated build

For a specific commit, download its `epic-osx-arm64-<commit>-<attempt>` artifact from a trusted **Apple Silicon package check** run and unpack the outer ZIP first. The artifact expires after 14 days. In that directory, require a matching checksum with `shasum -a 256 -c epic-osx-arm64.tar.gz.sha256`, then extract the archive to a fresh directory and set `install_dir` to that directory. Use a scratch database and the dedicated `epic-macos-test` registration. If that name already exists, choose an unused test name or reuse the intended test registration.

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
