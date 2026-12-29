# Connect Epic to GitHub Copilot in VS Code

This recipe uses VS Code's local MCP support. It is not the config for [Copilot CLI](copilot-cli.md).

1. [Install Epic](../../README.md#quick-start) and choose **Skip**. Find [the host and database paths](local-mcp.md#find-epics-paths).
2. In VS Code, open the Command Palette and choose **MCP: Open User Configuration**. For one workspace, use `.vscode/mcp.json` instead. Add the entry below under `servers`, using your own absolute paths. Don't replace existing entries.
3. Run **MCP: List Servers**, start `epic` if needed, and review the trust prompt. In a new Copilot chat with tools enabled, ask it to **list your Epic workspaces**.

```json
{
  "servers": {
    "epic": {
      "type": "stdio",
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

Use a remote user configuration if VS Code and Epic run on a remote host rather than on your machine. Copilot may require its own sign-in. See the [VS Code MCP configuration reference](https://code.visualstudio.com/docs/agents/reference/mcp-configuration).
