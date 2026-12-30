# Use Epic with your agent

Start with the [client tutorials](install/README.md#connect-your-agent). For configuration shared by all clients, see [Connect another local MCP client](install/local-mcp.md).

## Open a workspace

Managed worktree operations require Git 2.41.0 or later so Epic can read their registrations before changing a checkout. Choose a workspace folder and parents without filesystem links. Git uses the managed path for every checkout write.

1. Restart your MCP Apps client and ask it to **Open Epic** (`epic_open`).
2. With Git on the host’s `PATH`, create a workspace, choose your Git checkout folders, and launch it.
3. Open **Changes** for local edits or **Repositories** for hosted reviews. [Configure provider access](provider-access.md) only if you need it.

A text-only stdio client can call `workspace_catalog` and other data tools without rendering an app. Use the browser launchers below for a local interface.

After updating Epic, close any Epic view already open, restart the MCP client, and ask it to **Open Epic** again. The new view loads the app assets bundled with the running host. If you use the local browser launcher, restart it after updating and reload the printed URL.

Choosing a workspace links the current chat and can set a project default. Enable **Settings > Workspace linking > Ask before linking a workspace to a chat or project** to confirm each link. The Epic view asks in its own dialog. For model calls, Epic asks through clients that support elicitation. The model asks in the conversation if elicitation is unavailable. Integrating clients should send stable thread and project identities using `context` or `epic/context` metadata; Epic doesn't infer them from display names.

## Module selection

Select which optional modules to load with the comma-separated `MCP_MODULES` variable. Check your package’s supported modules before opting in.

| Module | What it provides |
| --- | --- |
| `workspace` | Workspace setup, repositories, and local changes. Always loaded. |
| `reviews` | PR reviews, Flags, and Findings. Requires `workspace-catalog`. |
| `index` | Knowledge indexes, documents, and dossiers. |
| `workspace-catalog` | Workspace and repository discovery. |
| `designer` | Context definitions, scenarios, process flows, requirements, and implementation evidence. |

The installer’s printed registration enables `reviews,index,workspace-catalog`. Add `designer` only if the selected package includes it and you want to use it. Choose a view from the EPIC title in the top-left corner. Clients can request a view with `epic_open`, or set `MCP_DEFAULT_MODULE` to select the initial view. Use `epic_open` with `module: index` to open Index.

- Epic opens the workspace named for the launch, the chat link or the project default, in that order. Without one of these it opens the only workspace the host can open, and when there are several, your last workspace selection. That fallback is saved by writable hosts and applies across unlinked chats on the same Epic installation and host account. It links nothing: the picker shows "Last opened" and the chat stays unlinked until you choose a workspace. `workspace_open` follows the same order. An explicit `workspaceId` in `epic_open` applies to that opening, including when you switch to Workspace. On a read-only host, the workspace picker opens workspaces locally.
- Index lists the workspaces authorized by `index_catalog`, including those outside the Workspace installation organization. Index detail links include the owning workspace. Older Index detail bookmarks that omit the workspace need to be reopened from the Index dashboard.
- In an empty Designer view, use **Refresh workspaces** after a workspace is registered elsewhere. The host checks both Workspace and Designer read permissions.

## Open the interface in a browser

These PowerShell commands are for contributors using a source checkout. If your agent can display MCP Apps, ask it to **Open Epic** instead.

After `./epic.ps1 setup` creates the named launcher, open the workspace in PowerShell:

```powershell
./epic.ps1 workspace  # Alternatively: ./epic.ps1 index or ./epic.ps1 designer
```

For a standalone source publish without a named launcher, point it at the published directory and its prepared database:

```powershell
./epic.ps1 workspace -Build '/absolute/path/to/publish' -Database '/absolute/path/to/epic.db'
```

Open the printed loopback URL. Treat its session key as private. The address follows the open page: a reload reopens it, and a page typed into the address opens in the app, which asks before that discards a draft. For every view (Workspace, Index and Designer), `EPIC_WORKSPACE_UI` can point to the readable absolute path of an Epic app build (`src/web-app/dist-mcp/epic.html` in a source checkout). Reload the browser after rebuilding that file. `EPIC_BROWSER_PORT` sets the host page port; the app uses a separate local origin. `EPIC_WORKSPACE_CONTEXT` can supply `authority`, `threadId`, and `projectId`. If set in the launching environment, provider credentials and scopes are passed to Epic; see [provider access](provider-access.md).
