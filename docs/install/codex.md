# Connect Epic to Codex

1. [Install Epic](../../README.md#quick-start) and choose **Codex** in the installer.
2. Start a new Codex session and ask it to **list your Epic workspaces**. An empty list is normal. If your Codex client can display Epic, ask **Open Epic** next.

## Register Epic manually

Use this if you skipped the picker, it printed setup instructions, or you installed from an archive. In Codex desktop, open **Settings → MCP servers**. In the CLI, use `/mcp` to check the current session. If `codex mcp get epic` already shows an entry, check its paths before changing it. The commands below use the installer defaults. For a manual archive or a custom database, substitute the [paths you prepared](local-mcp.md#find-epics-paths).

**Windows · PowerShell**

```powershell
$hostPath = Join-Path $env:LOCALAPPDATA 'EpicMcp\current\Epic.Mcp.Host.exe'
$database = Join-Path $env:LOCALAPPDATA 'Epic\epic.db'
codex mcp add epic --env "EPIC_DATABASE=$database" --env 'MCP_MODULES=reviews,index,workspace-catalog' -- $hostPath
codex mcp get epic
```

**Linux · Bash**

```bash
data_home="${XDG_DATA_HOME:-$HOME/.local/share}"
host_path="$data_home/epic-mcp/current/Epic.Mcp.Host"
database="$data_home/Epic/epic.db"
codex mcp add epic --env "EPIC_DATABASE=$database" --env 'MCP_MODULES=reviews,index,workspace-catalog' -- "$host_path"
codex mcp get epic
```

On macOS, use the same Bash registration command with the host and database paths from [Apple Silicon setup](../macos-package.md). See the [Codex MCP reference](https://learn.chatgpt.com/docs/extend/mcp?surface=cli) for settings and scope.
