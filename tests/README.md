# Test execution contract

- Keep the normal development loop independent of package publication and external Epic host processes.
- Run the published-host boundary explicitly so preparation time, execution time and failures remain visible.
- Preserve workflow assertions and requirement identities when moving cases between suites.

## Commands

| Command | Scope | Reason |
| --- | --- | --- |
| `dotnet test` | Projects in the root `Epic.slnx` | Default discovery cannot enter the process stage. |
| `./epic.ps1 test` | The default .NET solution | One contributor entry point for normal checks and per-module TRX reports. |
| `./epic.ps1 test -Suite dotnet` | The default .NET solution | Explicit selection of the same normal checks. |
| `./epic.ps1 test -Suite integration` | Prepare packages and run `Epic.Process.Tests` | Verify the published executables and require a successful capture for every wire fixture. |
| `./epic.ps1 test -Suite all` | Default .NET, integration, frontend, browser and installer suites | Full repository verification remains an explicit choice. |
| `./epic.ps1 test -Suite web` | Frontend lint, unused-code checks, tests and production build | Verify frontend changes without publishing hosts. |
| `./epic.ps1 test -Suite browser` | Browser workflows | Verify rendered interaction through Playwright. |
| `npm run test:web:lint` | Discarded Promise diagnostics | Verify Epic UI imports resolve to checkout source and the lint gate rejects discarded Promises while accepting awaited calls. |
| `./epic.ps1 test -Suite scripts` | Installer and source-update acceptance | Exercise activation, rollback and backup behavior. |

- `test` accepts `-Configuration Debug` or `-Configuration Release`. Debug is the default. Package preparation and process execution use the same configuration.
- Module project references still build embedded frontend assets when their inputs change. A clean checkout needs the SDK pinned in `global.json`, Node 24 or later and PowerShell 7. The Epic app and shared UI use one locked root install.
- The [package smoke test](../scripts/release/smoke-package.mjs) reads the published Epic app, checks its shared layout styles, and reads the shared Mermaid resource.

## Suite ownership

| Project | Responsibility | In the default solution |
| --- | --- | --- |
| `Epic.Domain.Tests` | Aggregate and value-object rules | Yes |
| `Epic.UnitTests` | Application ports, policies and module forwarding | Yes |
| `Epic.Connectors.Tests` | Provider contracts against controlled APIs | Yes |
| `Epic.ContractTests` | In-process MCP and SQLite adapter contracts | Yes |
| `Epic.Reviews.Tests` | Module-owned business acceptance catalog | Yes |
| `Epic.Architecture.Tests` | Dependency direction, compiled assembly ownership and default-stage boundaries | Yes |
| `Epic.Process.Tests` | Published-host startup, MCP/HTTP workflows, database tools, recovery and shutdown | No |

- The process project stays outside `Epic.slnx`. CI restores, audits and formats it and the fixture-host project explicitly.
- `CompositionCases` lives in `tests/Fixtures` because both in-process wire tests and process tests use its independent expected values.
- `RepositoryPaths` provides source discovery without bringing the process harness into structural tests.
- Unit and connector tests exercise branching behavior at the owning service. SQLite contracts cover queries, transaction failures and migrations. Published tests cover representative user workflows, protocol wiring and process lifetime.
- [Snapshot publication](Epic.ContractTests/SnapshotPublicationTests.cs) races two completed SQLite snapshots at the destination and checks that the sole winner's contents survive. A Unix publication failure reports the destination and native cause. A cleanup failure reports the remaining stage path while preserving the original backup error.
- Each test owns its mutable inputs. Tests that need a clean SQLite database copy an empty schema prepared with the production migrator. Upgrade and recovery cases run the real migrations against their own files.
- Reviews cases have separate setup and operation deadlines. The default one-minute operation budget allows for concurrent Windows CI runs, and cleanup releases only the case's SQLite pools.

- An installed host with no permitted Workspace shows an unavailable view and lets the user switch to another enabled module.
- [Workspace access contracts](Epic.ContractTests/WorkspaceAccessTests.cs) exercise the host limit and hosted metadata for both assignment readers.

- Azure DevOps PR evidence reads both sides of provider continuation through the authenticated transport. It projects commit ID, author and comment and ignores unrelated metadata. Work item reports admit same-organization Shared Steps and Shared Parameters in either direction without following a second hop.

## Frontend recovery

- Review lists and details resolve against one indexed snapshot. Archive lists resolved Flags. Finding comments use the selected revision and its captured excerpt.

- Dossier saves with unconfirmed outcomes keep the exact draft through failed reloads. A scoped reload restores editing if it confirms the first save is absent or the prior revision is still current. Finding the attempted revision confirms it in the editor, reader, and list. A different saved revision needs an explicit discard before replacing the edits.
- Retaining a pull request can navigate only the workspace and repository list visit that started the write.
- Retaining an external pull request is a separate action from loading its details. Detail retries use the identity returned by retention.
- An issue receipt with a durable uncertain status is checked through history. Exact resend requires an available history with no receipt for the unacknowledged attempt.

- Switching Epic modules retains Settings drafts and pending saves. Leaving Settings through a page link asks before discarding a draft. The form keeps drafts editable during refresh, reconciles untouched fields with the server, and enables a full-form save only after a successful refresh. Dirty-field detection uses the same normalization as saving.
- The shell shares one theme preference and host context across all modules.
- An invalid nested Workspace launch leaves the enabled module switcher available so users can open Index.
- Workspace setup fixes the launch inputs before dispatch and replays the same draft when registration may have committed, including when its reply is unreadable. The store recognizes an identical retained registration after its checkout moves. A new registration still requires an existing checkout.
- Changes reads every window of a patch against the first window's digest. If the file changes between reads, the app discards the partial patch and asks the reader to select the file again.
- The model context reporter retries one transient failure and resends the selected context when a later update leaves the host's context uncertain.

- A confirmed PR comment receipt survives stale detail and write responses. Definite tool rejection shows the reason and leaves the draft editable.
- A successful Index navigation load clears a previous failure when the module becomes active again. The navigation tool returns workspace and index metadata. Opening sources or recovering an upload lists folders and document metadata only for the selected workspace and index.
- Each source upload receipt remains recoverable until an accepted read finds the document in that receipt's workspace, index, and folder. Newer reads and confirmed writes supersede earlier reads in the same index. Readback retries reuse the receipt, and automatic summarization follows the original creation outcome.
- A successful scoped source refresh clears that index's earlier error. Folder creation reconciles by folder ID when a refresh already saw the folder.
- Dossiers open from their saved summary and pinned evidence if source metadata is unavailable. A failed source lookup displays one alert with a scoped retry. Editors show cached sources immediately and refresh the same index without replacing draft selections.
- The dossier dashboard renders each index as its list finishes. A failed group retries its own list while the other groups keep their results and pending requests.
- After Workspace setup saves a workspace, a failed or cancelled link offers retry and an option to open the saved workspace directly. The setup footer follows the configured home route.

## Host and workspace contracts

- Review summaries project the first retained excerpt path and authored lines from the current revision. The list can show and search them without pulling excerpt text or report bytes. The persisted-evidence contract and the published wire fixtures cover this projection.
- `mcp-app-only-tools` keeps app-only tools out of discovery and refuses their direct calls for clients that do not advertise MCP Apps support. Clients with support receive the declared model and app visibility. Visibility does not grant capabilities. [Visibility tests](Epic.UnitTests/AppToolVisibilityTests.cs) · [Wire contracts](Epic.ContractTests/ToolBoundaryTests.cs)
- `mcp-argument-errors` reports correctable argument shape failures before dispatch without repeating values. Calls compatible with the binder reach the tool when they keep the names and the ranges that its schema declares. An argument whose schema lists names takes one of those names only, spelled in a way that the converter reads. The name of a request type is the exception: the boundary leaves it to the registry, so every name that the installation does not offer gets [the same receipt](Epic.ContractTests/IndexChangeTypeNameTests.cs). A number, a number as text and a comma-separated list are refused, although the converter reads a member of the enumeration from each. A whole number that the parameter cannot hold is refused with the range of the parameter, also inside an object or a list. The name of a parameter counts in its own spelling only. The name of a member of a nested object counts in any letter case, as the binder reads it, so a rule that holds for one spelling holds for every other one. A member that the schema does not know is dropped by the binder; `index_dossier_save` refuses it, with its path and the nearest names. Text with half of a surrogate pair, which JSON allows and nothing can read, is refused. A date, and a date and time, must be text that the binder reads, and a date and time must state its offset. A pre-dispatch refusal carries the Rejected outcome, also for a tool that declares a structured output schema. Unknown tools keep the SDK protocol error. [Argument tests](Epic.UnitTests/ToolArgumentsTests.cs) · [Wire contracts](Epic.ContractTests/ToolBoundaryTests.cs) · [Width of a whole number](Epic.ContractTests/ToolBoundaryWholeNumberTests.cs) · [Names of nested members](Epic.UnitTests/ToolArgumentChecks/NestedMemberNameTests.cs) · [Dates](Epic.UnitTests/ToolArgumentChecks/DateAndTimeTests.cs) · [Unknown members](Epic.UnitTests/ToolArgumentChecks/KnownMembersOnlyTests.cs) · [Storage of an Index write](Epic.ContractTests/ConnectedMode/StorageByNameTests.cs)
- The HTTP UI uses the single loopback endpoint selected by its host setting. Published tests cover inherited listener configuration.
- The registered Workspace open and create tools pass request cancellation through to registration storage.
- Workspace catalog access reports database and retained-data failures as unavailable, with the original error attached. The registered Workspace launch, link and unlink tools return the draft or context reference on failure. A failed save reports Rejected and leaves durable state unchanged. A lost commit acknowledgement reports Unknown. Failed readback of a committed write keeps the reference and omits the write outcome. The registered Reviews issue target reports a failed first-time pin without dispatching an issue. A later call can reconcile a pin that committed.
- Workspace reads frozen provider and repository origin names independently of their enum ordinals. Hosted binding rehydrates the repository from its retained origin. A missing repository behind a checkout or an unknown retained enum name reports a storage failure.
- Workspace endpoint migration tests prepare both the old Workspace identity schema and the existing Index UTC schema. Only demonstrated Workspace use grants access. Designer reads retained sources, evidence and work-item links after each upgrade. [Workspace storage tests](Epic.ContractTests/WorkspaceStorageContractTests.cs) · [Designer tests](Epic.ContractTests/DesignerTests.cs)
- Workspace isolation tests require repository ownership to survive release and block cross-workspace relinking at the use case and database. Registration and Settings apply the same folder rule under the checkout writer lock. Folder admission follows the filesystem's directory identity and serializes concurrent claims. Live leases and pending recovery prevent relocation or clearing. Worktree reads reject stale registrations whose directory now belongs to another repository. [Tracking persistence](Epic.ContractTests/RepositoryTrackingPersistenceTests.cs) · [Folder admission](Epic.ContractTests/WorkspaceFolderTests.cs) · [Worktree reads](Epic.ContractTests/GitWorktreeReaderTests.cs)
- [Workspace schema upgrade tests](Epic.ContractTests/WorkspaceEfPersistenceTests.cs) verify that deployment preserves workspaces, recent selections and checkout paths while adding unset folders and an empty checkout operations table.
- [Checkout admission](Epic.UnitTests/CheckoutOperationsTests.cs) gives a replacement its full lease after preparation. At the exact deadline the name is still reserved but no work can start. Recovery rechecks the owner and original layout, so a failed cleanup, cancellation or competing takeover leaves the retained operation recoverable. If the cleanup lock is busy, the failed checkout keeps its original layout for immediate recovery. [SQLite checkout tests](Epic.ContractTests/WorkspaceCheckoutStoreTests.cs) commit unrelated writes during removal on both takeover and completion.
- The [SQLite writer histogram](../src/Epic.Infra.Sqlite/SqliteUnitOfWork.cs) records queue, acquisition and hold seconds after releasing the writer. Context, phase and outcome keep the dimensions bounded. Failure to start or record telemetry leaves the committed result intact.
- The shared [SQLite operation contracts](Epic.ContractTests/SqliteUnitOfWorkTests.cs) verify snapshot isolation, precommit cancellation, cleanup, and writer release. Cancellable transactions check for cancellation between one-second attempts to acquire a writer held by another connection. [Reviews history tests](Epic.ContractTests/ReviewsStorageContractTests.cs) cancel after materializing the first receipt and verify the snapshot stops reading.
- [Request replay](Epic.ContractTests/Requests/RequestWriterTests.cs) checks the count, kind, address and order of all known effects before returning a stored receipt.
- [Index model checks](Epic.ContractTests/IndexDataContextModelTests.cs) exercise all four combinations of optional payload and summary tables. [Module checks](Epic.ContractTests/IndexModuleStorageTests.cs) verify that `epic_open` advertises only served summaries. The [upload workflow](../src/web-app/tests/browser/index-connected-upload.spec.ts) keeps upload confirmation available without summary tools.
- The [Index storage contracts](Epic.ContractTests/IndexStorageContractTests.cs) verify that production preparation retains ticks, nulls and graph references when a stale preparer reaches the writer after another preparer commits. Invalid legacy timestamps, dependent schema objects and a failed history insert preserve the previous schema and data. Unrelated views and triggers can mention a rebuilt table in literals and comments. Runtime reads reject timestamps outside the .NET tick range or stored as text or real values. Equivalent historical pages use the latest valid tick and the ascending GUID tie-break. An unreadable equivalent fails the save. Unrelated history cannot affect the pin. A source attachment to an older head checks every page’s statement placements before rendering. An oversized expansion creates neither a payload nor a successor revision.
- Reviews SQLite calls return faulted or canceled Tasks for operational failures. Cancellation stops between a summary page and its continuation query and between reading a Flag number and loading its initial evidence. An exact Flag replay honors cancellation before a receipt is returned. A Finding revision with a lost commit acknowledgement can be read after reopening and replayed without another version increase.
- Reviews composition uses the Workspace catalog by default. An explicit singleton assignment reader can be registered before or after Reviews composition. Reviews resolves it behind its own workspace access guard.
- Workspace registration stops advancing checkout rows when cancellation arrives. A restricted host offers no setup draft, and a committed context link or unlink returns its resulting selection even if the request is canceled after commit. Reviews uses caller-supplied assignments only within the host's workspace allowlist for registration, review queries, decisions, publication, and retained pull requests.
- Designer and Index isolate caller identities by workspace. SQLite contract tests verify independent writes and retries across workspaces, database rejection of duplicate revision IDs within one workspace, and rejection of revisions assigned to a different workspace from their dossier. Schema upgrade tests adopt an equivalent checkout uniqueness key under a different name and preserve the existing checkout name. They reject a superseded baseline with a missing or incompatible key before replacing its history. They preserve dossier IDs, page pins, Designer updates and Index upload receipts, retry after a failed migration history write, preserve a later migration already committed by another preparer, and refuse a rebuild that would discard an extra populated column. [Deployment safeguards](../docs/security-configuration.md)

- Document and dossier resources demand the same Index read capability as their matching tools. Both surfaces return a leading third-party notice and the same first window so resource clients can continue the read with the tool.
- An Index tool that a model may call leads its result with the third-party notice when the result holds text that its caller did not send in the same call. That includes the names, titles and descriptions of the catalog, the sources and the dossier list, the draft of a dossier, and the text returned by index creation, dossier saves, source uploads and saved summaries. [Connected writes](Epic.ContractTests/ConnectedMode/ConnectedWriteNoticeTests.cs) verify the first member in both text and structured content when the host changes the submitted text. It holds for both storages. A draft that is passed back to `index_dossier_save` with the notice still in it is saved. [Index tools](Epic.ContractTests/IndexToolTests.cs) · [Dossier drafts](Epic.ContractTests/ConnectedIndexTools/DossierDraftNoticeTests.cs)

## Failure tracing

- Published startup tests verify the diagnostic and inner cause when a comma-only workspace list fails startup. An unknown action in the allow-list fails before protocol output. The live settings owners contribute their read and write actions. Blank workspace access denies every workspace. Formatter tests verify that early startup diagnostics mask all three configured tokens, including overlapping values.
- Classified MCP and HTTP failures expose the same code, classification and write outcome independently of the caller-facing message. The MCP boundary logs one entry for an Epic error result. Published and in-process tests check the severity, the retained storage cause, and the same scope on tool logs and SDK exception logs. A storage failure on a read keeps its cause and omits the write outcome. An Index storage failure before commit keeps its cause and reports Rejected for the current attempt. Document and dossier source uploads check for a committed replay before checking the destination. After ruling out replay, a missing scoped destination reports MOD104 with NotCommitted and a genuine conflict reports MOD105 with NotCommitted. A spent budget reports Rejected on both transports even for a read. Settings tools classify a null or blank page ID as validation and an unknown page ID as not found.
- Fake provider tests verify HTTP, socket, TLS, and JSON facts without retaining provider text or carrying an earlier HTTP status into a failed retry. Real Git tests distinguish unexpected exits and an origin output limit from expected probes and bounded patches. Local logging tests verify that only Debug includes masked Git standard error. Trace configuration is covered by the host telemetry suite.

## Index SQL query contract

- [Paging](Epic.UnitTests/IndexPaging/IndexListPagesTests.cs) follows immutable identity so a summary rename cannot skip or repeat a continuously present document. [Connected readers](Epic.UnitTests/IndexRemote/RemoteIndexPagingTests.cs) restore display order after the last page. A traversal does not guarantee a snapshot of concurrent additions.
- [Fetch](Epic.ContractTests/Pairing/IndexFetchTests.cs) checks the size and available pinned SHA-256 digest before admitting original bytes. A mismatch leaves the dependent dossier pending for both a whole index and a single dossier.
- The [publish plan](Epic.ContractTests/Pairing/PublishPlanTests.cs) binds the destination, provider sign-in, steps, document bytes and complete outgoing dossier drafts to approval. One comparison reuses its source reads. A later comparison obtains fresh evidence. [Dispatch](Epic.ContractTests/Pairing/IndexPublishTests.cs) stops on content drift and preserves the completed steps.
- [Publish checks](Epic.ContractTests/IndexPublishing/IndexPublishToolTests.cs) cover the model and app sharing the same budget checks and invalidating the observed receipt before a retry. Only the model keeps a new receipt. [Unreadable receipt envelopes](Epic.ContractTests/LocalIndexStorage/IndexPublishReceiptTests.cs) require a fresh preview. [Partial transfers](Epic.ContractTests/IndexPublishing/StoppedRunTests.cs) distinguish a failed step from later unattempted steps in both responses.
- [Host retries](Epic.UnitTests/Hosted/SignInScopeTests.cs) check the same sign-in on every attempt. [Conditional reads](Epic.UnitTests/IndexRemote/RemoteIndexConditionalReadTests.cs) reuse text only for a matching strong tag. [Host limits](Epic.ContractTests/Pairing/HostSizeLimitTests.cs) remain in force when a storage decorates its dossier operations.
- Local revision membership requires the same workspace, exact index key and dossier. [Text comparison checks](Epic.ContractTests/IndexTextComparisonTests.cs) reject a trailing space even when the database ignores it. It reads IDs in batches of at most 500 without loading page content. Comparing two differing heads through the local adapter uses one listing and one membership query. The HTTP fallback reads individual revisions.
- Null Index document IDs and null source IDs are validation failures, with Rejected on write tools. A cataloged document with missing payload bytes is a storage failure for reads and dossier citations. Dossier replay tests pin both the unversioned and current retained fingerprints.

- Domain and SQLite compare folder names and filenames using the same invariant uppercase key. [Upload tests](Epic.UnitTests/IndexUploadOrderTests.cs) apply that rule to competing names. [Copy admission](Epic.ContractTests/Pairing/InMemoryPlaceTests.cs) decides a retry by ID and content before folder lookup. [Comparison](Epic.ContractTests/Pairing/IndexComparisonTests.cs) supplies the clash key that the [app](../src/web-app/tests/index-local-copy.test.ts) uses for Unicode filenames.
- Dossier saves hash normalized content with a versioned layout. A retained request from the previous layout still returns its original revision on an identical retry. Retrying preserves the timestamp recorded from the host clock.

- Dossier activity reads use the requested limit and an exclusive sequence cursor. The browser validates non-null activity timestamps before formatting them, with null reserved for unknown dates. Activity reads retain attachments from each saved revision in filename and document identity order.
- Source lookups must search by revision identity so their cost follows the requested window instead of every attachment in the index. Workspace and index filters retain ownership checks.
- Nonempty activity windows use five database reads, including workspace and head lookup. A cursor before the first revision uses only those two lookups.
- [Index query checks](Epic.ContractTests/IndexQueryTests.cs) verify these rules for full, limited, older and empty windows against SQLite query plans.

## Integration lifecycle

1. Create one owned run directory under `artifacts/integration/<run-id>`.
2. Build the process project and its dependencies incrementally. Publish the production and fixture packages from those outputs with `--no-build`.
3. Record the prepared configuration and platform. Run the process project with `--no-build` and `EPIC_TEST_PACKAGE_ROOT` selecting those packages.
4. Preserve results, timings and workspaces after execution. Package, host and test failures propagate as a failed command.

- `PreparedPackages` validates files, configuration, platform and matching Epic assemblies before any case starts. It performs no publication and never deletes the packages.
- TUnit’s `Application` parallel group shares one published host and MCP client for compatible workflows. Tests use distinct workspace, thread or operation identities. The `Published hosts` group covers startup configurations, process recovery and cross-process writes. Up to four scenarios run at once, bounded by the available processor count.
- Kestrel assigns a loopback port to each live host. Mutable databases and files live under the run’s work directory.
- Host stderr and failed-start stdout/stderr are retained beside the case's work files. No persistent package cache is selected automatically.
- Direct process-project execution without preparation fails with the command needed to prepare it.

## Prepared packages and IDE runs

- Run `./epic.ps1 publish -Output artifacts/browser-package`, set `EPIC_PACKAGED_BROWSER_HOST` to that package's `Epic.Mcp.Host.dll`, and run `npm run test:published --workspace epic-app` to check the packaged Index in Chromium.

- Run `./epic.ps1 test -Suite integration` first. The command prints its run directory.
- Set `EPIC_TEST_PACKAGE_ROOT` to that run's absolute `packages` path in the test runner environment.
- Select the matching build configuration. Run the selected process cases from the IDE, or use `dotnet test --project tests/Epic.Process.Tests/Epic.Process.Tests.csproj --no-build`.
- Prepare a new run after source changes. Configuration and assembly checks reject a package that differs from the executing test build.
- Keep prepared paths under this checkout's `artifacts/integration` directory so work files remain inside the owned run.

## Evidence and CI

| Path | Evidence |
| --- | --- |
| `artifacts/test-results/` | Default-suite per-module TRX reports from `epic.ps1`. |
| `artifacts/integration/<run-id>/timings.json` | Status, configuration, preparation seconds, execution seconds and failure phase. |
| `artifacts/integration/<run-id>/logs/` | Build, production publish, fixture publish and test execution output. |
| `artifacts/integration/<run-id>/results/` | Process-suite TRX reports. |
| `artifacts/integration/<run-id>/work/` | Isolated databases, workspaces, shutdown evidence and host logs. |
| `artifacts/integration/<run-id>/packages/` | The prepared production and fixture packages, plus preparation metadata. |

- CI runs integration on Windows and Ubuntu in parallel with the default .NET jobs. Frontend and browser jobs remain separate. The Ubuntu browser job also opens the published Index over the stdio bridge and renders an uploaded diagram using its packaged resource.
- Integration participates in the existing reusable verification workflow. Release packaging waits for that workflow to succeed.
- CI retains timings, logs and TRX results for every integration run, plus workspaces on failure. Local run directories remain available for diagnosis and IDE execution.
- Reviews business requirements remain in their existing canonical catalog. Method-level requirement metadata follows each case to its owning suite.
- Frontend gateways require provider receipts for successful writes and an affirmative Designer unlink acknowledgement. Workspace review data keeps the verified commit link and derives review errors from membership. Index activity rejects invalid timestamps in the Epic app.
- Markdown edits and undo preserve independent line breaks and claim offsets. Closing a gap between a bare CR and an LF keeps both breaks. Removing a pin preserves text undo and redo with the surviving claims' offsets.
- Index document and dossier uploads retain the exact prepared request after an unconfirmed outcome. Retrying or resuming a picker upload reuses the request without reopening the file. On the first send and on replay, a document acknowledgement must identify the upload and match the prepared document's byte count. A dossier acknowledgement must identify the requested dossier and revision. A mismatched acknowledgement keeps the exact request available for recovery.
- A dossier save receipt settles the attempted revision. The reader and list use the current revision, including when a replay confirms a historical save. Opening a list row during a pending post-save refresh reads the current revision by dossier ID. Confirming discard reads the current revision at that moment and keeps the editor recoverable if the reads disagree.
- An unconfirmed commit reports `Unknown` and identifies the original upload or dossier revision for exact replay. Both upload tools check for a committed replay before reporting a conflict as `NotCommitted`. That outcome allows replacement or removal, and a dossier batch can continue after the refused file is removed. `Rejected` releases an initial send only, including a definitive JSON-RPC refusal before dispatch. A refusal before replay lookup, such as a denied capability, leaves an earlier uncertain send unresolved.
- Workspace confirmation must identify the selected workspace. Its text says when a chat link also sets an absent project default and that a project default keeps chat exceptions. Restoring a project default returns a review detail to its active collection. A launch receipt adds the workspace to the picker for the rest of the session. A pending workspace launch holds the workspace switcher, a launch that finishes after its setup was left opens nothing, and the setup footer asks before dropping a draft in every catalog shape. A pending link pauses editing until it settles and preserves the active view. Workspace setup errors offer retry for a failed lazy read. After a stale-workspace launch, the workspace the user picks opens in Changes. Opening Epic on the only workspace links an unlinked chat once and leaves explicit and inherited selections unlinked.
- The [Backlog catalogue](Epic.ContractTests/Requirements/backlog-acceptance.json) covers storage isolation, scoped review, scenario links and the published planning workflow. Connected responses are captured in [the wire fixtures](Payloads) for the app parsers.
- The [Designer catalog](Epic.ContractTests/Requirements/designer-business-acceptance.json) and the [Epic shell catalog](Epic.ContractTests/Requirements/epic-shell-browser-acceptance.json) assign browser rules to Playwright cases. Browser runs check unfiltered discovery first so missing and unknown requirement tags fail even when the requested run filters cases. Designer browser case titles identify which tests require a tag.
- [Workspace access checks](Epic.Process.Tests/WorkspaceAccessTests.cs) cover launcher policy propagation and protection of existing context bindings.
- The [runtime and deployment models](Epic.ContractTests/ModulePersistenceBoundaryTests.cs) agree on column types, nullability and supplied keys. Existing Reviews repository keys keep their text representation and continue to scope retained reads.
- [Module ownership checks](Epic.Architecture.Tests/WorkspaceModuleTests.cs) cover settings contributions and Workspace reporting contracts. [Settings contracts](Epic.ContractTests/SettingsPageTests.cs) verify owner uniqueness across module selections and classified rejection from a replacement Azure DevOps settings service.
- [Domain admission tests](Epic.Domain.Tests/IndexAdmissionTests.cs) and [evidence pinning tests](Epic.Domain.Tests/IndexTests.cs) cover retained dossier rules. The [argument failure guard](Epic.Architecture.Tests/RuleFailureTests.cs) checks resolved runtime exception types, including qualified or aliased calls, while ignoring comments. [Published Changes tests](Epic.Process.Tests/RepositoryChangesTests.cs) verify the Git workflow.

## Sources

- [Command dispatcher](../epic.ps1)
- [Integration stage](../scripts/tests/Test-Integration.ps1)
- [Production publisher](../scripts/build/Publish-Epic.ps1)
- [Prepared package validation](Epic.Process.Tests/PreparedPackages.cs)
- [Process harness](Epic.Process.Tests/ServerProcess.cs)
- [Default-stage regression check](Epic.Architecture.Tests/TestExecutionBoundaryTests.cs)
- [Shared wire expectations](Fixtures/CompositionCases.cs)
- [Shared source paths](Fixtures/RepositoryPaths.cs)
- [Reviews business requirements](Epic.Reviews.Tests/Requirements/reviews-business-acceptance.json)
- [CI workflow](../.github/workflows/ci.yml)

## Frontend acceptance

| Contract | Verification |
| --- | --- |
| Feature ownership and routes | `boundaries.test.ts` checks registry entries and bridge ownership. A feature imports only its own folder, only the shell composes features, and shared code such as `lib` imports neither a feature nor the shell, including side-effect and dynamic imports. Every selector of feature CSS carries the feature prefix. `routes.test.ts` checks encoding and rejects malformed paths. |
| Workspace selection and drafts | `workspace-selection.test.ts` checks launch selection and the selection reducer, and drives the selection hook in a React root without a browser: a switch commits only after a confirmed link, a canceled confirmation, a kept draft, a refused or failed link and a receipt for another workspace keep the current workspace, drafts are checked only for a workspace change, and a pending launch refuses switches. `epic-app.spec.ts` covers cross-view switches, link confirmation and keep-or-discard decisions for setup, Designer, Index and Reviews drafts. Epic home and page links ask the same question for a draft on the active view, and setup shows no page links. It also covers canceled Settings saves, Index ownership and upload retry recovery across a canceled switch. `index-workspace.spec.ts` covers Index without a workspace catalog, Back to another workspace's index, a discarded dossier batch and one dossier list read per navigation. |
| Read and write consistency | `tool-read.test.ts` checks stale responses and recovery. The gateway and browser suites cover transport failures, rejected writes and saved upload readback. |
| Published app | `IndexModuleTests` checks that the Workspace host embeds the app and renderer. `WorkspaceAppTests` verifies that Index and Designer still launch when the optional Workspace catalog read fails and can discover the restored catalog. `Test-EpicMcp.mjs` checks published resources and Index launch. The layout check requires the compiled viewport-height rule in an inline stylesheet so a class name in markup or script cannot pass. |
| Frontend wire payloads | The .NET suites compare MCP responses with `tests/Payloads` through registered tools. Populated examples cover Index items, repository commits, Designer trace assessments, Reviews feed entries and each `epic_open` launch variant. `wire-payloads.test.ts` reads the frontend tools from the parser registries that every app tool call takes its parser from, and checks that only the modules with a registry call tools, that every tool has a fixture, that each response parses with the app's parser, and that the shell reads every member of the `epic_open`, `workspace_open` and `workspace_create` fixtures with its value intact. |

Set `EPIC_REGENERATE_WEB_PAYLOADS=1` for the .NET and integration suites when intentionally changing the captured wire contracts. Review the fixture diff and run all affected suites with the variable unset.

- [Draft lifetime checks](../src/web-app/tests/browser/draft-lifetimes.spec.ts) verify that Settings holds edits while waiting for fresh values and submits only after untouched fields have refreshed. Failed reads leave the draft editable and offer retry. The page-leave dialog names all affected drafts, and workspace switches preserve launch-scoped drafts. Designer restores the editor and history guard on remount, consumes a saved response, and closes editing after a definite flow-read refusal.
- Checkout contracts reject filesystem links during layout setup and require readable Git worktree registrations before creation. A creation that succeeds still returns its opaque worktree identity when readback fails. Checkout admission reconciles a lost commit reply and stops work when a renewal deadline expires, including after a confirmed renewal followed by storage failures. Staged clones publish only under their original placement and lease. Adoption verifies a normal registration through the original checkout's origin and rechecks the match before changing placement. An interrupted hosted link recovers its original repository ID on retry or Sync and reads back the assignment if SQLite loses the commit reply. Sync refuses a replacement Git directory with the same origin or changed local Git configuration in the original directory. It keeps the intent and retained history and leaves the checkout untouched. Address-only discovery cannot restore hosted history. Expired staging is cleaned under the original layout. A pending link keeps its layout until the assignment commits or an operator abandons it after moving the checkout. Review checkout tests exercise the real writer against a local fetch, verify the pinned commit, and confirm the local Git configuration gate runs before fetching.
- Deletion contracts change ignored content after preview and require a fresh receipt, check detached commit reachability and local Git notes, and recover recorded quarantine moves without deleting unrelated folders. The browser checks refreshed deletion previews, polling through temporary catalog failure, and worktree completion while Reviews is hidden.
- [Workspace folder settings checks](../src/web-app/tests/browser/workspace-folder-settings.spec.ts) verify that the folder page shows and saves the folder of the selected workspace, that an empty save clears it, that a refused folder shows the reason and keeps the draft, and that Browse fills the input. A workspace switch asks before it ends a folder draft and keeps a draft of an installation page. Without a selected workspace the page shows a hint instead of a form. The draft lifetime matrix has a driver for workspace settings.
- The browser uses the published `workspace-catalog` host's no-view launch fixture. It checks that an explicit launch stays local on delayed Workspace entry, that a delayed entry can adopt the first registration, and that setup takes precedence over Settings and retains a registration completed in another module.
- Reviews breadcrumbs and record arrows ask before discarding an edited issue even after its dialog closes. Index checks colliding keys across workspaces, workspace choices exclusive to its own catalog, an upload discarded during file preparation, and reader scrolling that preserves the app route.
