# Configuration requirements

- Each connector or module owns its configuration model, validation and form specification.
- `Epic.Configuration` owns the shared specification, owner and storage contracts and selected-owner discovery. It depends only on the framework.
- `ConfigurationSpecs` stores each specification as JSON by owner ID. `SettingsDocuments` stores that owner's JSON values separately, so publishing a specification does not configure the owner or replace saved values.
- Selected owners publish their current specifications during Workspace startup, after schema verification and before transport startup. Matching contributions from multiple modules become one specification. Conflicts stop startup before persistence.
- Discovery and action permissions use persisted specifications. Stored specifications cannot activate an unselected owner. Discovery never reads configuration values or credentials.
- Owners validate complete edits before saving. Owner documents are isolated, arbitrary JSON retains its structure, and a restart or specification refresh retains saved values.
- Tokens remain environment credentials. The Azure DevOps page exposes configured status only.
- Form specifications describe field IDs, labels, editors, length limits, read-only status and action permissions. The supported controls are URL, multiline text and read-only status. Owners validate their configuration models.
- The Workspace module owns `settings_pages_list`, `settings_page_get` and `settings_page_save`. The host shares configuration assembly identity but owns no settings workflow or tool registration.
- `WorkspaceCatalogScope` in `Epic.Workspace.Contracts` owns the existing fixed organization ID. Catalog membership retains that identity.
- C# consumers must rebuild against `Epic.Configuration`. `Epic.Settings.Contracts`, its namespace and the host settings types are removed. The MCP tool names and JSON payloads remain stable.
- Deployment applies `PersistConfigurationSpecs` before startup. It adds the specification table without rewriting existing values or other owners' tables.

| Requirement | Verification |
| --- | --- |
| Persisted specification discovery, matching contributions, conflict rejection and selected owners | All discovery cases in `SettingsPageTests`; `CompositionTests.Settings_DiscoverySharesOneConnectorPageAcrossSelectedModuleContexts` |
| Persisted action permissions precede owner value access | `SettingsPageTests.Permission_UsesTheStoredSpecBeforeAnyOwnerValueAccess`; published settings workflow in `WorkspaceAppTests` |
| Specification refresh retains arbitrary owner JSON and isolates owners | `SettingsPageTests.Refresh_ReplacesTheSpecAndRetainsOwnerJsonAcrossStorageInstances`; all `SettingsPersistenceTests` |
| Discovery and startup refresh propagate cancellation | `SettingsPageTests.DiscoveryAndRefresh_PropagateCancellation` |
| SQL specifications contain valid JSON and matching owner IDs | `SettingsPersistenceTests.Specifications_RejectInvalidJsonAndMismatchedOwnerIdentity` |
| Owner validation and credential isolation | All `AdoSettingsTests`; settings validation and restart cases in `SettingsPersistenceTests` and `WorkspaceAppTests` |
| Shared boundary, module tool ownership and catalog scope | All `ConfigurationBoundaryTests`, `BoundaryTests`, `LayeringTests`, `PackageTests` and `CompositionTests` |
| Fixed catalog scope survives the boundary move | Catalog scope cases in `IndexQueryTests`, `RepositoryPullRequestPersistenceTests`, `WorkspaceCatalogTests`, `ReviewsBoundaryTests` and `RepositoryPullRequestTests` |
| MCP inventories and payloads survive the boundary move | `McpWireTests`, `AdapterTests`, `IndexAppTests` and the shared inventory in `CompositionCases` |
| Deployment and runtime models agree | `ReviewsPersistenceTests`; upgrade, downgrade and repeated preparation in `SettingsPersistenceTests` |
| Schema readiness precedes transport | `RecoveryTests.Initialize_MissingWorkspaceTable_BlocksHostBeforeTransport`, including `ConfigurationSpecs` |
| Stable app protocol and editable values | Settings gateway and value cases in `src/web-app/tests/mcp-workspace-gateway.test.ts` and `settings-values.test.ts` |

## Sources

- [Configuration boundary](../../src/Epic.Configuration)
- [Owner implementation](../../src/Epic.Connectors.Ado/Settings)
- [SQL storage](../../src/Epic.Infra.Sqlite/Settings)
- [Settings contract tests](../../tests/Epic.ContractTests/SettingsPageTests.cs)
- [Settings persistence tests](../../tests/Epic.ContractTests/SettingsPersistenceTests.cs)
- [Published settings tests](../../tests/Epic.Architecture.Tests/WorkspaceAppTests.cs)
- [Configuration boundary tests](../../tests/Epic.Architecture.Tests/ConfigurationBoundaryTests.cs)
