# Workspace deletion technical design

Workspace coordinates deletion through the authenticated loopback UI. SQLite freezes the approved workspace and commits the data purge in one transaction. A durable deletion operation lets the host restore staged Git paths before that commit or finish cleaning them afterward.

The [original design](../workspace-deletion-technical-design.md) describes the draft implementation. This design defines its replacement. The [implementation plan](implementation-plan.md) sequences the changes and release checks.

## Scope and ownership

| Owner | Deletion scope |
| --- | --- |
| [Workspace](workspace.md) | Workspace catalog row, bindings, provider memberships, owned repositories, remotes, and checkout records. Released repository identities remain in scope. |
| [Reviews](reviews.md) | Local PR references, Flags, Findings, revisions, and receipts owned through those repositories. |
| [Index](index.md) | Workspace indexes, folders, documents and payload bytes, summaries, and dossier graphs. |
| [Designer](designer.md) | Workspace design graphs, creation receipts, evidence, and local provider references. |
| Workspace Git adapter | Verified Epic-managed checkouts and registered managed worktrees, including their quarantine data. |

Shared provider connections, remote records, external checkouts, unrelated files, and the workspace root have separate owners. An outside registered worktree that uses a managed clone's Git metadata blocks removal of that clone.

## Database ownership and write protection

- Use deployment foreign keys for durable ownership. Add missing root references and preserve full workspace and parent keys on descendants. Keep restrictive edges where a missed delete should abort the purge. Schema tests enumerate the deployed tables independently and require each module table to have a provable workspace owner or an explicit shared purpose. Backfill only relationships proved by retained keys.
- Use the existing SQLite trigger mechanism as the write fence. A live precommit deletion operation rejects workspace-owned inserts, updates, and deletes. Resolve ownership through indexed keys and check both old and new owners on updates. The database enforces the fence for EF and direct statements alike. Use explicit updates or conflict updates for owned records so the guard sees both versions. Roll back the unit of work on rejection and map it to the existing conflict contract. Application code checks caller scope, assignment, and current inputs through its existing stores.
- Add one database-maintained `DeletionRevision` to `Workspaces`. Ordinary stores read that column and leave writes to the triggers and recovery transaction. Reuse each table's owner expression in its guard and revision triggers. On a committed owned write, advance the affected workspace revisions in the same transaction. An update that moves ownership advances both distinct owners. The root revision trigger excludes its own counter updates. The purge skips revision work for the workspace being removed. A replay that performs zero writes leaves the revision unchanged.
- Freeze applied migration definitions. Install the revised triggers after SQLite finishes rebuilding the ownership tables while holding the same transaction. Commit the schema, guards, and both migration history entries together. Workspace readiness verifies the current model, including durable setup drafts. Keep owner expressions aligned with the module's deployed foreign keys. A fresh-database and upgrade test must independently prove trigger coverage and purge results for every owned table. Missing ownership, trigger coverage, or purge coverage fails the release gate.
- Use the existing maintenance connection and transaction. Call Reviews, Index, and Designer SQL in that order, then delete the Workspace graph. Keep each module's statements next to its SQL ownership rules. Keep raw Workspace statements in the maintenance adapter to preserve the Workspace SQL policy. The coordinator passes the admitted scope and transaction and owns commit. Module availability in the UI has no bearing on the installed data. A failure anywhere rolls back the deletions and journal transition together.

## Preview and confirmation

1. Read the workspace ID, organization, revision, impact counts, and known blockers in one deferred snapshot. Count database records by owner key. Inspect managed Git separately and surface incomplete inspection or uncertain publication outcomes. Preview acquires no exclusive activity scope.
2. Issue a short-lived opaque receipt per confirmable preview. Use the receipt ID as the future operation ID. Bind it to organization, workspace, revision, and inspected Git targets and local-work indicators. Store receipts by ID in the existing process-local cache with bounded lifetime and size. Several current receipts for the same workspace can coexist. An unadmitted receipt needs a fresh preview after expiry or restart. The operation becomes durable on admission.
3. Reauthenticate confirmation and take exclusive activity scope for the selected workspace. Reinspect Git and compare the approved plan. In one short SQLite writer transaction, compare the current revision, verify that checkout recovery and workspace eligibility allow deletion, and record the scoped operation and move manifest. A write that committed first invalidates confirmation. A write that arrives later hits the database fence.
4. Stage verified Git paths under the exclusive scope. Commit all module deletes and the journal transition to cleanup pending in one SQLite transaction. Perform the Git cleanup after commit.

Checkout mutations and Reviews dispatch hold a shared workspace scope during their actual external work and local settlement. Confirmation and recovery verify the filesystem enforces the exclusive scope before using it. The [Workspace design](workspace.md) defines lock order and filesystem recovery. The [Reviews design](reviews.md) defines what can be inferred when a provider outcome remains uncertain.

## Durable operation and recovery

The phase determines which filesystem action is safe when a host resumes a deletion.

```mermaid
stateDiagram-v2
  accTitle: Proposed workspace deletion lifecycle
  accDescr: Confirmation closes writes before Git staging. A precommit failure restores the workspace. After the database commit, recovery only cleans quarantine.
  state "Active" as ACTIVE
  state "Deleting and staging" as STAGING
  state "Restoring Git" as RESTORING
  state "Database removed, cleaning Git" as CLEANUP
  state "Complete" as COMPLETE
  [*] --> ACTIVE
  ACTIVE --> STAGING: Admit confirmation
  STAGING --> RESTORING: Fail before database commit
  RESTORING --> ACTIVE: Verify Git restoration
  STAGING --> CLEANUP: Commit database purge
  CLEANUP --> COMPLETE: Verify quarantine removal
```

| Persisted phase | Contract |
| --- | --- |
| Staging | Freeze owned writes and reserve the folder. Any restart before a proven commit restores journaled moves. Restoring uses the same durable phase and keeps the fence in place. |
| Cleanup pending | The database purge committed. Keep the reservation until verified quarantine cleanup. |
| Restored | The purge did not commit and paths were restored. Release the reservation and invalidate pre-restore previews in the same SQLite transaction. The workspace can accept writes again. |
| Complete | The database purge and quarantine cleanup are confirmed. Release the reservation. |

- Keep `WorkspaceDeletionOperations` independent of the workspace row. Key it by operation ID and enforce one live operation per workspace and one live reservation per managed folder. Store scope, phase, layout identity, ordered moves, and any required disk authorization flag. Scrub paths and the manifest after settlement. Retain the scoped terminal outcome through the HTTP retry window and prune it with existing recovery work.
- Reuse the current transaction-local `Purging` phase to permit the guarded deletion statements for that operation. Setting it, purging rows and recording cleanup pending are one writer transaction. The phase is never committed on its own. A rollback leaves the precommit operation and its fence in place.
- Resume pending operations at host startup and on an authorized retry. Read the operation through a fresh connection after an ambiguous commit. Restore only after proving the precommit phase. Clean quarantine only after proving the committed phase. Retain the journal and reservation while either database or path evidence is unavailable.

## Availability and verification

- The SQLite database and its backing filesystem are the installation-wide single point of failure. The persistent operation allows recovery after a host restart. Loss of the database or journal can prevent every module from accessing data and prevent safe Git recovery. Keep the existing database backup process and rehearse restoring a matching database and managed paths. A database backup contains no checkout contents.
- SQLite allows one writer at a time. Keep provider and Git calls outside writer transactions. Use indexed owner keys and set-based deletes. Measure writer hold time against a populated deletion fixture while an unrelated workspace writes. Confirm that preview and confirmation never read Index payload bytes.
- Before release, prove statement-level fences and revision changes on both fresh and upgraded schemas, purge rollback after every module, preservation of adjacent workspaces and shared providers, and process recovery on both sides of the database commit. Use the [canonical acceptance requirements](../../tests/Epic.ContractTests/Requirements/workspace-deletion-acceptance.json) and the [implementation plan](implementation-plan.md) for the suite assignments.

## Sources

- [Current deletion store](../../src/Epic.Database.Maintenance/SqliteWorkspaceDeletionStore.cs) and [guard schema](../../src/Epic.Database.Maintenance/WorkspaceDeletionSchema.cs)
- [Deployed database model](../../src/Epic.Database.Migrations/EpicDbContext.cs) and [operation mapping](../../src/Epic.Workspace.Data.Sql/Configurations/WorkspaceDeletionOperationConfiguration.cs)
- [SQLite triggers](https://www.sqlite.org/lang_createtrigger.html), [foreign keys](https://www.sqlite.org/foreignkeys.html), and [isolation](https://www.sqlite.org/isolation.html)
- [Installer backup and recovery](../../scripts/README.md#update-guarantees-and-recovery)
