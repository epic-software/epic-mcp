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
    await app.getByRole("button", { name: "New proposal" }).click()
    const dialog = app.getByRole("dialog")
    await dialog.getByLabel("Title").fill("Export customer history")
    await dialog.getByRole("button", { name: "Save work item" }).click()
    await expect(dialog.getByLabel("Title")).toBeDisabled()
    await dialog.getByRole("button", { name: "Retry same request" }).click()
    await expect(app.getByText("Export customer history")).toBeVisible()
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
