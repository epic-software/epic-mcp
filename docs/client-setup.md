# Client setup

## Connect a client

The release installer prints a registration command; it does not register the client. A manually extracted Windows or Linux package uses its bundled database tool and registers the packaged host over stdio.

| Setting | Packaged build | Source publish |
| --- | --- | --- |
| Command | Absolute path to `Epic.Mcp.Host.exe` (Windows) or `Epic.Mcp.Host` (Linux) | `dotnet` |
| Arguments | None | Absolute path to `Epic.Mcp.Host.dll` |
| Environment | `EPIC_DATABASE` and `MCP_MODULES` | `EPIC_DATABASE` and `MCP_MODULES` |

### Prepare a fresh database

Use an absolute database path. These first-run commands refuse to touch an existing database; choose another path if the file already exists. For an upgrade, stop all Epic clients and [copy the database before preparing it](../ONBOARDING.md#update-or-recover-an-installation).

**Windows PowerShell** (no installer script or execution-policy change required):

```powershell
& {
    $ErrorActionPreference = 'Stop'
    $epicHome = 'C:\absolute\path\to\extracted\epic'
    $database = Join-Path $env:LOCALAPPDATA 'Epic/alpha-first-run.db'
    if (Test-Path -LiteralPath $database) { throw "Choose a fresh database: $database" }
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $database) | Out-Null
    & (Join-Path $epicHome 'Epic.Database.Migrations.exe') prepare $database
    if ($LASTEXITCODE -ne 0) { throw 'Epic database preparation failed.' }
    codex mcp add epic-alpha --env "EPIC_DATABASE=$database" `
      --env MCP_MODULES=reviews,index,workspace-catalog -- (Join-Path $epicHome 'Epic.Mcp.Host.exe')
    if ($LASTEXITCODE -ne 0) { throw 'Epic registration failed.' }
}
```

**Linux**

```sh
(
  set -e
  epic_home="/absolute/path/to/extracted/epic"
  database="$HOME/.local/share/Epic/alpha-first-run.db"
  if [ -e "$database" ] || [ -L "$database" ]; then
    printf 'Choose a fresh database: %s\n' "$database" >&2
    exit 1
  fi
  mkdir -p "$(dirname "$database")"
  "$epic_home/Epic.Database.Migrations" prepare "$database"
  codex mcp add epic-alpha --env "EPIC_DATABASE=$database" \
    --env MCP_MODULES=reviews,index,workspace-catalog -- "$epic_home/Epic.Mcp.Host"
)
```

Restart Codex and call `workspace_catalog` on `epic-alpha`. For another client, use the command, arguments, and environment in the table above. For a source publish, use [`epic.ps1 database`](../scripts/README.md#source-workflows) with an explicit database path.

## Open a workspace

1. Restart your MCP Apps client and ask it to **Open Epic** (`epic_open`).
2. With Git on the host’s `PATH`, create a workspace, choose your Git checkout folders, and launch it.
3. Open **Changes** for local edits or **Repositories** for hosted reviews. [Configure provider access](provider-access.md) only if you need it.

A text-only stdio client can call `workspace_catalog` and other data tools without rendering an app. Use the browser launchers below for a local interface.

Choosing a workspace links the current chat and can set a project default. Enable **Settings > Workspace linking > Ask before linking a workspace to a chat or project** to confirm each link. Integrating clients should send stable thread and project identities using `context` or `epic/context` metadata; Epic doesn't infer them from display names.

## Module selection

Select which optional modules to load with the comma-separated `MCP_MODULES` variable. Check your package’s supported modules before opting in.

| Module | What it provides |
| --- | --- |
| `workspace` | Workspace setup, repositories, and local changes. Always loaded. |
| `reviews` | PR reviews, Flags, and Findings. Requires `workspace-catalog`. |
| `index` | Knowledge indexes, documents, and dossiers. |
| `workspace-catalog` | Workspace and repository discovery. |
| `designer` | Context definitions, scenarios, process flows, requirements, and implementation evidence. |

The installer’s printed registration command enables `reviews,index,workspace-catalog`. Add `designer` only if the selected package includes it and you want to test it. Use the app switcher to change views. Clients can request a view with `epic_open`, or set `MCP_DEFAULT_MODULE` to select the initial view. Existing integrations can still use `index_open` to open Index.

## Open the interface in a browser

After `./epic.ps1 setup` creates the named launcher, open the workspace in PowerShell:

```powershell
./epic.ps1 workspace  # Alternatively: ./epic.ps1 index or ./epic.ps1 designer
```

For a standalone source publish without a named launcher, point it at the published directory and its prepared database:

```powershell
./epic.ps1 workspace -Build '/absolute/path/to/publish' -Database '/absolute/path/to/epic.db'
```

Open the printed loopback URL. Treat its session key as private. `EPIC_BROWSER_PORT` sets the host page port; the app uses a separate local origin. `EPIC_WORKSPACE_CONTEXT` can supply `authority`, `threadId`, and `projectId`. If set in the launching environment, provider credentials and scopes are passed to Epic; see [provider access](provider-access.md).
