# Epic MCP

Give your coding agent local project context. Review changes, keep project knowledge close to the code, and turn the observations you accept into findings.

[Quick start](#quick-start) · [Client tutorials](docs/install/README.md#connect-your-agent) · [Wiki](https://github.com/epic-software/epic-mcp/wiki) · [Releases](https://github.com/epic-software/epic-mcp/releases)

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
