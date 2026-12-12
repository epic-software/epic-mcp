import { expect, test, type Frame, type Page } from "@playwright/test"

// Playwright hides scrollbars in headless Chromium, and a hidden scrollbar cannot disappear.
test.use({ launchOptions: { ignoreDefaultArgs: ["--hide-scrollbars"] }, viewport: { width: 1280, height: 320 } })

function layout(frame: Page | Frame) {
  return frame.evaluate(() => ({
    scrollbar: window.innerWidth - document.documentElement.clientWidth,
    content: document.querySelector("[data-epic-page-content]")?.getBoundingClientRect().toJSON(),
  }))
}

const requirement = { tag: "@requirement:epic-shell-browser-open-menus" }

test("the Flags page keeps its scrollbar and layout while a filter or view menu is open", requirement, async ({ page }) => {
  await page.goto("/?mode=flag-detail#/workspace/review/flags")
  await expect(page.getByRole("link", { name: "Details FLG-2", exact: true })).toBeVisible()
  const before = await layout(page)
  expect(before.scrollbar).toBeGreaterThan(0)

  await page.getByRole("button", { name: "Filters", exact: true }).click()
  for (const name of ["Severity", "Repository"]) {
    await page.getByRole("combobox", { name, exact: true }).click()
    await expect(page.getByRole("listbox")).toBeVisible()
    expect(await layout(page)).toEqual(before)
    await page.keyboard.press("Escape")
    await expect(page.getByRole("listbox")).toHaveCount(0)
  }
  await page.keyboard.press("Escape")
  await page.getByRole("button", { name: "View", exact: true }).click()
  await expect(page.getByRole("menu")).toBeVisible()
  expect(await layout(page)).toEqual(before)
})

test("the Pull requests page keeps its scrollbar and layout while its filter is open", requirement, async ({ page }) => {
  await page.goto(`/epic-app.html?view=workspace&reviews&twoWorkspaces&repositoryPull&page=${encodeURIComponent("#/workspace/repositories/pull-requests")}`)
  const app = page.frameLocator("iframe")
  await expect(app.locator('[data-slot="card-footer"]').getByRole("button", { name: "Review", exact: true })).toBeVisible()
  const frame = page.frames().find(item => item !== page.mainFrame())
  if (!frame) throw new Error("The Epic frame is missing.")
  const before = await layout(frame)
  expect(before.scrollbar).toBeGreaterThan(0)
  await app.getByRole("button", { name: "Filter", exact: true }).click()
  await expect(app.getByRole("menu")).toBeVisible()
  expect(await layout(frame)).toEqual(before)
})

for (const [kind, url, button] of [
  ["dialog", "/?mode=flag-detail#/workspace/review/flags/flag%2Fretry", "Dismiss"],
  ["sheet", "/finding-quickview.html", "Quickview FND-001"],
] as const) test(`a ${kind} still locks the page behind it`, requirement, async ({ page }) => {
  await page.goto(url)
  await page.getByRole("button", { name: button, exact: true }).click()
  await expect(page.getByRole("dialog")).toBeVisible()
  await expect(page.locator("body")).toHaveCSS("overflow-y", "hidden")
})
