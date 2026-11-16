# Module ownership

- `owner-settings-storage`: mandatory Workspace contributes the ADO settings page once. Optional Reviews consumes ADO settings and connector services without contributing another page.
- Settings discovery works with Workspace alone, Workspace and the catalog, Workspace and Index, Workspace with Reviews and the catalog, and all modules together.
- Registering Workspace and Reviews in either order retains one ADO page and one shared settings service. Saving through that page updates the settings consumed by the connector.
- Every configuration page ID has exactly one contribution. Repeated instances, equal page definitions with different handlers, and conflicting definitions all fail catalog construction before storage access.
- Live owners remain authoritative for permission actions and settings values. Stored specifications cannot expose an unselected owner.
- `workspace-reporting-contracts`: `IWorkItemReportService`, `WorkItemReportDto` and `WorkItemReportAccessException` belong to `Epic.Workspace.Contracts.WorkItems`.
- Workspace reporting depends on its own published contracts. The Workspace application does not depend on optional Reviews contracts.
- The C# reporting namespace move is a breaking change. Consumers must reference Workspace contracts; no forwarding aliases are provided.
- Work-item reporting retains its existing MCP response, provider validation, authorization, cancellation and explicit-save behavior.

| Verification | Coverage |
| --- | --- |
| [Settings page contracts](../Epic.ContractTests/SettingsPageTests.cs) | Every changed discovery case, duplicate admission, both module registration orders, shared settings and existing permission, refresh, cancellation and boolean-value cases |
| [Settings persistence contracts](../Epic.ContractTests/SettingsPersistenceTests.cs) | Stored settings, isolation and failure behavior |
| [Configuration architecture](../Epic.Architecture.Tests/ConfigurationBoundaryTests.cs) | Framework-only configuration boundary |
| [Workspace architecture](../Epic.Architecture.Tests/WorkspaceModuleTests.cs) | Reporting contract ownership and absence of Reviews dependencies in the Workspace application |
| [Reviews architecture](../Epic.Architecture.Tests/ReviewsModuleStructureTests.cs) | Discovery and Finding contracts remain Reviews-owned |
| [Reviews boundary contracts](../Epic.ContractTests/ReviewsBoundaryTests.cs) | Published Reviews ports and models exclude Workspace reporting |
| [Work-item unit tests](../Epic.UnitTests/WorkItemToolTests.cs) | All report tool, authorization, validation, cancellation and connector-configuration cases use Workspace reporting contracts |
| [Work-item provider tests](../Epic.Connectors.Tests/AdoWorkItemTests.cs) | All report context, Markdown, provider failure and cancellation cases use Workspace reporting contracts |
| [Work-item workflow contracts](../Epic.ContractTests/WorkItemIndexTests.cs) | Report response and explicit Index save remain separate operations |
| [Published-host composition](../Epic.Process.Tests/CompositionTests.cs) | Every settings discovery case starts the selected real modules and exposes exactly one ADO page |
| [Published-host recovery](../Epic.Process.Tests/RecoveryTests.cs) | Retained Finding receipts and provenance survive host restart |

## Sources

- [Module selection](../../src/Epic.Mcp.Host/ModuleSelection.cs)
- [Workspace composition](../../src/Epic.Modules.Workspace/WorkspaceModule.cs)
- [Reviews provider composition](../../src/Epic.Modules.Reviews/PullRequestProviders.cs)
- [Configuration catalog](../../src/Epic.Configuration/ConfigurationCatalog.cs)
- [Workspace reporting contracts](../../src/Epic.Workspace.Contracts/WorkItems)
