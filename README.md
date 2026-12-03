# Epic MCP

Give your coding agent local project context. Epic can review changes with you, turn the observations you accept into findings, and keep project knowledge close to the code.

**[Quick start](#quick-start)** · **[Client setup](docs/client-setup.md)** · **[Contribute](CONTRIBUTING.md)** · **[Releases](https://github.com/epic-software/epic-mcp/releases)**

## Quick start

Run one line in an interactive terminal to install the latest stable Epic MCP and prepare its local database. No coding agent, account, API key, or .NET SDK is required to install.

**Windows x64 (PowerShell)**

```powershell
powershell -NoProfile -Command "& ([scriptblock]::Create((Invoke-RestMethod 'https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.ps1' -ErrorAction Stop)))"
```

**Linux x64** (requires Bash, `curl`, `tar`, and Python 3)

```sh
installer=$(curl -fsSL https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.sh) && bash -c "$installer"
```

The installer asks where to register Epic: **Codex**, **Claude Code**, or **JetBrains Junie**. It uses an existing supported CLI when detected, or shows manual setup. Choose **Skip** (or press Enter) to install only Epic MCP; the installer never installs an agent. After registering, restart your client and ask it to **Open Epic**.

These commands run the installer from this repository. [Manual setup](docs/client-setup.md#prepare-a-fresh-database) is also available.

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
