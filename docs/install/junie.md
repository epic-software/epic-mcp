# Connect Epic to Junie

## Junie via ACP in JetBrains Air

ACP connects Air to Junie. Epic is still the local MCP server that Junie starts on your machine.

1. [Install Epic](../../README.md#quick-start). If you choose **Junie**, keep the configuration the installer prints. If the installer already added an `epic` entry for your user, use that rather than adding a second copy.
2. Open Junie's user MCP file: `~/.junie/mcp/mcp.json` on Linux or macOS, or `%USERPROFILE%\.junie\mcp\mcp.json` on Windows. Create it if it doesn't exist. For a project-only setup, use `.junie/mcp/mcp.json` in the project instead. If you have configured a different Junie home, use its MCP file.
3. Add the configuration below with [your actual Epic paths](local-mcp.md#find-epics-paths). If the file already exists, add only the `epic` entry inside `mcpServers`; don't overwrite other servers.
4. Start a new Junie session in Air. Type `/mcp` to see the server, then ask Junie to **list your Epic workspaces**. In ACP sessions, `/mcp` shows server status but doesn't edit the file.

```json
{
  "mcpServers": {
    "epic": {
      "command": "/home/you/.local/share/epic-mcp/current/Epic.Mcp.Host",
      "args": [],
      "env": {
        "EPIC_DATABASE": "/home/you/.local/share/Epic/epic.db",
        "MCP_MODULES": "reviews,index,workspace-catalog"
      }
    }
  }
}
```

This recipe uses Junie's own configuration, so it doesn't depend on Air passing a shared server into the session. See [Junie in ACP clients](https://junie.jetbrains.com/docs/junie-cli-acp.html) and [Junie's MCP configuration](https://junie.jetbrains.com/docs/junie-cli-mcp-configuration.html).

## Other Junie setups

- **Junie CLI:** Use the same Junie MCP file. Run `/mcp` in the CLI to check the connection.
- **Standalone Junie IDE plugin:** Open **Settings > Tools > Junie > MCP Settings** and use **Add** to open its config. Add the same `epic` entry. [Junie plugin settings](https://junie.jetbrains.com/docs/junie-plugin-mcp-settings.html)
- **Junie in JetBrains AI Assistant:** To use an AI Assistant-managed server instead, add a local STDIO server under **Settings > Tools > AI Assistant > Model Context Protocol (MCP)**, then enable **Pass custom MCP servers** under **Agents**. Use one configuration route for Epic. [JetBrains MCP settings](https://www.jetbrains.com/help/ai-assistant/mcp.html#connect-to-an-mcp-server)

Follow your client's trust prompts. Keep user-specific paths and credentials out of shared project config.
