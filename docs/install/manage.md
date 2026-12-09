# Update, recover, or uninstall Epic

Before updating or removing Epic:

1. In each client's MCP settings, record the Epic command and the absolute path in `EPIC_DATABASE`. If the client inherits that setting, check the environment that starts it. Installer-managed copies also record the tag and database path in `current/VERSION` and `current/DATABASE` under the install folder. For a manual copy, record the release tag you downloaded.
2. Close all clients running Epic. If you can't confirm which database an entry uses, stop here rather than guessing or creating a new one.

## Update an installer-managed copy

Run the [installer for the same release channel](../../ONBOARDING.md#use-the-public-installer) and pass the recorded database path (`-Database` in PowerShell, `--database` in Bash). Both installers also accept `EPIC_DATABASE` in the session that runs them. If clients sharing the same executable use different databases, don't replace that executable in place. Use separate [manual archive updates](#update-a-manual-archive) so each client switches only after its database is ready.

Keep the backup path printed by the installer and the old release tag. Restart your client and ask it to list Epic workspaces. Confirm a workspace you recognize is still there.

## Update a manual archive

Download and [verify](verify.md) the new archive and extract it into a **new folder**. Open a terminal in that folder. Replace the example source path below with the active database path you recorded. Pick a fresh destination every time, outside both the old and new program folders.

**Windows · PowerShell**

```powershell
& {
    $database = 'C:\path\to\the\active\epic.db'
    $updatedDatabase = 'C:\path\to\your\data\epic-next.db'
    & .\Epic.Database.Migrations.exe copy $database $updatedDatabase
    if ($LASTEXITCODE -ne 0) { throw 'Copy failed. Keep using the original database.' }
    & .\Epic.Database.Migrations.exe prepare $updatedDatabase
    if ($LASTEXITCODE -ne 0) { throw 'Update failed. Keep using the original database.' }
}
```

**Linux or macOS · Bash**

```bash
(
  set -e
  database='/absolute/path/to/the/active/epic.db'
  updated_database='/absolute/path/to/your/data/epic-next.db'
  ./Epic.Database.Migrations copy "$database" "$updated_database"
  ./Epic.Database.Migrations prepare "$updated_database"
)
```

Only after both commands succeed, point the client at the new executable and set `EPIC_DATABASE` to the prepared copy. Confirm a known workspace is still there. Keep the original database and executable together for rollback.

## Roll back

Close Epic clients. Point them to the previous verified release and the matching pre-upgrade database. If the installer removed the old executable, download that exact tag again and verify the archive before extracting it into a separate folder. Don't open the upgraded database with the older executable.

## Uninstall

1. Before removing any settings or files, check where every database and backup lives. If any are inside the program folder, keep that folder unless you have saved and checked copies elsewhere.
2. Remove the Epic server entry from each client's MCP settings.
3. Remove only the program folder, once you know it contains no data or backups you need. Only delete the database and backups if you want to permanently remove your Epic data.
