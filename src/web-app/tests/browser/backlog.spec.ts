import { readFileSync } from "node:fs"
import { expect, type Page } from "@playwright/test"
import type { View } from "../../src/features/backlog/gateway"
import { test } from "./fixtures/test"

async function selectBacklog(page: Page) {
  await page.goto("/epic-app.html?view=index&views=index,backlog&connected&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  const modules = app.getByRole("combobox", { name: "Epic module" })
  await modules.selectOption({ label: "Backlog" })
  await expect(modules).toHaveValue("backlog")
  return app
}

async function returnToBacklog(app: Awaited<ReturnType<typeof selectBacklog>>) {
  const body = app.locator("body")
  await body.evaluate(el => el.ownerDocument.defaultView?.history.back())
  await expect(app.getByRole("combobox", { name: "Epic module" })).toHaveValue("index")
  await body.evaluate(el => el.ownerDocument.defaultView?.history.forward())
  await expect(app.getByRole("combobox", { name: "Epic module", includeHidden: true })).toHaveValue("backlog")
}

test("Backlog shows only Milestones and holds an uncertain edit for exact replay",
  { tag: "@requirement:backlog-connected-planning" }, async ({ page }, testInfo) => {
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
        if (storage !== "connected") throw new Error("Backlog requires the platform")
        if (params.name === "backlog_catalog") {
          answer({ workspaces: [{ id: workspaceId, name: "Research team", code: "R" }] })
        } else if (params.name === "backlog_read" && args.workspaceId === workspaceId) {
          const backlogId = args.backlogId
          const backlogs = [{ id: workspaceId, name: "Naga" }, { id: "mobile", name: "Mobile" }]
          answer({ workspaceId, backlogId, backlogs, version: "read-version", progress: [], requirements: [], scenarios: [], currentScope: [], readiness: [],
            plan: { revision: item && backlogId === workspaceId ? 1 : 0, items: item && backlogId === workspaceId ? [item] : [], milestones: [], gates: [], tests: [],
              evidence: [], scenarios: [], decisions: [], baselines: [] } })
        } else if (params.name === "backlog_change" && args.workspaceId === workspaceId && args.change.expectedVersion === "read-version") {
          if (!previous) {
            previous = JSON.stringify(args)
            send({ isError: true, content: [{ type: "text", text: "Save unconfirmed" }], _meta: { "epic/writeOutcome": "Unknown" } })
          } else if (previous === JSON.stringify(args)) {
            item = args.change.item
            answer({ workspaceId, backlogId: args.change.backlogId, operationId: args.change.operationId, revision: 1 })
          }
        }
      }, true)
    })
    const app = await selectBacklog(page)
    const links = app.getByRole("navigation", { name: "Epic pages" }).getByRole("link")
    await expect(links).toHaveText(["Milestones"])
    await expect(links).toHaveAttribute("aria-current", "page")
    await expect(links).toHaveCSS("text-transform", "uppercase")
    await expect(app.getByText(/Connected · https:.*Research team/)).toBeVisible({ timeout: 15000 })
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
    const trail = app.getByRole("navigation", { name: "breadcrumb" })
    const backlog = trail.getByRole("combobox", { name: "Switch backlog" })
    await expect(trail.getByRole("combobox")).toHaveText(["Research team", "Naga"])
    await expect(trail.getByText("Backlog", { exact: true })).toHaveCount(0)
    await expect(app.getByRole("combobox", { name: "Active backlog" })).toHaveCount(0)
    await backlog.press("Enter")
    await expect(app.getByRole("option", { name: "Naga" })).toHaveAttribute("aria-selected", "true")
    await page.keyboard.press("ArrowDown")
    await expect(app.getByRole("option", { name: "Mobile" })).toBeFocused()
    await page.keyboard.press("Enter")
    await expect(app.getByText("Export customer history")).toHaveCount(0)
    await expect(backlog).toHaveText("Mobile")
    await expect(backlog).toBeFocused()
    await expect.poll(() => viewport.evaluate(el => el.scrollWidth - el.clientWidth)).toBe(0)
    await backlog.click()
    await app.getByRole("option", { name: "Naga", exact: true }).click()
    await expect(backlog).toHaveText("Naga")
    await expect(app.getByText("Export customer history")).toBeVisible()
    await resizeView(1440)
    await backlog.click()
    await expect(app.getByRole("option", { name: "Mobile" })).toBeVisible()
    await page.screenshot({ path: testInfo.outputPath("backlog-dropdown.png"), animations: "disabled" })
    await page.keyboard.press("Escape")
    await expect(backlog).toBeFocused()
    await page.screenshot({ path: testInfo.outputPath("milestones.png"), animations: "disabled" })
    await app.getByRole("button", { name: "New proposal" }).click()
    await dialog.getByLabel("Title").fill("Proposal draft")
    await returnToBacklog(app)
    await expect(dialog.getByLabel("Title")).toHaveValue("Proposal draft")
    await expect(app.getByRole("link", { name: /^Milestones$/i, includeHidden: true })).toHaveAttribute("aria-current", "page")
    await dialog.getByRole("button", { name: "Cancel" }).click()
    await dialog.getByRole("button", { name: "Discard draft" }).click()
    await app.getByRole("tab", { name: /Follow-up/ }).click()
    await expect(app.getByText("Export customer history")).toBeVisible()
    await app.locator("body").evaluate(el => { el.ownerDocument.location.hash = "#/backlog/local" })
    await expect(app.getByRole("link", { name: "Go to Backlog home" })).toBeVisible()
    await expect(app.getByRole("button", { name: "New proposal" })).toHaveCount(0)
  })

const planning = { tag: "@requirement:backlog-connected-planning" }
type Write = { storage: string; workspaceId: string; change?: { expectedVersion: string; item: { title: string; owner: string } }
  requirement?: { operationId: string; description: string } }

async function openPlan(page: Page, mode: "refresh" | "uncertain" | "mapping" | "workspace" | "wording") {
  const snapshot = new URL("../../../../tests/Payloads/backlog_read/connected.json", import.meta.url)
  const data: View = JSON.parse(readFileSync(snapshot, "utf8")).data
  await page.addInitScript(({ data, mode }) => {
    if (window !== window.top) return
    const writes: Write[] = []
    Object.assign(window, { writes })
    const research = { id: "workspace-1", code: "RSH", name: "Research" }
    const operations = { id: "workspace-3", code: "OPS", name: "Operations" }
    let catalogs = 0
    let reads = 0
    if (mode === "mapping") {
      const mappings = data.plan.gates[0].requirements
      if (!mappings?.length) throw new Error("The shared plan needs a gate mapping.")
      mappings[0].rationale = "Review all retained records.\n".repeat(90)
      mappings.push({ ...mappings[0], requirementId: "R2", rationale: null })
      data.requirements.push({ id: "R2", description: "Preserve the date", descriptionVersion: "v1" })
    }
    window.addEventListener("message", event => {
      const { method, params, id } = event.data ?? {}
      if (method !== "tools/call" || !params?.name?.startsWith("backlog_")) return
      event.stopImmediatePropagation()
      const args = params.arguments
      const { storage, workspaceId } = args
      if (storage !== "connected") throw new Error("Backlog requires the platform")
      const send = (result: unknown) => (event.source as Window).postMessage({ jsonrpc: "2.0", id, result }, { targetOrigin: location.origin })
      const answer = (value: unknown) => send({ content: [], structuredContent: { data: value, storage, host: "https://epic.test" } })
      const unknown = () => send({ isError: true, content: [{ type: "text", text: "Lost reply" }], _meta: { "epic/writeOutcome": "Unknown" } })
      if (params.name === "backlog_catalog") {
        catalogs++
        answer({ workspaces: catalogs > 1 ? [research, operations] : [research] })
      } else if (params.name === "backlog_read") {
        data.backlogId = workspaceId
        data.backlogs = [{ id: workspaceId, name: workspaceId === operations.id ? "Rollout" : "Main" }]
        reads++
        if (mode === "refresh" && reads === 2) {
          window.addEventListener("finishRefresh", () => {
            data.plan.items[0].title = "Someone else's title"
            answer({ ...data, workspaceId, version: "v2" })
          }, { once: true })
          document.documentElement.dataset.refresh = "held"
        } else answer({ ...data, workspaceId, version: "v1" })
      } else {
        writes.push(args)
        if (params.name === "backlog_requirement_save") {
          data.requirements[0].description = args.requirement.description
          data.requirements[0].descriptionVersion = "updated"
          unknown()
        } else if (mode === "uncertain" && writes.length === 1) unknown()
        else if (mode === "refresh") send({ isError: true, content: [{ type: "text", text: "Review the newer version" }],
          _meta: { "epic/writeOutcome": "NotCommitted" } })
        else answer({ workspaceId, backlogId: args.change.backlogId, operationId: args.change.operationId, revision: 12 })
      }
    }, true)
  }, { data, mode })
  const app = await selectBacklog(page)
  await expect(app.getByRole("button", { name: /g1.*Review/ })).toBeVisible({ timeout: 15000 })
  const dialog = app.getByRole("dialog")
  const writes = () => page.evaluate(() => (window as unknown as { writes: Write[] }).writes)
  return { app, dialog, writes }
}

test("an editor opened during refresh keeps the version that supplied its fields", planning, async ({ page }) => {
  const { app, dialog, writes } = await openPlan(page, "refresh")
  await app.getByRole("tab", { name: /Follow-up/ }).click()
  await app.getByRole("button", { name: "Refresh backlog" }).click()
  await expect(page.locator("html")).toHaveAttribute("data-refresh", "held")
  await app.getByRole("button", { name: /Check format/ }).click()
  await dialog.getByRole("button", { name: "Edit", exact: true }).click()
  await dialog.getByLabel("Owner").fill("Alex")
  await page.evaluate(() => window.dispatchEvent(new Event("finishRefresh")))
  await dialog.getByRole("button", { name: "Save work item" }).click()
  await expect(dialog.getByRole("alert")).toHaveText("Review the newer version")
  expect((await writes())[0].change).toMatchObject({ expectedVersion: "v1", item: { title: "Check format", owner: "Alex" } })
})

test("Back protects the exact retry for an untouched prefilled follow-up", planning, async ({ page }) => {
  const { app, dialog, writes } = await openPlan(page, "uncertain")
  await app.getByRole("button", { name: /g1.*Review/ }).click()
  await dialog.getByRole("button", { name: "Create follow-up" }).click()
  await dialog.getByRole("button", { name: "Save work item" }).click()
  const retry = dialog.getByRole("button", { name: "Retry same request" })
  await expect(retry).toBeVisible()
  await returnToBacklog(app)
  await retry.click()
  await expect(dialog).toHaveCount(0)
  const attempts = await writes()
  expect(attempts).toEqual([attempts[0], attempts[0]])
})

test("Back reopens earlier mappings before restoring the selected link", planning, async ({ page }) => {
  const { app, dialog } = await openPlan(page, "mapping")
  await app.getByRole("button", { name: /g1.*Review/ }).click()
  await dialog.getByText(/Mapping details/).first().click()
  const link = dialog.getByRole("button", { name: /R2.*Preserve the date/ })
  await link.scrollIntoViewIfNeeded()
  const body = dialog.getByRole("region", { name: "Record details" })
  const offset = await body.evaluate(el => el.scrollTop)
  await link.click()
  await expect(dialog.getByRole("heading", { name: "Preserve the date" })).toBeVisible()
  await dialog.getByRole("button", { name: "Back" }).click()
  await expect(dialog.locator("details").first()).toHaveJSProperty("open", true)
  await expect(link).toBeFocused()
  await expect(link).toBeInViewport()
  await expect(body).toHaveJSProperty("scrollTop", offset)
})

test("choosing the launch workspace after a catalogue refresh restores the write destination", planning, async ({ page }) => {
  const { app, dialog, writes } = await openPlan(page, "workspace")
  await expect(app.getByText(/Connected · https:.*Research/)).toBeVisible()
  await app.getByRole("button", { name: "Refresh backlog" }).click()
  const picker = app.getByRole("combobox", { name: "Switch workspace" })
  for (const name of ["Operations", "Research"]) {
    await picker.click()
    await app.getByRole("option", { name, exact: true }).click()
    await expect(picker).toHaveText(name)
    await expect(app.getByText("Connected · https://epic.test · " + name)).toBeVisible()
    await expect(app.getByRole("combobox", { name: "Switch backlog" })).toHaveText(name === "Operations" ? "Rollout" : "Main")
  }
  await app.getByRole("button", { name: "New proposal" }).click()
  await dialog.getByLabel("Title").fill("Research question")
  await dialog.getByRole("button", { name: "Save work item" }).click()
  await expect(dialog).toHaveCount(0)
  expect((await writes())[0]).toMatchObject({ storage: "connected", workspaceId: "workspace-1" })
})

test("a lost wording confirmation checks the saved text before another write", planning, async ({ page }) => {
  const { app, dialog, writes } = await openPlan(page, "wording")
  await app.getByRole("tab", { name: /Requirements/ }).click()
  await app.getByRole("button", { name: /R1.*Retain the export/ }).click()
  await dialog.getByRole("button", { name: "Edit", exact: true }).click()
  await dialog.getByLabel("Requirement wording").fill("Retain all rows")
  await dialog.getByRole("button", { name: "Save requirement" }).click()
  await expect(dialog).toHaveCount(0)
  await expect(app.getByRole("button", { name: /R1.*Retain all rows/ })).toBeVisible()
  const attempts = await writes()
  expect(attempts).toHaveLength(1)
  expect(attempts[0].requirement?.operationId).toBeTruthy()
})
