# Epic MCP

Give your coding agent local project context. Epic can review changes with you, turn the observations you accept into findings, and keep project knowledge close to the code.

**[Quick start](#quick-start)** · **[Client setup](docs/client-setup.md)** · **[Contribute](CONTRIBUTING.md)** · **[Releases](https://github.com/epic-software/epic-mcp/releases)**

## Quick start

Install the latest stable Epic MCP and prepare its local database in one command. No coding agent, account, API key, or .NET SDK needed.

**Windows x64 (PowerShell)**

```powershell
& { $installer = Join-Path ([IO.Path]::GetTempPath()) ("epic-install-$([guid]::NewGuid()).ps1"); try { Invoke-WebRequest -UseBasicParsing https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.ps1 -OutFile $installer -ErrorAction Stop; & $installer -Client skip } finally { Remove-Item -LiteralPath $installer -ErrorAction SilentlyContinue } }
```

**Linux x64** (requires `curl`, `tar`, and Python 3)

```sh
( installer=$(mktemp) || exit; trap 'rm -f -- "$installer"' EXIT; curl -fsSL https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.sh -o "$installer" && sh "$installer" --client skip )
```

Epic MCP is installed as a local server. To use it from an agent, [connect an MCP client](docs/client-setup.md#connect-a-client) and ask it to **Open Epic**. If your system blocks the installer script, use the [manual package setup](docs/client-setup.md#prepare-a-fresh-database).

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
