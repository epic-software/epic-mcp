# DomainDrivenDesign module requirements

## Ownership

- All code formerly under `src/Epic.Workspace/Definitions` belongs to `Epic.DomainDrivenDesign.Domain`. It contains no MCP, EF Core or provider dependency. The bounded context aggregate owns definition membership, classification, names, fields and relationship consistency.
- `Epic.DomainDrivenDesign.Data.Sql` implements the domain's transaction port. It maps only `BoundedContexts`, `Concepts`, `ConceptFields` and `ConceptRelationships`. Workspace SQL no longer maps these tables.
- `Epic.Modules.DomainDrivenDesign` owns tool registration, definition permissions, app integration and readiness. All three projects belong to the `modules/ddd` solution folder.
- Workspace owns setup, repository registration, local changes, work item reports and the shared native app shell. WorkspaceCatalog is a separate selectable module; it publishes destinations without admitting definition edits or repository membership changes.

## Selection and behavior

- Select `domain-driven-design` in `MCP_MODULES` to enable DOMAIN in the existing native Workspace resource. Workspace loads as the app host. DDD does not require Reviews, Index or WorkspaceCatalog.
- The Windows development helper selects Reviews, Index, WorkspaceCatalog and DomainDrivenDesign. Workspace loads automatically.
- Without DDD, the DOMAIN navigation and sidebar are absent. The default page is local changes. The frontend issues no definition read or mutation calls; stale DOMAIN links explain which module is needed.
- DOMAIN frontend components, models, navigation helpers, scenarios and transport bindings live under `src/web-app/src/modules/domain-driven-design`. The host still builds one native HTML resource and shares its layout, theme and diagram renderer with selected features.
- DDD tools use the `domain_driven_design_` prefix. Reads require `domain-driven-design.read`; edits require `domain-driven-design.write`. Workspace permissions and app visibility grant neither permission.
- Definitions remain installation-wide, matching the former model. This extraction introduces no workspace-specific model scope.
- Invalid names, purposes, classifications, containment, ownership and stale versions fail before an edit commits. A rejected member creation leaves no orphan. Each aggregate edit is atomic; cancellation or a failed edit leaves the prior state available.
- Namespace and module ownership changes preserve existing definition tables, IDs, rows, relationships and versions. Deployment composes the new EF model with the existing migration history. No data rewrite or schema migration is required for this extraction.
- Catalog selection is `workspace-catalog`. Its `workspace_catalog` tool requires `workspace-catalog.read` and lists only the installation's registered destinations. It is available without DDD or Reviews. Reviews declares WorkspaceCatalog as a required selected dependency; Index can use its own catalog without selecting WorkspaceCatalog.
- Unselected broken DDD or catalog packages cannot stop Workspace. Selected modules verify their own storage before readiness. Startup never applies migrations.

## Breaking contracts

- Replace `Epic.Workspace.Definitions` and its nested Domain namespace with `Epic.DomainDrivenDesign.Domain`. Replace former `workspace_model_*`, `workspace_context_*`, `workspace_concept_*`, `workspace_field_*`, `workspace_member_*` and `workspace_relationship_*` tool calls with the `domain_driven_design_` equivalents. No aliases remain.
- `workspace_catalog` now belongs to WorkspaceCatalog, with its own read permission. Workspace entry responses advertise `domainDrivenDesignAvailable` and no longer load or summarize definitions.
- Rebuild the host and modules together. Select `workspace-catalog` when enabling Reviews. Existing callers must update namespace, tool and permission references.

## Verification

| Requirement | Evidence |
| --- | --- |
| DDD edits work without Reviews or Catalog, reject stale versions and survive restart | [Published DDD workflow](../../tests/Epic.Architecture.Tests/DomainDrivenDesignTests.cs) |
| Workspace runs with broken unselected optional packages; catalog has its own read permission | [Published module isolation](../../tests/Epic.Architecture.Tests/DomainDrivenDesignTests.cs) |
| Domain rules reject cycles, multiple entity owners, invalid reclassification and partial member creation | [Definition rules](../../tests/Epic.UnitTests/DefinitionTests.cs) |
| Existing edits, relationships, fields, authorization and restart behavior remain available when DDD is selected | [Native app workflows](../../tests/Epic.Architecture.Tests/WorkspaceAppTests.cs) |
| Every selected composition advertises the correct owner tools and resources | [Composition tests](../../tests/Epic.Architecture.Tests/CompositionTests.cs), [package tests](../../tests/Epic.Architecture.Tests/PackageTests.cs) |
| An unselected frontend makes no domain requests, and selected requests preserve all bounded context fields, versions and cancellation | [DDD gateway tests](../../src/web-app/tests/domain-driven-design-gateway.test.ts), [navigation tests](../../src/web-app/tests/app-shell.test.ts), [gateway contracts](../../src/web-app/tests/mcp-workspace-gateway.test.ts) |
| Seed vocabulary and typed model consumers follow the domain library | [Model fixture tests](../../src/web-app/tests/model.test.ts), [domain assembly tests](../../tests/Epic.Domain.Tests/BoundaryTests.cs) |
| EF mappings and migrations retain the deployment model | [Migration and model checks](../../tests/Epic.ContractTests/ReviewsPersistenceTests.cs) |

## Sources

- [Definition aggregate](../../src/Epic.DomainDrivenDesign.Domain/BoundedContext.cs)
- [Domain transaction service](../../src/Epic.DomainDrivenDesign.Domain/DefinitionService.cs)
- [Definition storage](../../src/Epic.DomainDrivenDesign.Data.Sql/SqliteDefinitionStorageService.cs)
- [DDD entrypoint](../../src/Epic.Modules.DomainDrivenDesign/DomainDrivenDesignModule.cs)
- [Catalog entrypoint](../../src/Epic.Modules.WorkspaceCatalog/WorkspaceCatalogModule.cs)
- [Solution](../../Epic.slnx)
