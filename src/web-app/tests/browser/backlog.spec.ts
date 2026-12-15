import { expect } from "@playwright/test"
import { test } from "./fixtures/test"

test("Backlog selects connected storage first and holds an uncertain edit for exact replay",
  { tag: "@requirement:backlog-connected-planning" }, async ({ page }) => {
    await page.addInitScript(() => {
      if (window !== window.top) return
      let previous: string | undefined
      let item: unknown
      window.addEventListener("message", event => {
        const { method, params, id } = event.data ?? {}
        if (method !== "tools/call" || !params?.name?.startsWith("backlog_")) return
        event.stopImmediatePropagation()
        const args = params.arguments
        const storage = args.storage
        const send = (result: unknown) => (event.source as Window).postMessage({ jsonrpc: "2.0", id, result }, { targetOrigin: location.origin })
        const answer = (data: unknown) => send({ content: [], structuredContent: { data, storage, host: "https://epic.test" } })
        const workspaceId = "workspace-1"
        const connected = storage === "connected"
        if (params.name === "backlog_catalog") {
          answer({ workspaces: [{ id: workspaceId, name: connected ? "Research team" : "Private research", code: "R" }] })
        } else if (params.name === "backlog_read" && args.workspaceId === workspaceId) {
          answer({ workspaceId, version: "read-version", progress: [], requirements: [], scenarios: [], currentScope: [], readiness: [],
            plan: { revision: item && connected ? 1 : 0, items: item && connected ? [item] : [], milestones: [], gates: [], tests: [],
              evidence: [], scenarios: [], decisions: [], baselines: [] } })
        } else if (params.name === "backlog_change" && connected && args.workspaceId === workspaceId && args.change.expectedVersion === "read-version") {
          if (!previous) {
            previous = JSON.stringify(args)
            send({ isError: true, content: [{ type: "text", text: "Save unconfirmed" }], _meta: { "epic/writeOutcome": "Unknown" } })
          } else if (previous === JSON.stringify(args)) {
            item = args.change.item
            answer({ workspaceId, operationId: args.change.operationId, revision: 1 })
          }
        }
      }, true)
    })
    await page.goto("/epic-app.html?view=backlog&connected&initial=research")
    const app = page.frameLocator("iframe[title=Epic]")
    await expect(app.getByText(/Connected · https:.*Research team/)).toBeVisible()
    const viewport = app.locator("html")
    // The test host adds its own margins. The embedded view owns the sheet width.
    const inset = await page.evaluate(() => window.innerWidth) - await viewport.evaluate(el => el.clientWidth)
    async function resizeView(width: number) {
      await page.setViewportSize({ width: width + inset, height: 860 })
      await expect.poll(() => viewport.evaluate(el => el.clientWidth)).toBe(width)
    }
    await resizeView(1536)
    await app.getByRole("button", { name: "New proposal" }).click()
    const dialog = app.getByRole("dialog")
    await expect.poll(() => dialog.evaluate(element => {
      const box = element.getBoundingClientRect()
      const frame = element.ownerDocument.documentElement
      return [box.top, box.right - frame.clientWidth, box.height - frame.clientHeight, box.width]
    })).toEqual([0, 0, 0, 896])
    await resizeView(1920)
    await expect(dialog).toHaveCSS("width", "992px")
    await resizeView(768)
    await expect.poll(() => dialog.evaluate(el => el.getBoundingClientRect().width / el.ownerDocument.documentElement.clientWidth)).toBeCloseTo(0.8, 2)
    await resizeView(1440)
    await dialog.getByLabel("Title").fill("Export customer history")
    await dialog.getByRole("button", { name: "Save work item" }).click()
    await expect(dialog.getByLabel("Title")).toBeDisabled()
    await dialog.getByRole("button", { name: "Retry same request" }).click()
    await expect(app.getByText("Export customer history")).toBeVisible()
    const chart = app.getByRole("region", { name: "Verification summary" }).locator("div").first()
    const accent = await chart.evaluate(element => {
      const probe = element.ownerDocument.createElement("span")
      probe.style.backgroundColor = "var(--accent)"
      element.append(probe)
      const color = getComputedStyle(probe).backgroundColor
      probe.remove()
      return color
    })
    await expect(chart).toHaveCSS("background-color", accent)
    const row = app.getByRole("button", { name: /Export customer history/ })
    await row.click()
    await expect(dialog.getByRole("button", { name: "Close details" })).toBeFocused()
    await resizeView(390)
    await expect.poll(() => dialog.evaluate(el => el.getBoundingClientRect().width)).toBe(await viewport.evaluate(el => el.clientWidth))
    await expect.poll(() => dialog.evaluate(el => el.scrollWidth - el.clientWidth)).toBe(0)
    await page.keyboard.press("Escape")
    await expect(row).toBeFocused()
    await resizeView(1440)
    await app.getByRole("link", { name: "Local backlog" }).click()
    await expect(app.getByText(/Local · This PC · Private research/)).toBeVisible()
    await expect(app.getByText("Export customer history")).toHaveCount(0)
    await app.getByRole("button", { name: "New proposal" }).click()
    await dialog.getByLabel("Title").fill("Private draft")
    await app.locator("body").evaluate(body => body.ownerDocument.defaultView?.history.back())
    const guard = app.getByRole("dialog", { name: "Discard drafts?" })
    await guard.getByRole("button", { name: "Keep drafts" }).click()
    await expect(dialog.getByLabel("Title")).toHaveValue("Private draft")
    await expect(app.getByRole("link", { name: "Local backlog", includeHidden: true })).toHaveAttribute("aria-current", "page")
    await dialog.getByRole("button", { name: "Cancel" }).click()
    await dialog.getByRole("button", { name: "Discard draft" }).click()
    await app.getByRole("link", { name: "Connected backlog" }).click()
    await app.getByRole("tab", { name: /Follow-up/ }).click()
    await expect(app.getByText("Export customer history")).toBeVisible()
  })
