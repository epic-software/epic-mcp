# Backlog

Use Backlog for proposals, planned work and milestone reviews. A workspace can hold several named backlogs. A proposal only needs a title. Schedule it when the team knows the outcome, owner and acceptance criteria.

## Open the module

- Follow [Hosted MCP setup](hosted-mcp.md#epic-on-windows) to configure `EPIC_HOSTED_URL` and `EPIC_HOSTED_CLIENT_ID`. If Epic asks you to sign in, run the command it displays.
- Add `backlog` to `MCP_MODULES` and restart Epic. Choose **Backlog** in the module selector or call `epic_open` with `module` set to `backlog`.
- **Milestones** opens the platform planner. The platform supplies workspaces, requirements, scenarios and review decisions. The app requires a connection and offers no offline plan.
- Prepare the database with the matching build. The `ScopeBacklogPlans` migration keeps earlier revisions on the original backlog. The `KeepBacklogSnapshots` migration adds the `BacklogSnapshots` table, which bounds the revisions a read replays, and the `IX_BacklogRevisions_Names` index, which bounds the revisions the backlog names are read from. Back up the database before upgrading. Restore the backup if you need to roll back.
- For a source build, choose an unused publish directory and a database path. The example creates an isolated installation. Configure the platform connection before opening the planner.

```powershell
$build = 'artifacts/planning'
$db = Join-Path $PWD 'artifacts/planning.db'
./epic.ps1 publish -Output $build
./epic.ps1 database -Build $build -Database $db
$env:MCP_MODULES = 'workspace,index,designer,backlog'
./epic.ps1 backlog -Build $build -Database $db
```

## Choose a backlog

- Choose a workspace in the breadcrumb, then open the dropdown beside it to switch backlogs. The dropdown shows the active backlog’s name. **New backlog** opens an empty plan. **Rename backlog** keeps its ID, history and links.
- A new workspace starts with **Main**. Names must be unique within the workspace, ignoring case. Use up to 100 characters.
- Milestones, gates, proposals, scenario links, evidence, tests, baselines and decisions belong to one backlog. The same item ID can appear in another backlog.
- Everyone with planning access to a workspace can see its backlogs. Designer requirements and available scenarios are shared. Editing requirement wording can reopen reviews in several backlogs.

## Plan a release

- Use **New proposal** for an idea. **Follow-up** also tracks actions, questions, findings, commitments and implementation work. An unscheduled item belongs to the inbox.
- Define the outcome and target date under **New milestone**. Add gates with a measurable criterion. Mark advisory gates optional.
- **Requirements** opens on wording linked to this plan by a gate, work item or scenario. Choose **Entire workspace** to find shared wording. The verification chart counts only the current plan. Open a gate to link the requirement. Cite the source of an explicit mapping. Explain the rationale for derived or proposed mappings. Only mark a mapping required when its verification must block the gate.
- Use **Manage scenarios** on a requirement to link it to a Designer business scenario. This works before the scenario has a flow. Step applicability remains in Designer.
- Schedule an acceptance test on its gate. Reuse its test code on other gates with separate occurrence IDs. Each occurrence has its own pass criterion and history.
- Open a milestone and **Capture baseline** to compare agreed obligations against the current plan. Adding an idea alone leaves the agreement unchanged.
- Open a gate, test or linked requirement to **Record evidence**. Record implementation and verification independently. Keep the environment and source with the result. Add a revision or expiry date where relevant.
- Review blockers before recording a decision. A gate needs direct verification, all required supporting checks and completed blocking work. A milestone needs at least one required gate, approval or waiver of every required gate, accepted predecessor milestones and completed milestone blockers.
- Only individual gates can be waived. Each decision retains the reason, actor and reviewed scope. Changed wording or criteria, expired proof and changed scope can require a new review. Reopening a gate and accepting it again requires fresh milestone sign-off. Earlier observations and decisions stay visible.

The donut counts each requirement once in the selected scope. The bar on a gate counts only that gate's mappings. A mixed result is partial unless it includes a failure or stale evidence. Failed, stale and unchecked results count as open. Verification, readiness and a person's decision answer separate questions.

## MCP tools

- The app always requests `connected` storage. Retry a failed request on the same host. A local workspace allow-list cannot constrain the host, so the server refuses a connected launch with `MCP_ALLOWED_WORKSPACES` set.
- Direct MCP callers can still use `local` storage. Those records stay on the installation, even when a workspace ID matches one on the platform.
- Call `backlog_read` with storage and workspace ID to discover `backlogs` and open the original plan. Supply `backlogId` to read another one. If the answer has a `page.next`, repeat the call with the same storage, workspace and backlog and that value as `cursor`. Finish the sequence before editing. Copy the returned ID and version into `change` or `decision`.
- Use `createBacklog` or `renameBacklog` as the only edit in `backlog_change`. Each takes the proposed name. Creation uses the operation ID as the new backlog ID. Read the returned `backlogId` before editing the new plan.
- Read before editing. A plan edit sends the reviewed version and a new UUID. An identical retry returns the original receipt. Reusing the ID for another edit or actor conflicts. After an uncertain response retain the request and reconcile on the same host. Requirement edits use Designer wording versions. Read the current wording to reconcile an uncertain requirement edit.
- The model sees stored text as third-party data. The person making a decision must supply its outcome and reason. Grant decision permission separately from ordinary authoring.

| Tool | Purpose | Additional permission |
| --- | --- | --- |
| `backlog_catalog` | Discover one storage's visible workspaces | Base read permissions |
| `backlog_read` | List backlogs and read one plan with its scope, evidence, decisions and blockers | Designer read when enabled locally |
| `backlog_change` | Create or rename a backlog, save one record or capture scope | Write permissions |
| `backlog_requirement_save` | Create or edit shared wording | Write permissions and Designer write when enabled locally |
| `backlog_decide` | Record an acceptance, rejection, waiver or reopening | Write permissions and `backlog.decide` |

- Base permissions are `workspace.read` and `backlog.read`. All writes add `workspace.write` and `backlog.write`. All connected writes add `backlog.share`. Local plan operations also require `designer.read` when Designer is enabled.
- When the Designer module is disabled, the local MCP service still has access to the shared wording catalogue under Backlog permissions. Treat these permissions as access to that wording. Scenario selection requires the scenario provider.

## Platform integration

The PC release ships the client. A platform deployment must include the [API project](../src/Epic.Modules.Backlog.Api/BacklogEndpoints.cs). An existing Index endpoint alone cannot store plans. The local MCP process does not expose host routes.

```mermaid
flowchart LR
  View[Milestones page] -->|connected only| Tools[MCP tools]
  Caller[Direct MCP caller] --> Tools
  Tools -->|connected| Client[HostConnection]
  Client -->|HTTPS| API[Platform Backlog API]
  API --> Shared[Host application service]
  Shared --> Ports[Caller scoped Workspace and Designer ports]
  Shared --> Store[Host plan store]
  Tools -->|local| Local[Local application service]
  Local --> SQLite[SQLite plan store]
  Local --> Catalogue[Local Workspace and Designer ports]
```

- Register the platform's authenticated account resolver with `services.AddBacklogApi(subject)`. The delegate accepts the request service provider and returns a stable subject ID. Resolve membership through `IWorkspaceDirectory` before taking a writer turn. A standalone wording save goes through `IRequirementCatalogue.SaveRequirementAsync`. Implement `IPlanStore.ReadAsync` and `AppendAsync` with the plan and its `PlanningCatalogue` in one transaction. These .NET contracts changed. Rebuild consumers together.
- The [SQLite adapter](../src/Epic.Backlog.Data.Sql/BacklogPersistence.cs) lends its transaction to [Designer](../src/Epic.Designer.Data.Sql/DesignerPlanningReader.cs) for materialized wording and optional scenario labels. A separate connection could pair old history with new wording. On an exact replay, return the receipt before reading those inputs. SQLite still executes local queries synchronously.
- Map `app.MapBacklogApi()` behind the existing platform authentication middleware. Define policies for `backlog.read`, `backlog.write`, `backlog.decide`, `designer.read` and `designer.write`. Enforce workspace-specific edit and decision rights in the host policies. A client-side grant alone is insufficient.
- For EF storage use `BacklogLedger.Configure` in the platform model. It maps `BacklogRevisions` and `BacklogSnapshots`. Deploy a provider-specific migration with workspace ownership for both tables and the filtered `IX_BacklogRevisions_Names` index on `WorkspaceId` and `Sequence`, which serves the read of the backlog names. Its filter, `BacklogName IS NOT NULL`, is valid on SQLite and SQL Server. The ledger only selects and inserts rows. Once 50 or more revisions follow the latest snapshot of a backlog, an append stages a snapshot with its revision, so reads and appends replay fewer than 50 revisions. Snapshot n holds only the changes since snapshot `n & (n - 1)`. A read takes the latest snapshot and one ancestor per further set bit of n, at most 7 rows for 10,000 revisions, and snapshot storage grows as n log n. A snapshot in an unknown format or that cannot be used makes the read replay from the first revision, and the next append at revision 50 or later stages the whole plan as a new first snapshot. A snapshot records the operation of its revision. The latest one cannot be used when it lies past the latest revision of its backlog or another operation holds its sequence. Until the history passes its sequence, appends stage no snapshot, so none takes its key. Serialize admission and append inside one writer transaction, translate duplicate sequence races into conflicts and preserve uncertain commit outcomes. The SQLite implementation is the executable example.
- The route group is `/api/backlog/v1`. Read `GET /catalog` and `GET /workspaces/{workspaceId}`. Read a specific plan at `GET /workspaces/{workspaceId}/backlogs/{backlogId}`. Plan reads and receipts now include `backlogId`. Update the host and client together. Post a `PlanChange`, `RequirementChange` or `ReviewDecision` to the workspace's `/changes`, `/requirements` or `/decisions` path. Both plan GETs take an optional `cursor` query parameter. They return the same page as `backlog_read`. The MCP client adds storage, host and the text notice. Old clients can mistake the first page for the complete plan. Deploy the host, connector and app together.
- The requirement save contract changed. Both `backlog_requirement_save` and `POST /requirements` now require a fresh `operationId` in the requirement change. The reply includes `workspaceId`, `operationId`, the original `submittedId` and the saved `requirement` with its canonical ID. The operation ID correlates the reply. Wording edits still rely on `expectedVersion` for concurrency. Update the client and host together.
- The [loopback contract test](../tests/Epic.ContractTests/ConnectedMode/ConnectedBacklogTests.cs) runs the actual API and remote adapter with independent databases, a test identity and real HTTP. It does not exercise a live platform deployment.

## Limits to consider

- Backlog links track intent. They do not update a provider issue or infer deployed behavior from a commit. Evidence quality still needs human review.
- The [read projection](../src/Epic.Backlog/BacklogPages.cs) sends the editing summary, shared requirements, saved baselines and live comparisons in order. A small plan fits one answer and omits `page`. Larger reads use a 1 MiB record budget to leave room for both MCP representations. A record too large for one answer travels as base64 fragments of at most 768 KiB of UTF-8. Join the decoded bytes in order before parsing the record.
- Each continuation identifies the snapshot, record position and byte position within that record. Keep the same host and caller. A changed snapshot gives a conflict. Discard partial data and restart the read. The browser and the C# client perform these checks before exposing a complete view.
- The reference implementation reconstructs history on each page. Hosts can reuse a projection if they recheck visibility and current revisions on every continuation. The 16 MiB connector limit still applies per HTTP response. The browser and full connector read each share one 100-second deadline across all pages. Closing a browser read cancels the bridge request. Writes can still complete after a disconnect. Reconcile them before retrying. The client holds the full review in memory. Keep large files in their source system.
- The workspace version includes shared wording. Unrelated wording edits can invalidate an open draft. Refresh and compare before reapplying a conflict.
- Review terms now keep multiline fields separate and include the wording linked through committed work. Earlier baselines remain in history. Comparisons against the earlier format show changed terms, and earlier approvals require fresh review.
- A waiver retains its blockers for audit. There is no separate approver workflow or automatic waiver expiry. Restrict decision rights on shared hosts.
- There is no implicit HTML import, automatic publishing or two-way synchronization. Exports reflect the filtered list.

## Sources

- [Readiness and scope rules](../src/Epic.Backlog.Domain/Readiness.cs)
- [Application contract](../src/Epic.Backlog/BacklogOperations.cs)
- [SQLite adapter](../src/Epic.Backlog.Data.Sql/BacklogPersistence.cs)
- [Connected client](../src/Epic.Backlog.Data.Remote/RemoteBacklog.cs)
- [Acceptance catalogue](../tests/Epic.ContractTests/Requirements/backlog-acceptance.json)
