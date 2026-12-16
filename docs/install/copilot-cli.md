# Connect Epic to GitHub Copilot CLI

This recipe uses Copilot CLI's local MCP support. It does not read the [VS Code-specific configuration](copilot-vs-code.md).

1. [Install Epic](../../README.md#quick-start) and choose **Skip**. Find [the host and database paths](local-mcp.md#find-epics-paths).
2. Add the entry below to the `mcpServers` object in `~/.copilot/mcp-config.json` on Linux or macOS, or `%USERPROFILE%\.copilot\mcp-config.json` on Windows. Replace the example paths and leave other entries intact.
3. Start a new Copilot CLI session, complete Copilot's own sign-in if prompted, and check `/mcp`. Ask it to **list your Epic workspaces** and review any tool approval prompt.

```json
{
  "mcpServers": {
    "epic": {
      "type": "stdio",
      "command": "/home/you/.local/share/epic-mcp/current/Epic.Mcp.Host",
      "args": [],
      "env": {
        "EPIC_DATABASE": "/home/you/.local/share/Epic/epic.db",
        "MCP_MODULES": "reviews,index,workspace-catalog"
      },
      "tools": ["workspace_catalog"]
    }
  }
}
```

`tools` lists which Epic tools Copilot can use. This example starts with the workspace list. After it works, add the other Epic tools you want Copilot to use. See [Copilot CLI MCP setup](https://docs.github.com/en/copilot/how-tos/copilot-cli/customize-copilot/add-mcp-servers).
