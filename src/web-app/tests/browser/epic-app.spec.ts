import { expect, test } from "@playwright/test"

test("Index-only opens Index with its own controls and no module switcher", async ({ page }) => {
  await page.goto("/epic-app.html")
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("button", { name: "Create index" })).toBeEnabled()
  await expect(app.getByRole("combobox", { name: "Epic module" })).toHaveCount(0)
  await app.getByRole("button", { name: "Create index" }).click()
  await expect(app.getByRole("dialog", { name: "Create index" })).toBeVisible()
})

test("multiple modules show the requested Index and can switch to Workspace and back", async ({ page }) => {
  await page.goto("/epic-app.html?profile=multiple")
  const app = page.frameLocator("iframe")
  const modules = app.getByRole("combobox", { name: "Epic module" })
  await expect(app.getByRole("button", { name: "Create index" })).toBeEnabled()
  await expect(modules).toHaveValue("index")
  await expect(modules.locator("option")).toHaveText(["Workspace", "Index"])
  await modules.selectOption("workspace")
  await expect(app.getByRole("heading", { name: "Create your first workspace" })).toBeVisible()
  await modules.selectOption("index")
  await expect(app.getByRole("button", { name: "Create index" })).toBeEnabled()
})

test("no modules show setup guidance and no module switcher", async ({ page }) => {
  await page.goto("/epic-app.html?profile=none")
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("status")).toContainText("No Epic app modules are enabled")
  await expect(app.getByRole("combobox", { name: "Epic module" })).toHaveCount(0)
})
