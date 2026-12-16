# Implementation plan for Epic MCP architecture

Reviewed on 14 December 2026 at `fe294f4`. The baseline and proposed changes below describe that revision. The source links point to the current implementation.

Fix the two reproducible correctness failures first. Shorten SQLite writes next. Before moving a rule, cover the outcomes that callers rely on. Keep the modular monolith, the four domain projects and the local SQLite database.

## Implementation status

| Area | Applied in this checkout | Evidence or release constraint |
| --- | --- | --- |
| Workspace and SQLite | Cleanup runs under the checkout lock outside the database writer. The service rechecks the old claim before removal and before replacement. The replacement lease starts after preparation. | Tests cover 0, 59, 60 and 61 seconds of cleanup, cancellation, a competing owner and unrelated Index writes during takeover and completion. A changed claim stops recovery and leaves the winner intact. |
| Index paging | Page by identity. Restore display order after joining the pages. | A saved summary can move a title across the cursor. Restart traversals when deploying the host change because earlier pages used display order. |
| Designer | Insert a complete graph and its receipt together. [ProcessFlowEdit](../src/Epic.Designer.Domain/ProcessFlowEdit.cs) validates the affected versions, placement and retirement before staging changes. | The flat 1, 10 and 100 step fixtures have the same read count and no generated step or flow existence reads. |
| Index publishing | [PublishIndex](../src/Epic.Index/Publishing/PublishIndex.cs) owns the approval sequence for both callers. [PublishConfirmation](../src/Epic.Modules.Index/Publishing/PublishConfirmation.cs) translates MCP answers. The model retains receipts and the app compares again on retry. | [Architecture tests](../tests/Epic.Architecture.Tests/IndexModuleTests.cs) guard the assembly boundary. The plan digest and existing receipt formats stay fixed. |
| Admission and replay | [Folder](../src/Epic.Index.Domain/Folder.cs) owns admission. [Document staging](../src/Epic.Index/Documents/DocumentAdmissionDecision.cs) shares the folder decision. [PublicationPolicy](../src/Epic.Reviews/PublicationPolicy.cs) owns Reviews replay and claim rules. | The dossier fingerprint has an explicit persisted projection. The original issue and comment fingerprints still match after a GitHub repository transfer. |
| Comparison | Reuse source evidence for one comparison. [Local history lookup](../src/Epic.Index/Dossiers/IIndexRevisionLookup.cs) reads only the qualifying dossier and revision IDs. | [SQLite checks](../tests/Epic.ContractTests/IndexQueryTests.cs) require one membership query for 1 or 100 revisions and two for 501. HTTP still reads individual revisions. |

**Source contracts**

- Callers of the removed `KnowledgeIndex.Folders` and `CreateFolder` members now supply the scoped retained folder to the domain policy.
- Designer creation writers must implement the graph insert. Dossier repositories must implement scoped revision membership. Reviews publication stores require the publication policy.
- No database migration or new wire fields are required for these local changes.

**Outstanding verification and host work**

- The SQLite histogram separates queue, acquisition and hold times by context and outcome. The tests establish lock release and query counts. Production timing, transfer volume and allocation comparisons remain unmeasured.
- The [platform repository](connected-mode-technical-design.md) owns the connected acceptance matrix and the host API. Section 9 still needs a coordinated projection, remote batch lookup and an explicit state for missing content evidence. The current comparison can treat unreferenced documents with matching ID and size as equal without comparing bytes. Approval still binds the bytes of a document to be sent.

## Delivery order

Each row is an independently verifiable change. The prerequisites identify where one change relies on another. Work on separate features can proceed in parallel.

| Change | Prerequisite | Evidence required to ship |
| --- | --- | --- |
| 1. Start checkout leases after cleanup | None | A slow takeover starts exactly once with a fresh lease |
| 2. Stabilize Index pagination | None | A rename between pages loses or repeats no existing document |
| 3. Insert new Designer graphs directly | None | Creating 100 new steps issues zero step existence queries |
| 4. Shorten SQLite write transactions | 1 | An unrelated write completes while checkout cleanup is paused |
| 5. Move Index publishing into the application | 2 | Both entry points pass the same safety checks and retain their distinct responses |
| 6. Give each invariant one owner | 3 for Designer | Production commands and domain tests exercise the same decisions |
| 7. Extract Reviews publication policy | None | A repository transfer or lost response cannot cause another dispatch |
| 8. Stabilize persisted request identities | Capture current vectors before 5 and 7 | Every retained format has an explicit projection and a fixed test vector |
| 9. Reduce connected comparison costs | 2 and 5, plus host contract agreement | Measured round trips fall and comparison distinguishes unverified content |

## Baseline and test discipline

The following measurements came from isolated probes on the reviewed checkout. Add permanent regression tests before changing the corresponding production path. Capture the failing result first and keep the corrected assertion in the same change.

| Path | Observed behavior | Reproduction |
| --- | --- | --- |
| Workspace takeover | Work started after 0 and 59 seconds of cleanup. At 61 seconds it expired before the callback. | Seed an abandoned clone in the checkout test store. Advance the fake clock inside staged clone removal. |
| Index sources | Both rows remained in SQLite. The second page returned only the folder and ended the list. | Read Alpha before Beta with a one-entry page. Save a summary that renames Alpha to Zulu. Resume the same cursor. |
| Designer creation | 1, 10 and 100 steps caused 7, 16 and 106 SELECTs respectively. One lookup per new step. | Create one root flow with fresh step IDs and no links. Count EF commands only during creation. |

- Use the [verification matrix](#verification-matrix) to identify the affected requirements and suites.
- Preserve the assembly rules in [LayeringTests](../tests/Epic.Architecture.Tests/LayeringTests.cs). The four domain projects currently have no project or package dependencies.
- Keep transaction management in adapters, use case sequencing in application code and decisions about valid state in domain code. Add a port only where a caller needs to cross a boundary.

## 1. Start checkout leases after cleanup

[CheckoutOperations.Reserve](../src/Epic.Workspace/CheckoutOperations.cs) uses the time captured before takeover cleanup as the heartbeat for the next operation. [HeldAsync](../src/Epic.Workspace/CheckoutOperations.cs) then subtracts the elapsed time from the one-minute lease.

- Keep the admission timestamp for evaluating existing claims. Read the clock again immediately before `CheckoutOperation.Begin`, after cleanup, layout checks and other potentially slow preparation.
- Preserve the retained operation ID and heartbeat when joining a running operation. Keep scheduler rejection, cancellation, lease renewal and uncertain commit reconciliation intact.
- Test both request-owned changes and host-owned clones. Cover 0, 59, 60 and 61 seconds of cleanup, a competing owner, and an expired reservation delayed after commit.
- Pin the deadline convention in [CheckoutOperationTests](../tests/Epic.Domain.Tests/CheckoutOperationTests.cs). Today `Holds` includes the exact deadline while `HeldAsync` rejects zero remaining time. Preserve that distinction. At the exact deadline the name is still reserved but no time remains to start work. Test takeover one tick later.

**Acceptance**

Cleanup time consumes none of the next lease. Time spent waiting for the scheduler still counts. This fix can ship before the transaction changes in section 4.

## 2. Stabilize Index pagination

[DocumentRepository](../src/Epic.Index.Data.EntityFramework/Repositories/DocumentRepository.cs) orders by title. [SummaryRequestStore](../src/Epic.Index.Data.EntityFramework/Summaries/SummaryRequestStore.cs) can change that title. [IndexListPages](../src/Epic.Index/Lists/IndexListPages.cs) locates the last ID in a freshly ordered list. A title edit can therefore move the cursor past an unseen document.

- Follow the dossier paging precedent. Page documents by immutable document ID using ordinal comparison. Preserve the document-before-folder sequence, existing cursor tags and byte accounting. Sort the assembled result for display in [RemoteIndexCatalogs](../src/Epic.Index.Data.Remote/Operations/RemoteIndexCatalogs.cs).
- Give each other list a total, stable order. Use workspace ID and short key together for index paging. Finish the title and key display ordering in [IndexRepository](../src/Epic.Index.Data.EntityFramework/Repositories/IndexRepository.cs) with workspace ID as the tie-breaker. Check workspace and folder ordering against mutable display names. Keep the existing workspace scope on every query.
- Begin with the shared paging helper. For larger lists, move continuation into ordered repository queries only after measuring repeated full reads. Resolve the cursor in scope, preserve invalid-cursor errors and use the exact serialized byte limit to select the page boundary.
- Add a SQLite contract test that completes an actual summary between reads. Test movement both ways, ties in different workspaces, page transitions between entity types, malformed cursors, repeated cursors, cancellation and the existing response limits.

**Acceptance**

Walking the pages returns every continuously present ID once under title edits. Concurrent additions still follow cursor semantics. A consistent snapshot across requests is outside this guarantee.

**Deployment**

Page order changes while the wire shape stays the same. Avoid mixing orderings in one traversal during deployment. Coordinate the host rollout and restart in-flight traversals across that change. The [platform register](https://github.com/epic-software/epic-platform/blob/HEAD/docs/local-mcp-technical-debt-and-findings.md) describes the title risk and the cross-workspace tie. The local summary path demonstrates the former. Verify the deployed host separately.

## 3. Insert new Designer graphs directly

[DesignerScenarioCreation](../src/Epic.Designer/Authoring/DesignerScenarioCreation.cs) generates flow and step IDs, then [DesignerRows.Put](../src/Epic.Designer.Data.EntityFramework/RowMappers/DesignerRows.cs) checks each key before inserting it. These lookups extend the database-wide writer lock.

- Separate creation from editing in [IDesignerScenarioCreationWriter](../src/Epic.Designer/Ports/ScenarioCreation.cs). Give creation an insert-only operation for the prepared scenario, flows, steps and links. Keep updates on the process editor's existing writer.
- Use the existing row mappings and stage new entities with EF `Add` or `AddRange`. Avoid per-row `Find`. Retain the scenario ID check, requirement wording checks, placement rules, uniqueness constraints and replay lookup.
- Commit the graph and receipt in the same unit of work. On a conflict or injected failure, roll back both. An exact retry must return the original IDs even after a later edit.
- Extend [DesignerQueryLog](../tests/Epic.ContractTests/DesignerQueryLog.cs) to count reads by table. Repeat the baseline with 1, 10 and 100 steps. Add a separate case with shared requirements and nested flows.

**Acceptance**

The no-link fixture has a constant SELECT count as step count increases. There are no existence reads for generated steps or flows. Inserts may still scale with graph size. Preview, cancellation, rollback, replay and duplicate-key tests pass.

## 4. Shorten SQLite write transactions

[SqliteUnitOfWork](../src/Epic.Infra.Sqlite/SqliteUnitOfWork.cs) takes the database writer before invoking the callback. Both takeover and completion in Workspace can call [recursive removal](../src/Epic.Infra.Git/WorkspaceCheckoutFiles.cs) inside that callback.

First measure queue wait, database lock acquisition and time from acquisition to release separately. Use elapsed time and bounded labels for feature, operation and outcome. Exclude paths, repository names, request bodies and identities. Record a baseline with concurrent Workspace, Designer and Index writes.

### Proposed takeover sequence

How can a host remove an abandoned clone without holding the SQLite writer or deleting a successor's files? Keep the existing row as recovery evidence and use the checkout mutation lock during cleanup.

```mermaid
sequenceDiagram
    participant DB as SQLite
    participant H as Checkout service
    participant F as Checkout files
    H->>DB: Read old operation and layout
    H->>F: Lock the original checkout name
    break Lock busy
        F-->>H: Refuse takeover
    end
    H->>DB: Recheck owner, expiry and layout
    break Changed or active
        H->>F: Unlock before reassessing
    end
    H->>F: Remove only the old stage
    break Cleanup failed
        H->>F: Unlock and leave old row intact
    end
    H->>DB: Recheck and replace in a short write
    DB-->>H: Return outcome
    H->>F: Unlock
    alt Commit uncertain
        H->>DB: Resolve by operation ID
    else Ownership changed
        Note over DB,H: Stop and keep the winner
    else Committed
        Note over DB,H: Schedule under the new lease
    end
```

- Keep the ordinary join and refusal paths short. Resolve the original managed root from the retained identity. Under the checkout lock, verify the workspace, normalized name, operation ID, host, heartbeat, status and layout again before removal. A changed root or unsafe path stops cleanup.
- Delete only the stage named by the old operation ID. Treat an already absent stage as complete. Leave the old row recoverable on failure, cancellation or a crash before replacement.
- In the final write, reload and compare the retained facts, rerun admission and stage the replacement atomically. Run mutating admission callbacks only in that write. If a competing host won, leave its row untouched and require a fresh request. Resolve a lost commit reply before scheduling work.
- Apply the same ownership checks to `End`. Release or mark the matching operation failed only after cleanup. Preserve the folder identity when cleanup must be retried. Always release the checkout lock on exit.
- Preserve the short ownership check around final clone publication. Moving a filesystem rename outside that check would introduce a separate race. Keep the existing deletion and link recovery journals.

**Acceptance**

Pause removal using a test barrier. A second connection can commit an unrelated Index change before releasing the barrier. A competing operation on the same name cannot publish. Verify restart after removal, lock refusal, cancellation, lost commit acknowledgement and two-host takeover. Compare writer wait and hold times with the baseline. Use optimistic writes elsewhere only where version checks cover every fact used to decide the write.

## 5. Move Index publishing into the application

[Model publishing](../src/Epic.Modules.Index/Publishing/IndexPublishTools.cs) and [app publishing](../src/Epic.Modules.Index/Publishing/IndexLocalCopyTools.cs) assemble the same safety checks independently. The old `PublishSteps` also read the MCP request context. A new caller could change the order or omit a check.

### Proposed dependency direction

Which code owns the decision to send? Each arrow points from a consumer or implementation to its dependency. Hexagons are application ports. The four components outside the module belong to `Epic.Index`.

```mermaid
flowchart TB
    subgraph MODULE["Epic.Modules.Index"]
        M[Model tool]
        V[App tool]
        A[MCP confirmation]
        S[StoragePlace]
    end
    P[Publish use case]
    C{{Confirmation port}}
    R[Comparison and planning]
    T{{Paired storage port}}
    M --> P
    V --> P
    A --> C
    S --> T
    P --> C
    P --> T
    P --> R
```

- First move [comparison, planning and transfers](../src/Epic.Index/Pairing/) into `Epic.Index`. Replace the `IndexStorages` constructor with a factory in `Epic.Modules.Index`. Keep `StoragePlace`, tool schemas, plan text parsing and response formatting there. Move `PublishPlan.Text` formatting to the adapter so the application can return a typed plan. Inject the two storage ports when composing the use case.
- Expose only the contracts required by adapters. Keep implementation helpers internal. Check dependencies by assembly identity because some types in `Epic.Requests` use the `Epic.Mcp` namespace.
- Introduce one publish use case. Enforce read, write and share permissions before consulting receipts. Validate scope, compare the current plan digest, skip empty plans, check available budget and obtain the person's decision. Recompute the plan after an in-call approval. An answer supplied with the call already precedes that call's comparison.
- Represent approval, decline and unavailable confirmation explicitly. Keep the app's pending dialog and its confirmed continuation separate from the model's refusal when the client cannot ask. A model call cannot select the app's confirmation path.
- Verify host capabilities and approved bytes or revisions before sending. Charge each host write once. Preserve dependency ordering, partial outcomes, cancellation reporting and the distinction between refused and unconfirmed writes.
- Keep the model's durable receipt behavior, including conditional removal by observed revision and rereading after a competing publish. The view currently compares again on retry. The platform matrix describes receipt retention generally. Clarify the scope there before changing either entry point.

**Acceptance**

Drive both adapters through the same cases for denial, exhausted budget, stale plan, changed sign-in, approval timing, changed bytes, interrupted transfer and overlapping retries. Assert zero host writes on refusal before dispatch. Preserve each adapter's existing payloads and tool annotations. [IndexModuleTests](../tests/Epic.Architecture.Tests/IndexModuleTests.cs) must keep MCP and storage implementations out of the application assembly.

## 6. Give each invariant one owner

| Boundary | Implementation | Acceptance evidence |
| --- | --- | --- |
| Index folder admission | The original `KnowledgeIndex.CreateFolder` was used by tests. [IndexCatalogs](../src/Epic.Index/Catalogs/IndexCatalogs.cs) checks retained names independently. Use a single folder policy over the admitted name and retained lookup result. Reuse `IndexNameKey` and the unique database index. | Direct creation refuses duplicates. Uploads that allow reuse select the existing folder. Cover case variants, Unicode, length limits, separate indexes and concurrent writers. |
| Designer process edits | Move the decision in [SaveStructure](../src/Epic.Designer/Authoring/DesignerProcesses.cs) into `Epic.Designer.Domain`. Supply retained flows, relevant ancestors, siblings, steps, expected versions and retirement time. Return the changed flows, steps and parents. The application loads and saves them together. | Check cycles, root assignment, stale versions on both parents, position collisions, unchanged children and retired step identity. Rejected edits persist nothing. |
| Index document staging | [DocumentStager](../src/Epic.Index/Documents/DocumentStager.cs) and [SqliteIndexChangeStore](../src/Epic.Index.Data.Sql/SqliteIndexChangeStore.cs) already use `DocumentAdmission.Decide`. Share the remaining folder selection and staging decisions where the semantics match. Keep typed request receipts atomic. | Run equivalent conflict and replay cases through typed requests, ordinary uploads, dossier sources and copy admission. Preserve intentional differences in folder creation and ID collision handling. |

Move tests of the in-memory folder collection to the production policy. Check exported consumers before retiring the collection and creation method. Removing those public members or changing the Designer writer interface breaks source contracts for callers that use them. Record the change and update affected callers in the same delivery.

## 7. Extract Reviews publication policy

The [issue store](../src/Epic.Reviews.Data.Sql/SqliteFindingIssuePublicationStorage.cs) reconstructs the original GitHub owner from a retained URL. The [comment store](../src/Epic.Reviews.Data.Sql/SqliteFindingCommentPublicationStorage.cs) also decides whether a transferred repository identifies the original target.

- Map storage rows to retained publication facts. Put replay, conflict, retry eligibility and terminal state decisions in `Epic.Reviews`. Pass GitHub URL interpretation through a provider identity port. Keep the implementation local and free of network calls inside a claim. Compare stable provider and native repository IDs and, for comments, the pull request reference.
- Apply the same pure decision to the preliminary lookup and the fresh state inside the atomic claim. Keep the issue's one-active-claim rule distinct from comment replay by operation key. Commit the claim before provider dispatch and complete it separately.
- A definitive rejection permits the existing explicit retry. An unresolved write blocks duplicate dispatch. Preserve final receipts against late completion and preserve the original target when the owner changes.

**Acceptance**

Run the same decision cases in memory and through SQLite. Include a transferred repository, reuse of its old name, changed content, a different pull request, concurrent claims, cancellation before and after dispatch, lost response, restart and failed completion. Assert provider call counts as well as receipt status.

## 8. Stabilize persisted request identities

[Reviews](../src/Epic.Reviews/RegistrationFingerprint.cs) writes explicit fingerprint fields. [Index](../src/Epic.Index/Changes/IndexRequestFingerprint.cs) serializes the mapped dossier draft and sorts object keys. Sorting protects against property order changes. A new DTO field can still change the persisted digest.

- Before moving code, freeze representative inputs, canonical bytes, hashes and replay outcomes for Index drafts and uploads, typed requests, Designer creation and evidence, Reviews publications and publish plans. Reuse existing vectors including [IndexStorageContractTests](../tests/Epic.ContractTests/IndexStorageContractTests.cs).
- Give the current dossier format an explicit projection. Preserve field names, null handling, array order, encoding, digest casing and version prefix. Compare old and proposed outputs over the fixture corpus before replacing the writer.
- Keep the meaning of request equality and retry specific to each feature. Share byte encoding or digest helpers only where the layouts actually match. Keep independent domain assemblies.
- Treat a changed persisted hash, plan digest or receipt format as a separate breaking decision. Document the affected records and release boundary before changing a format. This plan assumes no data migration.

**Acceptance**

The same request after restart returns the retained result. Changing a material field conflicts. An unrelated DTO change leaves the hash unchanged. A damaged receipt never triggers silent redispatch.

## 9. Reduce connected comparison costs

[PlaceReader](../src/Epic.Index/Pairing/PlaceReader.cs) reads complete listings. [IndexPairing](../src/Epic.Index/Pairing/IndexPairing.cs) checks revision history per differing dossier. [SourceContents](../src/Epic.Index/Pairing/SourceContents.cs) checks bytes only for relevant sources. The current [comparison tests](../tests/Epic.ContractTests/Pairing/IndexComparisonTests.cs) deliberately treat other equal-size documents with the same ID as equal.

- **Measure first.** Record HTTP calls, transferred bytes, elapsed time and peak allocations for one dossier, a whole index, many differing heads and many shared sources. Use the same seeded fixtures before and after. Separate preview, revalidation and transfer.
- **Reduce duplicate reads locally.** Reuse source and digest evidence within one comparison only. Discard it on a fresh comparison or after confirmation. Never reuse evidence across a restore, sign-in or host change.
- **Coordinate the API change.** Define a scoped, paged comparison projection with folder keys, document IDs, sizes and digests, dossier heads and source IDs. Batch revision membership checks. Add the operation to [contract discovery](../src/Epic.Index/Storages/IndexContractOperations.cs), the host, the remote adapter and [exchange fixtures](../tests/Contracts/index-api/README.md) together.
- **Make equality explicit.** Compare digests when available. Model missing evidence separately from verified equality. A dependent dossier cannot cross stores until its required sources are verified. Preserve the final byte check immediately before publication.
- **Keep resource limits.** Enforce the existing page, total byte, cursor and time limits. Validate scope, duplicate IDs and digest format. Cancel outstanding reads on cancellation and fail a malformed comparison without sending anything.

**Release boundary**

A new required field, comparison state or operation changes the host or app contract. Agree the version and unsupported-host behavior in the platform design first. Update the TypeScript decoder, local-copy messages, snapshots and browser cases together. A host that cannot supply evidence must leave the affected content unverified.

**Acceptance**

For a fixed number of pages, revision lookups grow with the number of batches. Equal-length documents with different digests clash. Compare request counts and bytes against the baseline. Require equivalent transfer decisions for unchanged evidence and record any deliberate differences.

## Verification matrix

Keep the requirement text, coverage metadata and behavioral assertions aligned in each change. The named checks are starting points. Run every affected suite, including tests moved out of their original project.

| Scope | Requirements and evidence |
| --- | --- |
| Workspace and SQLite | Preserve the lifetime metadata on [CheckoutOperationsTests](../tests/Epic.UnitTests/CheckoutOperationsTests.cs). Cover domain deadlines, [checkout persistence](../tests/Epic.ContractTests/WorkspaceCheckoutStoreTests.cs), Git cleanup, multi-host recovery and shutdown. |
| Index lists and admission | Update the [connected acceptance matrix](https://github.com/epic-software/epic-platform/blob/HEAD/docs/local-mcp-requirement-acceptance-matrix.md) with the page traversal cases. Run [paging tests](../tests/Epic.UnitTests/IndexPaging/IndexListPagesTests.cs), remote paging, large-list, API replay, folder and upload tests. |
| Designer | Keep the [Designer catalog](../tests/Epic.ContractTests/Requirements/designer-business-acceptance.json) synchronized with domain, [creation](../tests/Epic.ContractTests/DesignerScenarioCreationTests.cs), published workflow and both coverage suites. |
| Index publication and comparison | Use the connected matrix above. Run [pairing](../tests/Epic.ContractTests/Pairing/), [publication](../tests/Epic.ContractTests/IndexPublishing/), local copy, receipts, request conformance, architecture, process and browser tests. Replay the same fixtures on the host for contract changes. |
| Reviews | Update the [Reviews catalog](../tests/Epic.Reviews.Tests/Requirements/reviews-business-acceptance.json) and method metadata together. Run publication acceptance, coverage, fingerprint, connector and SQLite contract tests. |

### Release checks

- Run `./epic.ps1 test -Suite dotnet` for the solution and `./epic.ps1 test -Suite integration` for published processes. The process project is outside the solution.
- For app or wire changes run `./epic.ps1 test -Suite web` and `./epic.ps1 test -Suite browser`. Check shared component accessibility and utility behavior when changing the view.
- Run `./epic.ps1 test -Suite all` for the integrated release. Retain the query counts, lock measurements, provider call counts and before-and-after contract results alongside the test reports.
- Deliver the local corrections separately from the host protocol change. If a change fails its checks, revert that isolated change and rerun its regression cases. Preserve operation rows and receipts during recovery. Never retry an uncertain external write as a fresh operation.

## Sources

- [Solution and module layout](../Epic.slnx)
- [Contributor reference](contributor-reference.md)
- [Test execution contract](../tests/README.md)
- [Connected mode design, requirements and debt ownership](connected-mode-technical-design.md)
- [Index API exchange contract](../tests/Contracts/index-api/README.md)
- [Provider access and transport ownership](provider-access.md)
