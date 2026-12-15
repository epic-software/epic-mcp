# Install Epic MCP

Use the [Quick Start](README.md#quick-start) for a stable install on Windows or Linux. On Apple Silicon, follow the [macOS guide](docs/macos-package.md).

## Use the public installer

**Already using Epic?** Switching channels replaces the active installation. Follow the [update guide](docs/install/manage.md) first. Record the installed release tag and the absolute `EPIC_DATABASE` path from your client, then close all Epic clients. Pass that path to the installer with `-Database` in PowerShell or `--database` in Bash. Otherwise the installer may prepare a different database.

For an isolated trial, [extract the beta archive](#install-from-an-archive) into a separate folder. Choose a new database path before running the preparation command and register the new host and database under a separate name such as `epic-beta`. Leave your existing registration unchanged.

Installers use the latest stable release by default. The commands below select the latest public beta. For a specific [public release](https://github.com/epic-software/epic-mcp/releases), replace `-Beta` with `-Version TAG` on Windows or `--beta` with `--version TAG` on Linux or macOS. Replace `TAG` with the exact release tag.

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

To inspect a versioned installer, use the `install.ps1` or `install.sh` asset from its [release](https://github.com/epic-software/epic-mcp/releases), when available. [Verify its build provenance](docs/release-maintenance.md#verify-build-provenance-manually) before running it.

## Install from an archive

1. Download your platform's archive and checksum from the same [public release](https://github.com/epic-software/epic-mcp/releases). [Verify the download](docs/install/verify.md) before opening it.
2. Extract into a new folder. [Prepare a fresh database and find the host path](docs/install/local-mcp.md#prepare-a-fresh-database).
3. [Connect your agent](docs/install/README.md#connect-your-agent) with those two paths and try a real Epic tool call.

## Build from source

See [Contributing](CONTRIBUTING.md#build-and-test) if you want to build or change Epic itself.

## Update or recover an installation

See [Update, recover, or uninstall](docs/install/manage.md). Stop your agent before changing Epic's files, and keep a copy of your database before updating a manual install.
