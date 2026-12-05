# Contributor reference

## C# conventions

- Follow [Microsoft's C# conventions](https://learn.microsoft.com/en-us/dotnet/csharp/fundamentals/coding-style/coding-conventions), with repository `.editorconfig` settings as the local policy. Apply formatting to changed files so unrelated code stays reviewable.
- Production assemblies may grant friend access only to repository test projects under `tests/` that declare `<IsTestProject>true</IsTestProject>`. Use documented public contracts for collaboration between production assemblies. Test public behavior through owned ports, registered composition, controlled transports and SQL contracts. Keep implementation helpers and storage rows private. [The compiled assembly check](../tests/Epic.Architecture.Tests/LayeringTests.cs) enforces this for every production project.
- Build the Mermaid renderer from Mermaid’s core modules and the locked DOMPurify dependency. The build checks the sanitizer version in the resulting single-file renderer before embedding it. Workspace serves the one renderer at `epic://workspace/mermaid.js`, and the Workspace and Index views both load it from there.
- Do not write a version into an app view URI by hand. `GenerateEpicAppContentVersion` in [the web build targets](../scripts/build/WebFrontend.targets) hashes the built view and generates the version segment, so `ui://epic/workspace/<hash>/app.html` and `ui://epic/index/<hash>/app.html` change exactly when the view changes. Tests and scripts read the URI from the module or from the tool metadata.
- Keep dependency direction and test requirements aligned with [module dependency checks](../tests/Epic.Architecture.Tests/LayeringTests.cs). Use behavioral tests for workflows and dependency checks for architecture.
- New fields follow [Microsoft's naming conventions](https://learn.microsoft.com/en-us/dotnet/csharp/fundamentals/coding-style/identifier-names): `_camelCase` for private instance fields and `s_camelCase` for static fields. Keep the existing behavior-oriented test method names.
- The process project is outside the default solution. Run its formatting and restore checks explicitly as documented in the [test execution contract](../tests/README.md).
- Verify changed C# files with `dotnet format style Epic.slnx --no-restore --verify-no-changes --diagnostics IDE1006 IDE0011 IDE0005 IDE0008 --severity info --include <changed-files>`. Verify whitespace separately with `dotnet format whitespace`.
- Run `./epic.ps1 test -Suite browser` for Chromium checks. The fixtures exercise production components and the CI matrix runs them on Windows and Ubuntu.

## Web lint

- Run `npm ci --include=dev` at the repository root to install the locked frontend workspaces and lint tools. The launcher and MSBuild include development dependencies even when npm is configured for production, because the local tooling builds both apps. They share a restore lock because `npm ci` replaces the dependency tree, and reuse it only when the required tools and assets are present. npm links the Epic UI packages to checkout source so edits reach their consumers. Before reusing a stamped install after a branch switch, restore verifies package resolution from both apps and reinstalls when a stale local copy shadows a link.
- Index owns its embedded component, styles, and standalone entry in `@epic/index-ui`. Workspace browser fixtures use the Index-owned test harness so internal Index refactors do not require changes in Workspace tests.
- Run `npm run lint:web` to check Workspace, Index and shared UI. Biome checks misplaced Promises and React hook dependencies and warns about unsafe types. Oxlint uses the TypeScript projects for discarded Promises, including calls through installed Epic UI packages and Mermaid calls from shared UI source. The compiler still checks both app builds.
- The Node test runner owns the Promise returned by `node:test` registration. Other Promise calls in test files still go through the rule.
- The Ubuntu Node job blocks on lint errors before running app tests. Lint is read-only. The formatter and import organizer are disabled.

## .NET acceptance verification

- Use `dotnet test --project tests/Epic.Reviews.Tests/Epic.Reviews.Tests.csproj -c Release` for the module-owned Reviews catalog. Use `./epic.ps1 test -Suite dotnet` for the default solution, `./epic.ps1 test -Suite integration` for published hosts and `./epic.ps1 test -Suite all` for all repository checks. See the [test execution contract](../tests/README.md).
- Use TUnit through the pinned SDK’s Microsoft.Testing.Platform runner. Each test class exposes its subject through a `Sut` property. Arrange the case in the test and await `Assert.That` on its result. [Shared test settings](../tests/TestProject.props)
- Add method-level `EpicRequirement` metadata to every Reviews acceptance case and synchronize [versioned acceptance catalog](../tests/Epic.Reviews.Tests/Requirements/reviews-business-acceptance.json). The compiled coverage case rejects missing rules and unknown IDs. Keep business assertions in the case; share resource setup, concise command defaults, published outbound fakes and fault coordination.
- Set `EPIC_TEST_EVIDENCE_ROOT` to an absolute artifact directory to retain compiled requirement metadata. Run with `--report-trx --results-directory <directory> --results-directory-layout per-module` to preserve each test executable's results.
- Compatible MCP and HTTP workflows share one host. Use a separate process for scenarios that depend on startup settings, restart, shutdown or competing writers. [Suite conventions](../tests/README.md)

## Compatibility notes

- Azure DevOps reporting contracts live in [`Epic.Workspace.Contracts.WorkItems`](../src/Epic.Workspace.Contracts/WorkItems), not the former `Epic.Reviews.Contracts.WorkItems` namespace.
- Flag decision calls must supply the `expectedRevisionId` of the loaded evidence. Reload if it changes. Reconcile uncertain decisions and provider writes before trying again; Epic does not automatically repost an uncertain PR comment.
- Breaking Index tool contract. `index_catalog()` returns `workspaces` and `indexes`. Clients that read folder or document metadata from the catalog must take `workspaceId` and `shortKey` from the chosen index and call `index_sources({ workspaceId, shortKey })`. The source read applies the same host workspace limit.
- Dossier pages and evidence belong to [dossier composition](../src/Epic.Index.Domain/DossierRevision.cs). Do not build against removed recording, statement, or branch domain APIs.
- Direct callers supply a separate assignment argument to `SqlitePullRequestReviewStorageService`, `SqliteFindingStorageService`, `FindingCommentService` and `FindingIssueService`. Pass the Workspace catalog for both arguments to use the default assignments.
- `SqliteReviewQueryService`, `SqliteFindingPublicationTargetReader`, `SqliteFlagDecisionStorageService`, `FlagRegistrationService`, `PullRequestReviews` and `RepositoryPullRequests` take the `IWorkspaceRepositoryAssignments` port for their checkout reads. A composed host applies the Workspace catalog’s host limit to every reader. Register a custom reader as a singleton before composing Reviews.
- A custom assignment outside the checkout's registered workspace can use an existing hosted identity for issue publication. Resolve an unpinned identity in the registered workspace first so the catalog can verify and retain the binding there.
- Workspace registration adapters implement `CanCreateWorkspace` and accept a cancellation token in `List`. Checkout lookups use `IWorkspaceCheckoutLookup`. Read-only provider consumers use `IWorkspaceProviderConnectionReader`.
- Explicit catalog implementations qualify `ListRepositories` with `IWorkspaceRepositoryAssignments`. Azure DevOps connection adapters implement `IAdoPullRequestCommitPages` when they support PR evidence paging. Work item adapters use only `IAdoConnection`.
- Comment publication stores implement `FindReplayAsync` to look up an exact receipt before checking evidence eligibility for a new dispatch. Finding detail replies omit unreadable publication histories so clients can retry them while displaying the evidence.
- The database tool can bridge a complete legacy history to the consolidated baseline. Older histories need the last matching pre-consolidation build first. See the [migration contract](../tests/Epic.ContractTests/SupersededHistoryTests.cs).
