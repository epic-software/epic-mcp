# Contributor reference

## C# conventions

- Follow [Microsoft's C# conventions](https://learn.microsoft.com/en-us/dotnet/csharp/fundamentals/coding-style/coding-conventions), with repository `.editorconfig` settings as the local policy. Apply formatting to changed files so unrelated code stays reviewable.
- Production assemblies may grant friend access to repository test projects under `tests/` that declare `<IsTestProject>true</IsTestProject>`. The provider access assemblies have a narrowly scoped exception for internal credentials. Use documented public contracts for collaboration between production assemblies. Test public behavior through owned ports, registered composition, controlled transports and SQL contracts. Keep implementation helpers and storage rows private. [The compiled assembly check](../tests/Epic.Architecture.Tests/LayeringTests.cs) enforces this for every production project.
- Build the shared Epic Mermaid resource from Mermaid’s core modules and the locked DOMPurify dependency. The build checks the sanitizer version in the resulting single-file renderer before embedding it.
- Keep dependency direction and test requirements aligned with [module dependency checks](../tests/Epic.Architecture.Tests/LayeringTests.cs). Use behavioral tests for workflows and dependency checks for architecture.
- New fields follow [Microsoft's naming conventions](https://learn.microsoft.com/en-us/dotnet/csharp/fundamentals/coding-style/identifier-names): `_camelCase` for private instance fields and `s_camelCase` for static fields. Keep the existing behavior-oriented test method names.
- The process project is outside the default solution. Run its formatting and restore checks explicitly as documented in the [test execution contract](../tests/README.md).
- Verify changed C# files with `dotnet format style Epic.slnx --no-restore --verify-no-changes --diagnostics IDE1006 IDE0011 IDE0005 IDE0008 --severity info --include <changed-files>`. Verify whitespace separately with `dotnet format whitespace`.
- Run `./epic.ps1 test -Suite browser` for Chromium checks. The fixtures exercise production components and the CI matrix runs them on Windows and Ubuntu.

## Web lint

- Run `npm ci --include=dev` at the repository root to install the locked frontend workspaces and lint tools. The launcher and MSBuild include development dependencies even when npm is configured for production, because the local tooling builds the unified Epic app. They share a restore lock because `npm ci` replaces the dependency tree, and reuse it only when the required tools and assets are present. npm links the Epic UI packages to checkout source so edits reach their consumers. Before reusing a stamped install after a branch switch, restore verifies package resolution from the app and shared UI and reinstalls when a stale local copy shadows a link.
- Run `npm run check:web` for the same frontend checks as CI. Knip checks unused code and dependencies. Biome checks misplaced Promises and React hook dependencies and warns about unsafe types. Oxlint uses the TypeScript projects for discarded Promises, including calls through installed Epic UI packages and Mermaid calls from shared UI source. The compiler checks both the Epic app and shared UI.
- Index owns its components and scoped source reads in the shared Epic app. The published Index browser smoke opens the real MCP Apps resource and renders a Mermaid diagram from an uploaded Markdown file.
- The Node test runner owns the Promise returned by `node:test` registration. Other Promise calls in test files still go through the rule.
- Both Node jobs block on lint errors before running app tests. Lint is read-only. The formatter and import organizer are disabled.

## .NET acceptance verification

- Use `dotnet test --project tests/Epic.Reviews.Tests/Epic.Reviews.Tests.csproj -c Release` for the module-owned Reviews catalog. Use `./epic.ps1 test -Suite dotnet` for the default solution, `./epic.ps1 test -Suite integration` for published hosts and `./epic.ps1 test -Suite all` for all repository checks. See the [test execution contract](../tests/README.md).
- Use TUnit through the pinned SDK’s Microsoft.Testing.Platform runner. Each test class exposes its subject through a `Sut` property. Arrange the case in the test and await `Assert.That` on its result. [Shared test settings](../tests/TestProject.props)
- Add method-level `EpicRequirement` metadata to every Reviews acceptance case and synchronize [versioned acceptance catalog](../tests/Epic.Reviews.Tests/Requirements/reviews-business-acceptance.json). The compiled coverage case rejects missing rules and unknown IDs. Keep business assertions in the case; share resource setup, concise command defaults, published outbound fakes and fault coordination.
- Set `EPIC_TEST_EVIDENCE_ROOT` to an absolute artifact directory to retain compiled requirement metadata. Run with `--report-trx --results-directory <directory> --results-directory-layout per-module` to preserve each test executable's results.
- Compatible MCP and HTTP workflows share one host. Use a separate process for scenarios that depend on startup settings, restart, shutdown or competing writers. [Suite conventions](../tests/README.md)
- Workspace composes both provider pipelines and supplies the Reviews provider registrations. New provider calls go through the owned transports so the grant, deadline and replay policy apply at the send. [Provider access](provider-access.md)

## Compatibility notes

- Rebuild .NET consumers against the new `DesignerConflictException(message, innerException)` and `WorkspaceStorageException(outcomeUnknown, innerException, readFailure)` constructors. The new arguments are optional for recompiled callers. Workspace repository lookup reports unreadable and invalid retained data through `WorkspaceStorageException`.
- Custom SQLite contexts call `SqliteStorageConventions.Configure(configurationBuilder)` in `ConfigureConventions` so GUIDs use canonical text and supported timestamps use UTC ticks. Replace `SqliteGuidConverter.ConfigureIdentities` with `KeepSuppliedIdentities` in `OnModelCreating` where application-assigned IDs must bypass generation.

- The `epic_open` result carries host capabilities at the top level and returns the selected workspace as `workspaceId` with `selectionSource`. The catalog can report a distinct `catalogError` when storage is unavailable.

- Connector factories require a Workspace-owned transport and `IProviderCredentials`. Reviews provider registrations live in `Epic.Reviews.Contracts`. The module requires Workspace’s provider-access marker and resolves PR and issue registrations independently. A registration activates its connector only after origin selection.
- Override provider primary handlers with DI factories keyed by `ProviderEndpoint`. Workspace owns their lifetime, and the keyed registration is the test seam for scripted HTTP endpoints.
- Azure DevOps reporting contracts live in [`Epic.Workspace.Contracts.WorkItems`](../src/Epic.Workspace.Contracts/WorkItems), not the former `Epic.Reviews.Contracts.WorkItems` namespace.
- Flag decision calls must supply the `expectedRevisionId` of the loaded evidence. Reload if it changes. Reconcile uncertain decisions and provider writes before trying again; Epic does not automatically repost an uncertain PR comment.
- Breaking Index tool contract. `index_catalog()` returns `workspaces` and `indexes`. Clients that read folder or document metadata from the catalog must take `workspaceId` and `shortKey` from the chosen index and call `index_sources({ workspaceId, shortKey })`. The source read applies the same host workspace limit.
- Release package verification requires `index_sources`. Activation of a retained build checks the Index topology that build advertises so rollback can use a compatible shared app from before scoped source reads.
- Dossier pages and evidence belong to [dossier composition](../src/Epic.Index.Domain/DossierRevision.cs). Do not build against removed recording, statement, or branch domain APIs.
- Reviews checkout reads use `ReviewsWorkspaceAssignments` to apply the host’s workspace limit before reading assignments. Direct callers can construct it with the Workspace catalog to use the default assignments. A composed host accepts a custom `IWorkspaceRepositoryAssignments` singleton registered before or after Reviews composition.
- A custom assignment outside the checkout's registered workspace can use an existing hosted identity for issue publication. Resolve an unpinned identity in the registered workspace first so the catalog can verify and retain the binding there.
- Workspace registration adapters implement `CanCreateWorkspace` and accept a cancellation token in `List`. `MatchesRegistration` checks the retained draft and normalized checkout metadata without creating a workspace. Folder adapters normalize local path syntax independently of existence so an exact retry can recover a moved checkout's registration. Checkout lookups use `IWorkspaceCheckoutLookup`. Read-only provider consumers use `IWorkspaceProviderConnectionReader`.
- Explicit catalog implementations qualify `ListRepositories` with `IWorkspaceRepositoryAssignments`. Azure DevOps connection adapters implement `IAdoPullRequestCommitPages` when they support PR evidence paging. Work item adapters use only `IAdoConnection`.
- Comment publication stores implement `FindReplayAsync` to look up an exact receipt before checking evidence eligibility for a new dispatch. Finding detail replies omit unreadable publication histories so clients can retry them while displaying the evidence.
- The database tool can bridge a complete legacy history to the consolidated baseline. Older histories need the last matching pre-consolidation build first. See the [migration contract](../tests/Epic.ContractTests/SupersededHistoryTests.cs).
