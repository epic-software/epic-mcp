import { Client } from "@modelcontextprotocol/client"
import { StdioClientTransport } from "@modelcontextprotocol/client/stdio"
import { rolldown } from "rolldown"
import { startMcpApp } from "../../scripts/browser/start-mcp-app.mts"

await startMcpApp({ publishedHost: process.argv[2], title: "Epic Index", modules: "index", launchers: [{ name: "epic_open", arguments: { module: "index" } }, { name: "index_open" }],
  resourceUris: ["epic://workspace/mermaid.js"], Client, StdioClientTransport, rolldown, bridgeEntry: import.meta.resolve("@modelcontextprotocol/ext-apps/app-bridge") })
