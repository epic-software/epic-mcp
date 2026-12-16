# Workspace deletion implementation plan

Implement the [technical design](README.md) in the active checkout. These stages are review boundaries for one coordinated release. Ownership, revision triggers, and the coordinator switch together at activation.

## Implementation stages

| Stage | Changes | Completion gate |
| --- | --- | --- |
| 1. Audit ownership | Inventory module tables from the deployed model. Trace their root keys, current guards, statements that can change owner, and shared records. Capture fresh and populated upgrade fixtures. | The inventory accounts for every module table and identifies unresolved ownership before schema changes. |
| 2. Strengthen SQLite | Add verified foreign keys, the deletion revision, and updated trigger SQL. Keep applied migrations frozen. Extend the existing journal for independent operation status and scoped live reservations. | Fresh and upgraded fixtures enforce the same owner, fence, and revision behavior. A missing guard or restrictive owner path fails the relevant test. |
| 3. Compose the purge | Implement module-scoped preview and purge queries for [Workspace](workspace.md), [Reviews](reviews.md), [Index](index.md), and [Designer](designer.md). Wire the explicit order into the existing store and transaction. | Every module rolls back on injected failure. Full purge removes the seeded graph across all installed data, including disabled module surfaces. |
| 4. Wire Git, authorization, and UI | Add per-workspace external activity scope and reuse checkout journals and publication claims. Implement receipt-by-ID and durable status. Check deferred input ownership in existing stores and renew known expired setup drafts. | Real host processes pass race, restart, permission, and lost-response cases. The original setup replay protection still holds. |
| 5. Verify the release | Run repository checks, rehearse the candidate schema upgrade, and verify recovery on the packaged hosts. | The release can settle prior deletion work, activate the migration, and pass the new end-to-end contract. |

## Storage and concurrency checks

- Verify trigger and foreign-key coverage using the deployed schema and fixture data independent of the runtime purge code. Exercise insert, update, conflict update, reparent, and delete with conflicting scopes. Check same-transaction revision bumps, ordinary writes when unfenced, rollback, and root revision updates. Match scope expressions to full foreign keys on fresh and upgraded databases.
- Exercise both writer orderings. A committed scoped write invalidates an issued preview. After admission, a scoped SQL write fails even when it bypasses normal adapter entry points. Tests should include child-key writes, the transaction-local purge phase, and proof that a verified restore reopens writes.
- Seed released repositories, Index payloads and receipts, and nested Designer graphs. Preserve a neighboring workspace with reused local keys and a shared provider. Assert zero payload reads on preview and confirmation. Measure writer hold time and progress of an unrelated writer on a populated purge.
- Use two host processes to prove cross-process activity locking and receipt behavior. Exercise lock contention and lock I/O failure separately. Interrupt before and after each Git move, after purge commit before acknowledgment, and during cleanup. Check active and abandoned provider claims, same-key retry, folder reservation, outside worktrees, and replacement paths.

## Verification and release

| Boundary | Command or evidence |
| --- | --- |
| Build and code checks | Run `dotnet build Epic.slnx -c Release`. Follow CI's restore and `dotnet format` checks for the solution, process tests, and fixture host. |
| In-process contracts | Run `./epic.ps1 test -Suite dotnet` for storage, architecture, and module acceptance. |
| Published host | Run `./epic.ps1 test -Suite integration` for the real loopback endpoint, cross-process locks, and recovery. Verify the activity primitive on each packaged OS. |
| Frontend | Run `./epic.ps1 test -Suite web` and `./epic.ps1 test -Suite browser`. Apply the repository's Tailwind CSS and shadcn/ui review checks to the affected frontend work. |
| Upgrade and recovery | Run `./epic.ps1 test -Suite scripts`. Rehearse the populated upgrade and matching backup restore with the packaged database preparer and disposable Git directories. |

- Keep the existing acceptance catalog and tests synchronized in both directions. Focus `WorkspaceDeletionTests` on installed schema, concurrency, and purge behavior. Add loopback and restart cases in the process suite and setup renewal in the browser suite. Record commands, checkout state, and results.
- Before activation, settle pending operations using the build that created them and stop all hosts sharing the database. Use the existing installer backup and candidate preparation flow. Verify the candidate schema and a fresh host startup before reopening writes. Report unresolved ownership or operations as upgrade blockers.
- Keep the previous package and its matching database backup. Use that pair after an activation failure before reopening writes. After new writes or a committed deletion, settle the journal with the matching build and account for newer data and managed paths before a restore.

## Sources

- [Workspace deletion acceptance](../../tests/Epic.ContractTests/Requirements/workspace-deletion-acceptance.json) and [deletion contracts](../../tests/Epic.ContractTests/WorkspaceDeletionTests.cs)
- [Loopback process cases](../../tests/Epic.Process.Tests/WorkspaceDeletionHttpTests.cs) and [browser acceptance](../../tests/Epic.ContractTests/Requirements/epic-shell-browser-acceptance.json)
- [Test execution contract](../../tests/README.md), [CI](../../.github/workflows/ci.yml), and [installer update and recovery](../../scripts/README.md#update-guarantees-and-recovery)
