import { Client } from "@modelcontextprotocol/client"
import { StdioClientTransport } from "@modelcontextprotocol/client/stdio"
import { rolldown } from "rolldown"
import { startMcpApp } from "../../scripts/browser/start-mcp-app.mjs"

await startMcpApp({ publishedHost: process.argv[2], title: "Epic workspace", modules: process.env.MCP_MODULES ?? "reviews,workspace-catalog",
  launchTool: "epic_open", launchArguments: { module: "workspace",
    ...(process.env.EPIC_WORKSPACE_CONTEXT && { context: JSON.parse(process.env.EPIC_WORKSPACE_CONTEXT) }) },
  resourceUris: ["epic://workspace/mermaid.js", "epic://index/mermaid.js"], uiPath: process.env.EPIC_WORKSPACE_UI,
  Client, StdioClientTransport, rolldown, bridgeEntry: import.meta.resolve("@modelcontextprotocol/ext-apps/app-bridge") })
