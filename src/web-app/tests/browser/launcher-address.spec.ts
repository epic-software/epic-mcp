import { readFile } from "node:fs/promises"
import { expect, type Page } from "@playwright/test"
import { test } from "./fixtures/test"
import { rolldown } from "rolldown"
import { startMcpApp } from "../../../../scripts/browser/start-mcp-app.mts"

// The page of the browser launcher itself, around the built app. The fake client stands in for the published host.
const viewUri = "ui://epic/app"
const settings = "#/workspace/settings"
const changes = "#/workspace/changes"

const payload = async (path: string): Promise<unknown> => JSON.parse(await readFile(new URL(`../../../../tests/Payloads/${path}.json`, import.meta.url), "utf8"))

const launcher = test.extend<{ url: string }>({
  // biome-ignore lint/correctness/noEmptyPattern: Playwright reads the fixtures a fixture needs from this pattern.
  url: async ({}, use) => {
    const view = await readFile(new URL("../../dist-mcp/epic.html", import.meta.url), "utf8")
    const { pages } = await payload("settings_pages_list/seeded") as { pages: { id: string }[] }
    const data: Record<string, unknown> = {
      epic_open: await payload("epic_open/workspace-entry"),
      settings_pages_list: { pages: pages.filter(page => page.id === "workspace.context") },
      settings_page_get: await payload("settings_page_get/seeded"),
    }
    class SettingsClient {
      async connect() {}
      async close() {}
      async listTools() {
        return { tools: Object.keys(data).map(name => ({ name, _meta: { ui: name === "epic_open" ? { resourceUri: viewUri } : { visibility: ["app"] } } })) }
      }
      async readResource() { return { contents: [{ uri: viewUri, mimeType: "text/html;profile=mcp-app", text: view }] } }
      async callTool({ name }: { name: string }) { return { content: [], structuredContent: data[name] } }
    }
    class FixtureTransport { stderr = { pipe() {} } }
    const launch = await startMcpApp({ publishedHost: "Epic.Mcp.Host.dll", title: "Launcher address test", modules: "workspace",
      launcher: { name: "epic_open" }, Client: SettingsClient, StdioClientTransport: FixtureTransport, rolldown,
      bridgeEntry: import.meta.resolve("@modelcontextprotocol/ext-apps/app-bridge") })
    await use(launch.url)
    await launch.stop()
  },
})

/** Types addresses one after another, before the page hears of the first. */
const type = (page: Page, ...addresses: string[]) => page.evaluate(typed => { for (const address of typed) location.hash = address }, addresses)
const address = (page: Page) => new URL(page.url()).hash

launcher("a page typed into the launcher's address asks before it discards a draft", { tag: "@requirement:epic-shell-browser-reload-page" }, async ({ page, url }) => {
  await page.goto(url + settings)
  const app = page.frameLocator("iframe")
  const draft = app.getByRole("checkbox", { name: "Ask before linking" })
  const guard = app.getByRole("dialog", { name: "Discard drafts?" })
  await draft.check()

  await type(page, changes)
  await expect(guard).toContainText("Leaving this page discards the open draft in Workspace linking.")
  expect(address(page)).toBe(settings)
  await guard.getByRole("button", { name: "Keep drafts" }).click()
  await expect(guard).toHaveCount(0)
  await expect(draft).toBeChecked()
  expect(address(page)).toBe(settings)

  // Of several addresses in a row the last one opens. One that names no page is put back and does not count.
  await type(page, "#/workspace/review", changes, "#settings")
  await expect(guard).toBeVisible()
  expect(address(page)).toBe(settings)
  await guard.getByRole("button", { name: "Discard drafts" }).click()
  await expect.poll(() => address(page)).toBe(changes)
  await expect(draft).toHaveCount(0)

  // Without a draft the page opens at once, and the discarded draft is gone.
  await type(page, settings)
  await expect(draft).not.toBeChecked()
  await expect.poll(() => address(page)).toBe(settings)
})

launcher("a page typed before the app has loaded opens in the app", { tag: "@requirement:epic-shell-browser-reload-page" }, async ({ page, url }) => {
  let load = () => {}
  const held = new Promise<void>(resolve => { load = resolve })
  await page.route("**/view", async route => {
    await held
    await route.continue()
  })
  await page.goto(url + changes, { waitUntil: "commit" })
  await expect.poll(() => page.locator("iframe").getAttribute("src")).toContain(changes)
  await type(page, settings)
  load()
  await expect(page.frameLocator("iframe").getByRole("checkbox", { name: "Ask before linking" })).toBeVisible()
  expect(address(page)).toBe(settings)
})

launcher("the installed dashboard keeps its key when a page replaces the launch fragment", { tag: "@requirement:epic-shell-browser-reload-page" }, async ({ page, url }) => {
  // The installed shell receives the key in the link instead of the developer launcher's data attribute.
  await page.addInitScript(() => {
    if (window !== window.top) return
    document.addEventListener("readystatechange", () => {
      const { dataset } = document.documentElement
      if (document.readyState !== "interactive" || !dataset.bridgeToken) return
      sessionStorage.setItem("printedKey", dataset.bridgeToken)
      delete dataset.bridgeToken
    })
  })
  await page.goto(url)
  await expect(page.locator("#status")).toHaveText("Open the dashboard link printed by Epic.")
  await type(page, "#key=" + await page.evaluate(() => sessionStorage.getItem("printedKey")))
  await expect(page.locator("#status")).toBeHidden({ timeout: 20000 })
  await type(page, settings)
  const draft = page.frameLocator("iframe").getByRole("checkbox", { name: "Ask before linking" })
  await expect(draft).toBeVisible()
  await expect.poll(() => address(page)).toBe(settings)
  await page.reload()
  await expect(draft).toBeVisible()
  expect(address(page)).toBe(settings)
})
