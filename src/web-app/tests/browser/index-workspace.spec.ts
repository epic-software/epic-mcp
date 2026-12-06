import { expect, test, type Page } from "@playwright/test"

// Records the tools the app calls through the test host, in order.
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
  return (name: string) => page.evaluate(tool => (window as unknown as { toolCalls: string[] }).toolCalls
    .filter(call => call === tool).length, name)
}

function appHash(page: Page) {
  return () => page.frameLocator("iframe[title=Epic]").locator("body").evaluate(body => body.ownerDocument.location.hash)
}

test("an Index navigation that changes the route reads each dossier list once", async ({ page }) => {
  const calls = await recordToolCalls(page)
  await page.goto("/epic-app.html?guide&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  const rail = app.getByRole("navigation", { name: "Indexes", exact: true })
  const settled = async () => {
    await expect(app.getByText("0 dossiers")).toBeVisible()
    await page.waitForTimeout(500)
    return calls("index_dossier_list")
  }
  const start = await settled()

  // The hash stays #/index, so this click shows what one panel mount reads.
  await rail.getByRole("button", { name: "Dashboard", exact: true }).click()
  const dashboard = await settled()
  const mount = dashboard - start
  expect(mount).toBeGreaterThan(0)

  await rail.getByRole("button", { name: "Guide", exact: true }).click()
  await expect.poll(appHash(page)).toBe("#/index/GUIDE")
  const guide = await settled()
  expect(guide - dashboard).toBe(mount)

  await rail.getByRole("button", { name: "Dashboard", exact: true }).click()
  await expect.poll(appHash(page)).toBe("#/index")
  expect(await settled() - guide).toBe(mount)
})

test("Back to an index of the previous workspace keeps the selected workspace and finds no index", async ({ page }) => {
  await page.goto("/epic-app.html?guide&dossier&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  const hash = appHash(page)
  const picker = app.getByRole("combobox", { name: "Switch workspace" })
  await expect(picker).toHaveText("Research")
  await app.getByRole("button", { name: "Guide", exact: true }).click()
  await expect.poll(hash).toBe("#/index/GUIDE")
  await app.getByRole("button", { name: "Sources", exact: true }).click()
  await expect.poll(hash).toBe("#/index/GUIDE/sources")
  await picker.click()
  await app.getByRole("option", { name: "Operations" }).click()
  await expect(app.getByText("This workspace has no indexes yet.")).toBeVisible()

  await app.locator("body").evaluate(body => body.ownerDocument.defaultView?.history.back())
  await expect.poll(hash).toBe("#/index/GUIDE")
  await expect(picker).toHaveText("Operations")
  await expect(app.getByRole("heading", { name: "Index not found" })).toBeVisible()
  await expect(app.getByRole("region", { name: "Research dossiers" })).toHaveCount(0)
  await expect(app.getByRole("button", { name: "Create dossier" })).toHaveCount(0)
})
