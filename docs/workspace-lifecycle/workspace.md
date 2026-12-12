# Workspace deletion design

Workspace owns authorization, operation status, and managed Git recovery. The [shared design](README.md) defines the database transaction and journal. Workspace Catalog reads the resulting catalog and scoped operation outcomes.

## Ownership and Git activity

- Resolve repository ownership from `Repositories.OwnerWorkspaceId` and organization before Workspace deletes the repository records. An assignment makes a repository eligible for current work. Releasing it leaves the owner available for deleting dependent history.
- Delete checkout records, context bindings, recent selections, provider memberships, assignment rows, repository remotes, and owned repository identities, then the workspace. Check new folder assignments against pending journal reservations using the same normalized folder identity.
- Use one cross-process activity scope per installed database and workspace. Resolve database path aliases to the same activity identity. Block managed moves containing the configured database path, the resolved database, or its activity directory. Checkout mutations hold shared scope from before recording an external intent through local settlement. Keep the existing per-checkout lock for writes to the same checkout. Confirm and recover with exclusive scope. Acquire workspace scope before checkout scope or the SQLite writer. Report contention as retryable and handle lock I/O failure as an unavailable operation.
- Keep existing checkout recovery. If no live holder remains but a checkout journal or intent is unresolved, reconcile it through the checkout workflow before deleting. Elapsed time alone is insufficient proof that an external action has stopped.

## Filesystem boundaries

- Build the manifest from server-side checkout records, verified physical identity, and Git worktree registrations. An absent managed worktree adds no move. Include its verified registered HEAD when checking which commits would be lost. An existing replacement or ambiguous registration blocks deletion. An outside registered worktree relying on the managed clone blocks removal.
- Journal each move before changing the filesystem. Stage managed worktrees before their main checkout. Rename on the same volume and recheck physical identity, registration, and reviewed local-work indicators before each move, accounting for moves already staged. Epic's activity lock coordinates Epic callers. Verification at the path protects against changes made outside Epic.
- On precommit recovery, restore moves in reverse order. Verify identities at both locations and preserve replaced paths. On postcommit recovery, clean only verified quarantine. Keep the folder reservation while a move is unresolved. The [operation phase](README.md#durable-operation-and-recovery) decides which action is allowed.

## Loopback HTTP and setup

| Route under `/api/workspaces` | Contract |
| --- | --- |
| `GET /` | Return workspaces in scope, delete eligibility, and authorized pending outcomes. |
| `POST /{workspaceId}/deletion/preview` | Return counts, managed targets, local-work impact, and blockers. A confirmable plan has an opaque receipt whose ID is the proposed operation ID. |
| `POST /{workspaceId}/deletion` | Confirm with a receipt or retry recovery with an admitted operation ID. Return `200` for settled removal and `202` if the durable operation is still progressing or cleanup is pending. |
| `GET /{workspaceId}/deletion/{operationId}` | Read the scoped phase and database outcome, including after the catalog item disappears. |

- Reuse the loopback bearer, Host, and Origin checks and the shared HTTP failure mapping. Require `workspace.read` for the catalog. Require read and the explicit `workspace.delete` grant for preview, confirmation, and operation status. Require `workspace.checkout` before exposing managed paths or performing disk work. Validate the workspace and organization on every route, including status and recovery. Expose deletion through the UI application function.
- Return stable codes for stale approval, active work, and blocked recovery. Use the existing write outcome contract for rejection, verified precommit rollback, and ambiguous commit. The browser checks the same operation ID after a lost response and retries the same unexpired receipt if admission is absent. A confirmed purge can update the row even when catalog refresh fails. A committed outcome supersedes earlier catalog requests, and a background retry leaves other confirmations open. Reconnect clears stale request state.
- Keep setup's existing draft and returned workspace identity contract. Consume a live draft before registration. A retry of a consumed draft can return the matching retained registration, and a deleted workspace stays deleted. Renew a known expired attempt with the user's form values. Reconcile an unknown launch result with the original attempt before issuing a fresh one.

## Acceptance

- Exercise distinct read, delete, and checkout grants, workspace limits, expired and competing previews, response loss, reconnect, catalog refresh failure, and the MCP tool inventory.
- Run checkout and deletion from different host processes. Interrupt before and after each rename and the database commit. Verify folder reservation, outside worktree protection, and preservation of replacement paths.
- Exercise setup replay after confirmed and unacknowledged writes, restart, and deletion. Check renewal after a known expired attempt.

## Setup replay

- Persist issued drafts in the catalog so multiple hosts can reconcile the same setup. Consume a draft in the same writer transaction that commits the registration. An expired draft can permit renewal only after that transaction proves no registration exists.
- Keep the original payload during an uncertain attempt. Renew the draft once the server reports definitive expiry, preserving the workspace name and repository choices.

## Sources

- [Workspace deletion orchestration](../../src/Epic.Workspace/DeleteWorkspace.cs) and [Git checkout files](../../src/Epic.Infra.Git/WorkspaceCheckoutFiles.cs)
- [Loopback deletion endpoint](../../src/Epic.Mcp.Host/WorkspaceDeletionEndpoints.cs) and [management UI](../../src/Epic.Mcp.Host/WorkspaceManagementUi.cs)
- [Registration admission](../../src/Epic.Workspace/WorkspaceRegistration.cs) and [setup screen](../../src/web-app/src/features/workspace/workspace-setup.tsx)
