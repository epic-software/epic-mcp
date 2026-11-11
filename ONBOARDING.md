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
- `dotnet test tests/Epic.Domain.Tests` exercises all three domain projects without running npm.

### Domain ownership contract

- Findings owns its aggregates, Flags, Notes, revisions and evidence in `Epic.Labs.Findings.Domain`. Keeping these types out of `Epic.Domain` prevents the shared model from owning a module's lifecycle.
- `Epic.Domain` retains settings, workspace repositories and provider pull request observations because Workspace and provider adapters use them independently of Findings.
- `Epic.Domain`, `Epic.Labs.Findings.Domain` and `Epic.Labs.Index.Domain` reference only framework assemblies. None references another domain project, a module, persistence or transport. [Domain boundary tests](tests/Epic.Domain.Tests/BoundaryTests.cs)
- Findings references its domain directly. Shared SQL references both the shared domain and the Findings domain because it maps both models. Provider ports keep their reference to the shared domain. [Project dependency tests](tests/Epic.Architecture.Tests/PackageTests.cs)
- This breaks C# references to the moved `Epic.Domain.Reviews` types. Their namespace is now `Epic.Labs.Findings.Domain`, with the existing `Base`, `Code`, `Flag` and `Verification` subnamespaces. The shared `Epic.Domain.Reviews.PullRequest` types retain their names.
- SQL table mappings retain their schema. The current EF model snapshot uses the new type names; historical migration metadata describes the model at each migration. [Schema and persistence tests](tests/Epic.ContractTests/FindingsPersistenceTests.cs)

### Test execution contract

- A clean checkout with the documented prerequisites must support `dotnet test Epic.slnx` without a separate publish command or test-specific environment variables.
- Selecting a published-host test in the IDE must prepare the same packages as the command line, using the .NET host running the tests and the test assembly's build configuration.
- The [published package fixture](tests/Epic.Architecture.Tests/PublishedPackages.cs) calls the existing [publisher](scripts/Publish-Epic.ps1) once for production modules and once for fixture modules before the selected process tests run. PowerShell 7 must be available as `pwsh` on `PATH`.
- Each test process uses an isolated package directory under `artifacts/tests/packages-*` and deletes it when the collection finishes, so local deployments and earlier runs cannot supply stale packages.
- The suites below share one xUnit collection. They run sequentially because xUnit 2 shares collection fixtures across classes through that collection. Tests outside the collection do not publish packages.
- Package preparation failures must fail the selected tests and include the publisher output.
- Process tests provision isolated databases through the shared SQL migrator before starting the published host. Preparation must support concurrent callers and repeated runs. [Recovery tests](tests/Epic.Architecture.Tests/RecoveryTests.cs)
- Composition discovery, isolation and capabilities cover all four Findings and Prompt Assistance combinations. Mixed-module checks also select Workspace and Index. Lifecycle and dependency-isolation fixtures use Findings and Prompt Assistance. [Composition tests](tests/Epic.Architecture.Tests/CompositionTests.cs) [Package tests](tests/Epic.Architecture.Tests/PackageTests.cs)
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

- `findings`
- `index`
- `prompt-assistance`
- `workspace`

For example: `MCP_MODULES=findings,prompt-assistance`. If the variable is unset or empty, the host loads the core host only. Unknown or malformed IDs cause startup to fail rather than silently selecting a different set of modules.

Findings, Index, and Workspace use the shared SQLite database. Select `MCP_MODULES=index` with a prepared database to use the Index tools. Call `index_open` to open the standalone Index app in an MCP Apps client. Index uses workspace records already in the database to scope documents. Module API version 3 requires the host and all selected packages to come from the same build. The host supports `MCP_ALLOWED_ACTIONS` to restrict actions. An unset value allows actions from selected modules.

`open_work_item` returns a dossier template and evidence from the requested work item and its direct links. It offers the Index save steps when both `index.read` and `index.write` are available and authorized. Otherwise, it asks the agent to return the dossier in the conversation.

- The optional HTTP shell lists selected modules. Its action list contains only authorized actions backed by a registered HTTP handler.
- Workspace and Index remain available through their MCP tools. Posting their action IDs to `/api/actions/{action}` returns HTTP 404.
- [Composition tests](tests/Epic.Architecture.Tests/CompositionTests.cs) exercise every advertised HTTP action with Workspace and Index selected and verify MCP discovery for both modules.
- Select a workspace from the dropdown at the top right. Epic selects the only workspace automatically and asks you to choose when several exist. Repositories, pull request details, Findings and Flags stay within the selected workspace. Epic reads Findings and Flags in one committed snapshot, including records without a pull request. [Workspace app tests](tests/Epic.Architecture.Tests/WorkspaceAppTests.cs)
- Select `workspace,findings` to register and review Flags. Use `workspace_catalog` to resolve the workspace and repository, then `flags_register` with a stable Flag ID. Supply available code excerpts, the chain of events, reproduction steps, any observed runs, verification and citations. Keep inferred steps distinct from observed results. Workspace alone shows an enable-Findings message on the Review page. [Flag registration](src/Epic.Labs.Findings/FlagTools.cs)
- Review severity uses Critical, High, Medium and Low. Flag registration defaults to Medium. New Finding and Flag evidence rejects severity labels outside the scale. Older labels outside the scale display as Medium, with their original evidence available for digest verification. [Severity](src/Epic.Labs.Findings.Domain/Base/Severity.cs)
- The repository catalog receives active pull requests from its provider. Cards, search and repository filters retain those requests regardless of the provider's display status, including `open` or a missing status. [Repository filtering tests](src/web-app/tests/repository-reviews.test.ts)
- Workspace setup checks exact duplicate folder selections in the browser. The server applies the host path comparison rule before saving: case-sensitive paths on Linux and case-insensitive paths on Windows. [Setup comparison tests](tests/Epic.UnitTests/WorkspaceSetupTests.cs)
- **Open pull request** on a Finding uses the MCP host link API. If the host refuses, a selectable URL remains available. [Provider link](src/web-app/src/components/provider-link.tsx) [Gateway tests](src/web-app/tests/mcp-workspace-gateway.test.ts)
- Reduced motion disables the empty-state glow animation. [Workspace styles](src/web-app/src/index.css)
- **Changes** shows the selected workspace repository's local Git checkout. Git must be available to the Epic host. **Working tree** separates staged changes from unstaged edits and shows untracked files under **Unstaged**. A file can appear in both groups. Conflicts appear under **All**. **Against main** shows committed file changes since the common ancestor with locally known `origin/main`, or local `main` if there is no `origin/main` ref. Select a file for its patch. Binary files, conflicts, and patches over 256 KiB or 4,000 lines have a status in the viewer. **Refresh** reads the checkout again without fetching or staging files. [Repository changes tests](tests/Epic.Architecture.Tests/RepositoryChangesTests.cs)
- The repository overview shows each active pull request’s opener and provider description when supplied. Use **Review** in the card footer to retain and open the Workspace review. Use **Open pull request** in the header menu to open the provider page. Linking a Finding to the pull request only records provider evidence. The review follows the provider repository and request reference. If the checkout changes to a different provider repository, select **Review** on the new request. The review and detail tools take an `identity` from the catalog, and numeric-only review links must be reopened from the repository page. [Pull request persistence tests](tests/Epic.ContractTests/RepositoryPullRequestPersistenceTests.cs)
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
- The bundled Workspace package routes pull request reads by the checkout's Git origin. It uses Azure DevOps for numeric work item IDs. Register additional providers in the package composition and supply provider links through the review contracts. [Workspace package](src/Epic.Workspace.Package/WorkspacePackage.cs)
- Findings accepts and returns pull request observations through a dedicated MCP payload. The server derives `reference` from the submitted number or external reference. Hosted links store the provider-resolved repository identity alongside the opaque locator. Findings checks the resolved identity against the PR target. Existing hosted links without a resolved identity need to be relinked before registering PR-linked Findings. [Findings wire tests](tests/Epic.ContractTests/McpWireTests.cs) [Persistence tests](tests/Epic.ContractTests/FindingsPersistenceTests.cs)
- Azure DevOps PR observations use the same lowercase `https://dev.azure.com/<organization>` key for HTTPS, SSH, and legacy clone URLs. API requests and browser links still use the checkout's provider address. Existing PR rows with legacy or mixed-case keys retain those keys. [Adapter tests](tests/Epic.UnitTests/AdoPullRequestTests.cs)
- The Findings list, preview, and detail use the designated primary code excerpt when supplied. [Evidence tests](src/web-app/tests/findings.test.ts)
- Work item and test-case reports retain the same headings, field order, tables and CRLF output across the standalone and related-item rendering paths. [Report regression tests](tests/Epic.UnitTests/AdoWorkItemTests.cs)
- Optional authored evidence uses the public C# type `EvidencePayload`. This replaces `EvidencePayloadV1` and breaks references to that type name. The explicit `EvidenceSchemaVersion` field and JSON property names remain unchanged. [Evidence contract](src/Epic.Labs.Findings/EvidencePayload.cs) [Wire tests](tests/Epic.ContractTests/McpWireTests.cs)

### Database setup

From the repository root, provision an absolute database path and pass the same `EPIC_DATABASE` value to the MCP host.

```powershell
$env:EPIC_DATABASE = Join-Path $PWD 'artifacts/epic.db'
dotnet tool restore
dotnet ef database update --project src/Epic.Infra.Sql -- $env:EPIC_DATABASE
```

Run the pinned EF Core tool from the same source revision as the server. It prepares the complete shared schema. Release bundles contain no database command, so provisioning requires the source checkout and SDK. At startup, each selected feature checks the migrations and tables it needs. Index also checks the shared workspace catalog because documents need a registered destination. A missing Index table blocks Index readiness. With Index disabled, Findings and Workspace can still start when their own schema is valid. If no path is set, EF Core tooling and the host use the Epic database under the user's local application data directory. [Readiness tests](tests/Epic.Architecture.Tests/RecoveryTests.cs)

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
