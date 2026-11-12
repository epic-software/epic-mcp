# Data ownership and query decisions

## Ownership

| Project | Responsibility | Main types |
| --- | --- | --- |
| `src/Epic.Workspace.Data.Sql` | Workspace and repository registration | `WorkspaceDbContext`, `SqliteWorkspaceRegistrationStorageService` |
| `src/Epic.DomainDrivenDesign.Data.Sql` | Bounded contexts, definitions, fields and relationships | `DomainDrivenDesignDbContext`, `SqliteDefinitionStorageService` |
| `src/Epic.Reviews.Data.Sql` | Findings, Flags, evidence and retained reviews | `ReviewsDbContext`, `SqliteFindingStorageService`, `SqliteReviewQueryService`, `SqliteFlagDecisionStorageService`, `SqlitePullRequestReviewStorageService` |
| `src/Epic.Index.Data.Sql` | Indexes, uploads and immutable dossier revisions | `IndexDbContext`, `SqliteIndexStorageService` |
| `src/Epic.Workspace.Catalog.Data.Sql` | Published catalog projections and observation references | `WorkspaceCatalogDbContext`, `SqliteWorkspaceCatalogQueryService`, `SqliteRepositoryReferenceRegistrationService` |
| `src/Epic.Infra.Sqlite` | Connection policy, schema checks, configuration specs and JSON values | `EpicDatabase`, `SqliteSchemaValidationService`, `SqliteSettingsStorageService` |
| `src/Epic.Database.Migrations` | Deployment model and schema history | `EpicDbContext`, `EpicDbContextFactory`, `EpicDatabaseMigrator` |
| `src/Epic.Configuration` | Persisted owner specifications, JSON storage contracts and discovery | `IConfigurationOwner`, `IConfigurationStorage`, `ConfigurationSpec`, `ConfigurationCatalog` |
| `src/Epic.Connectors.Ado/Settings` | ADO settings validation, values and form definition | `AdoSettings`, `IAdoSettingsService`, `AdoSettingsService`, `AdoSettingsPageService` |

- Feature projects reference their domain and contracts. SQL adapters implement the storage interfaces owned by those features. Module entrypoints select implementations. Runtime modules never load the deployment context. Boundary checks use existing project files so retained build output from retired projects cannot count as a source dependency. [Layering tests](tests/Epic.Architecture.Tests/LayeringTests.cs).
- Shared contracts reference only other contract projects and use no NuGet packages. The host references contract projects and `Epic.Mcp`; adapters reference neither module entrypoints, the host nor deployment migrations. These rules allow new dependencies inside a boundary without freezing each project's reference list. [Dependency rules](tests/Epic.Architecture.Tests/LayeringTests.cs)
- Startup schema checks belong to the packages that select SQL storage. They call the adapter registration API directly; Index, Reviews and Workspace own no readiness interfaces or readiness DI registrations. The adapters share `SqliteSchemaValidationService` for column and migration checks and retain their own model and migration requirements. Checks never apply migrations. [Layering tests](tests/Epic.Architecture.Tests/LayeringTests.cs), [startup recovery tests](tests/Epic.Architecture.Tests/RecoveryTests.cs), [migration checks](tests/Epic.ContractTests/RepositoryPullRequestPersistenceTests.cs) and [work item Index fixture](tests/Epic.ContractTests/WorkItemIndexTests.cs).
- Catalog projections use scalar values and provider DTOs. The adapter references no Workspace application or domain project. Borrowed connections and transactions remain owned by their caller.
- Runtime contexts map their owner's tables. Deployment composes these models and adds physical foreign keys between owners. Domain aggregates retain their own boundaries even though tables share one database file.
- Workspace SQL grants no friend access. Deployment resolves cross-owner foreign keys through the published EF model and deployed table names, keeping private row types out of its source contracts. Contract fixtures use parameterized SQL against that schema; contexts, rows and storage implementations remain internal. [Workspace boundary tests](tests/Epic.Architecture.Tests/WorkspaceModuleTests.cs), [schema fixtures](tests/Epic.ContractTests/WorkspaceSqlFixture.cs), [migration model checks](tests/Epic.ContractTests/ReviewsPersistenceTests.cs).
- `Epic.Connectors.Ado` has no SQL project or EF dependency. The shared settings store retains JSON by owner ID. ADO interprets and validates its own document.
- Configuration specifications and JSON values are stored by owner ID. Owners retain their models and validation. Workspace publishes selected specifications at startup; discovery and permissions read them from the database. Identical contributions share one page, while conflicts stop startup. The host shares assembly identity only. See [configuration requirements](docs/requirements/configuration.md) for the contract and complete verification mapping.
- Gateway changes and retries cancel stale page reads and reset pending form state. Page switching stays disabled during a save so results remain attached to their owner.
- Generic tools are `settings_pages_list`, `settings_page_get` and `settings_page_save`. ADO uses `connector.ado.settings.read` and `connector.ado.settings.write`. Former Workspace settings tools are removed. Clients must use page ID `connector.ado` and a `values` object for saves. PAT values remain in `EPIC_ADO_PAT`; the page exposes only configured status.
- Prepare `AddSettingsDocuments` through [database setup](ONBOARDING.md#database-setup). It retains ADO values and replaces the computed JSON identity index with a unique index on the five actual pull request identity columns. Native SQLite removal of the unreferenced virtual column avoids EF's table rebuild and keeps this migration transactional. Downgrade restores the virtual column with native `ADD COLUMN` and retains ADO values.
- An API adapter is a future implementation. No empty `Data.Api` projects exist. Reviews and settings ports already use asynchronous operations. DomainDrivenDesign definitions and Index still expose synchronous local operations; those ports and their callers need asynchronous signatures before a network adapter is added. Blocking HTTP calls behind those ports would be a defect.

## Module availability

- Workspace always loads. Reviews, Index, WorkspaceCatalog and DomainDrivenDesign are optional modules. Release packages contain all five. Reviews requires an explicitly selected WorkspaceCatalog module.
- Breaking contract change: PromptAssistance is removed. Its module selector, prompt tools, improvement prompt, metrics resource, evaluator contracts, submission evaluation endpoint and dashboard asset are unavailable. No compatibility alias remains. [Composition and selection tests](tests/Epic.Architecture.Tests/CompositionTests.cs) [HTTP behavior tests](tests/Epic.Architecture.Tests/BehaviorTests.cs)
- Loader integrity, dependency isolation, cancellation and service disposal remain covered with Index and Reviews fixtures. [Package tests](tests/Epic.Architecture.Tests/PackageTests.cs) [Cancellation tests](tests/Epic.Architecture.Tests/CancellationTests.cs)

## Index module ownership

| Project | Owns |
| --- | --- |
| `Epic.Index` | Document and dossier operations, application models and storage interfaces |
| `Epic.Index.Domain` | Index aggregates, identities, revisions and business rules |
| `Epic.Index.Data.Sql` | SQL mappings, queries, writes and storage readiness |
| `Epic.Modules.Index` | The manifest, the single `IndexModule` entrypoint, MCP tools and registration, frontend build, embedded reader assets, dependency wiring and lifecycle |

- `Epic.Modules.Index.IndexModule` is the only Index type implementing `IMcpModule`. It registers Index operations and SQL storage directly. `Epic.Index` contains no inner module and references neither the SQL adapter nor the module entrypoint. [Module boundary test](tests/Epic.Architecture.Tests/IndexModuleTests.cs) [Dependency rules](tests/Epic.Architecture.Tests/LayeringTests.cs)
- Index consumers use public application operations, storage ports and their request/result types. `Epic.Index` must grant no friend access, so the compiler enforces its assembly boundary. SQL operation adapters, contexts and mapping types remain internal. [Contract visibility test](tests/Epic.Architecture.Tests/IndexModuleTests.cs)
- `Epic.Index.Data.Sql` grants friend access only to `Epic.ContractTests` for persistence verification. Deployment composes the published EF model without access to private row types. [Assembly boundary](src/Epic.Index.Data.Sql/AssemblyInfo.cs), [deployment model](src/Epic.Database.Migrations/EpicDbContext.cs).
- The module owns MCP tool definitions and embeds the HTML reader and Mermaid renderer in `Epic.Modules.Index.dll`. `Epic.Index` has no MCP tool definitions, browser resources, npm targets or direct MCP SDK references, so building Index operations or SQL storage does not build the frontend. Frontend source and intermediate output live in `src/index-app`. [Module ownership tests](tests/Epic.Architecture.Tests/IndexModuleTests.cs)
- The host selects `index` and loads `Epic.Modules.Index.dll` using its [manifest](src/Epic.Modules.Index/module.json). The published module retains `Epic.Index`, `Epic.Index.Domain` and `Epic.Index.Data.Sql` in its private load context. Retained tools keep their names, permissions and resource URIs. The retired project binding contract is described below. [Published module tests](tests/Epic.Architecture.Tests/IndexAppTests.cs)
- Index assembly names and namespaces are breaking changes. C# consumers must adopt the projects above and rebuild the host and selected modules together. No aliases remain. Migration designer models and the snapshot use the renamed Index types. [Domain ownership tests](tests/Epic.Domain.Tests/BoundaryTests.cs)

- Published composition checks use each adapter's owning module context. Reviews requires an explicitly selected Workspace catalog module. Recovery fixtures select those dependencies before checking feature-specific schema failures. Workspace setup reports DomainDrivenDesign availability and carries no model counts. [Provider sharing and setup checks](tests/Epic.Architecture.Tests/WorkspaceAppTests.cs), [schema recovery checks](tests/Epic.Architecture.Tests/RecoveryTests.cs).

## Workspace module ownership

| Project | Owns |
| --- | --- |
| `Epic.Workspace` | Setup, registration, repository changes and work item report coordination |
| `Epic.Workspace.Domain` | Workspace and repository registration aggregates |
| `Epic.Workspace.Data.Sql` | Registration persistence, mappings and schema checks |
| `Epic.Modules.Workspace` | Workspace tools, configuration tools, native app shell, shared browser assets, wiring and lifecycle |

- These four projects belong to `src/modules/workspace`. Workspace contains no definition service or definition table mappings. Its app reports selected DDD availability and does not request a model when DDD is absent. [Workspace boundaries](tests/Epic.Architecture.Tests/WorkspaceModuleTests.cs) [Module selection](tests/Epic.Architecture.Tests/DomainDrivenDesignTests.cs)
- Workspace and Workspace.Domain grant no friend access. Consumers use public contracts; SQL contexts and row types remain private. [Boundary tests](tests/Epic.Architecture.Tests/WorkspaceModuleTests.cs)
- The native app shell hosts selected feature pages. DOMAIN frontend code lives under `src/web-app/src/modules/domain-driven-design`; definition operations belong to DDD. Reviews continues to use the same shell. [Frontend module requirements](docs/requirements/domain-driven-design.md)

## DomainDrivenDesign and catalog ownership

| Solution folder | Project | Owns |
| --- | --- | --- |
| `src/modules/ddd` | `Epic.DomainDrivenDesign.Domain` | Everything formerly in Workspace/Definitions: aggregate rules, definition service, input/result models and transaction ports |
| `src/modules/ddd` | `Epic.DomainDrivenDesign.Data.Sql` | Definition mappings, operation-owned contexts, transactional storage and readiness |
| `src/modules/ddd` | `Epic.Modules.DomainDrivenDesign` | DDD tool metadata, permissions, native app integration, wiring and lifecycle |
| `src/modules/workspace-catalog` | `Epic.Workspace.Contracts` | Published catalog projection contracts and installation scope |
| `src/modules/workspace-catalog` | `Epic.Workspace.Catalog.Data.Sql` | Catalog projections and observation-only repository reference admission |
| `src/modules/workspace-catalog` | `Epic.Modules.WorkspaceCatalog` | Catalog tool metadata, its selected query service and readiness |

- [DomainDrivenDesign requirements](docs/requirements/domain-driven-design.md) own selection, permissions, persistence, frontend behavior and the verification mapping. Catalog remains separate from the definition model.
- Catalog SQL helpers can borrow another adapter's transaction without owning its connection. Workspace registration and observation writers retain these helpers so their operations stay atomic. Only the selected WorkspaceCatalog module registers the shared catalog query service. [Catalog contracts](tests/Epic.ContractTests/WorkspaceCatalogTests.cs) [Process isolation](tests/Epic.Architecture.Tests/DomainDrivenDesignTests.cs)

## Index destination selection

- Index tools require explicit workspace and index identities for document and dossier operations. The catalog returns workspaces, indexes, folders and document metadata. It does not resolve a client project. [Published Index tests](tests/Epic.Architecture.Tests/IndexAppTests.cs)
- The UI opens its first workspace when one exists. Users select another workspace through the dropdown and choose an index within that workspace. An empty catalog has no workspace or index selection. [Navigation tests](src/index-app/tests/index-navigation.test.ts)
- Breaking contract change: `index_open` and `index_catalog` take no arguments. Their responses omit project context. The `index_project_workspace_link` tool, `EPIC_PROJECT_KEY` fallback, catalog project fields and workspace link button are removed. No compatibility alias remains. [Published tool contracts](tests/Epic.Architecture.Tests/IndexAppTests.cs)
- Deployment applies `RemoveIndexProjectWorkspaces` before the new Index module starts. It drops the retired workspace-only project bindings while retaining workspace, index, document and dossier data. Historical migrations retain their recorded operations. [Removal and retained data test](tests/Epic.ContractTests/IndexProjectBindingRemovalTests.cs)

## Workspace EF persistence

- Scope: every maintained file in every current `Epic.Workspace*` project, including project files. Generated `bin` and `obj` output is excluded. The [complete review inventory](docs/workspace-sql-review.csv) records a decision and SHA-256 checksum for each file: 10 application files, 9 domain files, 4 contract files, 7 registration adapter files and 6 catalog adapter files.
- Three files contained direct SQL execution: catalog queries, registration storage and reference admission. All three now use EF LINQ or tracked inserts. Catalog readiness also uses empty EF projections rather than a handwritten column inventory.
- Four fixed SQL expressions remain in EF check-constraint mappings: repository origin, provider kind, remote ordinal and hosted-target pairing. EF requires expressions for these database constraints. They execute no runtime data statements. Shared SQLite schema/history inspection and deployment migrations live outside these five projects.
- Domain aggregates keep validation and membership rules. Registration maps an admitted aggregate to private persistence rows. The catalog has a separate scalar model because consumers must not load Workspace application or domain assemblies. Its mappings are excluded from migrations; deployment remains the schema owner.
- Read operations use operation-owned contexts, explicit scalar projections, canonical GUID text predicates and no tracking. Joins and organization filters execute in SQLite. Catalog operations each issue one query, so standalone reads need no multi-query transaction. Borrowed reads explicitly enlist in the caller's snapshot.
- Registration replay and reference admission start an immediate writer transaction before the existence query. This serializes competing admissions without a handwritten upsert. Registration stages the workspace, repositories and assignments, then saves once. Any failure or cancellation before commit rolls back the unit.
- Reference admission uses a separate EF tracker on the caller's connection and transaction. It neither flushes pending caller changes nor commits caller transactions. Without a caller transaction it owns and commits its own writer transaction. Existing repository origin, labels and organization stay intact; new observation references receive no workspace membership.
- The synchronous ports remain synchronous. Cancellation is checked before catalog enumeration, between rows and before returning; registration checks before staging and before commit. SQLite cannot interrupt every synchronous disk operation through these ports. No `Task.Run` wrapper or blocking asynchronous bridge is introduced.
- EF Core `11.0.0` is already centrally pinned and is the latest stable SQLite provider verified on 2026-11-12. No package or deployed schema change is required. Public contracts remain unchanged.

| Requirement | Verification |
| --- | --- |
| Every Workspace file is reviewed at its current content; direct SQL execution cannot return unnoticed | `WorkspaceSqlPolicyTests.ReviewInventory_CoversEveryWorkspaceFileAtItsReviewedContent`, `WorkspaceSqlPolicyTests.WorkspaceProjects_ContainNoDirectSqlExecution` |
| Empty and populated registrations replay with authoritative repository identities; changed metadata, paths or labels are rejected | `WorkspaceEfPersistenceTests.Registration_ReplaysTheRetainedRequestAndRejectsChangedData` |
| Concurrent identical registrations retain one workspace and repository | `WorkspaceEfPersistenceTests.Registration_ConcurrentRetriesRetainOneWorkspaceAndRepository` |
| A repository conflict rolls back the workspace and every new checkout; cancellation leaves no workspace | `WorkspaceEfPersistenceTests.Registration_RollsBackEveryRowWhenARepositoryConflicts`, `WorkspaceEfPersistenceTests.Registration_CancellationLeavesNoWorkspace` |
| Observation admission joins caller commit or rollback; standalone concurrent admissions retain one unassigned reference | `WorkspaceEfPersistenceTests.ReferenceAdmission_EnlistsWithoutCommittingOrDisposingTheCallerTransaction`, `WorkspaceEfPersistenceTests.ReferenceAdmission_ConcurrentStandaloneCallsRetainOneUnassignedReference` |
| Admission preserves existing registration data and pending caller changes | `WorkspaceEfPersistenceTests.ReferenceAdmission_PreservesExistingRegistrationAndDoesNotFlushCallerChanges` |
| Missing mapped columns in all five catalog tables fail readiness without applying migrations | `WorkspaceEfPersistenceTests.CatalogReadiness_RejectsMissingProjectionColumns` |
| Organization filters, empty workspaces, checkout order and cancellation remain stable | [Workspace checkout contracts](tests/Epic.ContractTests/WorkspaceCheckoutTests.cs) |
| Hosted identities remain opaque; borrowed reads retain uncommitted changes and repeatable snapshots without taking resource ownership | [Workspace catalog contracts](tests/Epic.ContractTests/WorkspaceCatalogTests.cs) |
| Dossier editing retains one catalog lookup plus three batched reads for both 1 and 25 pages | `IndexQueryTests.EditDossier_BatchesPinnedPagesAndStatementsAndUsesTheirIdentityIndexes` |
| EF model and deployed schema remain synchronized | `ReviewsPersistenceTests.GenerateDatabase_MatchesTheFindingModelAndLeavesTheTablesEmpty` |
| Domain and application boundaries stay independent of EF and SQL adapters | [Workspace boundary checks](tests/Epic.Architecture.Tests/WorkspaceModuleTests.cs), [layering checks](tests/Epic.Architecture.Tests/LayeringTests.cs) |

| EF guidance checked | Application |
| --- | --- |
| Short-lived contexts and sequential use | One context per operation; no context stored in singleton services |
| Project needed columns; use server filters and joins | Catalog DTO projections and scoped checkout paths; no per-repository reads |
| Read-only queries should avoid tracking | Explicit `AsNoTracking`; write rows retain EF change tracking |
| Transactions must cover the complete business unit | Replay query, staged inserts and commit share one writer transaction |
| Cross-context transactions share connection and transaction | `UseSqlite` with caller ownership and `UseTransaction`; caller rollback remains effective |
| Database constraints enforce persisted invariants | Existing keys, composite ownership relationships and check constraints remain unchanged |
| Test relational behavior against the production provider | Contract tests provision real SQLite files through deployment migrations |

## Query review

- Review scope: all production EF terminal queries, raw commands, mapping constraints, migration operations and seed SQL. Test-only database corruption commands are fixtures.
- Query values use EF parameters or `SqliteParameter`. SQL fragments selected by code are fixed literals. No caller text becomes SQL structure.
- Ordinary index and folder creation use EF change tracking. Summary completion uses scoped `ExecuteUpdate` statements in one transaction. Deliberate upserts and database-side copies remain SQL because they need atomic conflict handling or must avoid materializing history.
- Read projections avoid tracking. Aggregate writes retain tracking, concurrency tokens and shadow values. Finding detail retains tracking because note order and repository/pull-request keys are shadow properties. Its related reads share a snapshot.
- Dossier editing batches all pinned subpages and distinct statement revisions. The query test compares 1 and 25 pages, requires one EF workspace lookup plus three batched EF dossier reads in either case and inspects SQLite's actual statement lookup plan. It also verifies borrowed context disposal preserves the caller's transaction.
- Workspace catalog lookups use canonical GUID text and matching key collation. Repository plus hosted remotes loads in one left join, preserving the distinction between a missing repository and one without hosted remotes. Optional organization and revision filters select distinct query shapes.
- Workspace validation and dependent Index writes share an immediate transaction. Multi-query reads use a deferred snapshot. Pull request review membership and observation reads now share a snapshot too.
- No global split-query or no-tracking setting is applied. Explicit snapshots protect multi-query consistency. Scalar projections already avoid change tracking.

| Source under `src` | Operations reviewed | Decision |
| --- | --- | --- |
| `Epic.Workspace.Catalog.Data.Sql/SqliteWorkspaceCatalogQueryService.cs` | List/find workspace, list checkouts, repository/remotes lookup | EF LINQ projections; canonical identity predicates; one joined query per operation |
| `Epic.Workspace.Catalog.Data.Sql/SqliteRepositoryReferenceRegistrationService.cs` | Observation-only repository admission | EF existence check and tracked insert in an immediate writer transaction; preserve caller ownership |
| `Epic.Workspace.Data.Sql/SqliteWorkspaceRegistrationStorageService.cs` | Catalog join, scoped path lookup, registration/replay reads, workspace/repository/checkout inserts | EF LINQ and one tracked save; immediate writer transaction protects replay and atomicity |
| `Epic.DomainDrivenDesign.Data.Sql/SqliteDefinitionStorageService.cs` | Four model reads, context lookup, three scoped child reads, tracked synchronization | Whole model is the requested result; separate child queries avoid multiplying sibling collections |
| `Epic.Reviews.Data.Sql/SqliteFindingStorageService.cs` | Receipt replay, ID/display lookup, details, text query, revision admission, revision updates | Bound text results to 100; keep full evidence only for details/writes; snapshot detail reads and reuse JSON options |
| `Epic.Reviews.Data.Sql/FlagRegistration.cs` | Scoped registration, replay and display number | Keep writer transaction and immutable evidence admission |
| `Epic.Reviews.Data.Sql/PullRequestObservationWriter.cs` | Canonical observation identity and tracked update | Direct compound identity index replaces computed JSON key |
| `Epic.Reviews.Data.Sql/SqlitePullRequestReviewStorageService.cs` | Scoped membership list, observation admission, retained membership check | Snapshot list and atomic admission; project only identity fields |
| `Epic.Reviews.Data.Sql/SqliteReviewQueryService.cs` | Finding/Flag summary joins and selected evidence detail | Bounded keyset pages; summaries omit report blobs and notes; details validate pinned evidence |
| `Epic.Reviews.Data.Sql/SqliteFlagDecisionStorageService.cs` | Scoped Flag lookup and tracked decision/Finding commit | Keep immediate transaction and original concurrency predicates |
| `Epic.Index.Data.Sql/SqliteIndexStorageService.cs` | Catalog projections, index/folder creation, upload reservation/payload, document verification, summary lifecycle | Metadata excludes payloads; EF CRUD and set updates; atomic upload and scoped byte verification remain SQL |
| `Epic.Index.Data.Sql/IndexDossierStore.cs` | Latest revision list, replay/head checks, recording/statement admission, membership writes, pinned page/source reads, edit reconstruction | Batch editor reads; direct main-page identity lookup; immutable conflict checks and source membership stay transactional |
| `Epic.Index.Data.Sql/IndexDossierUploads.cs` | Upload replay, new revision copy, page/source copy, default folder upsert | Keep `INSERT SELECT` copies and atomic upsert; avoid loading unchanged history |
| `Epic.Index.Data.Sql/IndexDossierActivityStore.cs` | Bounded revision range plus page/source metadata | Three batched range queries; no per-revision queries or document bodies |
| `Epic.Infra.Sqlite/Settings/SqliteSettingsStorageService.cs` | Owner specification and value projections and upserts | Specification refresh is transactional and preserves values; owner replacement is atomic |
| `Epic.Infra.Sqlite/SqliteSchemaValidationService.cs` | Schema columns and migration history | Metadata only; history presence and IDs read in one snapshot |
| `Epic.Database.Migrations/EpicDatabaseMigrator.cs` | History, model checks and WAL PRAGMAs | Deployment only; no runtime migration discovery on module contexts |
| `Epic.Database.Migrations/Migrations` | Generated DDL, review format guard, settings copy and embedded Workspace seed | Keep historical semantics; migration tests verify fresh creation, repeated preparation and retained data |

- Text search uses substring matching and can scan projected text. A normal B-tree cannot accelerate arbitrary substring search. An FTS index needs search requirements and measurements before adding another stored representation.
- Index catalog still returns the complete metadata inventory. Activity and review lists are bounded. Large catalog paging needs a separate client contract; no invented cap silently drops destinations.
- Source passage validation reads one document per distinct cited upload. This limits retained payload memory instead of batching potentially many 10 MiB payloads. Immutable page revision reuse compares content within the indexed dossier/page scope.
- Connection pooling remains disabled. Short-lived connections release file handles for local replacement, recovery and deletion. Changing that policy needs lifecycle measurements and tests, not an assumed speedup.
- Fresh provisioning still emits EF SQLite warnings for historical table rebuilds in `RemoveLegacyReviewMetadata`, `MapReviewAggregates` and `AddIndexProjectWorkspaceAndPageHierarchy`. Their recorded operations remain intact so an existing history entry keeps its meaning. The new settings/index migration uses native column DDL inside one transaction.
- Flag acceptance commits one decision and one resulting Finding atomically. Concurrent replay returns the same Finding and preserves the reviewed evidence. Decision links must retain the same repository and revision. [Published replay and constraint tests](tests/Epic.Architecture.Tests/WorkspaceAppTests.cs) [Decision transaction tests](tests/Epic.ContractTests/ReviewWorkflowTests.cs)
- No production-load latency claim is made. Regression evidence covers query count, index selection, scope, atomicity, replay and corruption behavior.

## EF Core and .NET assessment

- Checked on 2026-11-12: the repository already pins .NET SDK `11.0.100`, target `net11.0`, C# `15.0`, EF Core `11.0.0` and `dotnet-ef` `11.0.0`. NuGet lists `11.0.0` as the stable SQLite provider. No package upgrade is needed.
- EF 11 complex-property indexes now cover the actual provider identity columns. Current `ExecuteSql`/`ExecuteSqlAsync` APIs replace obsolete interpolated API names. Parameters remain parameters.
- EF 11 treats missing migrations as an error. Module readiness checks owned columns and the required historical migration without calling migration discovery on contexts that deliberately own no migrations. The deployment project keeps migration discovery and pending-model validation.
- EF 11 split-query consistency changes reinforce the explicit snapshot policy. SQL Server and Cosmos changes do not apply to the SQLite provider. The supported SQLite native bundle remains pinned through central packages.
- .NET 11 supplies runtime and JIT improvements without a syntax rewrite. The host already uses asynchronous provider I/O, cancellation and short-lived contexts. SQLite itself performs synchronous disk I/O even through its async methods; wrapping queries in `Task.Run` would add scheduling without changing that fact.
- Runtime Async needs no preview feature switch on .NET 11. No preview switch is added. Dynamic module loading and reflection are essential here, so Native AOT, trimming and single-file publication remain disabled. Enabling them would require a different module deployment design.
- Process capture helpers and new memory stream types were reviewed. Git diff reads require byte caps, environment isolation and process-tree cleanup. Those explicit controls remain. The current report stream already wraps a byte array without copying. No unmeasured allocation claim justifies changing it.
- Source-generated JSON could suit a closed set of DTOs, but host module payloads are dynamic and review evidence uses custom converters and digest invariants. No global serializer replacement is applied. Reused fingerprint options remove an actual per-registration options allocation without changing the retained hash.

## Verification

- Verified on 2026-11-12: 116 domain tests, 200 unit tests, 118 contract tests, 147 architecture/process tests, 81 Workspace frontend tests and 15 Index frontend tests passed. The affected contract and process suites were rerun after the final migration change.
- Subsequent SQL boundary verification on 2026-11-12: 112 contract tests and 27 selected architecture checks passed after removing Workspace SQL friend access and the Index SQL grant to migrations. Migration model checks found no schema changes. This verification covered the changed fixtures and boundary rules; the earlier full-suite snapshot above records broader process and frontend coverage. [Workspace boundary checks](tests/Epic.Architecture.Tests/WorkspaceModuleTests.cs), [deployment model checks](tests/Epic.ContractTests/ReviewsPersistenceTests.cs), [schema fixtures](tests/Epic.ContractTests/WorkspaceSqlFixture.cs).
- Release publication and package smoke passed for all three modules, including the three generic settings tools. EF reports no pending model changes. The generated new migration contains one transaction and no PullRequests rebuild. Workspace production HTML is 1,185,505 bytes, below its 1,190,000-byte budget.

- [Index query tests](tests/Epic.ContractTests/IndexQueryTests.cs): batching, query plan and borrowed resource ownership.
- [Settings persistence tests](tests/Epic.ContractTests/SettingsPersistenceTests.cs): owner isolation, validation, restart, upgrade, downgrade and migration SQL without a PullRequests rebuild.
- [Settings page tests](tests/Epic.ContractTests/SettingsPageTests.cs): discovery, definition conflicts and authorization.
- [Review persistence tests](tests/Epic.ContractTests/ReviewsPersistenceTests.cs) and [review workflow tests](tests/Epic.ContractTests/ReviewWorkflowTests.cs): evidence, snapshots, replay and concurrent decisions.
- [Package tests](tests/Epic.Architecture.Tests/PackageTests.cs), [layering tests](tests/Epic.Architecture.Tests/LayeringTests.cs) and [recovery tests](tests/Epic.Architecture.Tests/RecoveryTests.cs): dependency direction, selected packages and readiness.
- [Frontend settings tests](src/web-app/tests/settings-values.test.ts) and [gateway tests](src/web-app/tests/mcp-workspace-gateway.test.ts): generic settings contracts and editable values.

## Sources

- [EF Core SQLite 11.0.0](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.Sqlite/11.0.0)
- [EF 11 features](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-11.0/whatsnew)
- [EF 11 breaking changes](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-11.0/breaking-changes)
- [Efficient EF queries](https://learn.microsoft.com/en-us/ef/core/performance/efficient-querying)
- [EF tracking](https://learn.microsoft.com/en-us/ef/core/querying/tracking)
- [SQLite ALTER TABLE](https://www.sqlite.org/lang_altertable.html)
- [EF SQLite migration limitations](https://learn.microsoft.com/en-us/ef/core/providers/sqlite/limitations)
- [SQLite async limitations](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/async)
- [.NET 11 overview](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/overview)
- [.NET 11 libraries](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/libraries)
- [EF context lifetime and threading](https://learn.microsoft.com/en-us/ef/core/dbcontext-configuration/)
- [EF transactions and cross-context enlistment](https://learn.microsoft.com/en-us/ef/core/saving/transactions)
- [SQLite transaction concurrency](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/transactions)
- [EF check constraints](https://learn.microsoft.com/en-us/ef/core/modeling/indexes#check-constraints)
