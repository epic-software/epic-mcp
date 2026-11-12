# Epic MCP onboarding

## Quick start

Choose the path that matches what you want to do:

- **Use Epic MCP:** install a self-contained release bundle. You do not need the .NET SDK. The install commands below become usable after the repository is public and a successful `main` build has published a release.
- **Build or change Epic MCP:** use the source-build steps below. This requires the exact .NET SDK pinned in `global.json`.

### Install a release bundle

Supported bundles are Windows x64, Linux x64, and macOS ARM64 (Apple silicon). The bundles include the .NET runtime.

On Windows, open PowerShell:

```powershell
irm https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.ps1 | iex
```

On Linux or macOS:

```sh
curl -fsSL https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.sh | sh
```

Review [install.ps1](https://github.com/epic-software/epic-mcp/blob/codex/issue-12-installer/scripts/install.ps1) or [install.sh](https://github.com/epic-software/epic-mcp/blob/codex/issue-12-installer/scripts/install.sh) before running them. The installers download the newest successful `main` prerelease, verify its SHA-256 checksum, and install it at a stable path. They print the exact command for registering the server with Codex. Copy and run that command, then check that Codex has the registration:

```sh
codex mcp list
```

For building from source, continue with [Build from source](#build-from-source).

## Install and run

### Requirements and supported platforms

| Platform | Bundle | Installer requirements |
| --- | --- | --- |
| Windows x64 | `win-x64` | PowerShell and an x64 processor |
| Linux x64 | `linux-x64` | `curl`, `tar`, and Python 3 |
| macOS ARM64 (Apple silicon) | `osx-arm64` | `curl`, `tar`, and Python 3 |

There is no bundle for Windows ARM64, Linux ARM64, or Intel macOS. macOS security settings may require you to allow an unsigned executable. No .NET SDK, GitHub CLI, or GitHub account is required to run a published bundle.

Until the repository is public, the public raw-script and release-download URLs above will not work for general users. A release also needs to have been published by a successful push to `main`.

### Azure DevOps personal access token

For Azure DevOps access, set an environment variable named `EPIC_ADO_PAT` to your Azure DevOps personal access token (PAT). Make it available to the process that launches Epic MCP, including your MCP client.

#### Create a PAT

1. Sign in to your organization at `https://dev.azure.com/<your-organization>`.
2. Open **User settings** (top right), select **Personal access tokens**, then **+ New Token**.
3. Enter a descriptive name (for example, `Epic MCP`), select the organization containing your repositories, and choose an expiration date.
4. Under **Scopes**, select **Custom defined** and grant only the permissions needed for your Azure DevOps tasks. For reading repositories and pull requests, use **Code (Read)**; posting pull request comments requires **Code (Read & write)**. The token cannot grant access beyond your own account permissions.
5. Select **Create**, then copy the token immediately into a password manager. Azure DevOps shows its value only once. If you lose it, create a replacement or regenerate the token.

See Microsoft's [PAT documentation](https://learn.microsoft.com/en-us/azure/devops/organizations/accounts/use-personal-access-tokens-to-authenticate?view=azure-devops) for details. If token creation or a required scope is unavailable, contact your Azure DevOps organization administrator.

#### Set `EPIC_ADO_PAT`

In PowerShell, set it for the current session:

```powershell
$env:EPIC_ADO_PAT = "<your-azure-devops-pat>"
```

To persist it for your Windows user:

```powershell
[Environment]::SetEnvironmentVariable("EPIC_ADO_PAT", "<your-azure-devops-pat>", "User")
```

In Bash or Zsh, set it for the current session:

```sh
export EPIC_ADO_PAT="<your-azure-devops-pat>"
```

Replace the placeholder locally with your token. Start your MCP client from that session so the server inherits the variable. After changing a persistent Windows user variable, open a new terminal and restart your MCP client; sign out and back in if it still has the old environment. For a client with an explicit server environment configuration, supply `EPIC_ADO_PAT` through that client's supported secret configuration.

Treat the PAT as a password: do not commit it, include it in shared MCP configuration, or print it in logs. Literal token values entered in shell commands may be saved in shell history. Replace `EPIC_ADO_PAT` when the token expires or is regenerated, and revoke a token if it is exposed.

Set the organization URL in Epic Workspace Settings before fetching work items. The host uses `EPIC_ADO_PAT` for Azure DevOps work item and pull request reads. The build and test commands run without live Azure DevOps access.

### Register with Codex

The installer prints a command using the actual installation path. Use that command, since it accounts for your platform and any custom `XDG_DATA_HOME` path. For a default Linux or macOS install, the command has this shape:

```sh
codex mcp add epic --env MCP_MODULES=prompt-assistance -- "$HOME/.local/share/epic-mcp/current/Epic.Mcp.Host"
codex mcp list
```

For Windows, the server executable is `%LOCALAPPDATA%\EpicMcp\current\Epic.Mcp.Host.exe`; copy the PowerShell command printed by the installer. Restart or reload Codex if the new server does not appear in the current session. `codex mcp list` confirms the saved registration; it does not by itself prove that the server started or that tool calls work.

The example selects the `prompt-assistance` module. See [Module selection](#module-selection) to choose other modules.

### Use another MCP client

Epic MCP uses a local stdio transport. In a client that supports local stdio servers, set its command to the installed executable path, leave its arguments empty, and set `MCP_MODULES` in the server process environment. On Windows, use `Epic.Mcp.Host.exe`; on Linux and macOS, use `Epic.Mcp.Host`.

The configuration file format and reload behavior depend on the client. Use that client's instructions to register a local stdio server. The Codex CLI example above should not be copied into a different client's configuration without adapting its format.

### Update or remove

To update, run the same installer again. The `current` installation path stays the same, so client registrations continue to point to the updated files. Stop clients using the server before updating, especially on Windows where running files may be locked. If a download or checksum verification fails, the installer keeps the previous installation in place.

To remove Epic MCP:

1. Remove the `epic` server registration from every client. For Codex, run `codex mcp remove epic`.
2. Delete the installation directory printed by the installer. The defaults are `$HOME/.local/share/epic-mcp` (or `$XDG_DATA_HOME/epic-mcp`) on Linux/macOS and `%LOCALAPPDATA%\EpicMcp` on Windows.

Module data lives in the separately configured [Epic database](#database-setup).

### Release selection

Successful pushes to `main` publish prereleases tagged `main-<run>-<attempt>`. The installer selects the highest run and attempt numbers, not simply the most recently published release. These builds are prereleases and do not replace stable GitHub releases. The installed `VERSION` file contains the selected tag. See the [release page](https://github.com/epic-software/epic-mcp/releases) for published assets.

## Build from source

Use this section if you want to change the code, run the repository verification commands, or use a source-built host. Normal installation does not require these tools.

### Prerequisites

- Git, to clone the repository.
- The exact .NET SDK pinned in `global.json`: `11.0.100`. The repository disables SDK roll-forward.
- PowerShell 7 or later, for the repository scripts.
- Node.js 24 or later, for the separate TypeScript workspace and its verification.

Check the installed versions from the repository root:

```powershell
dotnet --version
pwsh --version
node --version
npm --version
```

`dotnet --version` should print `11.0.100`.

### Clone and verify

Clone the public repository, or your fork if you are contributing:

```sh
git clone https://github.com/epic-software/epic-mcp.git
cd epic-mcp
```

From the repository root, run the .NET and TypeScript verification steps:

```powershell
dotnet test Epic.slnx
npm --prefix src/web-app ci
npm --prefix src/web-app test
npm --prefix src/web-app run build
npm --prefix src/index-web ci
npm --prefix src/index-web test
npm --prefix src/index-web run build
```

- `./scripts/Test-Epic.ps1` is an optional shortcut for `dotnet test Epic.slnx --logger trx` and both `npm test` commands. It stops on the first failure and restores the caller's directory.
- Workspace and Index each build with their own npm package and share UI components through `src/web-ui`.
- `dotnet test tests/Epic.Domain.Tests` exercises the Workspace, Reviews and Index domains plus installation configuration without running npm.

### Domain ownership contract

- `Epic.Labs.Reviews` owns Finding and Flag operations, repository pull request browsing, retained reviews and provider evidence use cases. `Epic.Labs.Reviews.Domain` owns their aggregates, identities, revisions and evidence. Published cross-module review queries, decisions and shared PR responses belong to [Reviews contracts](#reviews-contracts).
- `Epic.Labs.Workspace.Domain` owns workspace and repository registration. Workspace and GitRepository remain separate aggregate roots; repository remotes and branches remain inside GitRepository. Provider connections and hosted repository identities stay with registration.
- `Epic.Configuration.AzureDevOpsSettings` owns the installation's Azure DevOps organization URL and comment writing preferences. Configuration and all three domain projects reference only framework assemblies. No domain references another domain, a module, persistence or transport. [Domain boundary tests](tests/Epic.Domain.Tests/BoundaryTests.cs)
- `Epic.Domain` and its namespaces are removed. Consumers must reference `Epic.Labs.Workspace.Domain` or `Epic.Configuration`; `Settings` becomes `AzureDevOpsSettings` and `LabsGuard` becomes `WorkspaceGuard`. There are no compatibility aliases. Runtime module selectors and MCP payloads stay unchanged. [Project dependency tests](tests/Epic.Architecture.Tests/PackageTests.cs) [Retired project guard](tests/Epic.Architecture.Tests/LayeringTests.cs)
- Reviews and Index consume the published Workspace catalog port and DTOs. The shared SQL adapter still depends on Workspace and Reviews domain models and Configuration; the catalog boundary does not split the shared EF context. See [Workspace catalog contracts](#workspace-catalog-contracts).
- Workspace owns registration, domain definitions, work item reports and local Changes. Its source and package register no pull request browser, provider, review store or Git origin reader. Reviews supplies these services without loading Workspace. [Layering tests](tests/Epic.Architecture.Tests/LayeringTests.cs) [Provider composition tests](tests/Epic.ContractTests/PullRequestQueryServiceTests.cs)
- `Epic.Reviews.Package` composes the Reviews module, Azure DevOps pull request provider and Git origin reader. `Epic.Workspace.Package` composes Workspace and Azure DevOps work item reports. The packages share provider contracts and the database, but neither references the other module. [Project dependency tests](tests/Epic.Architecture.Tests/PackageTests.cs)
- SQL table mappings retain their schema, including the singleton Settings row and seed. The current EF model snapshot uses the Reviews and Configuration namespaces; historical migration metadata retains its original type names. No database migration is required. [Schema and persistence tests](tests/Epic.ContractTests/ReviewsPersistenceTests.cs) [Settings persistence tests](tests/Epic.ContractTests/SettingsPersistenceTests.cs)
- Workspace registration retains organization boundaries, portable checkout names and case-insensitive assignment uniqueness. Remotes retain complete provider identities and reject duplicate links. Branches retain exact names, UTC tips and terminal lifecycle rules. [Workspace tests](tests/Epic.Domain.Tests/WorkspaceTests.cs) [Remote tests](tests/Epic.Domain.Tests/RepositoryRemoteTests.cs) [Branch tests](tests/Epic.Domain.Tests/GitBranchTests.cs)
- Configuration retains atomic edits, absolute HTTPS organization URLs without credentials, query or fragment, and the 1000-character writing-style limit. SQL retains its singleton and length constraints. [Configuration tests](tests/Epic.Domain.Tests/SettingsTests.cs) [Settings persistence tests](tests/Epic.ContractTests/SettingsPersistenceTests.cs)
- The affected registration, checkout, provider and review suites verify the moved models through their application and persistence adapters. [Setup tests](tests/Epic.UnitTests/WorkspaceSetupTests.cs) [Checkout tests](tests/Epic.ContractTests/WorkspaceCheckoutTests.cs) [Review persistence tests](tests/Epic.ContractTests/ReviewsPersistenceTests.cs) [Work item integration tests](tests/Epic.ContractTests/WorkItemIndexTests.cs)

### Provider service contracts

- `Epic.Providers.Contracts` owns provider service interfaces, their DTOs and access exceptions. It references only framework assemblies, so independently selected modules can share these types without loading an adapter, domain model, persistence library or MCP transport.
- Service interfaces end in `Service`. Operations use verbs. Provider DTOs end in `Dto`; DTOs carry data and do not fetch it. `PullRequestSnapshotDto.Reference` and `Identity` retain their existing computed identity behavior.
- `Repositories.ProviderRepositoryDto` carries hosted repository identity for both Workspace catalog projections and pull requests. `PullRequests` owns pull request locators, snapshots, previews and evidence. `WorkItems.WorkItemReportDto` carries report Markdown and its source URL.

| Service interface | Operations | Implementation |
| --- | --- | --- |
| `IWorkItemReportService` | `GenerateReportAsync` fetches work item context and renders Markdown | `AdoWorkItemReportService` |
| `IPullRequestQueryService` | `ListActiveAsync`, `GetAsync`, `GetDetailsAsync` query external pull requests | `RoutingPullRequestQueryService` |
| `IPullRequestProviderQueryService` | The same queries plus `CanHandleOrigin` for provider selection | `AdoPullRequestQueryService` |
| `IGitOriginQueryService` | `GetOriginAsync` reads the registered checkout root | `GitOriginQueryService` |

- Reviews selects exactly one provider for an origin before accessing settings or credentials. Missing and ambiguous matches fail explicitly. Workspace registers only the work item report service. Sharing interface identity does not register an unselected module or its services.
- The host loads one `Epic.Providers.Contracts` assembly in `Default` and shares it across module load contexts. Azure DevOps, Git and SQL implementations remain private to their module contexts. The publisher removes private provider-contract copies; startup rejects packages that retain one.
- `Epic.Configuration.InstallationDefaults.OrganizationId` owns the existing local organization default, `99b7162e-af26-46ca-90bf-1c4b4363538a`. Registration and review membership use the same value so persisted registrations remain visible.
- `Epic.Contracts` and `Epic.Ports` are removed. C# consumers must replace their assembly references, namespaces and former Source, Provider and Reader interface names with the services above. Rebuild the host and selected packages together. No aliases remain. MCP operation names, permissions, JSON fields and SQL schema retain their existing contracts; no database migration is required.

Sources:

- [Provider contract ownership and dependencies](tests/Epic.ContractTests/ProviderContractsTests.cs)
- [Provider routing, cancellation and Git origin checks](tests/Epic.ContractTests/PullRequestQueryServiceTests.cs)
- [Project dependency and private-copy checks](tests/Epic.Architecture.Tests/PackageTests.cs)
- [Shared identities across modules](tests/Epic.Architecture.Tests/CompositionTests.cs) and [private adapter loading](tests/Epic.Architecture.Tests/WorkspaceAppTests.cs)
- [Retired project checks](tests/Epic.Architecture.Tests/LayeringTests.cs) and [installation configuration ownership](tests/Epic.Domain.Tests/BoundaryTests.cs)
- [Work item handoff](tests/Epic.ContractTests/WorkItemIndexTests.cs), [review persistence](tests/Epic.ContractTests/RepositoryPullRequestPersistenceTests.cs) and [MCP payloads](tests/Epic.ContractTests/McpWireTests.cs)

### Workspace catalog contracts

- `Epic.Labs.Workspace.Contracts` publishes `IWorkspaceCatalog`, `WorkspaceSummary`, `RepositoryCheckout`, `RepositoryRegistration` and `HostedRepository`. Its only project dependency is `Epic.Providers.Contracts`; it has no domain, persistence, application or transport dependency. Workspace domain does not reference Contracts. [Project tests](tests/Epic.Architecture.Tests/PackageTests.cs) [Contract dependency test](tests/Epic.ContractTests/WorkspaceCatalogTests.cs)
- The catalog performs synchronous local reads with cancellation. Workspace enumeration includes empty workspaces and supports an explicit organization filter. Repository enumeration checks matching organization ownership at both ends of an assignment. Missing destinations return null or empty results. [Catalog scope tests](tests/Epic.ContractTests/WorkspaceCheckoutTests.cs)
- Local workspace and repository IDs use GUIDs. Hosted identities remain `Epic.Providers.Contracts.Repositories.ProviderRepositoryDto` values with opaque provider identifiers. Unresolved hosted links remain visible with a null identity and cannot authorize a Finding target. The SQL adapter performs the mapping from Workspace domain identities. [Catalog projection tests](tests/Epic.ContractTests/WorkspaceCatalogTests.cs) [Finding target tests](tests/Epic.ContractTests/ReviewsPersistenceTests.cs)
- `SqlWorkspaceCatalog` owns catalog SQL. Normal calls open read-only connections. Persistence adapters can borrow an existing connection and transaction; the catalog never commits, rolls back or disposes the borrowed resources. Review and Flag writes retain their in-transaction membership checks; review overview reads retain one snapshot. Index catalog reads and project-to-workspace linking use the same port within their existing snapshot or write transaction. [Transaction and snapshot tests](tests/Epic.ContractTests/WorkspaceCatalogTests.cs) [Admission tests](tests/Epic.ContractTests/RepositoryPullRequestPersistenceTests.cs) [Flag snapshot tests](tests/Epic.ContractTests/ReviewsPersistenceTests.cs)
- Reviews and Index read no Workspace catalog tables or Workspace domain models directly. Reviews owns provider browsing and review records; Index owns index and document records. The SQL adapter remains available without selecting Workspace MCP operations. [Consumer layering tests](tests/Epic.Architecture.Tests/LayeringTests.cs) [Review unit tests](tests/Epic.UnitTests/RepositoryPullRequestTests.cs) [Published app tests](tests/Epic.Architecture.Tests/IndexAppTests.cs) [Wire tests](tests/Epic.ContractTests/McpWireTests.cs)
- The host shares the Workspace catalog contract across module load contexts. Provider services and DTOs use the shared identity defined under [Provider service contracts](#provider-service-contracts). The publisher removes private contract copies; module validation rejects packages that include them. [Composition tests](tests/Epic.Architecture.Tests/CompositionTests.cs) [Provider boundary tests](tests/Epic.Architecture.Tests/WorkspaceAppTests.cs) [Package rejection tests](tests/Epic.Architecture.Tests/PackageTests.cs) [Publisher](scripts/Publish-Epic.ps1)
- The former SQL `RepositoryCatalog` and `WorkspaceSqlQuery` APIs and Reviews-local browse and repository-scope ports are removed. C# consumers use the new Workspace contract. Existing MCP names and payloads, database tables and schema stay unchanged; no database migration is required.

### Reviews contracts

- `Epic.Labs.Reviews.Contracts` owns `IWorkspaceReviewCatalog`, `IWorkspaceFlagReview`, their review snapshot and evidence DTOs, `PullRequestSummary` and `PullRequestReviewReference`. The workspace prefix identifies the scope of these review projections. Reviews remains their owner. [Contract ownership tests](tests/Epic.ContractTests/ReviewsContractsTests.cs)
- Reviews.Contracts references only `Epic.Providers.Contracts` and framework assemblies. It has no domain, application, persistence, MCP or Workspace dependency. Provider data belongs to [Provider service contracts](#provider-service-contracts). Domain-bound request validation and local application types remain in Reviews. [Project boundary tests](tests/Epic.Architecture.Tests/PackageTests.cs) [Contract dependency tests](tests/Epic.ContractTests/ReviewsContractsTests.cs)
- Workspace references Reviews.Contracts for its optional review integration. Reviews supplies the query and decision services; Workspace owns no review implementation or storage. Selecting Workspace alone does not select Reviews or advertise its operations. [Layering tests](tests/Epic.Architecture.Tests/LayeringTests.cs) [Standalone and mixed composition tests](tests/Epic.Architecture.Tests/CompositionTests.cs) [Workspace availability tests](tests/Epic.Architecture.Tests/WorkspaceAppTests.cs)
- The host shares one Reviews.Contracts assembly across module load contexts, alongside Workspace.Contracts and neutral provider contracts. The publisher removes private copies and module validation rejects them. Provider implementations remain private to each module context; their service interfaces and DTOs are shared. `Epic.Mcp` contains module lifecycle, hosting and authorization contracts without review business DTOs. [Shared identity tests](tests/Epic.Architecture.Tests/CompositionTests.cs) [Package rejection tests](tests/Epic.Architecture.Tests/PackageTests.cs) [Provider boundary tests](tests/Epic.Architecture.Tests/WorkspaceAppTests.cs)
- Consumers must replace the former `Epic.Mcp` review contracts and `Epic.Contracts` review response namespaces with `Epic.Labs.Reviews.Contracts`. No aliases remain. Rebuild the host and selected packages together. MCP tool names, permissions, JSON fields, transaction behavior and SQL schema stay unchanged; no database migration is required. [Review unit tests](tests/Epic.UnitTests/RepositoryPullRequestTests.cs) [Review persistence tests](tests/Epic.ContractTests/RepositoryPullRequestPersistenceTests.cs) [Projection tests](tests/Epic.ContractTests/WorkspacePersistenceTests.cs) [Wire tests](tests/Epic.ContractTests/McpWireTests.cs)

### Index contracts

- `Epic.Labs.Index.Contracts.Dossiers` owns `WorkItemDossierHandoff` and `WorkItemDossierSchema`, the existing cross-module API for composing and saving work item dossiers. The contract project references only framework assemblies. Index storage ports and editor drafts that use domain types remain inside Index. [Ownership and dependency tests](tests/Epic.ContractTests/IndexContractsTests.cs) [Project boundary tests](tests/Epic.Architecture.Tests/PackageTests.cs)
- Workspace consumes the Index destination tool names, permissions and Markdown schema without referencing the Index implementation or domain. `open_work_item` remains a Workspace operation; its name is not part of the Index destination contract. Workspace can return the dossier template and conversation instructions when Index is unselected or its required capabilities are unavailable. [Workspace layering test](tests/Epic.Architecture.Tests/LayeringTests.cs) [Agent handoff tests](tests/Epic.ContractTests/WorkItemIndexTests.cs)
- The schema retains its exact headings, table columns, title placeholder and CRLF template bytes. Index admission still rejects malformed dossiers before writing document metadata or Markdown bytes. Provider evidence DTOs belong to [Provider service contracts](#provider-service-contracts). [Format and permission tests](tests/Epic.ContractTests/WorkItemIndexTests.cs)
- The host shares one Index.Contracts assembly across load contexts. The publisher removes private copies and module validation rejects them. Workspace and Index use that shared format contract while their runtime modules remain independently selectable. [Composition tests](tests/Epic.Architecture.Tests/CompositionTests.cs) [Package rejection tests](tests/Epic.Architecture.Tests/PackageTests.cs) [Workspace module tests](tests/Epic.Architecture.Tests/WorkspaceAppTests.cs) [Standalone Index tests](tests/Epic.Architecture.Tests/IndexAppTests.cs)
- C# consumers must reference `Epic.Labs.Index.Contracts` and replace the former `Epic.Contracts.Dossiers` namespace. The former `WorkItemDossierHandoff.OpenToolName` member is removed, with no alias. Rebuild the host and selected modules together. MCP operation names, permissions, JSON payloads, stored documents and database schema stay unchanged; no migration is required.

### Pull request review contract

- Select `reviews` to load `Epic.Reviews.Package`, `Epic.Labs.Reviews` and its domain. The former Findings projects and `findings` module selector are removed. C# consumers must use the Reviews namespaces. This is a breaking change, with no compatibility aliases or database migration.
- Reviews owns `reviews_catalog`, `reviews_list`, `reviews_pull_request_review` and `reviews_pull_request_detail`. They work without Workspace. The catalog and membership list require `reviews.query`; review admission requires `reviews.register`; detail requires `reviews.read`.
- `findings_register`, `findings_get`, `findings_query`, `flags_register` and the Findings resource keep their domain vocabulary. Their permissions and HTTP action names use `reviews.register`, `reviews.read` and `reviews.query`.
- Repository browsing resolves the installation's workspace membership before reading a checkout origin or provider. Browsing keeps provider failures per repository, propagates cancellation and never admits a local review.
- Review admission rereads the selected provider request, checks its complete identity and validates it through Reviews constructors. Persistence rechecks catalog membership and commits the observation and explicit review together. Concurrent identical retries keep one retained request and membership.
- Details require explicit local review membership. An observation attached to a Finding alone does not admit a review. Unknown, foreign, removed or mismatched repositories cannot grant review access.
- Provider query services exchange the DTOs defined under [Provider service contracts](#provider-service-contracts). Reviews maps external facts into its own model before admitting an observation.
- Workspace's app calls Reviews tools only when the Reviews module is selected. It joins catalog snapshots and review references by checkout repository ID, provider, organization, native repository ID and canonical request reference. A membership read failure keeps the catalog visible, reports review status separately and disables review actions until retry.
- Without Reviews, Workspace still supports setup, definitions, work item reports and Changes. The Repositories and Review pages explain that Reviews must be enabled; the gateway makes no Reviews catalog or membership call.
- `workspace_review_catalog` and the former `findings_*` pull request review tools are removed. Clients must call Reviews tools and use `reviewsAvailable` from Workspace entry responses. Existing `workspace_findings_list` and `workspace_flag_decide` remain Reviews-owned optional app adapters.
- SQL storage remains shared. Reviews verifies its review, repository membership and provider settings tables at startup. Workspace requires no pull request or retained-review tables.

| Verification | Contract coverage |
| --- | --- |
| [Review unit tests](tests/Epic.UnitTests/RepositoryPullRequestTests.cs) | Reviews-owned browsing and admission, provider errors, identity validation, cancellation and detail membership |
| [Review persistence tests](tests/Epic.ContractTests/RepositoryPullRequestPersistenceTests.cs) | Read-only catalog, retries, restart, concurrent admission, Finding observations, changed origins and organization isolation |
| [Provider tests](tests/Epic.ContractTests/PullRequestQueryServiceTests.cs) | Reviews package routing, missing or ambiguous providers and absence of pull request providers in Workspace |
| [Composition tests](tests/Epic.Architecture.Tests/CompositionTests.cs), [app tests](tests/Epic.Architecture.Tests/WorkspaceAppTests.cs) | Reviews alone, Workspace alone, mixed composition, optional app attachment, renamed permissions and exact tool ownership |
| [Project tests](tests/Epic.Architecture.Tests/PackageTests.cs), [layering tests](tests/Epic.Architecture.Tests/LayeringTests.cs), [domain tests](tests/Epic.Domain.Tests/BoundaryTests.cs) | New assembly identities, dependency direction and no review application code in Workspace |
| [Wire tests](tests/Epic.ContractTests/McpWireTests.cs), [Finding persistence tests](tests/Epic.ContractTests/ReviewsPersistenceTests.cs), [remote tests](tests/Epic.Domain.Tests/RepositoryRemoteTests.cs) | Standalone Reviews browsing and review workflow, unchanged business payloads, schema consistency and hosted identity mapping |
| [Gateway tests](src/web-app/tests/mcp-workspace-gateway.test.ts), [membership tests](src/web-app/tests/review-membership.test.ts) | Reviews tool routing, disabled-module behavior, cancellation and exact membership joins |
| [Recovery tests](tests/Epic.Architecture.Tests/RecoveryTests.cs) | Missing review tables block Reviews while Workspace and Index remain independent |

### Test execution contract

- A clean checkout with the documented prerequisites must support `dotnet test Epic.slnx` without a separate publish command or test-specific environment variables.
- Selecting a published-host test in the IDE must prepare the same packages as the command line, using the .NET host running the tests and the test assembly's build configuration.
- The [published package fixture](tests/Epic.Architecture.Tests/PublishedPackages.cs) calls the existing [publisher](scripts/Publish-Epic.ps1) once for production modules and once for fixture modules before the selected process tests run. PowerShell 7 must be available as `pwsh` on `PATH`.
- Each test process uses an isolated package directory under `artifacts/tests/packages-*` and deletes it when the collection finishes, so local deployments and earlier runs cannot supply stale packages.
- The suites below share one xUnit collection. They run sequentially because xUnit 2 shares collection fixtures across classes through that collection. Tests outside the collection do not publish packages.
- Package preparation failures must fail the selected tests and include the publisher output.
- Process tests provision isolated databases through the shared SQL migrator before starting the published host. Preparation must support concurrent callers and repeated runs. [Recovery tests](tests/Epic.Architecture.Tests/RecoveryTests.cs)
- Composition discovery, isolation and capabilities cover all four Reviews and Prompt Assistance combinations. Mixed-module checks also select Workspace and Index. Lifecycle and dependency-isolation fixtures use Reviews and Prompt Assistance. [Composition tests](tests/Epic.Architecture.Tests/CompositionTests.cs) [Package tests](tests/Epic.Architecture.Tests/PackageTests.cs)
- Use `dotnet test Epic.slnx --logger trx` for standard reports in each test project's `TestResults` directory. CI associates runs with the checked-out commit. The optional wrapper no longer writes source manifests or custom verification JSON.

| Suite | Behavior exercised against the prepared packages |
| --- | --- |
| [BehaviorTests](tests/Epic.Architecture.Tests/BehaviorTests.cs) | Authorization and transport behavior |
| [CancellationTests](tests/Epic.Architecture.Tests/CancellationTests.cs) | Cancellation, service disposal, and shutdown |
| [CompositionTests](tests/Epic.Architecture.Tests/CompositionTests.cs) | Module selection, discovery, and isolation |
| [IndexAppTests](tests/Epic.Architecture.Tests/IndexAppTests.cs) | Index app behavior and persisted sources |
| [PackageTests](tests/Epic.Architecture.Tests/PackageTests.cs) | Package integrity, dependency isolation, and startup failures |
| [RecoveryTests](tests/Epic.Architecture.Tests/RecoveryTests.cs) | Shared SQL preparation, persistence, and recovery |
| [RepositoryChangesTests](tests/Epic.Architecture.Tests/RepositoryChangesTests.cs) | Repository changes through the Workspace host |
| [WorkspaceAppTests](tests/Epic.Architecture.Tests/WorkspaceAppTests.cs) | Workspace app behavior and persisted edits |

- The storage contract test checks that an inaccessible database produces a classified failure without exposing the path. It uses a directory at the database path so it exercises the same failure on Windows and Linux. [Adapter tests](tests/Epic.ContractTests/AdapterTests.cs)
- The shutdown tests verify that an idle or busy host can stop and retain the stdio process exit code. [Cancellation tests](tests/Epic.Architecture.Tests/CancellationTests.cs)

### Publish a source-built host

To publish the host and its modules for a local MCP client:

```powershell
./scripts/Publish-Epic.ps1
```

The script writes to `artifacts/epic`. Its destination must be empty so that old module files cannot remain beside the new publish. It uses the SDK from `global.json`.

### Register a source-built host with Codex

The source-built host is a framework-dependent .NET application. Register it by launching `dotnet` with the absolute path to the published DLL:

```sh
codex mcp add epic-source --env MCP_MODULES=prompt-assistance -- dotnet /absolute/path/to/epic-mcp/artifacts/epic/Epic.Mcp.Host.dll
codex mcp list
```

Replace the example path with the absolute path on your machine. Restart or reload Codex if needed. To remove this registration, run `codex mcp remove epic-source`.

### Register with another MCP client

For clients that accept a command, arguments, and environment variables, the source-build configuration has this shape:

```json
{
  "command": "dotnet",
  "args": ["/absolute/path/to/epic-mcp/artifacts/epic/Epic.Mcp.Host.dll"],
  "env": {
    "MCP_MODULES": "prompt-assistance"
  }
}
```

This is a generic stdio configuration shape. MCP clients use different configuration formats, and this example has not been tested end to end with a named client. Configure the equivalent command, DLL argument, and environment variable using your client's documentation.

After registering a server, use the client to inspect its discovered tools and, for example, invoke `prompt_select_instruction` with a non-empty `prompt` such as `Explain this code`. The host source defines that tool and input. Client interoperability still needs a real client test.

### Module selection

Set `MCP_MODULES` to a comma-separated list of module IDs:

- `reviews`
- `index`
- `prompt-assistance`
- `workspace`

For example: `MCP_MODULES=prompt-assistance,reviews`. If the variable is unset or empty, the host loads the core host only. Unknown or malformed IDs cause startup to fail rather than silently selecting a different set of modules.

Reviews, Index, and Workspace use the shared SQLite database. Select `MCP_MODULES=index` with a prepared database to use the Index tools. Call `index_open` to open the standalone Index app in an MCP Apps client. Index uses workspace records already in the database to scope documents. Module API version 3 requires the host and all selected packages to come from the same build. The host supports `MCP_ALLOWED_ACTIONS` to restrict actions. An unset value allows actions from selected modules.

`open_work_item` returns a dossier template and evidence from the requested work item and its direct links. It offers the Index save steps when both `index.read` and `index.write` are available and authorized. Otherwise, it asks the agent to return the dossier in the conversation.

- The optional HTTP shell lists selected modules. Its action list contains only authorized actions backed by a registered HTTP handler.
- Workspace and Index remain available through their MCP tools. Posting their action IDs to `/api/actions/{action}` returns HTTP 404.
- [Composition tests](tests/Epic.Architecture.Tests/CompositionTests.cs) exercise every advertised HTTP action with Workspace and Index selected and verify MCP discovery for both modules.
- Select a workspace from the dropdown at the top right. Epic selects the only workspace automatically and asks you to choose when several exist. Repositories, pull request details, Findings and Flags stay within the selected workspace. Epic reads Findings and Flags in one committed snapshot, including records without a pull request. [Workspace app tests](tests/Epic.Architecture.Tests/WorkspaceAppTests.cs)
- Select `reviews,workspace` to register and review Flags. Use `workspace_catalog` to resolve the workspace and repository, then `flags_register` with a stable Flag ID. Supply available code excerpts, the chain of events, reproduction steps, any observed runs, verification and citations. Keep inferred steps distinct from observed results. Workspace alone shows an enable-Reviews message on the Review page. [Flag registration](src/Epic.Labs.Reviews/FlagTools.cs)
- Review severity uses Critical, High, Medium and Low. Flag registration defaults to Medium. New Finding and Flag evidence rejects severity labels outside the scale. Older labels outside the scale display as Medium, with their original evidence available for digest verification. [Severity](src/Epic.Labs.Reviews.Domain/Base/Severity.cs)
- The repository catalog receives active pull requests from its provider. Cards, search and repository filters retain those requests regardless of the provider's display status, including `open` or a missing status. [Repository filtering tests](src/web-app/tests/repository-reviews.test.ts)
- Workspace setup checks exact duplicate folder selections in the browser. The server applies the host path comparison rule before saving: case-sensitive paths on Linux and case-insensitive paths on Windows. [Setup comparison tests](tests/Epic.UnitTests/WorkspaceSetupTests.cs)
- **Open pull request** on a Finding uses the MCP host link API. If the host refuses, a selectable URL remains available. [Provider link](src/web-app/src/components/provider-link.tsx) [Gateway tests](src/web-app/tests/mcp-workspace-gateway.test.ts)
- Reduced motion disables the empty-state glow animation. [Workspace styles](src/web-app/src/index.css)
- **Changes** reads the selected workspace repository's local checkout. Git must be available to the host. **Working tree** keeps staged and unstaged changes separate, with untracked files under **Unstaged** and conflicts under **All**. A file can appear in both layers.
- Changed files use the MIT-licensed [ReUI Tree](https://reui.io/components/tree) so long paths can be browsed by folder. Each change layer has its own tree. Folders start expanded, sort before files and share common path segments. Arrow keys, Home and End move focus; Enter or Space opens a file's diff or toggles a folder. Folders leave the current diff selected. Status badges and rename origins stay visible, and full paths remain available on hover and in the diff. Untracked directory entries remain selectable so their existing status can be read. Git path casing and special characters are preserved. [Tree tests](src/web-app/tests/changed-file-tree.test.ts) [ReUI license](src/web-app/src/components/reui/LICENSE)
- **Main / master** compares committed HEAD with the common ancestor of the first locally available ref in this order: `origin/main`, `main`, `origin/master`, `master`. A missing main falls back to master. A missing base or common ancestor returns a clear error. **Previous commit** compares HEAD with its first parent; an initial commit has no previous commit. **Select commit** compares the chosen commit directly with HEAD, including differences on both sides. These modes exclude staged and unstaged edits. [Git comparison tests](tests/Epic.Architecture.Tests/RepositoryChangesTests.cs)
- The commit combobox lists up to 40 locally available commits and suggests matches by message or SHA as the user types. It supports pointer selection, arrow keys, Home, End, Enter, Escape and entering an available commit SHA. Search cancels stale requests and does not fetch remote history. Commit search and comparisons require `workspace.read` and a registered checkout in the selected workspace.
- The shared breadcrumb uses **Changes > repository name > current HEAD SHA**, shortened to eight characters in every comparison mode. Its links return to Working tree. A checkout without commits shows **No commits yet**. The file path stays in the diff panel. [Navigation and diff tests](src/web-app/tests/repository-changes.test.ts)
- The diff presents source lines, old and new line numbers and readable hunk labels. Git metadata such as `diff --git`, `index`, file markers and raw hunk headers stays out of the viewer. Source lines that resemble those markers retain their content. A rename without text changes has an explicit empty-text state. Binary files, conflicts and patches over 256 KiB or 4,000 lines retain their status messages.
- `repository_changes_list` returns `comparison` and the resolved selected `commit` alongside HEAD and base endpoints. Clients must pass those values to `repository_changes_patch`; this changes the patch tool contract. A changed HEAD, base or file membership rejects stale patch reads. `repository_commits_list` supplies scoped commit suggestions. [Gateway contract tests](src/web-app/tests/mcp-workspace-gateway.test.ts)
- **Refresh** rereads local state without fetching, staging or changing Git's index. The initial Workspace app remains below 1.19 MB with commit selection and the changed-file tree; Mermaid stays in a separate resource. [Published app tests](tests/Epic.Architecture.Tests/WorkspaceAppTests.cs)
- The repository overview shows each active pull request’s opener and provider description when supplied. Use **Review** in the card footer to retain the review in Reviews and open it in the Workspace app. Use **Open pull request** in the header menu to open the provider page. Linking a Finding to the pull request only records provider evidence. The review follows the provider repository and request reference. If the checkout changes to a different provider repository, select **Review** on the new request. The review and detail tools take an `identity` from the catalog, and numeric-only review links must be reopened from the repository page. [Pull request persistence tests](tests/Epic.ContractTests/RepositoryPullRequestPersistenceTests.cs)
- Pull request detail uses the Finding overview tab style for **Overview**, **Files changed**, and **Commits**. Files and commits show their counts in the tab labels. Overview renders the provider description as sanitized Markdown using the same component as Index. [Shared Markdown component](src/web-ui/components/markdown.tsx)
- **Files changed** uses the original path when Azure DevOps omits a file's current path. Entries without either path cannot identify a file and are omitted. [Adapter tests](tests/Epic.UnitTests/AdoPullRequestTests.cs)
- The Workspace MCP view ships as one HTML resource. Its 1,150,000-byte budget keeps the startup payload bounded with the Markdown renderer included. [Workspace app tests](tests/Epic.Architecture.Tests/WorkspaceAppTests.cs)
- The pull request detail shows a chat icon and the number of comments above the observed UTC time. The count includes individual comments and replies across all Azure DevOps thread statuses and excludes deleted comments and system messages. The label reads `0 comments` when the pull request has none and `1 comment` when it has one. [Azure DevOps threads](https://learn.microsoft.com/en-us/rest/api/azure/devops/git/pull-request-threads/list?view=azure-devops-rest-7.1) [Adapter tests](tests/Epic.UnitTests/AdoPullRequestTests.cs)
- Switch workspaces with the dropdown in the first breadcrumb. Each choice opens that workspace's **Dashboard**. The **Indexes** navigation lists **Dashboard** and the selected workspace's indexes. Dashboard shows all their dossiers, grouped by index. Selecting an index shows its dossiers. Search works within the displayed indexes. Inside a dossier, the index breadcrumb returns to its index and the Silkscreen Epic wordmark returns to Dashboard. The workspace dropdown is also available in dossier, source and editor views. It is disabled while the current operation is saving or uploading. The headers share a row with the breadcrumbs. The theme switch sits immediately to the right of **Edit dossier**. **Main overview** shows the upload box beside the description and executive summary, or above them on narrow screens. Authored Markdown follows below. **Activity log** lists saved changes, including parent changes, newest first. Older revisions without timestamps show **Time not recorded**. [Index layout](src/index-web/src/index-layout.tsx) [Dossier reader](src/index-web/src/dossier-reader.tsx) [Index navigation tests](src/index-web/tests/index-navigation.test.ts)
- Fenced `mermaid` blocks render as inline SVG with a transparent background in Index documents and dossier pages. Default diagram colors follow the reader's light or dark theme. Open **Diagram source** to read the original fence. If rendering fails, Index displays the source and continues to render the rest of the page. The preview loads the pinned renderer from the Index module without an external request.
- Index opens HTTP and HTTPS links through the MCP host. Fragment links retain in-document navigation. Unsupported destinations cannot navigate the reader, and host failures leave a selectable URL. Markdown remains sanitized before rendering. [Link validation tests](src/index-web/tests/markdown-links.test.ts) [Host gateway tests](src/index-web/tests/gateway.test.ts)
- Use **Create dossier** in its owning index and write an executive summary. **Topics** is separate from **Dossier** and lists the dossier's pages. Search the navigation to find entries by title. Page matches show their ancestors so you can locate them in the hierarchy. Select a parent title to open its overview with a clickable table of contents, the saved dossier's attached sources and any authored Markdown. Use its chevron to expand or collapse its children. Source metadata includes the filename, size in bytes, SHA-256 digest and any catalog title, folder and description. **Create page** starts a child of the selected page, or a top-level page from the overview. In the editor, choose a parent and order pages within that group. Removing a parent moves its direct children up one level. The dossier rejects cycles and parents outside its pages. Add an executive summary to an older dossier when saving edits or uploading its first source. [Index dossier editor](src/index-web/src/dossier-editor.tsx) [Hierarchy and persistence tests](tests/Epic.Architecture.Tests/IndexAppTests.cs)
- To reuse a workspace across visits, pass a stable `projectKey` to `index_open` or set `EPIC_PROJECT_KEY` for a host configured for one project. Use the same key across clients that should share the link. From the desired workspace, choose **Link project to this workspace**. Index opens there on later visits and still lets you browse other workspaces. Choosing a different workspace and linking it replaces the preference. [Project workspace tests](tests/Epic.Architecture.Tests/IndexAppTests.cs)
- Open **Uploads & sources** to read attached files. Upload from there or from **Main overview**. Drop one or more Markdown files on **Upload documents** to start uploading immediately to **Dossier sources**. Click the tile to browse for files and choose a folder. Each file and its attachment commit together in a new dossier revision. If the dossier has no summary, enter it in the upload form and Epic saves it with the first file. The default folder is created on demand in the owning index. The editor can also attach existing raw files from that index. [Index app tests](tests/Epic.Architecture.Tests/IndexAppTests.cs)
- A saved dossier revision pins its executive summary, main page, subpage order and parent relationships, cited statement revisions and source selections. Omit `parentPageId` for a top-level page. Save with the expected current revision and a fresh revision ID. Reuse that ID for an identical retry. A stale edit returns a conflict. Pinned pages and uploads stay readable in older revisions. [Index app tests](tests/Epic.Architecture.Tests/IndexAppTests.cs)
- Use `index_dossier_list` and `index_dossier_read` to find a subject and read its main page with the navigation map. Use its revision ID with `index_dossier_page_read` and `index_dossier_source_read` to retrieve a single page or original upload. `index_dossier_save` requires `index.write`. Reads require `index.read`. [Dossier tools](src/Epic.Labs.Index/DossierTools.cs)
- Call `index_open` only when the user explicitly requests the native Index app. It is the only Index tool that advertises a UI resource and thread entrypoint. Catalog reads, index and folder creation, uploads, and dossier reads and changes return data directly. The open app calls those same data tools through the MCP bridge. [Index tool registration](src/Epic.Labs.Index/IndexToolSurface.cs) [Index app tests](tests/Epic.Architecture.Tests/IndexAppTests.cs) [Work item Index tests](tests/Epic.ContractTests/WorkItemIndexTests.cs)
- Index requires the `AddIndexProjectWorkspaceAndPageHierarchy` schema. Prepare an existing database with EF Core tooling before running the updated Index module. Existing dossier pages start at the top level. [Database setup](#database-setup)
- Index gives each document an eight-character lowercase Crockford Base32 identity within its index and retains the original upload filename as metadata. Markdown bytes live in SQLite, so the domain identity does not define a storage filename. [Document identity tests](tests/Epic.Domain.Tests/KnowledgeIndexTests.cs) [Index storage](src/Epic.Labs.Index/IndexStore.cs)
- Index validates uploads and summaries before persistence. A duplicate index, folder, or filename produces a conflict. A failed upload leaves neither metadata nor payload bytes. Completing the same summary request again returns the committed result. [Index application tests](tests/Epic.Architecture.Tests/IndexAppTests.cs)
- Reviews composes its pull request provider router, Azure DevOps adapter and Git origin reader. Workspace supplies Azure DevOps work item reports. Either module can be selected independently. [Workspace package](src/Epic.Workspace.Package/WorkspacePackage.cs) [Reviews package](src/Epic.Reviews.Package/ReviewsPackage.cs)
- Reviews accepts and returns pull request observations through a dedicated MCP payload. The server derives `reference` from the submitted number or external reference. Hosted links store the provider-resolved repository identity alongside the opaque locator. Reviews checks the resolved identity against the PR target. Existing hosted links without a resolved identity need to be relinked before registering PR-linked Findings. [Findings wire tests](tests/Epic.ContractTests/McpWireTests.cs) [Persistence tests](tests/Epic.ContractTests/ReviewsPersistenceTests.cs)
- Azure DevOps PR observations use the same lowercase `https://dev.azure.com/<organization>` key for HTTPS, SSH, and legacy clone URLs. API requests and browser links still use the checkout's provider address. Existing PR rows with legacy or mixed-case keys retain those keys. [Adapter tests](tests/Epic.UnitTests/AdoPullRequestTests.cs)
- The Findings list, preview, and detail use the designated primary code excerpt when supplied. [Evidence tests](src/web-app/tests/findings.test.ts)
- Work item and test-case reports retain the same headings, field order, tables and CRLF output across the standalone and related-item rendering paths. [Report regression tests](tests/Epic.UnitTests/AdoWorkItemTests.cs)
- Optional authored evidence uses the public C# type `EvidencePayload`. This replaces `EvidencePayloadV1` and breaks references to that type name. The explicit `EvidenceSchemaVersion` field and JSON property names remain unchanged. [Evidence contract](src/Epic.Labs.Reviews/EvidencePayload.cs) [Wire tests](tests/Epic.ContractTests/McpWireTests.cs)

### Database setup

From the repository root, provision an absolute database path and pass the same `EPIC_DATABASE` value to the MCP host.

```powershell
$env:EPIC_DATABASE = Join-Path $PWD 'artifacts/epic.db'
dotnet tool restore
dotnet ef database update --project src/Epic.Infra.Sql -- $env:EPIC_DATABASE
```

Run the pinned EF Core tool from the same source revision as the server. It prepares the complete shared schema. Release bundles contain no database command, so provisioning requires the source checkout and SDK. At startup, each selected feature checks the migrations and tables it needs. Index also checks the shared workspace catalog because documents need a registered destination. A missing Index table blocks Index readiness. With Index disabled, Reviews and Workspace can still start when their own schema is valid. If no path is set, EF Core tooling and the host use the Epic database under the user's local application data directory. [Readiness tests](tests/Epic.Architecture.Tests/RecoveryTests.cs)

The EF Core migrations preserve retained reviews and Finding links during the identity upgrade. Databases from before explicit review tracking retain their observations and Finding links. Select **Review** for any request that only has an observation. [Upgrade tests](tests/Epic.ContractTests/RepositoryPullRequestPersistenceTests.cs)

### What has and has not been verified

The repository source defines the installer targets, release asset names, installation paths, checksum checks, and stdio host configuration. PR checks for the release-bundle change run the packaged host's MCP initialization and tool-discovery smoke test on Windows x64, Linux x64, and macOS ARM64.

Those checks do not exercise public release publication, public downloads, installation on a user's machine, Codex registration, or another MCP client's configuration and tool call. The source-build client examples above also have not been tested end to end. Do not treat `codex mcp list` alone as proof that the server started successfully.

## TypeScript apps

The browser launchers connect to the published MCP host. Publish the host and [prepare the database](#database-setup) first. Run the commands for the app you want from the repository root.

```powershell
npm --prefix src/web-app ci
node ./src/web-app/start-workspace.mjs ./artifacts/epic/Epic.Mcp.Host.dll
```

```powershell
npm --prefix src/index-web ci
node ./src/index-web/start-index.mjs ./artifacts/epic/Epic.Mcp.Host.dll
```

Open the local URL printed by the launcher. The Index launcher loads the Index module on its own.

### Pull request retrieval

- Selecting Review opens the pull request page immediately so provider latency has visible feedback. Keep the selected title, repository and reference above a page skeleton until review retention and detail retrieval finish.
- Use a labeled loading status and decorative placeholders for the description, files, commits, reviewers and checks. Respect reduced motion for skeletons and spinners. Do not imply measured progress when the provider supplies none.
- Retain an external request only after an explicit Review selection. Local reviews and direct detail navigation stay read-only. Use the provider identity returned by retention for the detail read.
- Keep Repositories available during retrieval. Pass cancellation through both requests and do not start a detail read after navigation cancels retention. A completed retention can remain stored after cancellation.
- Surface retrieval failures with Try again and Back to repositories so a failed provider call does not leave a permanent loader.

### Sources

- [Pull request loading flow](src/web-app/src/lib/pull-request-loading.ts)
- [Retrieval contract tests](src/web-app/tests/pull-request-loading.test.ts)
- [MCP gateway contract tests](src/web-app/tests/mcp-workspace-gateway.test.ts)
