# Epic MCP

Give your coding agent local project context. Epic can review changes with you, turn the observations you accept into findings, and keep project knowledge close to the code.

**[Quick start](#quick-start)** · **[Client setup](docs/client-setup.md)** · **[Contribute](CONTRIBUTING.md)** · **[Releases](https://github.com/epic-software/epic-mcp/releases)**

## Quick start

### Install

Use a Windows x64 or Linux x64 package. The installer includes the .NET runtime, prepares a local database, and prints a registration command. On Linux, have `curl`, `tar`, and Python 3 available.

**Windows PowerShell**

```powershell
Invoke-WebRequest https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.ps1 -OutFile install.ps1
.\install.ps1
```

**Linux**

```sh
curl -fsSLo install.sh https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.sh
tr -d '\r' < install.sh | sh
```

If packages aren’t public or the installer doesn’t support your platform, see [setup options](ONBOARDING.md).

### Connect

Run the Codex registration command printed by the installer, then restart your client. For another MCP client, [use the same host and environment settings](docs/client-setup.md#connect-a-client).

### Try a local review

Ask your client to **Open Epic**, create a workspace, and select a local Git checkout. Open **Changes** to inspect local edits. No provider token is needed for local changes. [Provider setup](docs/provider-access.md) is only needed for hosted work.

## Explore

| I want to… | Start here |
| --- | --- |
| Configure a client, select modules, or open the browser UI | [Client setup](docs/client-setup.md) |
| Review a hosted pull request or read work items | [Provider access](docs/provider-access.md) |
| Install from source, update, or recover an installation | [Setup options](ONBOARDING.md) |
| Build, test, or contribute | [Contributor guide](CONTRIBUTING.md) |
| Report a vulnerability | [Security policy](SECURITY.md) |

Epic MCP is source-available under [Apache 2.0](LICENSE) subject to the [Commons Clause](COMMONS_CLAUSE.md).
