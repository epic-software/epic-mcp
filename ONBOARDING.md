# Install Epic MCP

Use the [Quick Start](README.md#quick-start) for a stable install on Windows or Linux. On Apple Silicon, follow the [macOS guide](docs/macos-package.md).

## Use the public installer

**Already using Epic?** Check the command in your client's MCP settings before switching channels.

- **Installer-managed host under `current`** — Switching channels replaces this host. Follow the [update guide](docs/install/manage.md#update-an-installer-managed-copy) first. Pass the active `EPIC_DATABASE` path with `-Database` in PowerShell or `--database` in Bash.
- **Extracted archive** — [Update a manual archive](docs/install/manage.md#update-a-manual-archive). Prepare a database copy, then switch the client command and `EPIC_DATABASE` together. The installer can upgrade the original database while your client still runs the old host.
- **Source checkout** — Use the [source update command](scripts/README.md#source-workflows) for your registered name.

For an isolated trial, [extract the beta archive](#install-from-an-archive) into a separate folder. Choose a new database path before running the preparation command and register the new host and database under a separate name such as `epic-beta`. Leave your existing registration unchanged.

The default stable release ([v0.0.1](https://github.com/epic-software/epic-mcp/releases/tag/v0.0.1)) supports Windows and Linux x64. For Apple Silicon, choose a beta that includes `epic-osx-arm64.tar.gz`. The commands below select the latest public beta. For a specific [public release](https://github.com/epic-software/epic-mcp/releases), replace `-Beta` with `-Version TAG` on Windows or `--beta` with `--version TAG` on Linux or macOS. Replace `TAG` with the exact release tag.

**Windows x64 · PowerShell**

If your PowerShell policy blocks script files, use a [verified archive](#install-from-an-archive) instead. Don't change the policy just for this install.

```powershell
$installer = Join-Path ([IO.Path]::GetTempPath()) ('epic-install-' + [Guid]::NewGuid().ToString('N') + '.ps1')
try {
    Invoke-WebRequest 'https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.ps1' -OutFile $installer -ErrorAction Stop
    & $installer -Beta
} finally {
    if (Test-Path -LiteralPath $installer) { Remove-Item -LiteralPath $installer }
}
```

**Linux x64 or Apple Silicon · Bash** (requires `curl`, `tar`, and Python 3)

```bash
installer=$(curl -fsSL https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.sh) && bash -c "$installer" -- --beta
```

For a scripted install without agent setup, pass `-Client skip` on Windows or `--client skip` on Linux or macOS. The interactive menu needs a terminal. See [client tutorials](docs/install/README.md#connect-your-agent) for manual registration or the [beta tool reference](docs/mcp-tool-reference.md) if you're integrating with Epic directly.

To inspect the installer before running it, download a tagged asset such as [install.ps1](https://github.com/epic-software/epic-mcp/releases/download/v0.3.1-beta.22/install.ps1) or [install.sh](https://github.com/epic-software/epic-mcp/releases/download/v0.3.1-beta.22/install.sh) from [v0.3.1-beta.22](https://github.com/epic-software/epic-mcp/releases/tag/v0.3.1-beta.22). [Verify its build provenance](docs/release-maintenance.md#verify-build-provenance-manually). To install that same package, pass `-Version v0.3.1-beta.22` or `--version v0.3.1-beta.22` when running the saved script.

## Install from an archive

1. Download your platform's archive and checksum from the same [public release](https://github.com/epic-software/epic-mcp/releases). [Verify the download](docs/install/verify.md) before opening it.
2. Extract into a new folder and [check the runtime](docs/install/local-mcp.md#check-the-runtime). [Prepare a fresh database and find the host path](docs/install/local-mcp.md#prepare-a-fresh-database).
3. [Connect your agent](docs/install/README.md#connect-your-agent) with those two paths and try a real Epic tool call.

## Build from source

See [Contributing](CONTRIBUTING.md#build-and-test) if you want to build or change Epic itself.

## Update or recover an installation

See [Update, recover, or uninstall](docs/install/manage.md). Stop your agent before changing Epic's files, and keep a copy of your database before updating a manual install.
