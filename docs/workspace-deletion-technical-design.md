# Workspace deletion technical design

This document records the original implementation design. The [workspace deletion lifecycle](workspace-lifecycle/README.md) describes the revised design.

## Decision

- Add a **Delete workspace** action to the authenticated loopback Epic UI. The UI previews the consequences and calls a Workspace application function after explicit confirmation. The function has an HTTP entry point only.
- Delete the workspace and its Epic-owned records in one SQLite transaction. Stage verified managed Git directories before that transaction and remove them after it commits. The operation must survive a host restart between any two steps.
- Use the existing loopback listener because it already authenticates browser requests. The embedded Workspace view uses the MCP Apps bridge for server calls. This design places the action in the loopback **Workspaces** screen. A host running only stdio has no deletion screen. [HTTP shell](../src/Epic.Mcp.Host/UiEndpoints.cs) · [Embedded bridge](../src/web-ui/tools/tool-client.ts)

## Ownership and scope

| Owner | Delete | How to resolve ownership |
| --- | --- | --- |
| Workspace | Workspace, repository assignments, owned repository identities and remotes, provider memberships, chat and project bindings, recent selections, and checkout operation and recovery records. | Use the admitted workspace UUID and organization. Capture all repository IDs by `OwnerWorkspaceId` and organization before deleting assignments. Released repositories may still own review history. |
| Reviews | Local PR references and reviews, Flags and decisions, Findings and Notes, evidence revisions, display IDs, and registration and publication receipts. | Use owned repository IDs, traversing through PR, Flag, and Finding keys where the child lacks a repository ID. |
| Index | Indexes, folders, documents and payload bytes, upload and summary receipts, dossiers, recordings, statements, revisions, sources, and page links. | Use workspace-scoped roots and the full composite or parent key for each descendant. Short keys may repeat across workspaces. |
| Designer | Domains, concepts, fields and relationships, flows, steps, scenarios, requirements, work-item references, Git source registrations, implementation history, and link or creation records. | Use the workspace on roots and follow their keys to child rows. Defer the self-reference while deleting a complete flow tree. |
| Git filesystem | Verified Epic-managed main checkouts, their registered managed worktrees, and private staging or quarantine data associated with the workspace. | Use retained assignment, layout, and Git registration evidence. A path inside the workspace folder alone does not establish ownership. |

- Shared provider connections and installation settings have their own lifetimes. Remote repositories, issues, comments, and work items remain provider-owned. External checkouts, unregistered folders, and the user-selected workspace root remain on disk. Existing backups and logs follow the installation's retention policy.
- Refuse a plan that would sever an outside worktree from Git metadata in a managed clone. The preview identifies the affected checkout so the user can resolve that link first. A missing managed directory contributes no disk target. An existing directory with unclear identity or ownership blocks deletion.
- Verify every target through the current Git path, identity, and reparse-point checks. Quarantine targets on the same volume. The browser supplies a workspace ID and an approval receipt. All paths come from server-side records and verified Git state.

## UI and HTTP contract

- Add a Workspaces section after the existing loopback token connection. Read the scoped list from the Workspace catalog. Put **Delete workspace** on each eligible workspace row. Use a same-origin alert dialog with the existing destructive button and keyboard focus conventions. Continue using the listener's bearer, Host and Origin checks. Keep the token in the authenticated page session.
- Identify the workspace by name and show what the preview found. Show the eligible managed paths and any local-only Git work that would be discarded, including unpushed commits and ignored files. Put initial focus on **Cancel**, support Escape before submission, and keep a visible focus indicator. Disable repeat submission while the request runs. Announce loading, conflicts, and cleanup progress. On success, refresh the list and move focus to the next workspace or the Workspaces heading.
- Require `workspace.read` for the list and `workspace.write` for preview and execution. Preview also requires read access. Require `workspace.checkout` before inspecting or removing managed checkout data. Apply the server's organization scope and `MCP_ALLOWED_WORKSPACES` on every request. Return the same unavailable result for a missing workspace and one outside the caller's scope.
- Map dedicated handlers under `/api/workspaces` after host readiness. The handlers invoke Workspace application code directly. Use the existing HTTP failure mapping where it applies.

| HTTP request | Result |
| --- | --- |
| `GET /api/workspaces` | Scoped catalog and pending deletion status for callers authorized to execute the operation. Show pending cleanup even after its workspace leaves the catalog. |
| `POST /api/workspaces/{workspaceId}/deletion/preview` | Read-only deletion plan with workspace name, affected data categories and counts, Git targets, local-work findings, blockers, and a short-lived opaque receipt when the plan can proceed. |
| `POST /api/workspaces/{workspaceId}/deletion` | Receives `{ receipt }` from the confirmation dialog or `{ operationId }` to reconcile an admitted retry. Returns `200` only after SQL and disk cleanup finish. Returns `202` if SQL committed and disk cleanup is still pending. Repeating the same operation can report or resume that cleanup. |
| Failure response | `400` for malformed input, `403` for missing capability, `404` for unavailable scope, `409` for stale preview, unsafe state, or another operation already running, and `503` when storage cannot establish an outcome. Preserve the host's bearer and rate-limit responses. |

- Bind the receipt to the organization, workspace, operation ID, expiry, DB ownership plan, and verified Git fingerprints. Authenticate it on the server. Reopen confirmation if the plan changes. A retry of a durably admitted operation uses its operation ID and rechecks authorization against the retained scope and disk plan. Receipt expiry prevents a new admission, while matching recovery can proceed after expiry.
- Keep the management view open on recoverable failure. If a response was lost, refresh the catalog and recovery status. A pending journal provides the outcome. If both workspace and journal have disappeared, report that the workspace is no longer available and refresh the view.
- A separate embedded app can hold a stale selection. Its next scoped request follows the existing workspace-unavailable handling. Removing stored chat and project links and the recent selection allows the next launch to resolve an available workspace through the existing rules.

## Application and storage

| Component | Responsibility |
| --- | --- |
| `Epic.Mcp.Host` | Serve the management UI and map its authenticated HTTP handlers. |
| `Epic.Workspace` | `DeleteWorkspace.DeleteAsync` and its read-only preview own deletion and recovery. Both reuse checkout inspection and quarantine. |
| `Epic.Database.Maintenance` | Runs the shared SQLite purge and owns the recovery journal queries. One ownership map scopes Workspace, Reviews, Index, and Designer records, including data whose module surface is disabled. SQLite triggers use the same map to fence writes. |
| `Epic.Workspace.Data.Sql` | Includes pending deletion journals when checking folder claims, so another workspace can reuse a folder only after recovery finishes. |
| `Epic.Infra.Git` | Verify directory identity, inspect local work, and stage, restore, or remove targets through the existing safeguards. |

- All four production adapters resolve the same SQLite database. Use one foreign-key-enabled writer transaction for the purge. The application uses a storage port. The migration project owns the full schema and verifies the journal against the runtime mapping.
- Snapshot the affected keys and any change values needed by the preview, such as publication and checkout state. Recheck the plan under the writer lock before admitting the operation. Write an independent deletion journal with the operation ID, scoped workspace ID, layout identity, planned moves, and phase. The journal must be readable after the workspace row is gone. Store only the data required to recover.
- Use the admitted journal as the workspace-wide exclusion marker. SQLite triggers check it inside every scoped mutation, including writes reached by a child ID and late background completions. A delete also checks existing checkout leases, recovery records, and in-flight Reviews publications with durable claims. Active work returns a conflict. Finish or resolve existing checkout recovery before admitting deletion.
- Take Git mutation gates in stable checkout-name order and recheck paths, identities, and Git fingerprints immediately before staging. Persist each checkout's moves before renaming any of its paths. Perform Git inspection and filesystem moves outside the SQLite writer transaction. Maintain the layout claim while recovery is outstanding so registration or Settings cannot assign the folder to another workspace.
- Delete owned records in dependency order. In Reviews, delete decision, publication, and receipt dependents before Flags, Findings, revisions, and PRs. In Index, delete dossier source and page links before their revisions and document roots. In Designer, delete implementation and join rows before their referenced sources, requirements, scenarios, and domains. Derive the full order from the migration model, including self-references and cascades. Remove Workspace memberships, checkouts, bindings, remotes, and repositories before the workspace row where required by foreign keys. Commit the purge and the journal phase change together.
- Add a migration for the independent journal. During rollout, upgrade all Epic processes sharing a database before enabling deletion so every writer sees the exclusion marker. Validate deletion on a database upgraded from the last released schema, including the repository ownership migration.
- Workspace setup currently uses the draft UUID as the workspace UUID. To keep an old `workspace_launch` retry from recreating a deleted workspace, admit a new registration only for a live draft issued by that host. Give issued drafts a bounded lifetime and atomically claim each in memory before its initial catalog write. A completed launch replays against the persisted workspace while it exists. A known pre-commit storage failure returns the draft to the issuing host. An unlaunched draft expires after 30 minutes or when that host stops. The wire shape stays the same and deletion needs no permanent workspace tombstone. [Current registration](../src/Epic.Workspace/WorkspaceRegistration.cs)

## Recovery

When can the host restore staged checkouts, and when must it finish deleting them?

```mermaid
flowchart TD
    ADMIT["Record approved plan"] --> STAGE["Stage managed checkouts"]
    STAGE -->|Staged| PURGE["Commit SQLite purge"]
    STAGE -->|Failed or canceled| RECOVER["Read durable journal"]
    PURGE -->|Known commit| CLEAN["Remove staged checkouts"]
    PURGE -->|Failed or uncertain| RECOVER
    RECOVER -->|Before commit| RESTORE["Restore staged checkouts"]
    RECOVER -->|After commit| CLEAN
    CLEAN -->|Verified clean| DONE["Clear journal and report deletion"]
```

- A pre-commit failure or cancellation restores every staged move in reverse order. Release the exclusion marker after restoration succeeds. A post-commit failure keeps the workspace absent and retries only the staged cleanup.
- A timeout, disconnect, or uncertain commit triggers an independent journal read. Use the persisted phase as the source of truth. If the journal cannot be read, keep the operation unavailable until its state is established.
- Recover on startup and on a matching UI retry. Use a single recovery owner per operation across hosts. A restart during staging uses the persisted manifest to restore the moves that actually happened. A restart after commit resumes cleanup. If a path was replaced, retain the journal and report the blocked path without touching the replacement.
- Retire the journal and release the folder claim after verifying all intended managed targets and operation staging data are gone. Delete an empty workspace through the same admission and commit sequence with an empty move manifest.

## Acceptance and verification

| Scenario | Evidence required during implementation |
| --- | --- |
| Complete scoped deletion | On real SQLite, seed two workspaces with overlapping local keys and a shared provider connection. Include a released repository with Reviews history and populated Index, Designer, context and checkout records. Delete one workspace, query every owned table, run `PRAGMA foreign_key_check`, and verify the other workspace and shared records are intact. Repeat for an upgraded database and a composition with a module surface disabled. |
| Filesystem ownership | Exercise a managed clone, managed worktree, missing checkout, external clone, outside worktree, junction or symlink, and unrelated folder. Verify exact managed targets are removed after approval and unsafe targets block the operation. |
| Stale approval and concurrent writers | Change reviewed checkout state after preview. Race a second deletion, a folder change, registration, a checkout operation, and each module's scoped writer, including late summary or publication completion. Verify a stale plan is refused and no write can recreate deleted data. Exercise old setup-draft and launch retries. |
| Recoverability | Inject a failure during staging, before commit, after commit, and during disk cleanup. Restart with each durable phase. Verify byte-preserving restoration or cleanup, operation replay without duplicate deletes, retained folder claims, and protection for replacement directories. |
| UI and access | Run the actual loopback page through confirm, cancel, stale preview, pending cleanup, and success. Check keyboard focus, feedback, and list refresh. Verify missing bearer, invalid Origin or Host, disallowed capabilities and workspace scopes, and unchanged MCP tool enumeration. |

The canonical acceptance catalog maps storage, concurrency, recovery, and loopback behavior to the contract and process suites. [Workspace deletion acceptance](../tests/Epic.ContractTests/Requirements/workspace-deletion-acceptance.json)

## Sources

- [Loopback route and authentication](../src/Epic.Mcp.Host/UiEndpoints.cs) and [deletion handlers](../src/Epic.Mcp.Host/WorkspaceDeletionEndpoints.cs)
- [Workspace deletion coordination](../src/Epic.Workspace/DeleteWorkspace.cs) and [shared SQLite purge](../src/Epic.Database.Maintenance/SqliteWorkspaceDeletionStore.cs)
- [Workspace tools and existing UI transport](../src/Epic.Modules.Workspace/WorkspaceTools.cs), [embedded bridge](../src/web-ui/tools/tool-client.ts), and [workspace access policy](../src/Epic.Workspace.Contracts/WorkspaceAccess.cs)
- [Existing repository deletion](../src/Epic.Workspace/RepositoryDeletion.cs), [checkout operation recovery](../src/Epic.Workspace/CheckoutOperations.cs), and [folder admission](../src/Epic.Workspace/WorkspaceFolderPolicy.cs)
- [Git path and quarantine adapter](../src/Epic.Infra.Git/WorkspaceCheckoutFiles.cs)
- [SQLite migration model](../src/Epic.Database.Migrations/EpicDbContext.cs), [schema snapshot](../src/Epic.Database.Migrations/Migrations/EpicDbContextModelSnapshot.cs), and [unit of work](../src/Epic.Infra.Sqlite/SqliteUnitOfWork.cs)
- [Workspace mappings](../src/Epic.Workspace.Data.Sql/WorkspaceDataModel.cs), [Reviews mappings](../src/Epic.Reviews.Data.Sql/ReviewsDataModel.cs), [Index mappings](../src/Epic.Index.Data.Sql/IndexDataModel.cs), and [Designer mappings](../src/Epic.Designer.Data.Sql/DesignerDataModel.cs)
- [Host protocol tests](../tests/Epic.Process.Tests/HostProtocolTests.cs), [workspace storage contracts](../tests/Epic.ContractTests/WorkspaceStorageContractTests.cs), and [checkout tests](../tests/Epic.ContractTests/WorkspaceCheckoutTests.cs)
