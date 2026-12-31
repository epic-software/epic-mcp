# Connect another local MCP client

Install Epic first. Your client must support starting a local MCP server, often called **stdio**. Use **Skip** in the installer if you plan to configure the client yourself.

## Find Epic's paths

Use the installed executable as the server command and give it no arguments. Set `EPIC_DATABASE` to the absolute path of your database. The defaults are:

| Platform | Epic command | Database |
| --- | --- | --- |
| Windows | `%LOCALAPPDATA%\EpicMcp\current\Epic.Mcp.Host.exe` | `%LOCALAPPDATA%\Epic\epic.db` |
| Linux or Apple Silicon installer | `~/.local/share/epic-mcp/current/Epic.Mcp.Host` | `~/.local/share/Epic/epic.db` |
| Apple Silicon manual archive | `Epic.Mcp.Host` in the folder you unpacked | The absolute path you chose in [macOS setup](../macos-package.md) |

Expand `~` and `%LOCALAPPDATA%` to full paths in client settings. On Linux or macOS, if you set `XDG_DATA_HOME`, use that directory instead of `~/.local/share`. If you chose a custom database, use that path. Keep the database outside the folder containing Epic's program files.

Here is an example entry for a client that accepts a JSON tool-server configuration. The client decides what the outer configuration key is. Replace both example paths. In Windows JSON paths, use doubled backslashes, such as `C:\\Users\\you\\Epic`.

```json
{
  "command": "/home/you/.local/share/epic-mcp/current/Epic.Mcp.Host",
  "args": [],
  "env": {
    "EPIC_DATABASE": "/home/you/.local/share/Epic/epic.db",
    "MCP_MODULES": "reviews,index,workspace-catalog"
  }
}
```

Only enable [modules included in your package](../client-setup.md#module-selection). There is no Epic API key for this local connection. [Provider access](../provider-access.md) is a separate step if you want hosted pull requests or work items.

## Check the runtime

The installer checks this for you. For a manual archive, look for `ASP.NET-CORE-RUNTIME` in the extracted folder. Archives without the marker include the runtime. If the marker is present, use the [Windows, Linux or macOS downloads for .NET 11](https://dotnet.microsoft.com/download/dotnet/11.0).

- **Windows x64** — Install both **.NET Runtime 11** and **ASP.NET Core Runtime 11** for x64. The [Windows installers](https://learn.microsoft.com/en-us/dotnet/core/install/windows#choose-the-correct-runtime) provide them separately.
- **Linux x64 or Apple Silicon** — Use ASP.NET Core Runtime 11 for Linux x64 or macOS arm64. The base .NET runtime alone is insufficient.

For a custom runtime, set `DOTNET_ROOT_X64` (Apple Silicon: `DOTNET_ROOT_ARM64`) to its absolute directory in the terminal and in the Epic server’s `env` alongside `EPIC_DATABASE`. For Codex or Claude Code, add `--env "DOTNET_ROOT_X64=/absolute/path/to/dotnet"` before `--` with the matching variable name. The installer includes this setting in new registrations. Update existing entries yourself and restart the client.

## Prepare a fresh database

Skip this step if you used the installer. Only do this for a manual archive and a **new** database. For existing data, use the [update steps](manage.md). Run from the extracted archive folder.

**Windows · PowerShell**

```powershell
& {
    if (Test-Path -LiteralPath .\ASP.NET-CORE-RUNTIME -ErrorAction Stop) {
        & .\Epic.Database.Migrations.exe --check-runtime
        if ($LASTEXITCODE -ne 0) { throw 'Check the x64 .NET Runtime 11 and ASP.NET Core Runtime 11 installations.' }
    }
    $database = Join-Path $env:LOCALAPPDATA 'Epic\epic.db'
    if (Test-Path -LiteralPath $database -ErrorAction Stop) {
        throw 'The database already exists. Follow the update guide.'
    }

    $hostPath = (Resolve-Path -LiteralPath .\Epic.Mcp.Host.exe -ErrorAction Stop).Path
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $database) -ErrorAction Stop | Out-Null
    & .\Epic.Database.Migrations.exe prepare $database
    if ($LASTEXITCODE -ne 0) { throw 'Epic could not prepare the database.' }

    "Server command: $hostPath"
    "Database: $database"
}
```

**Linux or macOS · Bash**

```bash
(
  set -e
  umask 077
  if [[ -f ASP.NET-CORE-RUNTIME ]]; then
    ./Epic.Database.Migrations --check-runtime
  fi
  database="${XDG_DATA_HOME:-$HOME/.local/share}/Epic/epic.db"
  if [[ -e "$database" || -L "$database" ]]; then
    printf '%s\n' 'The database already exists. Follow the update guide.' >&2
    exit 1
  fi
  mkdir -p -- "$(dirname "$database")"
  ./Epic.Database.Migrations prepare "$database"
  printf 'Server command: %s\nDatabase: %s\n' "$PWD/Epic.Mcp.Host" "$database"
)
```

## Check the connection

Restart your client and ask it to **list your Epic workspaces** with `workspace_catalog`. A successful empty list means the connection works. Then try **Open Epic** if your client can display MCP Apps.
