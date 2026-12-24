import { expect, test, type Page } from "@playwright/test"

/** What a shell with its own pages says about bare headings and labels. It reaches the shared views in it as well. */
const shellRules = `@layer base {
  h1 { font-size: 31px; line-height: 1.1; font-weight: 600; letter-spacing: -.045em; }
  h2 { font-size: 18px; line-height: 28px; font-weight: 600; letter-spacing: -.025em; }
  h3 { font-size: 16px; font-weight: 600; letter-spacing: -.018em; }
  label, legend { font-size: 14px; line-height: 20px; font-weight: 500; }
  label:has(> input:not([type="radio"], [type="checkbox"])) { display: grid; gap: 8px; }
}`

const looks = (page: Page) => page.locator("[data-epic-ui] :is(h1, h2, h3, label, legend, input):not(.sr-only)").evaluateAll(elements => elements.map(element => {
  const { fontSize, fontWeight, lineHeight, letterSpacing } = getComputedStyle(element)
  return [element.tagName + " " + (element.textContent || element.getAttribute("aria-label")), fontSize, fontWeight, lineHeight, letterSpacing].join(" | ")
}))

/** Adds the rules of the shell and takes them away again. */
async function keepsItsLook(page: Page) {
  const own = await looks(page)
  expect(own.length).toBeGreaterThan(0)
  const rules = await page.addStyleTag({ content: shellRules })
  expect.soft(await looks(page)).toEqual(own)
  await rules.evaluate(element => (element as HTMLStyleElement).remove())
}

test("the header of the app has the flask, and one height in every module", async ({ page }) => {
  const heights: number[] = []
  for (const view of ["index", "backlog"]) {
    await page.goto("/epic-app.html?view=index&views=index,backlog&connected&initial=research")
    const app = page.frameLocator("iframe")
    await app.getByRole("combobox", { name: "Epic module" }).selectOption(view)
    await expect(app.getByRole("combobox", { name: "Epic module" })).toHaveValue(view)
    if (view === "backlog") await expect(app.getByRole("navigation", { name: "Epic pages" })).toBeVisible()
    await expect(app.getByRole("link", { name: "Epic home" }).locator("svg")).toHaveCount(2)
    heights.push(await app.locator("header").first().evaluate(element => element.getBoundingClientRect().height))
  }
  expect(heights).toEqual([49, 49])
})

test("Index looks the same in a shell that styles bare headings and labels", async ({ page }) => {
  await page.goto("/index-view.html")
  await expect(page.getByRole("button", { name: /Pump test/ })).toBeVisible()
  await keepsItsLook(page)
  await page.getByRole("button", { name: /Pump test/ }).click()
  await expect(page.getByRole("heading", { name: "Executive summary" })).toBeVisible()
  await expect(page.getByRole("heading", { name: "Executive summary" })).toHaveCSS("font-size", "18px")
  await keepsItsLook(page)
  await page.getByRole("button", { name: "Activity log" }).click()
  await expect(page.getByRole("heading", { name: "Activity log" })).toBeVisible()
  await expect(page.getByRole("heading", { name: "Revision 3" })).toBeVisible()
  await keepsItsLook(page)
  await page.getByRole("button", { name: "Uploads & sources" }).click()
  await expect(page.getByRole("heading", { name: "Attached sources" })).toBeVisible()
  await keepsItsLook(page)
  await page.getByRole("button", { name: "Edit dossier" }).click()
  await expect(page.getByLabel("Dossier title")).toBeVisible()
  await keepsItsLook(page)
  for (const place of [{ view: "sources" }, { view: "sources", documentId: "7k2m9qxc" }, { view: "index", shortKey: "gone" }]) {
    await page.goto("/index-view.html?place=" + encodeURIComponent(JSON.stringify({ workspaceId: "10000000-0000-0000-0000-000000000010", shortKey: "wire", ...place })))
    await expect(page.getByRole("heading", { level: 1 }).first()).toBeVisible()
    await keepsItsLook(page)
  }
})

test("Designer looks the same in a shell that styles bare headings and labels", { tag: "@requirement:designer-browser-shared-view" }, async ({ page }) => {
  await page.goto("/designer-view.html?scenario=accept")
  for (const tab of ["Overview", "Process", "Requirements", "Work items"]) {
    await page.getByRole("tab", { name: tab, exact: true }).click()
    await expect(page.getByRole("tabpanel", { name: tab, exact: true })).not.toContainText("Loading")
    await keepsItsLook(page)
  }
  await page.getByRole("button", { name: "Edit scenario" }).click()
  await expect(page.getByRole("dialog")).toBeVisible()
  await keepsItsLook(page)
})

test("Backlog looks the same in a shell that styles bare headings and labels", async ({ page }) => {
  await page.goto("/backlog-view.html")
  await expect(page.getByRole("heading", { level: 1 })).toBeVisible()
  for (const tab of await page.getByRole("tab").all()) {
    await tab.click()
    await keepsItsLook(page)
  }
  for (const name of ["New proposal", "New milestone"]) {
    await page.getByRole("button", { name }).first().click()
    await expect(page.getByRole("dialog")).toBeVisible()
    await keepsItsLook(page)
    await page.getByRole("dialog").getByRole("button", { name: /Cancel|Close/ }).first().click()
    await expect(page.getByRole("dialog")).toHaveCount(0)
  }
})

test("Reviews looks the same in a shell that styles bare headings and labels", async ({ page }) => {
  await page.goto("/reviews-view.html")
  await expect(page.locator(".entry").first()).toBeVisible()
  await keepsItsLook(page)
  await page.locator(".entry").first().click()
  await expect(page.getByRole("dialog").getByText("Independently verified")).toBeVisible()
  await keepsItsLook(page)
})
