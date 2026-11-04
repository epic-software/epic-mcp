# Epic SQLite schema and operations

`Epic.Infra.Sql` owns the shared SQLite schema. The first migration provisions Findings, review and checkout data, the Workspace domain model, and Index metadata together. A module can start against a clean file without relying on another module to create its tables.

| Boundary | Ownership |
| --- | --- |
| `Epic.Domain` | Aggregate invariants and value objects |
| `Epic.Application` | Finding commands, results, and the repository port |
| `Epic.Infra.Sql` | `EpicDbContext`, SQLite connection policy, Findings and review adapters, migrations |
| `Epic.Infra.Sql.Legacy` | Workspace, Finding, and Flag export importers used by the maintenance CLI |
| `Epic.Labs.Findings` | MCP composition and wire entry points |
| `Epic.Labs.Workspace` | Workspace editing and its EF read/write mapping |
| `Epic.Labs.Index` | Index queries and upload recovery across SQLite and the filesystem |

## Provision a clean database

From the repository root, choose an unused absolute path on local disk. The default is `%LOCALAPPDATA%\Epic\epic.db` on Windows. The standalone command and the host use `EPIC_DATABASE` to select the same file.

```powershell
$env:EPIC_DATABASE = Join-Path $env:LOCALAPPDATA 'Epic/epic-fresh.db'
dotnet run --project src/Epic.Findings.Db
```

- The published command is `dotnet tools/findings-db/Epic.Findings.Db.dll`, relative to the publish directory. An absolute positional path overrides the environment setting for that invocation.
- A selected Findings or Workspace module prepares the same schema before readiness. Index uses the prepared database through its Findings dependency and reconciles pending uploads after startup.
- Previous migration histories and nonempty unversioned schemas are rejected before schema or journal changes. Keep the old file for the release that owns it. Use supported export imports against the new path for data you choose to carry forward. A database-to-database upgrade would require a separate, verified transfer.
- When starting clean, choose a separate absolute `EPIC_INDEX_UPLOAD_ROOT` if the old database already has uploaded files. Index stores paths and digests in SQLite and Markdown bytes on disk.

## Requirements and checks

| Requirement | Check |
| --- | --- |
| Application and Domain stay provider-free. The CLI and MCP modules depend on Infrastructure. Only the maintenance CLI uses the legacy import assembly at runtime. | `project-boundaries` |
| One baseline matches the EF model and leaves Findings, revisions, notes, and receipts empty. | `finding-generated-schema`, `finding-startup-empty` |
| Provisioning rejects unknown or missing schema history before changing an existing schema. A corrupt file blocks readiness. | `database-schema-lineage`, `finding-startup` |
| Concurrent standalone provisioning and later reruns create one history entry. The Workspace seed and empty Index are ready before MCP starts. The file uses WAL. | `database-standalone-migration` |
| A Workspace-only host can initialize. The baseline retains the canonical [Workspace seed](../Epic.Labs.Workspace/seed.json) and [Finding model](../Epic.Labs.Workspace/finding-model.json), and Workspace edits persist across restarts. | `workspace-mcp-app` |
| Pull requests map directly from the domain. Findings in the same repository and pull request share the latest provider observation. Equal observations can supply a missing fork identity. Workspace reads the retained link and URL. | `finding-pull-request-link`, `labs-workspace-storage` |
| Workspace imports retain checkout paths and roll back on conflicts. Finding registration and Flag decisions keep their existing transaction and replay rules. | `labs-workspace-storage`, `finding-recovery`, `finding-process-replay` |
| Index recovery reconciles staged uploads against files and preserves completed metadata. | `index-upload` |

## Change the schema

```powershell
dotnet tool restore
dotnet ef migrations add MigrationName --project src/Epic.Infra.Sql --output-dir Migrations
dotnet ef migrations has-pending-model-changes --project src/Epic.Infra.Sql
dotnet ef migrations script --project src/Epic.Infra.Sql
./scripts/Test-Epic.ps1
```

- Keep SDK, provider, design package, and EF CLI versions aligned when upgrading the pinned toolchain.
- Review the generated migration, designer, snapshot, and SQL together. Keep applied migrations and their SQL resources immutable. The `EpicDbContext` snapshot tracks the EF Findings model. The embedded SQL owns the STRICT Workspace tables, seed, Index metadata, review support tables, and display-number triggers. Test changes to those objects on a real SQLite file.
- Inspect any SQLite table rebuild for affected triggers, foreign keys, indexes, and data. Generate SQL for a known migration range. SQLite has no EF idempotent script support. Use the maintenance command for actual application so schema validation and WAL policy run.
- Exercise clean creation, the upgrade from the last deployed schema, and recovery on a disposable copy before releasing a migration that changes retained data. Check row counts, foreign keys, and integrity after a rebuild.

## Backup and recover

- Use a local filesystem with space for the database, its WAL, and a backup. SQLite permits one writer at a time. Keep write transactions short and measure lock contention before extending timeouts. A deployment spanning machines needs a server database and its own provider migrations.
- Stop Epic writers before a coordinated schema rollout and backup of both SQLite and the Index upload directory. Use the online backup option in `epic-dev-tools.ps1` for SQLite. Restore a copy and check `PRAGMA integrity_check` and `PRAGMA foreign_key_check` before switching the host to it.
- If preparation reports a timeout, check for another migrator or writer. If every writer is stopped and an interrupted EF migration left an abandoned `__EFMigrationsLock`, back up the file and clear that lock per the provider guidance. Retry with the standalone command.
- For a failed upgrade, keep the failed file for diagnosis and restore the pre-upgrade snapshot with the matching Epic release. The initial migration's downgrade removes the schema and its data, so reserve it for disposable databases.

## Sources

- [EF Core design-time context creation](https://learn.microsoft.com/en-us/ef/core/miscellaneous/cli/dbcontext-creation)
- [EF Core migration management](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/managing)
- [Applying EF Core migrations](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)
- [EF Core SQLite limitations and migration lock recovery](https://learn.microsoft.com/en-us/ef/core/providers/sqlite/limitations)
- [SQLite write-ahead logging](https://sqlite.org/wal.html)
- [SQLite online backup API](https://sqlite.org/backup.html)
