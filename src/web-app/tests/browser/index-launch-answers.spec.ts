import { expect, type Page } from "@playwright/test"
import { test } from "./fixtures/test"

// Some clients show the app but run none of its calls. For them the launch carries the answers to the first reads of
// the opening page, and the app shows those answers instead of an empty page. A client that runs the calls reads live.
// Only the answers of the fixture list the index "Launch brief".

/** Records the name of every tool call that the app sends to the host. */
async function recordToolCalls(page: Page) {
  await page.addInitScript(() => {
    if (window !== window.top) return
    const calls: string[] = []
    Object.assign(window, { toolCalls: calls })
    window.addEventListener("message", event => {
      const data = event.data as { method?: string; params?: { name?: string } } | undefined
      if (data?.method === "tools/call") calls.push(String(data.params?.name))
    })
  })
  return () => page.evaluate(() => (window as unknown as { toolCalls: string[] }).toolCalls)
}

test("a client without server tools shows the Connected indexes dashboard from the answers of the launch", { tag: "@requirement:epic-shell-browser-launch-answers" }, async ({ page }) => {
  const toolCalls = await recordToolCalls(page)

  await page.goto("/epic-app.html?guide&connected&noServerTools&launchAnswers&initial=research")

  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("navigation", { name: "Indexes", exact: true }).getByRole("button", { name: "Launch brief", exact: true })).toBeVisible()
  // The dossier lists are read after the catalog. Once both groups show their lists, every read of the page has been made.
  await expect(app.getByRole("region", { name: "Guide", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()
  await expect(app.getByRole("region", { name: "Launch brief", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()
  const notice = app.getByRole("status").filter({ hasText: "This client does not offer Epic its tools" })
  await expect(notice).toBeVisible()
  await expect(notice.locator("time")).toHaveAttribute("datetime", "2026-12-15T10:00:00+00:00")
  expect(await toolCalls()).toEqual([])
})

test("a client with server tools reads the Connected indexes dashboard live even when the launch carries answers", { tag: "@requirement:epic-shell-browser-launch-answers" }, async ({ page }) => {
  const toolCalls = await recordToolCalls(page)

  await page.goto("/epic-app.html?guide&connected&launchAnswers&initial=research")

  const app = page.frameLocator("iframe[title=Epic]")
  const rail = app.getByRole("navigation", { name: "Indexes", exact: true })
  await expect(rail.getByRole("button", { name: "Guide", exact: true })).toBeVisible()
  // This host offers no dossiers for its indexes, so the live dossier reads end in its refusal and not in the empty lists of the answers.
  await expect(app.getByRole("status").filter({ hasText: "The host that this installation is connected to does not offer it." })).toBeVisible()
  await expect(rail.getByRole("button", { name: "Launch brief", exact: true })).toHaveCount(0)
  await expect(app.getByRole("status").filter({ hasText: "does not offer Epic its tools" })).toHaveCount(0)
  expect(await toolCalls()).toContain("index_catalog")
})
