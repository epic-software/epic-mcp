# Epic MCP

Epic MCP is a modular .NET server for workspaces, reviews and knowledge indexes. Its Workspace and Index views use TypeScript.

## Install

Once this repository is public, install the latest successful main build with:

```sh
curl -fsSL https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.sh | sh
```

On Windows PowerShell:

```powershell
irm https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.ps1 | iex
```

The scripts can be inspected at [install.sh](scripts/install.sh) and [install.ps1](scripts/install.ps1), or downloaded and inspected before execution. Linux requires `curl`, `tar`, and Python 3. Windows requires PowerShell and an x64 processor. Automated releases provide Windows x64 and Linux x64 bundles. macOS bundles are not currently built by CI. Release assets include the .NET runtime; no SDK, GitHub CLI, or GitHub account is required once the repository is public. Until then, public download commands cannot access this internal repository.

The installer verifies the downloaded archive against the release checksum and installs into `~/.local/share/epic-mcp/current` (or `$XDG_DATA_HOME/epic-mcp/current`) on Linux and `%LOCALAPPDATA%\EpicMcp\current` on Windows. It prints the command to register the server with Codex. For example, on Linux:

```sh
codex mcp add epic --env MCP_MODULES=reviews,index,workspace-catalog,domain-driven-design -- "$HOME/.local/share/epic-mcp/current/Epic.Mcp.Host"
codex mcp list
```

Use the path printed by the installer if `XDG_DATA_HOME` is set, or on Windows. Every host startup loads Workspace and requires a prepared database. Follow [database setup](ONBOARDING.md#database-setup) before starting it. Other MCP clients can use the same executable as a stdio server with the `MCP_MODULES` environment variable. See [module selection](ONBOARDING.md#module-selection) for available modules and dependencies. The installer leaves client configuration to you.

Run the install command again to update the same registered path. Stop clients using the server first, especially on Windows where running files may be locked. To uninstall, remove the `epic` registration from each client (for Codex, `codex mcp remove epic`) and delete the installation directory. See [database setup](ONBOARDING.md#database-setup) for the separately stored module data.

The release workflow calls the shared verification workflow to run .NET tests and Node tests/build on Windows and Linux before packaging. It then checks the Windows installer and smoke-tests each packaged host. Each successful push to `main` publishes a prerelease tagged with the workflow run and attempt number; the installer chooses the highest numbered main build, independent of completion order. These prereleases are retained until manually removed, and do not replace stable GitHub releases. The installed `VERSION` file identifies the build. If installation fails, check network access, GitHub API rate limits, platform support and the release page; the installer leaves the previous version in place if a download or verification fails.

## Azure DevOps authentication

For Azure DevOps access, set `EPIC_ADO_PAT` to your Azure DevOps personal access token and make it available to the process that launches your MCP client and Epic MCP. See [Azure DevOps personal access token setup](ONBOARDING.md#azure-devops-personal-access-token) for token creation, permission scopes, and PowerShell/Bash environment variable commands.

Workspace uses the token to fetch Azure DevOps work items. Reviews uses it to browse pull requests and read review evidence. Keep it private and replace it when it expires or is regenerated. Local builds and tests run without a live token.

For GitHub pull requests, set `EPIC_GITHUB_TOKEN` on the Epic host. Reviews selects the connector from each checkout's origin. See [GitHub connector setup and behavior](ONBOARDING.md#github-connector) for permissions, supported features and provider differences.

The [preserved GitHub connector proposal](docs/design/github-connector.md) records the broader design before the Reviews ownership correction.

The [active connector design](docs/design/github-connector.initial-scope.md) specifies Reviews-owned ports and connector behavior. See [Reviews requirements](docs/requirements/reviews-connectors.md) for module ownership, repository discovery and verification coverage.

## Windows release signing setup

Before enabling releases, configure Microsoft Artifact Signing and the GitHub `production` environment. A missing or unsuccessful signing setup fails the release; it does not publish an unsigned Windows bundle. Pull request builds and manual workflow runs verify and package without accessing signing credentials. Only pushes to `main` invoke signing in `production` and publish a release.

1. In Azure, use an Artifact Signing account with a validated identity and a **Public Trust** certificate profile. Create a Microsoft Entra application and service principal, and grant it the **Artifact Signing Certificate Profile Signer** role scoped to the signing account or certificate profile.
2. Configure a GitHub Actions federated identity credential for that application with audience `api://AzureADTokenExchange` and subject `repo:epic-software/epic-mcp:environment:production`. In GitHub, use the existing `production` environment and restrict its deployment branches to `main` before enabling the credential. Use environment protection and reviewers as appropriate for your release policy.
3. In the `production` environment, add variables `SIGNING_AZURE_CLIENT_ID`, `SIGNING_AZURE_TENANT_ID`, and `SIGNING_AZURE_SUBSCRIPTION_ID` for the existing signing service principal and subscription. Authentication uses the federated identity from step 2, so no client secret is required. The workflow configures the non-secret signing destination directly: endpoint `https://weu.codesigning.azure.net/`, signing account `dmr-epic-prd-sgn`, and certificate profile `dmr-epic-prd-pub-trust`.
4. When validating the setup, confirm a main workflow completes its signing job and publishes a release. The job verifies the Authenticode signatures and timestamps, refreshes module hashes, and smoke-tests the signed bundle before publishing. On Windows, check the installed host with `Get-AuthenticodeSignature "$env:LOCALAPPDATA\EpicMcp\current\Epic.Mcp.Host.exe"`.

The signing job derives its targets from the Windows package. It signs the host and Epic-owned module binaries. Third-party binaries retain their original signatures. The release smoke test starts every packaged module against a temporary database prepared with the source checkout's pinned EF Core tooling and checks tool discovery. Microsoft Artifact Signing does not supply Apple Developer ID signing or notarization, which are separate macOS setup tasks. Linux bundles have checksums but no publisher signature; a checksum downloaded alongside an archive detects corruption, but on its own does not establish publisher identity.

## Prerequisites

- The .NET 11 SDK version pinned in `global.json`. Source builds target .NET 11 and C# 15.
- PowerShell and Node.js 24 or later.

## Build and test

From the repository root:

```powershell
dotnet test Epic.slnx
npm --prefix src/web-app ci
npm --prefix src/web-app test
npm --prefix src/web-app run build
npm --prefix src/index-app ci
npm --prefix src/index-app test
npm --prefix src/index-app run build
```

- The .NET tests prepare their own packages, including when selected in the IDE. See the [test execution contract](ONBOARDING.md#test-execution-contract) for prerequisites, suite coverage, and reports.
- `./scripts/Test-Epic.ps1` is an optional shortcut for the .NET and both frontend test commands. It stops on the first failure.

See [data ownership, the SQL review and the .NET 11 assessment](DATA.md) for adapter boundaries, settings discovery, query decisions and remaining API-port work.

To publish the MCP host and modules separately:

```powershell
./scripts/Publish-Epic.ps1
```

This writes to `artifacts/epic`. Set `MCP_MODULES` to select modules for the stdio host. Workspace always loads, so prepare the database before starting the host. See [module selection and database setup](ONBOARDING.md#module-selection).

Run either [browser launcher](ONBOARDING.md#typescript-apps) against the published host to open Workspace or Index locally.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). Epic MCP is licensed under Apache License 2.0 subject to the Commons Clause. These terms make the project source-available; see [LICENSE](LICENSE) and [COMMONS_CLAUSE.md](COMMONS_CLAUSE.md).
