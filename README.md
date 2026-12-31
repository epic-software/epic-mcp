# Epic MCP

Give your coding agent local project context. Review changes, keep project knowledge close to the code, and turn the observations you accept into findings.

[Quick start](#quick-start) · [Dashboard beta](#install-the-dashboard-beta) · [Client tutorials](docs/install/README.md#connect-your-agent) · [Wiki](https://github.com/epic-software/epic-mcp/wiki) · [Releases](https://github.com/epic-software/epic-mcp/releases)

## Quick start

### 1. Install Epic

These commands install the latest stable Epic and set up its local database. You don't need a .NET SDK, an Epic account, or an API key to install it.

**Windows x64 · PowerShell**

```powershell
powershell -NoProfile -Command "iex (irm 'https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.ps1')"
```

**Linux x64 · Bash** (needs `curl`, `tar`, and Python 3)

```bash
installer=$(curl -fsSL https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/install.sh) && bash -c "$installer"
```

**Apple Silicon · Bash:** [Install a public beta with the installer or a verified archive](docs/macos-package.md). On Windows or Linux, [try a public beta or install manually](ONBOARDING.md) instead of running the stable command.

### 2. Connect your agent

Choose **Codex**, **Claude Code**, or **Junie** in the installer, or **Skip** to set it up later. The installer doesn't install the agent itself. If it prints a command or JSON, complete the matching tutorial below before starting a session. In Codex desktop, check **Settings → MCP servers**. In the CLI, check `/mcp`.

[Codex](docs/install/codex.md) · [Claude Code](docs/install/claude-code.md) · [Junie via ACP](docs/install/junie.md) · [Copilot and other clients](docs/install/README.md#connect-your-agent)

### 3. Check it works

Start a new agent session and ask: **“Use Epic to list my workspaces.”** An empty list is normal on a fresh install. If your client can show Epic's interface, ask **“Open Epic”** next. [Open your first workspace](docs/client-setup.md#open-a-workspace).

[Update or uninstall](docs/install/manage.md) · [Get help](docs/install/troubleshooting.md) · [Verify a download](docs/install/verify.md) · [Contribute](CONTRIBUTING.md)

## Install the dashboard beta

The stable Quick Start does not install `epic dashboard` yet. Once a beta containing `dashboard-host.js` ships, use these commands to opt in. Look for the installer’s “Installed command” message. Stop running Epic hosts before updating.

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
