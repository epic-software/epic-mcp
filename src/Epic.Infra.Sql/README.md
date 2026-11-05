# Epic SQLite schema and operations

EpicDbContext owns every operational table. Feature configurations declare keys, columns, and constraints explicitly. The database uses names such as WorkspaceId, RepositoryId, PullRequestId, and FindingId. Review records reference stable local IDs so display names and legacy aliases cannot change their scope.

| Boundary | Ownership |
| --- | --- |
| Epic.Domain | Aggregate invariants and value objects |
| Epic.Labs.Findings and Epic.Labs.Workspace | Feature-owned contracts, use cases, domain definitions and adapter ports |
| Epic.Infra.Sql | Authoritative EF schema, SQLite connection policy, checkout catalog and migration history |
| Epic.Mcp | Shared module boundaries and transport contracts |

## Prepare a database

Choose an unused absolute path on local disk. Run the maintenance command with that path. It applies migrations and enables WAL. At startup the modules verify the migration history and mapped columns before serving.

The published command is dotnet tools/findings-db/Epic.Findings.Db.dll, relative to the publish directory. An absolute positional path overrides EPIC_DATABASE. The default is %LOCALAPPDATA%\Epic\epic.db.

## Requirements and checks

| Requirement | Check |
| --- | --- |
| Shared Domain aggregates and module-owned use cases stay independent of storage and transport. Each feature owns its contracts and ports. Infrastructure references Domain; feature adapters bind storage and MCP boundaries. | project-boundaries, module-layering |
| The baseline and metadata cleanup migrations match the EF model and leaves Findings, revisions, notes, and receipts empty. | finding-generated-schema, finding-startup-empty |
| Provisioning rejects earlier schema history. Startup rejects corruption and missing mapped objects. | database-schema-lineage, finding-startup, database-physical-schema |
| Concurrent standalone provisioning and later reruns apply both migrations once. The Workspace seed and empty Index are ready before MCP starts. The file uses WAL. | database-standalone-migration |
| The Workspace seed and Finding definitions survive fresh provision. BoundedContext owns its definitions, fields and relationship graph. Edits commit together, persist across restarts and reject stale versions. | workspace-mcp-app, workspace-definition-invariants |
| A first launch opens setup when the catalog is empty. Each checkout requires a repository name and short key. Launch commits all paths and labels together. An identical retry reuses the workspace; changed labels reject the retry. | workspace-setup |
| Findings share a provider observation through its local pull request and repository IDs. A new observation can advance it or fill a missing fork identity at equal time. | finding-pull-request-link, labs-workspace-storage |
| A caller can select RepositoryId when repository short names collide. The same revision name can exist in different repositories with independent evidence. | finding-repository-scope |
| Flag acceptance and its Finding commit together. A replay returns the same Finding. The decision pins the exact reviewed revision as the new Finding's initial evidence. Composite foreign keys reject cross-repository and wrong-revision links. | flag-decision-provenance |
| Index commits uploaded Markdown and metadata together. Summary reads are bound to a request ID and require Index read access. | index-upload |

## Workspace setup

Register or import the workspace before admitting review records that belong to its repositories. A registration can carry RepositoryId to select a checkout explicitly.

- `workspace_open` uses the catalog in `EPIC_DATABASE` to decide whether onboarding is needed. An imported workspace also satisfies the check. It returns the persisted workspace ID, Code and Name when one workspace identifies the navigation scope. Multiple registrations leave that scope unselected.
- **Add repository** opens the folder picker in Epic. Browse from the host's working directory or enter an absolute path. Each selection exposes the next Add repository row. Closing the picker keeps the current draft.
- **Launch workspace** registers selected paths with their repository names and short keys. Repository names must be unique within the workspace. The local organization scopes these registrations.
- `workspace_launch` returns the registered workspace ID, Code and Name so navigation can identify the workspace immediately.
- `workspace_launch` accepts `repositories` entries with `path`, `name`, and `shortKey`. Names and short keys are required. The short key is retained in `Repositories.ShortName` for the review catalog.

## Retired review metadata

- The second migration removes obsolete legacy aliases, Flag import timestamps and envelopes, and the legacy decision marker. These fields are no longer mapped by the operational model.
- Retained revision evidence and report bytes stay unchanged. Verify an online backup before selecting a migrated copy. Restoring the original database with its original build is the rollback path.

## Change the schema

```powershell
dotnet tool restore
dotnet ef migrations add MigrationName --project src/Epic.Infra.Sql --output-dir Migrations
dotnet ef migrations has-pending-model-changes --project src/Epic.Infra.Sql
dotnet ef migrations script --project src/Epic.Infra.Sql
./scripts/Test-Epic.ps1
```

- Keep SDK, provider, design package, and EF CLI versions aligned when upgrading the pinned toolchain.
- Review the generated migration, designer, snapshot, and SQL together. The baseline uses SQL only for the Workspace seed.
- Inspect any SQLite table rebuild for affected triggers, foreign keys, indexes, and data. Generate SQL for a known migration range. SQLite has no EF idempotent script support. Use the maintenance command for actual application so schema validation and WAL policy run.
- Exercise clean creation, the upgrade from the last deployed schema, and recovery on a disposable copy before releasing a migration that changes retained data. Check row counts, foreign keys, and integrity after a rebuild.

## Backup and recover

- Use a local filesystem with space for the database, its WAL, and a backup. SQLite permits one writer at a time. Keep write transactions short and measure lock contention before extending timeouts. A deployment spanning machines needs a server database and its own provider migrations.
- Stop Epic writers before a coordinated schema rollout and backup of SQLite. Use the online backup option in `epic-dev-tools.ps1` for SQLite. Restore a copy and check `PRAGMA integrity_check` and `PRAGMA foreign_key_check` before switching the host to it.
- If preparation reports a timeout, check for another migrator or writer. If every writer is stopped and an interrupted EF migration left an abandoned `__EFMigrationsLock`, back up the file and clear that lock per the provider guidance. Retry with the standalone command.
- For a failed upgrade, keep the failed file for diagnosis and restore the pre-upgrade snapshot with the matching Epic release. The initial migration's downgrade removes the schema and its data, so reserve it for disposable databases.

## Sources

- [EF Core design-time context creation](https://learn.microsoft.com/en-us/ef/core/miscellaneous/cli/dbcontext-creation)
- [EF Core migration management](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/managing)
- [Applying EF Core migrations](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)
- [EF Core SQLite limitations and migration lock recovery](https://learn.microsoft.com/en-us/ef/core/providers/sqlite/limitations)
- [SQLite write-ahead logging](https://sqlite.org/wal.html)
- [SQLite online backup API](https://sqlite.org/backup.html)
