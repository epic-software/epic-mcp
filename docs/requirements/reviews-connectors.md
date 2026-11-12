# Reviews contracts and connector requirements

- Reviews owns the contracts used to retrieve external review context. Implementations live in connectors and infrastructure projects.
- PR and comment behavior is outside this delivery's acceptance. Its implementation and test migration require separate assessment.
- The original broad proposal remains a historical design record. The active connector design owns the current contract specification.

| Requirement | Required behavior | Verification |
| --- | --- | --- |
| Reviews contract ownership | PR, comment, repository discovery, Git-origin and work-item report contracts belong to `Epic.Reviews.Contracts`. Contract dependencies are framework-only. | `ReviewsBoundaryTests`, `ReviewsModuleStructureTests.DiscoveryOriginAndWorkItemContracts_AreOwnedByReviews`, `WorkspaceCatalogTests.PublishedContract_HasNoDomainPersistenceOrTransportDependency` |
| Reviews project names | Reviews application, contracts, domain and SQL projects use `Epic.Reviews` names. The module entry point belongs to `Epic.Modules.Reviews`. | Domain suite namespace/assembly checks; architecture package, composition and load-context suites |
| Solution structure | All five Reviews projects belong to `/src/modules/reviews/`. No `/domain/` solution folder remains. | `ReviewsModuleStructureTests.Solution_GroupsAllReviewsProjectsUnderModulesReviews` |
| Module boundaries | Use cases and domain reference no connector or SQL implementation. Composition selects adapters; the host shares one Reviews contract assembly. | `LayeringTests`, `PackageTests`, `CompositionTests`, `WorkspaceAppTests` |
| ADO discovery | Keep discovery by project, stable native IDs and null default branches for empty repositories. Propagate cancellation. Reject untrusted configuration before reading credentials. Preserve programming errors rather than translating them into availability failures. | All four methods in `AdoRepositoryTests` |
| GitHub discovery | Keep authenticated account discovery, private/empty repository metadata and all GraphQL pages. Reject missing accounts, repeated cursors and invalid account names. Propagate cancellation before credentials. | All three methods in `GitHubRepositoryTests` |
| App contract consumers | Preserve MCP payload names and values through namespace consolidation. Keep presentation models in the frontend. | MCP contract suite and complete frontend suite; PR-specific payload acceptance remains pending |
| Documentation preservation | Keep one unchanged copy of the original broad design. Use CRLF for edited text. | Original proposal comparison and line-ending scan |

- The repository currently uses xUnit `Trait("Requirement", ...)` declarations. It has no `EpicRequirement` attribute or enrichment pipeline; no richer requirement traceability is claimed.
- Namespace-only changes affect the complete domain, contract and architecture suites. Changed PR tests are not counted as passing until their migration is completed and those complete suites run successfully.

## Sources

- [Reviews contracts](../../src/Epic.Reviews.Contracts/Epic.Reviews.Contracts.csproj)
- [Module composition](../../src/Epic.Modules.Reviews/ReviewsModule.cs)
- [ADO discovery](../../src/Epic.Connectors.Ado/Repositories/RepositoryService.cs)
- [GitHub discovery](../../src/Epic.Connectors.GitHub/Repositories/RepositoryService.cs)
- [ADO discovery tests](../../tests/Epic.UnitTests/AdoRepositoryTests.cs)
- [GitHub discovery tests](../../tests/Epic.UnitTests/GitHubRepositoryTests.cs)
- [Contract ownership tests](../../tests/Epic.ContractTests/ReviewsBoundaryTests.cs)
- [Module structure tests](../../tests/Epic.Architecture.Tests/ReviewsModuleStructureTests.cs)
