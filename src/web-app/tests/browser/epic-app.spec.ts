import { expect, test, type Page } from "@playwright/test"

async function openEpicHomeWhileCatalogLoads(page: Page) {
  const app = page.frameLocator("iframe")
  await expect(page.locator("html")).toHaveAttribute("data-catalog-requested", "true")
  await expect(app.getByRole("status")).toHaveText("Loading Index…")
  await app.getByRole("button", { name: "Epic home" }).click()
  await page.evaluate(() => window.dispatchEvent(new Event("release-index-catalog")))
}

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

test("a failed default Workspace launch still lets the caller open Index", async ({ page }) => {
  await page.goto("/epic-app.html?profile=recovery")
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("alert")).toHaveText("Workspace capability denied.")
  await app.getByRole("combobox", { name: "Epic module" }).selectOption("index")
  await expect(app.getByRole("button", { name: "Create index" })).toBeEnabled()
})

test("Sources keeps the workspace switcher clickable at 375 pixels", async ({ page }) => {
  await page.setViewportSize({ width: 375, height: 812 })
  await page.goto("/epic-app.html?profile=narrow")
  const app = page.frameLocator("iframe")
  await app.getByRole("button", { name: "Sources" }).click()
  await expect(app.getByRole("heading", { name: "Sources" })).toBeVisible()
  await expect(app.getByRole("combobox", { name: "Epic module" })).toBeVisible()
  await app.getByRole("combobox", { name: "Switch workspace" }).click()
  await app.getByRole("option", { name: "Operations" }).click()
  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveText("Operations")
})

test("Epic home clicked while the catalog loads keeps the overview and Create index in Zulu", async ({ page }) => {
  await page.goto("/epic-app.html?profile=scoped-index&holdCatalog")
  const app = page.frameLocator("iframe")
  await openEpicHomeWhileCatalogLoads(page)
  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveText("Zulu")
  await app.getByRole("button", { name: "Create index" }).click()
  const dialog = app.getByRole("dialog", { name: "Create index" })
  await expect(dialog.getByRole("combobox", { name: "Workspace" })).toHaveText("Zulu (ZUL)")
})

test("Epic home clicked while the catalog loads recovers when the workspace is absent", async ({ page }) => {
  await page.goto("/epic-app.html?profile=stale-readonly&holdCatalog")
  const app = page.frameLocator("iframe")
  await openEpicHomeWhileCatalogLoads(page)
  await app.getByRole("navigation", { name: "Indexes", exact: true }).getByRole("button", { name: "Guide", exact: true }).click()
  await app.getByRole("button", { name: "Sources" }).click()
  await expect(app.getByRole("heading", { name: "Sources" })).toBeVisible()
  await app.getByRole("button", { name: "Create index" }).click()
  const dialog = app.getByRole("dialog", { name: "Create index" })
  await expect(dialog.getByRole("combobox", { name: "Workspace" })).toHaveText("Choose a workspace")
  await expect(dialog.getByRole("button", { name: "Create index" })).toBeDisabled()
})

test("Epic home recovers read-only access to Guide from a stale workspace", async ({ page }) => {
  await page.goto("/epic-app.html?profile=stale-readonly")
  const app = page.frameLocator("iframe")
  const guide = app.getByRole("navigation", { name: "Indexes", exact: true }).getByRole("button", { name: "Guide", exact: true })
  await expect(app.getByRole("button", { name: "Create index" })).toBeEnabled()
  await expect(guide).toHaveCount(0)
  await app.getByRole("button", { name: "Epic home" }).click()
  await expect(guide).toBeVisible()
  await guide.click()
  await app.getByRole("button", { name: "Sources" }).click()
  await expect(app.getByRole("heading", { name: "Sources" })).toBeVisible()
})

test("no modules show setup guidance and no module switcher", async ({ page }) => {
  await page.goto("/epic-app.html?profile=none")
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("status")).toContainText("No Epic app modules are enabled")
  await expect(app.getByRole("combobox", { name: "Epic module" })).toHaveCount(0)
})

for (const profile of ["scoped-index", "scoped-workspace", "linked-index"]) {
  test(`creating an index from ${profile} saves it to the active workspace`, async ({ page }) => {
    await page.goto(`/epic-app.html?profile=${profile}`)
    const app = page.frameLocator("iframe")
    if (profile === "scoped-workspace") {
      await app.getByRole("combobox", { name: "Epic module" }).selectOption("index")
    }
    await app.getByRole("button", { name: "Create index" }).click()
    const dialog = app.getByRole("dialog", { name: "Create index" })
    await expect(dialog.getByRole("combobox", { name: "Workspace" })).toContainText("Zulu")
    await dialog.getByLabel("Short key").fill("my-index")
    await dialog.getByLabel("Title").fill("Zulu index")
    await dialog.getByRole("button", { name: "Create index" }).click()
    await expect(dialog).not.toBeVisible()
    await expect(page.locator("html")).toHaveAttribute("data-saved-workspace", "workspace-2")
  })
}

for (const home of ["Dashboard", "Epic home"]) {
  test(`unlinked Index still asks for an owner after navigating to ${home}`, async ({ page }) => {
    await page.goto("/epic-app.html?profile=narrow")
    const app = page.frameLocator("iframe")
    await expect(app.getByRole("combobox", { name: "Switch workspace" })).toBeVisible()
    await app.getByRole("button", { name: home, exact: true }).click()
    await app.getByRole("button", { name: "Create index" }).click()
    const dialog = app.getByRole("dialog", { name: "Create index" })
    await expect(dialog.getByRole("combobox", { name: "Workspace" })).toHaveText("Choose a workspace")
    await expect(dialog.getByRole("button", { name: "Create index" })).toBeDisabled()
    await dialog.getByRole("combobox", { name: "Workspace" }).click()
    await app.getByRole("option", { name: "Operations" }).click()
    await dialog.getByLabel("Short key").fill("my-index")
    await dialog.getByLabel("Title").fill("Operations index")
    await dialog.getByRole("button", { name: "Create index" }).click()
    await expect(page.locator("html")).toHaveAttribute("data-saved-workspace", "workspace-2")
  })
}

test("switching both ways preserves workspace and dossier drafts", async ({ page }) => {
  await page.goto("/epic-app.html?profile=drafts")
  const app = page.frameLocator("iframe")
  const modules = app.getByRole("combobox", { name: "Epic module" })
  await app.getByRole("button", { name: "Create dossier" }).click()
  await app.getByLabel("Dossier title").fill("An unfinished dossier")
  await app.getByLabel("Executive summary").fill("Summary in progress")
  await modules.selectOption("workspace")
  await app.getByRole("textbox", { name: "Workspace name" }).fill("An unfinished workspace")
  await modules.selectOption("index")
  await expect(app.getByLabel("Dossier title")).toHaveValue("An unfinished dossier")
  await expect(app.getByLabel("Executive summary")).toHaveValue("Summary in progress")
  await modules.selectOption("workspace")
  await expect(app.getByRole("textbox", { name: "Workspace name" })).toHaveValue("An unfinished workspace")
})

test("a different workspace scope waits for the open dossier draft", async ({ page }) => {
  await page.goto("/epic-app.html?profile=draft-scope")
  const app = page.frameLocator("iframe")
  const modules = app.getByRole("combobox", { name: "Epic module" })
  await app.getByRole("button", { name: "Create dossier" }).click()
  await app.getByLabel("Dossier title").fill("Still editing Alpha")
  await modules.selectOption("workspace")
  await expect(app.getByRole("combobox", { name: "Epic module" })).toHaveValue("workspace")
  await modules.selectOption("index")
  await expect(app.getByLabel("Dossier title")).toHaveValue("Still editing Alpha")
  await app.getByRole("button", { name: "Cancel", exact: true }).click()
  await app.getByRole("button", { name: "Create index" }).click()
  const dialog = app.getByRole("dialog", { name: "Create index" })
  await expect(dialog.getByRole("combobox", { name: "Workspace" })).toContainText("Zulu")
})
