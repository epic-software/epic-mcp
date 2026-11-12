# Epic MCP onboarding

Connect Epic to your MCP client, then create a workspace for your local repositories.

Setup currently requires a source checkout and the pinned .NET SDK, even with a release bundle, because database provisioning is not bundled.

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
./scripts/Publish-Epic.ps1
```

The script builds the web apps and publishes Epic to `artifacts/epic`. The output directory must be empty. Run the remaining commands from the repository root.

## Database setup

Every Epic host needs a prepared database. Create one before connecting your client:

```powershell
$env:EPIC_DATABASE = Join-Path $PWD 'artifacts/epic.db'
dotnet tool restore
dotnet ef database update --project src/Epic.Database.Migrations -- $env:EPIC_DATABASE
```

Pass this same absolute `EPIC_DATABASE` path to the client. When upgrading, run the database command from the same source revision as the host.

## Connect your MCP client

For Codex, run this after database setup:

```powershell
codex mcp add epic --env "EPIC_DATABASE=$env:EPIC_DATABASE" --env MCP_MODULES=reviews,index,workspace-catalog,domain-driven-design -- dotnet "$PWD/artifacts/epic/Epic.Mcp.Host.dll"
codex mcp list
```

For another local stdio client, use:

| Setting | Value |
| --- | --- |
| Command | `dotnet` |
| Arguments | Absolute path to `artifacts/epic/Epic.Mcp.Host.dll` |
| Environment | `EPIC_DATABASE` as above; `MCP_MODULES` from the table below |

Restart your client. The registration list confirms configuration; creating a workspace checks that Epic runs.

## Create your first workspace

1. Ask your client: **Create an Epic workspace**. The client needs MCP Apps support to display the setup form.
2. Name the workspace, select your local repository folders and choose **Launch workspace**.
3. Open **Changes** to inspect local edits, **Repositories** to select a pull request for review, or ask to **open Epic Index** to store documents.

Local changes need Git on the host. Hosted pull requests need the provider credentials below. If your client cannot display MCP Apps, use the [browser launchers](#typescript-apps).

## Module selection

Set `MCP_MODULES` to a comma-separated list. The registration above enables all optional modules.

| Module | Purpose |
| --- | --- |
| `workspace` | Workspace setup, repository registration, local changes and Azure DevOps work item reports. Always loaded. |
| `reviews` | Pull request reviews, Findings and Flags. Requires `workspace-catalog`. |
| `index` | Knowledge indexes, documents and dossiers. |
| `workspace-catalog` | Published workspace and repository discovery through `workspace_catalog`. |
| `domain-driven-design` | The DOMAIN navigation, bounded contexts, definitions, fields and relationships in the Workspace app. |

An unset or empty `MCP_MODULES` loads Workspace only. Add `domain-driven-design` to enable DOMAIN. Add `workspace-catalog` when selecting Reviews; dependencies must be selected explicitly. See [DomainDrivenDesign requirements](docs/requirements/domain-driven-design.md) for ownership and permission changes.

## Provider credentials

Configure only the provider you use. Make its token available to the Epic server process through your client's environment settings, or start the client from the terminal where you set it. Restart the client after changes. Keep tokens out of repository files.

### Azure DevOps personal access token

Create an organization-scoped PAT under **User settings > Personal access tokens > New Token**. Grant **Work Items (Read)** for work item reports and **Code (Read)** for pull requests. Comment writes need **Code (Read & write)**. See [Microsoft's PAT setup](https://learn.microsoft.com/en-us/azure/devops/organizations/accounts/use-personal-access-tokens-to-authenticate?view=azure-devops).

```powershell
$env:EPIC_ADO_PAT = '<your-pat>'
```

In Bash or Zsh, use `export EPIC_ADO_PAT='<your-pat>'`.

Set your organization URL, `https://dev.azure.com/<organization>`, under **Settings > Azure DevOps** in Workspace before fetching work items. Each selected owner publishes its configuration specification to the database; saved JSON values remain separate. Apply `PersistConfigurationSpecs` through database setup before starting this version. See [configuration requirements](docs/requirements/configuration.md).

### GitHub connector

Create a [GitHub token](https://docs.github.com/en/authentication/keeping-your-account-and-data-secure/managing-your-personal-access-tokens) with access to the repositories you want to review. It needs read access to pull requests, contents, commit statuses and checks. Comment writes need pull request write access.

```powershell
$env:EPIC_GITHUB_TOKEN = '<your-token>'
```

In Bash or Zsh, use `export EPIC_GITHUB_TOKEN='<your-token>'`.

Reviews selects the provider from each repository's Git origin. GitHub support covers `github.com`; GitHub Enterprise is unsupported.

## Release bundles

When public releases are available, use the [install commands in the README](README.md#install). CI builds Windows x64 and Linux x64 bundles with the .NET runtime included.

Use a source checkout at the installed release's `VERSION` tag for [database setup](#database-setup). Then register the installed executable using the command printed by the installer, adding `EPIC_DATABASE` and your chosen `MCP_MODULES`.

Run the installer again to update. Stop clients using Epic first. To remove it, unregister the server and delete its installation directory. The database is stored separately.

## TypeScript apps

To use Workspace or Index in a browser, publish the host and prepare the database first. From that same PowerShell session, run one launcher:

```powershell
node ./src/web-app/start-workspace.mjs ./artifacts/epic/Epic.Mcp.Host.dll
```

```powershell
node ./src/index-app/start-index.mjs ./artifacts/epic/Epic.Mcp.Host.dll
```

Open the local URL printed by the launcher. The Workspace launcher enables Reviews, WorkspaceCatalog and DomainDrivenDesign; the Index launcher enables Index.

The browser launchers currently forward `EPIC_ADO_PAT` but omit `EPIC_GITHUB_TOKEN`. Use an MCP client configured with the GitHub token for GitHub reviews.

## Test execution contract

Contributor checks live in [Build and test](README.md#build-and-test). Published-host tests prepare their own packages and databases, including individual IDE runs; no manual publish is needed. Contract fixtures configure their own storage paths and verify adapter readiness; published-host tests exercise module composition and lifecycle. Each package variant uses its own build directory so publishing cannot replace or invalidate the test runner's build outputs. Keep `pwsh` on `PATH`. Add `--logger trx` to `dotnet test Epic.slnx` for reports.

## Sources

- [Publisher](scripts/Publish-Epic.ps1)
- [Database path configuration](src/Epic.Infra.Sqlite/EpicDatabase.cs)
- [Module selection](src/Epic.Mcp.Host/ModuleSelection.cs)
- [Browser launcher](scripts/start-mcp-app.mjs)
- [Data ownership and storage](DATA.md)
