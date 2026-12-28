# Connect Epic to Claude Code

1. [Install Epic](../../README.md#quick-start) and choose **Claude Code** in the installer.
2. Start a new Claude Code session. Check `/mcp` for `epic`, then ask Claude to **list your Epic workspaces**. An empty list is normal.

## Register Epic manually

Run the command below in a terminal where `claude` is available. It registers Epic for your user across projects. Check any existing entry with `claude mcp get epic` before replacing it. The commands use the installer defaults. For a manual archive or a custom database, substitute the [paths you prepared](local-mcp.md#find-epics-paths).

**Windows · PowerShell**

```powershell
$hostPath = Join-Path $env:LOCALAPPDATA 'EpicMcp\current\Epic.Mcp.Host.exe'
$database = Join-Path $env:LOCALAPPDATA 'Epic\epic.db'
claude mcp add --scope user --transport stdio epic --env "EPIC_DATABASE=$database" --env 'MCP_MODULES=reviews,index,workspace-catalog' -- $hostPath
```

**Linux · Bash**

```bash
data_home="${XDG_DATA_HOME:-$HOME/.local/share}"
host_path="$data_home/epic-mcp/current/Epic.Mcp.Host"
database="$data_home/Epic/epic.db"
claude mcp add --scope user --transport stdio epic --env "EPIC_DATABASE=$database" --env 'MCP_MODULES=reviews,index,workspace-catalog' -- "$host_path"
```

On macOS, use the same Bash command with the paths from [Apple Silicon setup](../macos-package.md). To register Epic for only the current project on your machine, use `--scope local` from that project's directory. See [Claude Code's local MCP setup](https://code.claude.com/docs/en/mcp#option-3-add-a-local-stdio-server).
