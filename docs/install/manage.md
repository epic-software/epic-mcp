# Update, recover, or uninstall Epic

Close every client using Epic before updating or removing its files. Your workspaces and project data live in the database, not in the folder with the Epic executable.

## Update an installer-managed copy

Run the same [installer](../../README.md#quick-start) again. If you already use a beta, keep using the [beta command](../../ONBOARDING.md#use-the-public-installer). The installer prepares a copy of the database before replacing the active files. Keep the backup path printed after a successful update until you've checked the new version.

Restart the agent and ask it to **list your Epic workspaces**. If it had an Epic view open before the update, close that view and ask it to open Epic again.

## Update a manual archive

Download and [verify](verify.md) the new archive, then extract it into a **new folder**. Run from that new folder. Use your actual database path and an unused path for the upgraded copy. These examples use the default paths.

**Windows · PowerShell**

```powershell
$database = Join-Path $env:LOCALAPPDATA 'Epic\epic.db'
$updatedDatabase = Join-Path $env:LOCALAPPDATA 'Epic\epic-updated.db'
& .\Epic.Database.Migrations.exe copy $database $updatedDatabase
if ($LASTEXITCODE -ne 0) { throw 'Copy failed. Keep using the original database.' }
& .\Epic.Database.Migrations.exe prepare $updatedDatabase
if ($LASTEXITCODE -ne 0) { throw 'Update failed. Keep using the original database.' }
```

**Linux or macOS · Bash**

```bash
(
  set -e
  data_home="${XDG_DATA_HOME:-$HOME/.local/share}"
  database="$data_home/Epic/epic.db"
  updated_database="$data_home/Epic/epic-updated.db"
  ./Epic.Database.Migrations copy "$database" "$updated_database"
  ./Epic.Database.Migrations prepare "$updated_database"
)
```

Only after both commands succeed, update the client's server command to the newly extracted executable and point `EPIC_DATABASE` to the prepared copy. Keep the old executable and its original database together. If you need to roll back, restore that matching pair; don't open an upgraded database with the older executable.

## Uninstall

1. Remove the `epic` server entry in your client's MCP settings. If you configured more than one agent, remove it from each.
2. Remove the folder that contains Epic's program files. For an installer-managed copy, the default is `%LOCALAPPDATA%\EpicMcp` on Windows or `~/.local/share/epic-mcp` on Linux. On Linux, replace `~/.local/share` if you use `XDG_DATA_HOME`. For a manual install, remove the folder you unpacked.
3. Keep your database if you might use Epic again. Only delete it and its backups if you want to permanently remove your Epic data. [Find the default database location](local-mcp.md#find-epics-paths).
