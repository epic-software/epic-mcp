# Epic MCP

Epic MCP is a modular .NET server for workspaces, reviews and knowledge indexes. Its Workspace and Index views use TypeScript.

## Install

Once this repository is public, install the latest stable release with:

```sh
curl -fsSL https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.sh | tr -d '\r' | sh
```

On Windows PowerShell:

```powershell
irm https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.ps1 | iex
```

The scripts can be inspected at [install.sh](scripts/install.sh) and [install.ps1](scripts/install.ps1), or downloaded and inspected before execution. Linux requires `curl`, `tar`, and Python 3. Windows requires PowerShell and an x64 processor. Automated releases provide Windows x64 and Linux x64 bundles. Release assets include the .NET runtime; no SDK, GitHub CLI, or GitHub account is required once the repository is public. Until then, public download commands cannot access this internal repository.

To test a specific Apple Silicon build, use its GitHub Actions test artifact. Follow the [macOS package guide](docs/macos-package.md).

The installer verifies the archive, prepares the database using the bundled migration tool and installs into `~/.local/share/epic-mcp/current` (or `$XDG_DATA_HOME/epic-mcp/current`) on Linux and `%LOCALAPPDATA%\EpicMcp\current` on Windows. No source checkout or SDK is needed. It prints the Codex registration command with the database path. For example, with the default Linux paths:

```sh
codex mcp add epic --env "EPIC_DATABASE=$HOME/.local/share/Epic/epic.db" --env MCP_MODULES=reviews,index,workspace-catalog -- "$HOME/.local/share/epic-mcp/current/Epic.Mcp.Host"
codex mcp list
```

Use the command printed by the installer if `XDG_DATA_HOME` or `EPIC_DATABASE` is set, or on Windows. Other MCP clients use the same executable and environment as a stdio server. See [module selection](ONBOARDING.md#module-selection) for modules and dependencies. Client registration remains explicit.

Run the install command again to update the same registered path. Stop clients using Epic first. Updates migrate a database copy before activation and retain the previous database. An unchanged installed version skips the download. See [update guarantees and recovery](scripts/README.md#update-guarantees-and-recovery). To uninstall, remove the `epic` registration from each client and delete the installation directory. The database is stored separately.

The release workflow runs .NET and frontend checks on Windows and Linux before packaging, then tests each platform's installer and smoke-tests the package. Green `main` builds produce a versioned beta after Windows signing approval. The manual **Promote Epic beta to stable** workflow publishes the exact signed beta files as a stable release after production approval. The installer defaults to stable; see the command guide to opt in to beta or pin a tag. The installed `VERSION` file identifies the build. See [the command guide](scripts/README.md) for version selection, failure handling and recovery limits.

## Azure DevOps authentication

For Azure DevOps access, set `EPIC_ADO_PAT` to your Azure DevOps personal access token and make it available to the process that launches your MCP client and Epic MCP. See [Azure DevOps personal access token setup](ONBOARDING.md#azure-devops-personal-access-token) for token creation, permission scopes, and PowerShell/Bash environment variable commands.

Workspace uses the token to fetch Azure DevOps work items. Reviews uses it to browse pull requests and read review evidence. Keep it private and replace it when it expires or is regenerated. Local builds and tests run without a live token.

For GitHub pull requests, set `EPIC_GITHUB_TOKEN` on the Epic host. Reviews selects the connector from each checkout's origin. See [GitHub connector setup and behavior](ONBOARDING.md#github-connector) for permissions, supported features and provider differences.

See the [published Reviews contracts](src/Epic.Reviews.Contracts) for pull request services and the [Workspace reporting contracts](src/Epic.Workspace.Contracts/WorkItems) for work-item reports. The reporting types moved from `Epic.Reviews.Contracts.WorkItems` to `Epic.Workspace.Contracts.WorkItems`; C# consumers must update their references and namespaces. This is a breaking API change.

Workspace registers the ADO settings page once for every supported module selection. Duplicate page IDs now fail configuration catalog construction, even when their definitions match. See the [settings ownership checks](tests/Epic.ContractTests/SettingsPageTests.cs) for the enforced boundary.

Flag decision commands require `expectedRevisionId` from the loaded evidence so concurrent edits cannot substitute unreviewed content. Older callers must send this required field and reload evidence when it changes. An uncertain browser decision retains its verdict for reconciliation. A PR comment with an uncertain backend outcome requires verification on the pull request and is never sent again automatically.

## Windows release signing setup

Before enabling releases, configure Microsoft Artifact Signing and the GitHub `production` environment. A missing or unsuccessful signing setup fails the release; it does not publish an unsigned Windows bundle. Pull request builds and manual workflow runs verify and package without accessing signing credentials. Only pushes to `main` invoke signing in `production` and publish a release.

1. In Azure, use an Artifact Signing account with a validated identity and a **Public Trust** certificate profile. Create a Microsoft Entra application and service principal, and grant it the **Artifact Signing Certificate Profile Signer** role scoped to the signing account or certificate profile.
2. Configure a GitHub Actions federated identity credential for that application with audience `api://AzureADTokenExchange` and subject `repo:epic-software/epic-mcp:environment:production`. In GitHub, use the existing `production` environment and restrict its deployment branches to `main` before enabling the credential. Use environment protection and reviewers as appropriate for your release policy.
3. In the `production` environment, add variables `SIGNING_AZURE_CLIENT_ID`, `SIGNING_AZURE_TENANT_ID`, and `SIGNING_AZURE_SUBSCRIPTION_ID` for the existing signing service principal and subscription. Authentication uses the federated identity from step 2, so no client secret is required. The workflow configures the non-secret signing destination directly: endpoint `https://weu.codesigning.azure.net/`, signing account `dmr-epic-prd-sgn`, and certificate profile `dmr-epic-prd-pub-trust`.
4. When validating the setup, confirm a main workflow completes its signing job and publishes a release. The job verifies the Authenticode signatures and timestamps, and smoke-tests the signed bundle before publishing. On Windows, check the installed host with `Get-AuthenticodeSignature "$env:LOCALAPPDATA\EpicMcp\current\Epic.Mcp.Host.exe"`.

The signing job derives its targets from the Windows package. It signs the host, database tool and Epic-owned binaries. Third-party binaries retain their original signatures. The release smoke test prepares a temporary database with the packaged database tool and checks module discovery. Microsoft Artifact Signing does not supply Apple Developer ID signing or notarization. Linux bundles have checksums but no publisher signature; a checksum downloaded alongside an archive detects corruption, but on its own does not establish publisher identity.

## Prerequisites

- The .NET 11 SDK version pinned in `global.json`. Source builds target .NET 11 and C# 15.
- PowerShell 7 and Node.js 24 or later.

## Build and test

From the repository root:

```powershell
./epic.ps1 doctor
./epic.ps1 test
```

- The default .NET suite runs without publishing packages or launching Epic host processes. See the [test execution contract](tests/README.md) for suite boundaries and evidence.
- Use `./epic.ps1 test -Suite integration` for published-host verification and `./epic.ps1 test -Suite all` for every repository check.
- Start with `./epic.ps1` for help. [The command guide](scripts/README.md) owns setup, updates, backup and browser commands.

See [dependency boundaries](tests/Epic.Architecture.Tests/LayeringTests.cs) and [module persistence checks](tests/Epic.ContractTests/ModulePersistenceBoundaryTests.cs) for the implemented adapter and storage boundaries.

The unused `Recording`, `RecordingRevision`, `Statement`, `StatementEmbed`, `GitBranch`, `BranchKind` and `BranchState` types, `Dossier.CountRecordings` and the `GitRepository.AddBranch` and `Branches` members were removed to keep the domain limited to implemented workflows. This is a breaking C# API change. [Dossier composition](src/Epic.Index.Domain/DossierRevision.cs) owns pages and pinned evidence.

To publish one release containing the host and every built-in module:

```powershell
./epic.ps1 publish
```

This writes to `artifacts/epic`. Set `MCP_MODULES` to select modules for the stdio host. Workspace always loads, so prepare the database before starting the host. See [module selection and database setup](ONBOARDING.md#module-selection).

Run either [browser launcher](ONBOARDING.md#typescript-apps) against the published host to open Workspace or Index locally.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). Epic MCP is licensed under Apache License 2.0 subject to the Commons Clause. These terms make the project source-available; see [LICENSE](LICENSE) and [COMMONS_CLAUSE.md](COMMONS_CLAUSE.md).
