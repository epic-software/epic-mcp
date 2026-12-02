# Epic MCP onboarding

Connect Epic to your MCP client, then create a workspace for your local repositories.

Release installation includes database preparation. Contributors use one command surface for source setup and updates.

## Build from source

You need:

- Git.
- The exact .NET SDK pinned in [global.json](global.json).
- PowerShell 7 or later, available as `pwsh`.
- Node.js 24 or later.

Run these commands in PowerShell:

```powershell
git clone https://github.com/epic-software/epic-mcp.git
cd epic-mcp
./epic.ps1 doctor
./epic.ps1 setup -Register
```

Setup publishes a fresh build, prepares a database copy, verifies Workspace, Reviews and Index over stdio, then selects it and registers `epic` with Codex. Omit `-Register` to print the registration command for inspection. Use `-Database <absolute-path>` to choose a database. Stop clients before repeating setup or updating. See [the command guide](scripts/README.md).

## Database setup

Setup and release installation prepare the database. To prepare one explicitly with an existing source publish:

```powershell
./epic.ps1 database -Build artifacts/epic -Database "$PWD/artifacts/epic.db"
```

Pass the same absolute `EPIC_DATABASE` path to the client. The default is the per-user `Epic/epic.db` path. Stop clients and back up before direct database preparation. `setup` and `update` prepare a copy and retain the previous database during activation.

The migration history starts at one consolidated baseline. Preparation moves a database that holds the complete earlier history onto it. A database that is further behind must first be prepared with the last build before the consolidation. See [superseded history checks](tests/Epic.ContractTests/SupersededHistoryTests.cs).

Upload callers must supply `uploadId` and retain it for an identical retry. See [upload replay checks](tests/Epic.ContractTests/IndexUploadTests.cs).

## Connect your MCP client

`setup -Register` configures Codex. For manual registration of a publish at `artifacts/epic`, run this after database setup:

```powershell
$env:EPIC_DATABASE = Join-Path $PWD 'artifacts/epic.db'
codex mcp add epic --env "EPIC_DATABASE=$env:EPIC_DATABASE" --env MCP_MODULES=reviews,index,workspace-catalog -- dotnet "$PWD/artifacts/epic/Epic.Mcp.Host.dll"
codex mcp list
```

For another local stdio client, use:

| Setting | Value |
| --- | --- |
| Command | `dotnet` |
| Arguments | Absolute path to `artifacts/epic/Epic.Mcp.Host.dll` |
| Environment | `EPIC_DATABASE` as above; `MCP_MODULES` from the table below |

Set `EPIC_DATABASE` to the prepared path before using that manual command. Restart your client. Source clients registered by setup use a stable named launcher. Run `./epic.ps1 update -Name epic` after stopping clients to publish, verify and select another source build.

Choose **Open Epic** or call `epic_open` to open the app. You can request a view with `module: "workspace"`, `module: "index"` or `module: "designer"`. An MCP Apps client is required to display the view. Other clients receive a text result and can still use the data tools. Existing `index_open` calls still open the legacy Index view. See [app display checks](tests/Epic.Process.Tests/AppDisplayTests.cs).

## Workspace links

- [Workspace context link checks](tests/Epic.ContractTests/WorkspaceContextTests.cs) cover project defaults and thread overrides.
- Open or resume uses `epic_open` with the Workspace module. Creating a new workspace uses `create_workspace`.
- Choosing a workspace links the current chat and establishes its project's default when none exists. Turn on **Settings > Workspace linking > Ask before linking a workspace to a chat or project** to review each link first. The saved setting applies to this Epic installation.
- Host adapters pass stable `context` identities or the `epic/context` request metadata envelope. Project IDs are required for project inheritance; Epic does not infer them from display names.
- For a browser integration, set `EPIC_WORKSPACE_CONTEXT` to a JSON object with `authority`, `threadId` and `projectId` before starting the Workspace launcher.

## Create your first workspace

1. Ask your client: **Create an Epic workspace**. The client needs MCP Apps support to display the setup form.
2. Name the workspace, select your local repository folders and choose **Launch workspace**.
3. Open **Changes** to inspect local edits, **Repositories** to select a pull request for review, or ask to **open Epic Index** to store documents.

Local changes need Git on the host. Hosted pull requests need the provider credentials below. If your client cannot display MCP Apps, use the [browser launchers](#typescript-apps).

## Module selection

Set `MCP_MODULES` to a comma-separated list. The registration above enables every optional module except `designer`. Add it to the list to use Designer.

| Module | Purpose |
| --- | --- |
| `workspace` | Workspace setup, repository registration, local changes and Azure DevOps work item reports. Always loaded. |
| `reviews` | Pull request reviews, Findings and Flags. Requires `workspace-catalog`. |
| `index` | Knowledge indexes, documents and dossiers. |
| `workspace-catalog` | Published workspace and repository discovery through `workspace_catalog`. |
| `designer` | Context definitions, scenarios and process flows, step requirements, implementation evidence from hosted Git and work item links. |

An unset `MCP_MODULES` opens Workspace. Set it to `index` or `designer` to open that view directly. Workspace still loads as a backend dependency. The installer profile `reviews,index,workspace-catalog` offers Workspace and Index because Reviews uses the Workspace view. Add `workspace-catalog` when selecting Reviews.

With multiple views, Open Epic shows a switcher. It opens the requested view if enabled, then tries `MCP_DEFAULT_MODULE`, and otherwise opens the first view in the configured order. An empty selection or a catalog-only selection shows instructions to enable a view. See [module boundary checks](tests/Epic.Process.Tests/WorkspaceCatalogModuleTests.cs) for catalog ownership and permission changes.

All modules ship in one flat release. Configuration selects active features; modules are not installed independently. `MCP_MODULE_ROOT` is unsupported. Apply database migrations before starting an updated release. See [module composition checks](tests/Epic.Process.Tests/CompositionTests.cs) and [dependency rules](tests/Epic.Architecture.Tests/LayeringTests.cs).

## Provider credentials

Configure only the provider you use. Make its token available to the Epic server process through your client's environment settings, or start the client from the terminal where you set it. Restart the client after changes. Keep tokens out of repository files.

### Azure DevOps personal access token

Create an organization-scoped PAT under **User settings > Personal access tokens > New Token**. Grant **Work Items (Read)** for work item reports and **Code (Read)** for pull requests. Comment writes need **Code (Read & write)**. See [Microsoft's PAT setup](https://learn.microsoft.com/en-us/azure/devops/organizations/accounts/use-personal-access-tokens-to-authenticate?view=azure-devops).

```powershell
$env:EPIC_ADO_PAT = '<your-pat>'
```

In Bash or Zsh, use `export EPIC_ADO_PAT='<your-pat>'`.

Set your organization URL, `https://dev.azure.com/<organization>`, under **Settings > Azure DevOps** in Workspace before fetching work items. Each selected owner publishes its configuration specification to the database; saved JSON values remain separate. See [configuration boundary checks](tests/Epic.Architecture.Tests/ConfigurationBoundaryTests.cs).

### GitHub connector

Create a [GitHub token](https://docs.github.com/en/authentication/keeping-your-account-and-data-secure/managing-your-personal-access-tokens) with access to the repositories you want to review. It needs read access to pull requests, contents, commit statuses and checks. Comment writes need pull request write access. Opening an issue from a Finding needs issue write access.

```powershell
$env:EPIC_GITHUB_TOKEN = '<your-token>'
```

In Bash or Zsh, use `export EPIC_GITHUB_TOKEN='<your-token>'`.

MCP client `env` entries apply to the server process, but their values remain plain text in the client configuration. An external Windows launcher can load a token encrypted for the current user and pass it only to Epic. Source updates accept a wrapper whose last three arguments are the current trace launcher, .NET executable and named build selection. Candidate checks unwrap it without reading the credential.

Reviews selects the provider from each repository's Git origin. GitHub support covers `github.com`; GitHub Enterprise is unsupported.

### Provider credential scopes

Workspace owns the provider connections and reads hosted repositories and Azure Boards work items through them, by a locator the caller supplies and not by a local checkout. Designer is the module that uses those reads today. A token is therefore sent only to a provider endpoint you approve for a workspace. Set `EPIC_PROVIDER_CREDENTIAL_SCOPES` to a comma-separated list of `workspace-id=endpoint` entries:

```powershell
$env:EPIC_PROVIDER_CREDENTIAL_SCOPES = '<workspace-id>=https://github.com,<workspace-id>=https://dev.azure.com/<organization>'
```

The endpoint is `https://github.com` or an Azure DevOps Services organization. The workspace ID is the one `designer_workspace_list` returns. An approved GitHub endpoint gets `EPIC_GITHUB_TOKEN` and an approved Azure DevOps endpoint gets `EPIC_ADO_PAT`, so an approval covers every repository that token can read. The host does not start with an entry in another form, whichever modules are selected. The host log then names the variable and the position of the entry, never its value.

Without an approval the reads are anonymous, so Designer sees public repositories only. A private repository then looks the same as one that does not exist. A provider that refuses an approved token, with 401 or 403, is reported as unavailable evidence. Every failed provider read is written to the host log with the provider host, the route and the status. See [credential scope checks](tests/Epic.ContractTests/DesignerProviderTests.cs).

## Release bundles

When public releases are available, use the [install commands in the README](README.md#install). CI builds Windows x64 and Linux x64 bundles with the .NET runtime included.

The installer prepares the database with the migration executable from that release. Register the installed executable using its printed command, which includes `EPIC_DATABASE` and all optional modules. No checkout, SDK or EF tooling is required.

Run the installer again to update. Stop clients using Epic first. Database and activation failures preserve the prior installation; successful updates retain a database backup. See [recovery limits](scripts/README.md#update-guarantees-and-recovery). To remove it, unregister the server and delete its installation directory. The database is stored separately.

### Internal macOS check for Stan

For [issue #23](https://github.com/epic-software/epic-mcp/issues/23), download the `stan-macos-arm64-<commit>-<attempt>` artifact from a successful **Stan macOS arm64 install check** run and unpack the outer ZIP. Use the run for the agreed commit. The inner archive contains its own .NET runtime and targets Apple Silicon. The artifact requires repository access and expires after 14 days.

On the Mac, open a terminal in the directory containing the inner archive and checksum.

```sh
(
  set -e
  sw_vers
  uname -m
  test "$(uname -m)" = arm64
  shasum -a 256 -c epic-osx-arm64.tar.gz.sha256
  mkdir -p "$HOME/.local/share/epic-mcp"
  install_dir=$(mktemp -d "$HOME/.local/share/epic-mcp/stan.XXXXXX")
  tar -xzf epic-osx-arm64.tar.gz -C "$install_dir"
  test -x "$install_dir/Epic.Mcp.Host"
  test -x "$install_dir/Epic.Database.Migrations"
  "$install_dir/Epic.Database.Migrations" prepare "$install_dir/stan.db"
  codex mcp add epic-stan --env "EPIC_DATABASE=$install_dir/stan.db" \
    --env MCP_MODULES=reviews,index,workspace-catalog -- "$install_dir/Epic.Mcp.Host"
)
```

In a new Codex session, ask Epic to call `workspace_catalog` and report the result. Record the commit, macOS version, architecture, install steps and any error text in #23. Include the original failed installation method and error if available.

This internal package has no Apple Developer ID signature or notarization. The checksum verifies the archive bytes. If macOS blocks the downloaded executable, record the exact Gatekeeper message.

The workflow checks the extracted package on GitHub's Apple Silicon runner. The job has a 25-minute execution limit once assigned, and runner availability governs queue time. If the runner is unavailable, check out the agreed commit on an Apple Silicon Mac, install the [source prerequisites](#build-from-source), run `npm ci --prefix src/index-app` and then run `pwsh -File ./epic.ps1 publish -Runtime osx-arm64 -SelfContained -Output artifacts/stan-local`. Run `node scripts/release/smoke-package.mjs artifacts/stan-local` for a native smoke result. Use the absolute path of `artifacts/stan-local` as `install_dir` in the database preparation and client registration commands above. Record that the source-build route was used.

## TypeScript apps

To use Workspace, Index or Designer in a browser, publish the host and prepare the database first. From that same PowerShell session, run one launcher:

```powershell
./epic.ps1 workspace
```

```powershell
./epic.ps1 index
```

```powershell
./epic.ps1 designer
```

Open the local URL printed by the launcher, including its `key`. The key changes on every launch and the host page refuses requests without it, so another local process or user cannot fetch the page and use your session. The Workspace launcher enables Reviews and WorkspaceCatalog by default. The Index launcher enables Index.

The launcher serves its host page on one loopback port and the app view on a second one, so the app runs on its own origin and cannot reach the host page. Browsers that refuse frames without an origin, such as the browser pane of the Claude desktop app, can therefore show it. Set `EPIC_BROWSER_PORT` to pin the host page's port; the view port stays dynamic.

The browser launchers currently forward `EPIC_ADO_PAT` but omit `EPIC_GITHUB_TOKEN`. Use an MCP client configured with the GitHub token for GitHub reviews.

## Test execution contract

Contributor checks live in [Build and test](README.md#build-and-test). `dotnet test` and `./epic.ps1 test` run the default .NET suite. Use `./epic.ps1 test -Suite integration` to prepare packages and exercise published hosts, or `-Suite all` for every repository check. The [test execution contract](tests/README.md) owns suite boundaries, prepared-package requirements, IDE execution and artifact paths.

## Sources

- [Command guide](scripts/README.md)
- [Publisher](scripts/build/Publish-Epic.ps1)
- [Database path configuration](src/Epic.Infra.Sqlite/EpicDatabase.cs)
- [Module selection](src/Epic.Mcp.Host/ModuleSelection.cs)
- [Browser launcher](scripts/browser/start-mcp-app.mjs)
- [Owner persistence checks](tests/Epic.ContractTests/ModulePersistenceBoundaryTests.cs)
