# Client setup

## Update tool callers

- Discover the current module-prefixed names with `tools/list`. Use each tool's declared output schema for successful `structuredContent`. An error carries its message in the text content.
- Treat `_meta["epic/writeOutcome"]` as the write outcome. `Rejected` means the current attempt was refused. `NotCommitted` means this exact write was ruled out. `Unknown` means to retain the original identifiers and inputs and reconcile the same attempt. A fetch or a publish of an index is the exception: its receipt says to [fetch or preview again](#keep-a-copy-of-a-host-index-on-your-pc).
- Workspace write errors may include `_meta["epic/reference"]` with the identifiers needed to check the original registration or context link.

```json
{
  "isError": true,
  "content": [{"type": "text", "text": "The upload may have completed. Check the same upload."}],
  "_meta": {"epic/writeOutcome": "Unknown"}
}
```

## Connect a client

For the hosted endpoint or shared Index and Backlog, use [Hosted MCP setup](hosted-mcp.md). It covers both the remote connector and the local program with browser sign-in.

The release installer can register Epic with Codex, Claude Code, or Junie CLI after you choose the client from its menu. It also offers manual setup. When using an extracted package, [prepare a fresh database](#prepare-a-fresh-database) before registering the packaged host over stdio.

| Setting | Packaged build | Source publish |
| --- | --- | --- |
| Command | Absolute path to `Epic.Mcp.Host.exe` (Windows) or `Epic.Mcp.Host` (Linux) | `dotnet` |
| Arguments | None | Absolute path to `Epic.Mcp.Host.dll` |
| Environment | `EPIC_DATABASE` and `MCP_MODULES` | `EPIC_DATABASE` and `MCP_MODULES` |

### Claude Code

Run the command printed by `-Client claude` (Windows) or `--client claude` (Linux) in a terminal with `claude` on `PATH`. For an extracted package, use the same form with your absolute paths. This Linux example registers Epic for your user across projects.

```sh
claude mcp add --scope user --transport stdio epic --env 'EPIC_DATABASE=/absolute/path/to/epic.db' --env MCP_MODULES=reviews,index,workspace-catalog -- '/absolute/path/to/Epic.Mcp.Host'
```

On Windows PowerShell, use single-quoted Windows paths and `Epic.Mcp.Host.exe`. Choose `--scope local` from the project directory if only that project should use Epic. If `epic` already exists, review its scope and command with `claude mcp get epic` before deciding whether to update it or use a different name. Start a new Claude Code session, open `/mcp`, and call `workspace_catalog` to verify the connection. See [Anthropic’s MCP documentation](https://code.claude.com/docs/en/mcp#option-3-add-a-local-stdio-server).

### JetBrains Junie

Selecting Junie in the menu adds Epic to the default user configuration when `junie` is on `PATH`. If that file already contains `epic`, the installer keeps the existing entry. Automatic merging into an existing file on Windows requires PowerShell 7.2 or later. Use the manual steps for custom config locations, project setup, or JetBrains IDE settings.

If Junie disables `mcp-default-locations` or uses custom MCP folders, add the JSON to `mcp.json` in a folder listed under `mcp-locations` or `JUNIE_MCP_LOCATIONS`. Relative paths in `config.json` start from the folder containing that file. [Junie configuration reference](https://junie.jetbrains.com/docs/junie-cli-configuration.html)

Copy the JSON printed by `-Client junie` (Windows) or `--client junie` (Linux). For an extracted package, fill in the paths below. On Windows, use `Epic.Mcp.Host.exe` and double backslashes in JSON paths, as in `C:\\Epic\\Epic.Mcp.Host.exe`.

```json
{
  "mcpServers": {
    "epic": {
      "command": "/absolute/path/to/Epic.Mcp.Host",
      "args": [],
      "env": {
        "EPIC_DATABASE": "/absolute/path/to/epic.db",
        "MCP_MODULES": "reviews,index,workspace-catalog"
      }
    }
  }
}
```

- **Junie CLI.** Save the JSON to `~/.junie/mcp/mcp.json` for your user (`%USERPROFILE%\.junie\mcp\mcp.json` in a typical Windows installation). For a single project, use `.junie/mcp/mcp.json` at its root and review any project trust or server approval prompt. In an existing file, add only the `epic` entry inside `mcpServers`, and review any existing `epic` entry before changing it. Check its status with `/mcp`. [Junie CLI MCP configuration](https://junie.jetbrains.com/docs/junie-cli-mcp-configuration.html#add-an-mcp-server-from-json-configuration)
- **Standalone Junie IDE plugin.** Open **Settings > Tools > Junie > MCP Settings**. Use **Add** to open the configuration file, then add `epic` to `mcpServers`. Review the scope and connection status in the MCP Servers list. [Junie plugin MCP settings](https://junie.jetbrains.com/docs/junie-plugin-mcp-settings.html)
- **Junie in JetBrains AI Assistant.** In **Settings > Tools > AI Assistant > Model Context Protocol (MCP)**, add a STDIO server, paste the JSON, choose its scope, and apply. Under **Settings > Tools > AI Assistant > Agents**, enable **Pass custom MCP servers**. Check the server status and start a new Junie chat. [AI Assistant MCP setup](https://www.jetbrains.com/help/ai-assistant/mcp.html#connect-to-an-mcp-server) · [Junie in AI Assistant](https://www.jetbrains.com/help/ai-assistant/junie-agent.html)

Once Epic is connected, ask Junie to call `workspace_catalog`. The same stdio settings can also be adapted for clients such as [VS Code](https://code.visualstudio.com/docs/agent-customization/mcp-servers).

### Prepare a fresh database

Use an absolute database path. These first-run commands refuse to touch an existing database; choose another path if the file already exists. For an upgrade, stop all Epic clients and [copy the database before preparing it](../ONBOARDING.md#update-or-recover-an-installation).

The examples prepare a database and register it with Codex. Claude Code and Junie users can omit the final Codex command and its exit-code check, then use the same host and database paths in the instructions above.

**Windows PowerShell** (no installer script or execution-policy change required)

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
  umask 077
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

After Codex registration, restart Codex and call `workspace_catalog` on `epic-alpha`. For a source publish, use [`epic.ps1 database`](../scripts/README.md#source-workflows) with an explicit database path.

## Open a workspace

Managed worktree operations require Git 2.41.0 or later so Epic can read their registrations before changing a checkout. Choose a workspace folder and parents without filesystem links. Git uses the managed path for every checkout write.

1. Restart your MCP Apps client and ask it to **Open Epic** (`epic_open`).
2. With Git on the host’s `PATH`, create a workspace, choose your Git checkout folders, and launch it.
3. Open **Changes** for local edits or **Repositories** for hosted reviews. [Configure provider access](provider-access.md) only if you need it.

A text-only stdio client can call `workspace_catalog` and other data tools without rendering an app. Use the browser launchers below for a local interface.

After updating Epic, close any Epic view already open, restart the MCP client, and ask it to **Open Epic** again. The new view loads the app assets bundled with the running host. Older views can still send Finding issue commands without the repository ID the updated host requires. If you use the local browser launcher, restart it after updating and reload the printed URL.

Choosing a workspace links the current chat and can set a project default. Enable **Settings > Workspace linking > Ask before linking a workspace to a chat or project** to confirm each link. The Epic view asks in its own dialog. For model calls, Epic asks through clients that support elicitation. The model asks in the conversation if elicitation is unavailable. Integrating clients should send stable thread and project identities using `context` or `epic/context` metadata; Epic doesn't infer them from display names.

## Module selection

Select which optional modules to load with the comma-separated `MCP_MODULES` variable. Check your package’s supported modules before opting in.

| Module | What it provides |
| --- | --- |
| `workspace` | Workspace setup, repositories, and local changes. Always loaded. |
| `reviews` | PR reviews, Flags, and Findings. Requires `workspace-catalog`. |
| `index` | Knowledge indexes, documents, and dossiers. |
| `workspace-catalog` | Workspace and repository discovery. |
| `backlog` | [Proposals and milestone planning](backlog.md), including gates, shared requirements and evidence. |
| `designer` | Context definitions, scenarios, process flows, requirements, and implementation evidence. |

The installer’s printed registration enables `reviews,index,workspace-catalog`. Add `designer` only if the selected package includes it and you want to test it. Use the app switcher to change views. Clients can request a view with `epic_open`, or set `MCP_DEFAULT_MODULE` to select the initial view. Use `epic_open` with `module: index` to open Index.

- Epic opens the workspace named for the launch, the chat link or the project default, in that order. Without one of these it opens the only workspace the host can open, and when there are several, your last workspace selection. That fallback is saved by writable hosts and applies across unlinked chats on the same Epic installation and host account. It links nothing: the picker shows "Last opened" and the chat stays unlinked until you choose a workspace. `workspace_open` follows the same order. An explicit `workspaceId` in `epic_open` applies to that opening, including when you switch to Workspace. On a read-only host, the workspace picker opens workspaces locally.
- Index lists the workspaces authorized by `index_catalog`, including those outside the Workspace installation organization. Index detail links include the owning workspace. Older Index detail bookmarks that omit the workspace need to be reopened from the Index dashboard.
- In an empty Designer view, use **Refresh workspaces** after a workspace is registered elsewhere. The host checks both Workspace and Designer read permissions.

## Keep a copy of a host index on your PC

In [connected mode](security-configuration.md#connected-mode), an index of the host can have a copy in the database on your PC. The two belong together by their workspace ID and short key. Fetch the copy, change it on your PC, and publish when you decide to.

| Tool | What it does |
| --- | --- |
| `index_fetch` | Brings what is only on the host into the copy, and makes the copy when there is none. Writes nothing to the host. |
| `index_publish_preview` | Shows what a publish would send, with the title and the start of the description that go along, and what it would leave, with the reason. Each list names at most 100 things and counts the rest. Returns the plan that `index_publish` takes. |
| `index_publish` | Sends what the plan names to the host, where everyone who signs in can read it. |

These tools return text and are offered to the model only. The Index view does the same through `index_local_copy_compare`, `index_local_copy_fetch` and `index_local_copy_publish`.

Epic asks you before a publish sends anything. A model can publish only through a client that supports elicitation; otherwise `index_publish` is refused, and you can publish from the Index view, which asks in its own dialog. A plan is refused when either place changed since the preview, or somebody signed in again on this PC, also when that happened while the question was open: preview again.

A fetch or a publish that stopped before its end answers with a receipt that names what was stored. Its members `retry` and `next` give one advice. `refresh` means that the two places may have changed: fetch again, or run a new preview, which shows what is still to send and asks you again. `wait` means that nothing was stored, so the same call can be made later. The message says how long to wait when a limit stopped it. Your approval covers the whole plan. The host write budget allows a burst of 20 and restores one permit every three seconds. If the budget runs out partway through, wait as directed, then preview and approve the remaining work.

An installation without a host lists the six tools and refuses them.

A client that acts on a refusal of these tools reads `_meta["epic/failure"]` and not the words of the message, which can be those of the host. Its `member` is `connection` when the installation has no host, `plan` when the plan no longer holds, so preview or compare again, and `operation` when the host does not offer what was asked. A refusal that came from the host has no `member` with one of these names.

## Renamed tools

| Previous name | Current name |
| --- | --- |
| `create_workspace` | `workspace_create` |
| `open_work_item` | `workspace_work_item_read` |
| `findings_register` | `reviews_finding_register` |
| `findings_get` | `reviews_finding_get` |
| `findings_query` | `reviews_findings_query` |
| `flags_register` | `reviews_flag_register` |
| `workspace_findings_list` | `reviews_findings_list` |
| `workspace_flag_decide` | `reviews_flag_decide` |
| `index_dossier_edit` | `index_dossier_draft_read` |
| `index_open` | `epic_open` with `module` set to `index` |

## Updated read responses

Use the workspace ID and index short key from `index_catalog` to call `index_sources`. The catalog supplies navigation metadata. Read folders and documents from the scoped response's `structuredContent`.

```json
{"name":"index_sources","arguments":{"workspaceId":"10000000-0000-0000-0000-000000000010","shortKey":"wire"}}
```

```json
{"structuredContent":{"folders":[{"id":"10000000-0000-0000-0000-000000000026","workspaceId":"10000000-0000-0000-0000-000000000010","indexKey":"wire","name":"Sources"}],"documents":[{"id":"doc-0001","folderId":"10000000-0000-0000-0000-000000000026","title":"Evidence","description":"","size":10,"originalFileName":"evidence.md"}]}}
```

In the Epic app, read suggestions from `repository_commits_list` under `structuredContent.commits`. The app passes a selected entry's full `sha` as `commit` with the `againstCommit` comparison.

```json
{"structuredContent":{"commits":[{"sha":"0123456789abcdef0123456789abcdef01234567","shortSha":"0123456","subject":"Update the API","author":"Alex Morgan","committedAt":"2026-12-01T10:00:00+01:00"}]}}
```

## Open the interface in a browser

After `./epic.ps1 setup` creates the named launcher, open the workspace in PowerShell:

```powershell
./epic.ps1 workspace  # Also available with index, designer or backlog
```

For a standalone source publish without a named launcher, point it at the published directory and its prepared database:

```powershell
./epic.ps1 workspace -Build '/absolute/path/to/publish' -Database '/absolute/path/to/epic.db'
```

Open the printed loopback URL. Treat its session key as private. For every view (Workspace, Index and Designer), `EPIC_WORKSPACE_UI` can point to the readable absolute path of an Epic app build (`src/web-app/dist-mcp/epic.html` in a source checkout). Reload the browser after rebuilding that file. `EPIC_BROWSER_PORT` sets the host page port; the app uses a separate local origin. `EPIC_WORKSPACE_CONTEXT` can supply `authority`, `threadId`, and `projectId`. If set in the launching environment, provider credentials and scopes are passed to Epic; see [provider access](provider-access.md).
