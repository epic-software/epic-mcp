# Set up Epic MCP

Start with the [quick start](README.md#quick-start) if you have a supported release package. Use the source path below if packages aren't available to you.

## Build from source

Install Git, [the pinned .NET SDK](global.json), PowerShell 7 or later, and Node.js 24 or later. To register automatically, also put the Codex CLI on your `PATH`. Then run:

```powershell
git clone https://github.com/epic-software/epic-mcp.git
cd epic-mcp
./epic.ps1 doctor
./epic.ps1 setup -Register
```

Setup publishes and verifies the host, prepares the database, and registers Epic with Codex. Omit `-Register` to print the registration command instead. Use [client setup](docs/client-setup.md) for a different client.

## Get an approved package

If a release requires repository access, download the correct archive and checksum from [Releases](https://github.com/epic-software/epic-mcp/releases) while signed in. Before extracting it, compare `Get-FileHash -Algorithm SHA256 <archive>` on Windows or `sha256sum <archive>` on Linux against the published `.sha256` file. Then use the [packaged host setup](docs/client-setup.md#connect-a-client). A package for one operating system or architecture won’t run on another.

## Update or recover an installation

Stop clients before updating. Rerun the release installer, or run `./epic.ps1 update -Name epic` for a source installation. The updater prepares a database copy and retains the prior database after a successful update.

To recover an older version, restore its matching pre-upgrade database. To uninstall, remove the MCP registration and the installed binaries. Decide separately whether to retain or delete the database. See [update and recovery](scripts/README.md#update-guarantees-and-recovery).

## Reference

- [MCP configuration, available modules, and local browser use](docs/client-setup.md)
- [GitHub and Azure DevOps credentials](docs/provider-access.md)
- [Install, publish, and maintain a database](scripts/README.md)
- [Build, tests, and contribution conventions](CONTRIBUTING.md)
