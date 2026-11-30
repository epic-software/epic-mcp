import { Client } from "@modelcontextprotocol/client"
import { StdioClientTransport } from "@modelcontextprotocol/client/stdio"
import { rolldown } from "rolldown"
import { startMcpApp } from "../../scripts/browser/start-mcp-app.mjs"

const designer = process.argv[3] === "designer"
const context = process.env.EPIC_WORKSPACE_CONTEXT ? { context: JSON.parse(process.env.EPIC_WORKSPACE_CONTEXT) } : {}
const configuredModules = process.env.MCP_MODULES ?? (designer ? "designer" : "reviews,workspace-catalog")
const modules = designer && !configuredModules.split(",").some(module => module.trim() === "designer")
  ? [configuredModules.trim(), "designer"].filter(Boolean).join(",")
  : configuredModules
const launch = { name: "epic_open", arguments: { module: designer ? "designer" : "workspace", ...context } }

await startMcpApp({ publishedHost: process.argv[2], title: designer ? "Epic Designer" : "Epic workspace", modules,
  launchers: designer ? [launch] : [launch, { name: "workspace_open", arguments: context }],
  resourceUris: ["epic://workspace/mermaid.js", "epic://index/mermaid.js"], uiPath: process.env.EPIC_WORKSPACE_UI,
  Client, StdioClientTransport, rolldown, bridgeEntry: import.meta.resolve("@modelcontextprotocol/ext-apps/app-bridge") })
