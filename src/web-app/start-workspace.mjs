import { Client } from "@modelcontextprotocol/client"
import { StdioClientTransport } from "@modelcontextprotocol/client/stdio"
import { rolldown } from "rolldown"
import { startMcpApp } from "../../scripts/browser/start-mcp-app.mts"

const view = process.argv[3] ?? "workspace"
const designer = view === "designer"
const context = process.env.EPIC_WORKSPACE_CONTEXT ? { context: JSON.parse(process.env.EPIC_WORKSPACE_CONTEXT) } : {}
const configuredModules = process.env.MCP_MODULES ?? (view === "workspace" ? "reviews,workspace-catalog" : view)
// Reviews is part of the Workspace view, so selecting either one enables that view.
const enabledBy = view === "workspace" ? ["workspace", "reviews"] : [view]
const modules = !configuredModules.split(",").some(module => enabledBy.includes(module.trim()))
  ? [configuredModules.trim(), view].filter(Boolean).join(",")
  : configuredModules
const launch = { name: "epic_open", arguments: { module: view, ...context } }

await startMcpApp({ publishedHost: process.argv[2], title: view === "workspace" ? "Epic" : designer ? "Epic Designer" : "Epic Index", modules,
  launcher: launch,
  resourceUris: ["epic://workspace/mermaid.js"], uiPath: process.env.EPIC_WORKSPACE_UI,
  Client, StdioClientTransport, rolldown, bridgeEntry: import.meta.resolve("@modelcontextprotocol/ext-apps/app-bridge") })
