import { expect, type FrameLocator, type Page } from "@playwright/test"
import { test } from "./fixtures/test"
import { moduleTitle, openModuleHome, switchModule } from "./fixtures/modules"

test.use({ viewport: { width: 1920, height: 1080 } })

const designer = "/epic-app.html?view=designer&views=designer,index&twoWorkspaces&linked=zulu&scenarios"
const appHash = (app: FrameLocator) => app.locator("body").evaluate(body => body.ownerDocument.location?.hash)
const releaseSave = (page: Page) => page.evaluate(() => window.dispatchEvent(new Event("release-scenario-save")))

for (const departure of ["view", "workspace"] as const) {
  test(`a Designer save that finishes after a ${departure} change leaves the current page in place`, { tag: "@requirement:designer-browser-draft-retention" }, async ({ page }) => {
    await page.goto(`${designer}&holdScenarioSave`)
    const app = page.frameLocator("iframe")
    await app.getByRole("button", { name: "Edit scenario" }).click()
    const draft = app.getByRole("dialog", { name: "Edit scenario" })
    await draft.getByLabel("Title", { exact: true }).fill("CRM renamed")
    await draft.getByRole("button", { name: "Save scenario", exact: true }).click()
    await expect(page.locator("html")).toHaveAttribute("data-held-scenario-save", "true")
    await switchModule(app, "index")
    await expect.poll(() => appHash(app)).toBe("#/index")

    if (departure === "view") {
      await releaseSave(page)
      await expect(app.locator("[data-epic-module=designer] [data-scenario=CRM]")).toHaveText("CRM renamed")
      await expect(moduleTitle(app)).toHaveAccessibleName("Epic Index")
      expect(await appHash(app)).toBe("#/index")
      await switchModule(app, "designer")
      await expect(app.getByRole("heading", { name: "CRM renamed", level: 1 })).toBeVisible()
      await expect(draft).toHaveCount(0)
      return
    }

    const workspaces = app.getByRole("combobox", { name: "Switch workspace" })
    await workspaces.click()
    await app.getByRole("option", { name: "Alpha" }).click()
    const guard = app.getByRole("dialog", { name: "Discard drafts?" })
    await guard.getByRole("button", { name: "Discard drafts" }).click()
    await expect(workspaces).toHaveText("Alpha")
    await releaseSave(page)
    await switchModule(app, "designer")
    await expect(app.getByRole("combobox", { name: "Context definition" })).toHaveText("Select context definition")
    expect(await appHash(app)).toBe("#/designer")
    await expect(app.getByText("The requested context definition is unavailable.")).toHaveCount(0)
  })
}

test("Designer keeps the shown default scenario when the reorder moves it", { tag: "@requirement:designer-browser-scenario-order" }, async ({ page }) => {
  await page.goto(`${designer}&reorder`)
  const app = page.frameLocator("iframe")
  const navigation = app.getByRole("navigation", { name: "Scenarios" })
  const crm = navigation.getByRole("button", { name: "CRM", exact: true })
  await expect(app.getByRole("heading", { name: "CRM", level: 1 })).toBeVisible()
  await expect(crm).toHaveAttribute("aria-current", "page")
  expect(await appHash(app)).toBe("#/designer")
  await crm.focus()
  await crm.press("Alt+ArrowDown")
  await expect(navigation.getByText("Scenario order saved.", { exact: true })).toBeAttached()
  await expect(navigation.locator("[data-scenario]").first()).toHaveAttribute("data-scenario", "MEZ")
  await expect(app.getByRole("heading", { name: "CRM", level: 1 })).toBeVisible()
  await expect(crm).toHaveAttribute("aria-current", "page")
  expect(await appHash(app)).toBe("#/designer/pricing/CRM")
})

test("Designer keeps the page behind an open scenario editor out of reach", { tag: "@requirement:designer-browser-draft-retention" }, async ({ page }) => {
  await page.goto(designer)
  const app = page.frameLocator("iframe")
  const navigation = app.getByRole("navigation", { name: "Scenarios" })
  const edit = await app.getByRole("button", { name: "Edit scenario" }).boundingBox()
  const create = await navigation.getByRole("button", { name: "New process in Opportunity creation" }).boundingBox()
  const mez = await navigation.getByRole("button", { name: "MEZ", exact: true }).boundingBox()
  const centre = (box: { x: number; y: number; width: number; height: number } | null) => {
    if (!box) throw new Error("The control is not displayed.")
    return [box.x + box.width / 2, box.y + box.height / 2] as const
  }

  await navigation.getByRole("button", { name: "New process in Opportunity creation" }).click()
  const draft = app.getByRole("dialog", { name: "New process" })
  await draft.getByLabel("Title", { exact: true }).fill("Unsaved new process")
  for (const control of [edit, create, mez]) await page.mouse.click(...centre(control))

  await expect(draft.getByLabel("Title", { exact: true })).toHaveValue("Unsaved new process")
  await expect(app.getByRole("dialog", { name: "Edit scenario" })).toHaveCount(0)
  expect(await appHash(app)).toBe("#/designer")
  await draft.getByRole("button", { name: "Cancel", exact: true }).click()
  await expect(draft).toHaveCount(0)
  await navigation.getByRole("button", { name: "MEZ", exact: true }).click()
  await expect(app.getByRole("heading", { name: "MEZ", level: 1 })).toBeVisible()
})

test("Designer keeps an open scenario draft on Back and when the user keeps it from the module menu",{ tag: "@requirement:designer-browser-draft-retention" }, async ({ page }) => {
  await page.goto(`${designer}&anotherContext&page=${encodeURIComponent("#/designer")}`)
  const app = page.frameLocator("iframe")
  const context = app.getByRole("combobox", { name: "Context definition" })
  await context.click()
  await app.getByRole("option", { name: "GES Pricing" }).click()
  await expect.poll(() => appHash(app)).toBe("#/designer/pricing")
  await app.getByRole("button", { name: "Edit scenario" }).click()
  const draft = app.getByRole("dialog", { name: "Edit scenario" })
  const title = draft.getByLabel("Title", { exact: true })
  await title.fill("Kept after Back")

  await app.locator("body").evaluate(body => body.ownerDocument.defaultView?.history.back())
  await expect.poll(() => appHash(app)).toBe("#/designer")
  await expect(title).toHaveValue("Kept after Back")
  await app.locator("body").evaluate(body => body.ownerDocument.defaultView?.history.forward())
  await expect.poll(() => appHash(app)).toBe("#/designer/pricing")

  await title.fill("Kept after the module menu")
  await openModuleHome(app)
  const guard = app.getByRole("dialog", { name: "Discard drafts?" })
  await expect(guard).toContainText("Leaving this page discards the open draft in Designer.")
  await guard.getByRole("button", { name: "Keep drafts" }).click()
  expect(await appHash(app)).toBe("#/designer/pricing")
  await expect(title).toHaveValue("Kept after the module menu")
  await expect(context).toHaveText("GES Pricing")
  await draft.getByRole("button", { name: "Cancel", exact: true }).click()
  await expect(draft).toHaveCount(0)
  await expect(context).toHaveText("GES Pricing")
})
