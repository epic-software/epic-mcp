import { Client } from "@modelcontextprotocol/client"
import { StdioClientTransport } from "@modelcontextprotocol/client/stdio"
import { rolldown } from "rolldown"
import { startMcpApp } from "../../scripts/start-mcp-app.mjs"

await startMcpApp({ publishedHost: process.argv[2], title: "Epic Workspace", modules: "reviews,workspace-catalog,domain-driven-design,workspace",
  launchTool: "workspace_open", resourceUris: ["epic://workspace/mermaid.js"], uiPath: process.env.EPIC_WORKSPACE_UI,
  Client, StdioClientTransport, rolldown, bridgeEntry: import.meta.resolve("@modelcontextprotocol/ext-apps/app-bridge") })
