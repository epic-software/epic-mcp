import { execFileSync } from "node:child_process"
import { mkdirSync } from "node:fs"
import { dirname, join, resolve } from "node:path"
import { DatabaseSync } from "node:sqlite"
import type { TestInfo } from "@playwright/test"
import { Client } from "@modelcontextprotocol/client"
import { StdioClientTransport } from "@modelcontextprotocol/client/stdio"
import { rolldown } from "rolldown"
import { startMcpApp } from "../../../../scripts/browser/start-mcp-app.mts"

export async function publishedApp(view: "index" | "backlog", title: string, testInfo: TestInfo, connected = false) {
  const configured = process.env.EPIC_PACKAGED_BROWSER_HOST
  if (!configured) throw new Error("Set EPIC_PACKAGED_BROWSER_HOST to a published Epic.Mcp.Host.dll.")
  const host = resolve(configured)
  const database = testInfo.outputPath("epic.db")
  mkdirSync(dirname(database), { recursive: true })
  execFileSync("dotnet", [join(dirname(host), "Epic.Database.Migrations.dll"), "prepare", database], { timeout: 60_000 })
  const seed = new DatabaseSync(database)
  try {
    seed.prepare("INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name) VALUES (?, ?, ?, ?)")
      .run("10000000-0000-0000-0000-000000000010", "99b7162e-af26-46ca-90bf-1c4b4363538a", "SMOKE", "Smoke workspace")
  } finally { seed.close() }

  class SmokeTransport extends StdioClientTransport {
    constructor(options: ConstructorParameters<typeof StdioClientTransport>[0]) {
      super({ ...options, env: {
        MCP_MODULES: view, EPIC_DATABASE: database,
        ...(connected && { EPIC_HOSTED_URL: "https://epic.invalid", EPIC_HOSTED_CLIENT_ID: "browser-test" }),
      } })
    }
  }

  return startMcpApp({ publishedHost: host, title, modules: view,
    launcher: { name: "epic_open", arguments: { module: view } }, resourceUris: ["epic://workspace/mermaid.js"],
    Client, StdioClientTransport: SmokeTransport, rolldown,
    bridgeEntry: import.meta.resolve("@modelcontextprotocol/ext-apps/app-bridge"),
  })
}
