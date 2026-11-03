# Getting started

This is a source-build guide; a packaged release and supported platform matrix have not yet been established. The repository pins the exact .NET SDK in `global.json` (currently a .NET 11 preview) and requires PowerShell and Node.js 24 or newer. Install that SDK before building.

## Build and verify

From the repository root:

```powershell
./scripts/Test-Epic.ps1
npm ci
npm test
npm run build
```

The .NET script publishes the real host and modules and test fixtures, then runs the solution tests. Results are written under `artifacts/verification`. To publish a separate host for use with a client, run `./scripts/Publish-Epic.ps1`; it writes to `artifacts/epic` and requires an empty destination.

## Connect an MCP client

The host uses stdio. In a client that accepts a command, arguments and environment variables for a local MCP server, use `dotnet` as the command and the absolute path to `artifacts/epic/Epic.Mcp.Host.dll` as its argument. Select modules through `MCP_MODULES`; an unset value selects the core host only. The following illustrates the common JSON shape on Windows; replace the path and adapt the wrapper to your client:

```json
{
  "command": "dotnet",
  "args": ["C:\\path\\to\\epic-mcp\\artifacts\\epic\\Epic.Mcp.Host.dll"],
  "env": { "MCP_MODULES": "prompt-assistance" }
}
```

Restart the client, inspect the server's discovered tools, and invoke `prompt_select_instruction` with a non-empty `prompt`, for example `Explain this code`. The exact client configuration format varies; this example still needs verification with a named client and the pinned SDK.

Available module IDs are `analysis`, `findings`, and `prompt-assistance`; separate them with commas to select more than one. Findings uses a local database; see [its configuration](src/Epic.Labs.Findings/README.md). Restrict actions with `MCP_ALLOWED_ACTIONS` when appropriate; if unset, all selected actions are allowed.

## Model workspace

The TypeScript model workspace is separate from the MCP stdio host. After `npm ci`, run `npm run build` and `npm start`, then visit http://127.0.0.1:3000. Its default SQLite file is `data/model.sqlite`; `DDD_DATABASE` overrides the path.
