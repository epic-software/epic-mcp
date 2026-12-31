# Update, recover, or uninstall Epic

Before updating or removing Epic:

1. In each client's MCP settings, record the Epic command and the absolute path in `EPIC_DATABASE`. If the client inherits that setting, check the environment that starts it. Installer-managed copies also record the tag and database path in `current/VERSION` and `current/DATABASE` under the install folder. For a manual copy, record the release tag you downloaded.
2. Close all clients running Epic. Confirm the recorded database exists. For older manual setups such as `epic-macos-check`, it may be inside the program folder. If you can't confirm which database an entry uses, stop here rather than guessing or creating a new one.

## Update an installer-managed copy

If clients sharing the same executable use different databases, don't replace that executable in place. Use separate [manual archive updates](#update-a-manual-archive) so each client switches only after its database is ready.

The installer on `main` reuses `current/DATABASE` unless you set `EPIC_DATABASE` or pass a database path. The command-line path takes precedence. If the record or database is missing or invalid, restore it or specify the verified path to your existing database.

Choose the [installer command](../../ONBOARDING.md#use-the-public-installer) for the channel you want to use. Pass the recorded database path (`-Database` in PowerShell, `--database` in Bash). For example, use `& $installer -Beta -Database 'D:\Epic\work.db' -Client skip` inside the PowerShell recipe or `bash -c "$installer" -- --beta --database "$HOME/data/work.db" --client skip` after downloading the Bash script. Substitute your actual path. For stable, omit only `-Beta` or `--beta`. Keep your existing client settings. If the installer prints a [custom runtime setting](local-mcp.md#check-the-runtime), add or update it in each existing Epic entry before restarting.

If activation fails, the installer attempts to restore the previous database and binaries. Check any recovery message before restarting. After a successful update, keep the printed **Previous database** path with the old release tag. Restart your client and ask it to list Epic workspaces. Confirm a workspace you recognize is still there.

## Update a manual archive

Download and [verify](verify.md) the new archive and extract it into a **new folder**. Open a terminal in that folder and [check the runtime](local-mcp.md#check-the-runtime). Replace the example source path below with the active database path you recorded. Choose an existing data directory outside both program folders.

Run the commands once per source database. Each run creates a fresh destination in the data directory. For subsequent updates, use the path now in the client entry as the source.

**Windows · PowerShell**

```powershell
& {
    $database = 'C:\path\to\the\active\epic.db'
    $ErrorActionPreference = 'Stop'
    if (Test-Path -LiteralPath .\ASP.NET-CORE-RUNTIME -ErrorAction Stop) {
        & .\Epic.Database.Migrations.exe --check-runtime
        if ($LASTEXITCODE -ne 0) { throw 'Check the x64 .NET Runtime 11 and ASP.NET Core Runtime 11 installations.' }
    }
    $dataDirectory = 'C:\path\to\your\data'
    $updatedDatabase = Join-Path $dataDirectory "epic-$([Guid]::NewGuid()).db"
    & .\Epic.Database.Migrations.exe copy $database $updatedDatabase
    if ($LASTEXITCODE -ne 0) { throw 'Copy failed. Keep using the original database.' }
    & .\Epic.Database.Migrations.exe prepare $updatedDatabase
    if ($LASTEXITCODE -ne 0) { throw 'Update failed. Keep using the original database.' }
    "Database: $updatedDatabase"
}
```

**Linux or macOS · Bash**

```bash
(
  set -e
  if [[ -f ASP.NET-CORE-RUNTIME ]]; then
    ./Epic.Database.Migrations --check-runtime
  fi
  database='/absolute/path/to/the/active/epic.db'
  data_directory='/absolute/path/to/your/data'
  destination=$(mktemp -d "$data_directory/epic.XXXXXXXX")
  updated_database="$destination/epic.db"
  ./Epic.Database.Migrations copy "$database" "$updated_database"
  ./Epic.Database.Migrations prepare "$updated_database"
  printf 'Database: %s\n' "$updated_database"
)
```

After the copy and preparation succeed, set `EPIC_DATABASE` to the same prepared copy in every client that shared the source database. If you used a custom runtime, set the same `DOTNET_ROOT_X64` or `DOTNET_ROOT_ARM64` in each client's Epic environment.

Point each client at the new executable. If you use the [macOS Keychain launcher](../secure-pat.md#upgrade-a-packaged-host), keep the launcher as the client command and update its `exec` line instead.

Confirm a known workspace is still there. With the launcher, also [verify private provider access](../provider-access.md#verify-provider-access). Keep the original database and executable together for rollback.

## Roll back

1. Close all Epic clients. Keep the upgraded database separate. A rollback restores only the data present before the upgrade.
2. Use the original verified program folder. If the installer removed it, download the recorded tag from [Releases](https://github.com/epic-software/epic-mcp/releases), [verify the archive](verify.md), and extract it into a separate folder.
3. Point each affected client at that folder's host. If you use the Keychain launcher, keep it as the command and point its `exec` line at that host instead. Set `EPIC_DATABASE` to the original manual database or a fresh copy of the matching **Previous database** backup printed by the installer. Never open the upgraded database with the older host.
4. Restart the client and list workspaces to confirm your data is back. If you use the launcher, also [verify private provider access](../provider-access.md#verify-provider-access).

## Uninstall

1. Before removing any settings or files, check where every database and backup lives. If any are inside the program folder, keep that folder unless you have saved and checked copies elsewhere.
2. Remove the Epic server entry from each client's MCP settings.
3. Remove only the program folder, once you know it contains no data or backups you need. Only delete the database and backups if you want to permanently remove your Epic data.
