import { Client } from "@modelcontextprotocol/client"
import { StdioClientTransport } from "@modelcontextprotocol/client/stdio"
import { rolldown } from "rolldown"
import { startMcpApp } from "../../scripts/browser/start-mcp-app.mjs"

const argumentsForWorkspace = process.env.EPIC_WORKSPACE_CONTEXT ? { context: JSON.parse(process.env.EPIC_WORKSPACE_CONTEXT) } : {}

await startMcpApp({ publishedHost: process.argv[2], title: "Epic workspace", modules: process.env.MCP_MODULES ?? "reviews,workspace-catalog",
  launchers: [
    { name: "epic_open", arguments: { module: "workspace", ...argumentsForWorkspace } },
    { name: "workspace_open", arguments: argumentsForWorkspace },
  ],
  resourceUris: ["epic://workspace/mermaid.js", "epic://index/mermaid.js"], uiPath: process.env.EPIC_WORKSPACE_UI,
  Client, StdioClientTransport, rolldown, bridgeEntry: import.meta.resolve("@modelcontextprotocol/ext-apps/app-bridge") })
