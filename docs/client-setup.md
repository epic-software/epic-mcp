# Client setup

## Connect a client

The normal release installer prints the values to register. For a manually extracted Windows or Linux package, use its bundled database tool to prepare an absolute database path, then register the packaged host as an MCP server over stdio.

| Setting | Packaged build | Source publish |
| --- | --- | --- |
| Command | Absolute path to `Epic.Mcp.Host.exe` (Windows) or `Epic.Mcp.Host` (Linux) | `dotnet` |
| Arguments | None | Absolute path to `Epic.Mcp.Host.dll` |
| Environment | `EPIC_DATABASE` and `MCP_MODULES` | `EPIC_DATABASE` and `MCP_MODULES` |

Set `EPIC_DATABASE` to an absolute, prepared path. For example, on Linux with an extracted package and `epic_home` pointing to its absolute path:

```sh
epic_home="/absolute/path/to/extracted/epic"
database="$HOME/.local/share/Epic/epic.db"
mkdir -p "$(dirname "$database")"
"$epic_home/Epic.Database.Migrations" prepare "$database"
codex mcp add epic --env "EPIC_DATABASE=$database" \
  --env MCP_MODULES=reviews,index,workspace-catalog -- "$epic_home/Epic.Mcp.Host"
codex mcp list
```

Stop running Epic clients before preparing or replacing a database. For a source publish, use [`epic.ps1 database`](../scripts/README.md#source-workflows). See [update and recovery](../scripts/README.md#update-guarantees-and-recovery) for older databases and rollback.

## Open a workspace

1. Restart your client and ask it to **Open Epic** (`epic_open`).
2. Create a workspace, choose your Git checkout folders, and launch it.
3. Open **Changes** for local edits or **Repositories** for hosted reviews. [Configure provider access](provider-access.md) only if you need it.

An MCP Apps client displays the interface. A stdio client without MCP Apps can still call Epic’s data tools. Use the browser launchers below for a local interface.

Choosing a workspace links the current chat and can set a project default. Enable **Settings > Workspace linking > Ask before linking a workspace to a chat or project** to confirm each link. Integrating clients should send stable thread and project identities using `context` or `epic/context` metadata; Epic doesn’t infer them from display names.

## Module selection

All modules ship together. Select which ones to load with the comma-separated `MCP_MODULES` variable.

| Module | What it provides |
| --- | --- |
| `workspace` | Workspace setup, repositories, and local changes. Always loaded. |
| `reviews` | PR reviews, Flags, and Findings. Requires `workspace-catalog`. |
| `index` | Knowledge indexes, documents, and dossiers. |
| `workspace-catalog` | Workspace and repository discovery. |
| `designer` | Context definitions, scenarios, process flows, requirements, and implementation evidence. |

The installer registers `reviews,index,workspace-catalog`. Add `designer` to opt in. With multiple views, use the app switcher. Clients can request a view with `epic_open`, or set `MCP_DEFAULT_MODULE` to select the initial view. Existing integrations can still use `index_open` to open Index.

## Open the interface in a browser

With a source checkout, a prepared host, and a database, run one command in PowerShell:

```powershell
./epic.ps1 workspace  # Alternatively: ./epic.ps1 index or ./epic.ps1 designer
```

Open the printed loopback URL. Treat its session key as private. `EPIC_BROWSER_PORT` sets the host page port; the app uses a separate local origin. `EPIC_WORKSPACE_CONTEXT` can supply `authority`, `threadId`, and `projectId`. If set in the launching environment, provider credentials and scopes are passed to Epic; see [provider access](provider-access.md).
