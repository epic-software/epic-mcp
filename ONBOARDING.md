# Set up Epic MCP

Start with the [quick start](README.md#quick-start). Release packages include the .NET runtime. For Apple Silicon, use the [manual macOS setup](docs/macos-package.md).

## Connect to a hosted Epic instance

Follow [Hosted MCP setup](docs/hosted-mcp.md) for a direct remote connector or the Windows app with shared Index and Backlog. The standard installer registers a standalone server.

## Get an approved package

For the internal Alpha, check the [Alpha handoff](https://github.com/epic-software/epic-mcp/issues/45) for the exact tag. The tested Designer candidate is [`main-45-1`](https://github.com/epic-software/epic-mcp/releases/tag/main-45-1); the older `main-42-1` package does not include Designer. Use the tag, not the asset filename alone.

Sign in to GitHub and download your platform’s archive and its `.sha256` file from the same release. If using the authenticated GitHub CLI, specify the tag: `gh release download main-45-1 --repo epic-software/epic-mcp --pattern 'epic-win-x64.zip*'` (use `epic-linux-x64.tar.gz*` for Linux). A signed-in browser does not authenticate the raw installer commands.

On Windows, compare the hash from `Get-FileHash -Algorithm SHA256 <archive>` with the hash at the start of the sidecar. On Linux, run `sha256sum -c epic-linux-x64.tar.gz.sha256` in the download directory. Sidecars published before [#101](https://github.com/epic-software/epic-mcp/issues/101) was fixed, including `main-45-1` and `v0.0.1`, contain only the hash, and `sha256sum -c` rejects them with "no properly formatted checksum lines found". For those, compare `sha256sum epic-linux-x64.tar.gz` with the sidecar. Extract only if they match, then follow [manual Windows or Linux setup](docs/client-setup.md#prepare-a-fresh-database). Add `designer` to the module list if testing Designer on the candidate.

## Use the public installer

Use these commands **only after a stable release and the installer are publicly downloadable**. The installer prepares a local database, then offers a numbered client menu in an interactive terminal. Choose Codex, Claude Code, JetBrains Junie, or skip client setup. Detected Codex and Claude Code CLIs can register Epic. Junie offers user-level CLI setup when available and shows manual IDE setup.

If only a public beta is available, download the exact announced beta tag from [Releases](https://github.com/epic-software/epic-mcp/releases). Verify its archive using the checksum from the same tag, then follow [manual Windows or Linux setup](docs/client-setup.md#prepare-a-fresh-database). Do not use the unversioned installer commands below for a beta-only release.

**Windows PowerShell**

```powershell
$installer = Join-Path ([IO.Path]::GetTempPath()) ('epic-install-' + [Guid]::NewGuid().ToString('N') + '.ps1')
try {
    Invoke-WebRequest https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.ps1 -OutFile $installer -ErrorAction Stop
    & $installer
} finally {
    if (Test-Path -LiteralPath $installer) { Remove-Item -LiteralPath $installer }
}
```

If Windows blocks the script, [use the manual package route](docs/client-setup.md#prepare-a-fresh-database) instead of changing execution policy.

**Linux** (requires `curl`, `tar`, and Python 3)

```sh
(
  set -e
  installer=$(mktemp -d)
  trap 'rm -f -- "$installer/download" "$installer/install.sh"; rmdir -- "$installer"' EXIT
  curl -fsSLo "$installer/download" https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.sh
  tr -d '\r' < "$installer/download" > "$installer/install.sh"
  sh "$installer/install.sh"
)
```

For scripted runs, pass `-Client` on Windows or `--client` on Linux with `codex`, `claude`, `junie`, or `skip`. The first three print manual setup and `skip` installs only Epic. With redirected input or output, or when `CI` is set, the installer defaults to printing the Codex command. Use the download-and-run commands above to get the menu in a terminal.

For Junie CLI, the standalone IDE plugin, or Junie in AI Assistant, follow the matching [Junie setup steps](docs/client-setup.md#jetbrains-junie). Run a local client that can launch the installed Epic binary. For example, use the Linux installer with a client running inside WSL, and the Windows installer with a native Windows client.

## Build from source

Install Git, [the pinned .NET SDK](global.json), PowerShell 7 or later, and Node.js 24 or later. To register automatically, also put the Codex CLI on your `PATH`. Then run:

```powershell
git clone https://github.com/epic-software/epic-mcp.git
cd epic-mcp
./epic.ps1 doctor
./epic.ps1 setup -Register
```

Setup publishes and verifies the host, prepares the database, and registers Epic with Codex. Omit `-Register` to print the registration command instead. Use [client setup](docs/client-setup.md) for a different client.

## Update or recover an installation

Stop all Epic clients before updating. Use the route that matches your registration:

- **Release installer:** Rerun it only for the installation it manages.
- **Source launcher set up with `epic.ps1 setup`:** Run `./epic.ps1 update -Name epic` (or use your configured name). This does not update a direct DLL registration.
- **Manual archive or direct DLL:** Keep the old build and its database. Download and verify the replacement in a separate directory. Use the new build’s database tool to `copy <old-absolute-db> <new-absolute-db>` and then `prepare <new-absolute-db>`. Stop if either command fails. Point the client at the new host and prepared copy, and verify a tool call before retiring the old configuration.

To recover an older version, restore its matching pre-upgrade database. To uninstall, remove the MCP registration and the installed binaries. Decide separately whether to retain or delete the database. See [update and recovery](scripts/README.md#update-guarantees-and-recovery).

## Reference

- [MCP configuration, available modules, and local browser use](docs/client-setup.md)
- [GitHub and Azure DevOps credentials](docs/provider-access.md)
- [Install, publish, and maintain a database](scripts/README.md)
- [Build, tests, and contribution conventions](CONTRIBUTING.md)
