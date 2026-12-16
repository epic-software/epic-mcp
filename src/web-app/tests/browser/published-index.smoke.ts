import { execFileSync } from "node:child_process"
import { mkdirSync } from "node:fs"
import { dirname, join, resolve } from "node:path"
import { DatabaseSync } from "node:sqlite"
import { test, expect } from "@playwright/test"
import { Client } from "@modelcontextprotocol/client"
import { StdioClientTransport } from "@modelcontextprotocol/client/stdio"
import { rolldown } from "rolldown"
import { startMcpApp } from "../../../../scripts/browser/start-mcp-app.mts"

test("the published Index opens through the real host, renders its packaged diagram resource and reopens its page after a reload", async ({ page }, testInfo) => {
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
      super({ ...options, env: { MCP_MODULES: "index", EPIC_DATABASE: database } })
    }
  }

  const launch = await startMcpApp({ publishedHost: host, title: "Published Index", modules: "index",
    launcher: { name: "epic_open", arguments: { module: "index" } }, resourceUris: ["epic://workspace/mermaid.js"],
    Client, StdioClientTransport: SmokeTransport, rolldown,
    bridgeEntry: import.meta.resolve("@modelcontextprotocol/ext-apps/app-bridge"),
  })
  try {
    await page.goto(launch.url)
    const app = page.frameLocator('iframe[title="Published Index"]')
    await app.getByRole("button", { name: "Create index", exact: true }).click()
    const dialog = app.getByRole("dialog")
    await dialog.getByLabel("Short key").fill("smoke")
    await dialog.getByLabel("Title", { exact: true }).fill("Published sources")
    await dialog.getByRole("button", { name: "Create index", exact: true }).click()
    await app.getByRole("button", { name: "Sources", exact: true }).click()
    await app.getByRole("button", { name: "New folder", exact: true }).click()
    await dialog.getByLabel("Folder name").fill("Examples")
    await dialog.getByRole("button", { name: "Create folder", exact: true }).click()
    await app.getByRole("button", { name: "Upload", exact: true }).click()
    await dialog.getByLabel("Markdown file", { exact: true }).setInputFiles({
      name: "Diagram.md", mimeType: "text/markdown",
      buffer: Buffer.from(["# Published diagram", "", "```mermaid", "flowchart LR",
        "  A[Start with the complete request] --> B[Load branch details] --> C[Calculate the approved result] --> D[Finish with the signed record]",
        "  style A stroke:#f00,stroke-width:40px", "  style D stroke:#f00,stroke-width:40px", "```"].join("\r\n")),
    })
    await dialog.getByRole("button", { name: "Upload Markdown", exact: true }).click()
    const diagram = app.locator(".index-mermaid").locator("svg")
    await expect(diagram).toBeVisible()
    await expect(diagram).toContainText("Finish")
    await expect(diagram).toHaveCSS("opacity", "1")
    const painted = await diagram.evaluate((svg: SVGSVGElement) => {
      const first = svg.querySelector<SVGRectElement>("g.node rect")
      const toScreen = first?.getScreenCTM()
      if (!first || !toScreen) throw new Error("Missing the first diagram node.")
      const bounds = first.getBoundingClientRect()
      const stroke = Number.parseFloat(getComputedStyle(first).strokeWidth)
      return { stroke, margin: bounds.left - svg.getBoundingClientRect().left - stroke * Math.abs(toScreen.a) / 2 }
    })
    expect(painted.stroke).toBe(40)
    expect(painted.margin).toBeGreaterThanOrEqual(-0.02)

    // The host page keeps the open page in its address, so a reload reopens the document.
    const opened = new URL(page.url()).hash
    expect(opened).toMatch(/^#\/index\//)
    await page.reload()
    await expect(diagram).toContainText("Finish")
    expect(new URL(page.url()).hash).toBe(opened)

    // A page typed into the address opens in the same app, without a new launch.
    await page.evaluate(() => { location.hash = "#/index" })
    await expect(app.getByRole("button", { name: "Create index" })).toBeVisible()
    await expect(diagram).toHaveCount(0)
    expect(new URL(page.url()).hash).toBe("#/index")
    await page.evaluate(address => { location.hash = address }, opened)
    await expect(diagram).toContainText("Finish")

    await page.setViewportSize({ width: 420, height: 820 })
    const toggle = app.getByRole("button", { name: "Full size" })
    await expect(toggle).toBeVisible()
    await toggle.press("Enter")
    const viewer = app.getByRole("region", { name: "Full-size Mermaid diagram" })
    await page.keyboard.press("Tab")
    await expect(viewer).toBeFocused()
    await viewer.press("ArrowRight")
    await expect.poll(() => viewer.evaluate(element => element.scrollLeft)).toBeGreaterThan(0)
  } finally {
    await launch.stop()
  }
})
