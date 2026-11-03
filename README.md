# Epic MCP

Epic MCP is a modular MCP server with a .NET host and optional modules for analysis, findings, and prompt assistance. The repository also contains a TypeScript model workspace.

## Prerequisites

- The exact .NET SDK version in `global.json` (currently a .NET 11 release candidate).
- PowerShell and Node.js 24 or later.

## Build and test

From the repository root:

```powershell
./scripts/Test-Epic.ps1
npm ci
npm test
npm run build
```

The .NET verification script publishes the host and modules and runs the solution tests. It writes results under `artifacts/verification`.

To publish the MCP host and modules separately:

```powershell
./scripts/Publish-Epic.ps1
```

This writes to `artifacts/epic`. The host uses stdio for MCP; set `MCP_MODULES` to a comma-separated list of module IDs (`analysis`, `findings`, `prompt-assistance`) to select modules. An unset value selects the core host only. See [findings persistence](src/Epic.Labs.Findings/README.md) for its database configuration.

The TypeScript workspace can be built and served locally with `npm run build` followed by `npm start` (http://127.0.0.1:3000).

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). Epic MCP is licensed under Apache License 2.0 subject to the Commons Clause. These terms make the project source-available; see [LICENSE](LICENSE) and [COMMONS_CLAUSE.md](COMMONS_CLAUSE.md).
