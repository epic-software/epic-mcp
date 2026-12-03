# Epic MCP

Give your coding agent local project context. Epic can review changes with you, turn the observations you accept into findings, and keep project knowledge close to the code.

**[Quick start](#quick-start)** · **[Client setup](docs/client-setup.md)** · **[Contribute](CONTRIBUTING.md)** · **[Releases](https://github.com/epic-software/epic-mcp/releases)**

## Quick start

1. **Install.** For the internal Alpha, sign in to GitHub and [download the exact test build](ONBOARDING.md#get-an-approved-package). Then follow the [manual Windows or Linux setup](docs/client-setup.md#prepare-a-fresh-database). Windows can use this route without running a PowerShell script or changing execution policy. For a public stable release, the [public installer](ONBOARDING.md#use-the-public-installer) can prepare it for you. For a public beta, download and verify the exact beta archive and use manual setup.
2. **Connect.** Choose Codex, Claude Code, or JetBrains Junie in the [public installer](ONBOARDING.md#use-the-public-installer) and follow its printed registration instructions. For an extracted package or another stdio client, use the [client setup guide](docs/client-setup.md#connect-a-client).
3. **Try a local review.** With an MCP Apps client and Git on Epic’s host `PATH`, ask the client to **Open Epic**, create a workspace for a local Git checkout, then inspect **Changes**. In a text-only client, ask it to call `workspace_catalog` first to verify the connection. No provider token is needed for either path.

## Explore

| I want to… | Start here |
| --- | --- |
| Configure a client, select modules, or open the browser UI | [Client setup](docs/client-setup.md) |
| Review a hosted pull request or read work items | [Provider access](docs/provider-access.md) |
| Install from source, update, or recover an installation | [Setup options](ONBOARDING.md) |
| Test a specific Apple Silicon build | [macOS package guide](docs/macos-package.md) |
| Build, test, or contribute | [Contributor guide](CONTRIBUTING.md) |
| Report a vulnerability | [Security policy](SECURITY.md) |

Epic MCP is source-available under [Apache 2.0](LICENSE) subject to the [Commons Clause](COMMONS_CLAUSE.md).
