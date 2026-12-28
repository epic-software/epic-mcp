# Epic MCP

Give your coding agent local project context. Epic can review changes with you, turn the observations you accept into findings, and keep project knowledge close to the code.

**[Quick start](#quick-start)** · **[Client setup](docs/client-setup.md)** · **[Contribute](CONTRIBUTING.md)** · **[Releases](https://github.com/epic-software/epic-mcp/releases)**

## Quick start

Run one line in an interactive terminal to install the latest stable Epic MCP and prepare its local database. No coding agent, account, API key, or .NET SDK is required to install.

**Windows x64 (PowerShell)**

```powershell
powershell -NoProfile -Command "iex (irm 'https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.ps1')"
```

**Linux x64** (requires Bash, `curl`, `tar`, and Python 3)

```sh
installer=$(curl -fsSL https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.sh) && bash -c "$installer"
```

The installer asks where to register Epic: **Codex**, **Claude Code**, or **JetBrains Junie**. It uses an existing supported CLI when detected, or shows manual setup. Choose **Skip** (or press Enter) to install only Epic MCP; the installer never installs an agent. After registering, restart your client and ask it to **Open Epic**.

`epic dashboard` requires a package containing `dashboard-host.js`. It ships on the [beta channel](#install-the-dashboard-beta) first and reaches stable when a dashboard build is promoted. Look for the installer’s “Installed command” message.

These commands run the installer from this repository. [Manual setup](docs/client-setup.md#prepare-a-fresh-database) is also available.

To check a download before you run it, use a tagged release asset and follow the [provenance verification steps](docs/release-maintenance.md#verify-build-provenance-manually).

## Install the dashboard beta

After the first beta containing `dashboard-host.js` ships, use the following commands to opt in. Stop running Epic hosts before updating.

**Windows x64 (PowerShell)**

```powershell
& ([scriptblock]::Create((irm 'https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.ps1'))) -Beta
```

**Linux x64 or Apple Silicon (Bash)**

```sh
installer=$(curl -fsSL https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.sh) && bash -c "$installer" -- --beta
```

Open a new terminal and run `epic dashboard` to open Epic in your browser. Check the printed database path. A nonempty `EPIC_DATABASE` overrides the recorded installation path. Unset it to return to the installed database. Updates reuse the recorded path unless you set that variable or pass `--database` (PowerShell `-Database`), which takes priority over both. A fresh install defaults to the local Epic database.

The dashboard restores the last workspace selected for this installation when available. Set `EPIC_DASHBOARD_NO_BROWSER=1` to print the link without opening a browser. Keep the link private and press Ctrl+C in the terminal to stop the dashboard.

For [management](docs/security-configuration.md), launch the installed `current/Epic.Mcp.Host` (`Epic.Mcp.Host.exe` on Windows) without the `dashboard` argument. Set `EPIC_DATABASE` to the same absolute path, `MCP_MODULES=reviews,index,workspace-catalog`, `MCP_UI_URL=http://127.0.0.1:5050` and `MCP_UI_TOKEN` to a private random token of at least 32 characters in that host’s environment. Open that URL and enter the token. Workspace deletion, in builds that include it, uses this separate listener. The dashboard ignores `MCP_UI_URL`.

## Explore

| I want to… | Start here |
| --- | --- |
| Configure a client, select modules, or open the browser UI | [Client setup](docs/client-setup.md) |
| Review a hosted pull request or read work items | [Provider access](docs/provider-access.md) |
| Install from source, update, or recover an installation | [Setup options](ONBOARDING.md) |
| Install on Apple Silicon | [macOS package guide](docs/macos-package.md) |
| Build, test, or contribute | [Contributor guide](CONTRIBUTING.md) |
| Report a vulnerability | [Security policy](SECURITY.md) |

Epic MCP is source-available under [Apache 2.0](LICENSE) subject to the [Commons Clause](COMMONS_CLAUSE.md).
