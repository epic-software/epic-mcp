import { readFile } from "node:fs/promises"
import { expect, test, type Page } from "@playwright/test"
import { rolldown } from "rolldown"
import { startMcpApp } from "../../../../scripts/browser/start-mcp-app.mts"
import type { ScenarioNarrative } from "../../src/designer/scenario-model"

// Chromium quantizes the intersection of fractional CSS pixels.
const fullViewportRatio = 0.99999

async function openEpicHomeWhileCatalogLoads(page: Page) {
  const app = page.frameLocator("iframe")
  await expect(page.locator("html")).toHaveAttribute("data-catalog-requested", "true")
  await expect(app.getByRole("status")).toHaveText("Loading Index…")
  await app.getByRole("button", { name: "Epic home" }).click()
  await page.evaluate(() => window.dispatchEvent(new Event("release-index-catalog")))
}

test("a malformed Index reply becomes an operation error and Workspace stays accessible", async ({ page }) => {
  await page.goto("/epic-app.html?profile=narrow&invalidIndexCatalog")
  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("alert")).toContainText("The Epic server returned unexpected data for index_catalog:")
  await app.getByRole("combobox", { name: "Epic module" }).selectOption("workspace")
  await expect(app.getByRole("heading", { name: "Create your first workspace" })).toBeVisible()
})

for (const outcome of ["cancel", "failed", "confirmed", "unlinked"]) {
  test(`Workspace switching preserves the open pull request until commit (${outcome})`, async ({ page }) => {
    await page.goto("/epic-app.html?profile=workspace-route" + (outcome === "failed" ? "&linkFailure" : ""))
    const app = page.frameLocator("iframe[title=Epic]")
    const pullRequest = app.getByRole("heading", { name: /Retained pull request/ }).first()
    await expect(pullRequest).toBeVisible()
    await app.getByRole("combobox", { name: "Switch workspace" }).click()
    await app.getByRole("option", { name: "Alpha", exact: true }).click()
    if (outcome === "failed") {
      await expect(app.getByText("Workspace link failed.", { exact: true })).toBeVisible()
    } else {
      const dialog = app.getByRole("dialog")
      await expect(dialog).toBeVisible()
      await expect.poll(() => app.locator("body").evaluate(body => body.ownerDocument.location?.hash))
        .toBe("#repositories/repository/pull-requests/github/owner/repository/number%3A42")
      await dialog.getByRole("button", { name: outcome === "cancel" ? "Cancel" : outcome === "confirmed" ? "Link workspace" : "Open without linking", exact: true }).click()
      await expect(dialog).toHaveCount(0)
    }
    const committed = outcome === "confirmed" || outcome === "unlinked"
    await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveText(committed ? "Alpha" : "Zulu")
    if (committed) {
      await expect.poll(() => app.locator("body").evaluate(body => body.ownerDocument.location?.hash)).toBe("#repositories")
      await expect(pullRequest).toHaveCount(0)
    } else await expect(pullRequest).toBeVisible()
  })
}

test("the Workspace header home link opens the configured home route", async ({ page }) => {
  await page.goto("/epic-app.html?profile=workspace-route")
  const app = page.frameLocator('iframe[title="Epic"]')
  const home = app.getByRole("link", { name: "EPIC home", exact: true })
  await expect(home).toHaveAttribute("href", "#changes")
  await home.press("Enter")
  await expect.poll(() => app.locator("body").evaluate(body => body.ownerDocument.location?.hash)).toBe("#changes")
  await expect(app.getByText("Page not found", { exact: true })).toHaveCount(0)
})

test("a held Finding reply cannot replace evidence after switching workspaces", async ({ page }) => {
  await page.goto("/epic-app.html?profile=workspace-route&findingScopeRace")
  const app = page.frameLocator('iframe[title="Epic"]')
  const host = page.locator("html")
  await expect(host).toHaveAttribute("data-pending-finding", "workspace-2")

  const workspace = app.getByRole("combobox", { name: "Switch workspace" })
  await workspace.click()
  await app.getByRole("option", { name: "Alpha", exact: true }).click()
  await app.getByRole("dialog").getByRole("button", { name: "Link workspace", exact: true }).click()
  await expect(workspace).toHaveText("Alpha")
  await app.locator("body").evaluate(body => { body.ownerDocument.defaultView!.location.hash = "#review/findings/scoped-finding" })
  const currentEvidence = app.getByRole("heading", { name: "Alpha evidence", exact: true })
  await expect(currentEvidence).toBeVisible()

  await page.evaluate(() => window.dispatchEvent(new Event("release-late-finding")))
  await expect(host).toHaveAttribute("data-released-finding", "workspace-2")
  await expect(currentEvidence).toBeVisible()
  await expect(app.getByRole("heading", { name: "Zulu evidence", exact: true })).toHaveCount(0)
})

test("a contradictory link confirmation keeps the current workspace and pull request", async ({ page }) => {
  await page.goto("/epic-app.html?profile=workspace-route&linkMismatch")
  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("heading", { name: /Retained pull request/ }).first()).toBeVisible()
  await app.getByRole("combobox", { name: "Switch workspace" }).click()
  await app.getByRole("option", { name: "Alpha", exact: true }).click()
  const dialog = app.getByRole("dialog")
  await dialog.getByRole("button", { name: "Link workspace", exact: true }).click()
  await expect(dialog.getByRole("alert")).toHaveText("Epic confirmed a different workspace. The current workspace is still open.")
  await dialog.getByRole("button", { name: "Cancel", exact: true }).click()
  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveText("Zulu")
  await expect(app.getByRole("heading", { name: /Retained pull request/ }).first()).toBeVisible()
})

test("restoring a project default returns an archived Flag to Archive", async ({ page }) => {
  await page.goto("/epic-app.html?profile=workspace-route&archiveFlag")
  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("navigation", { name: "breadcrumb" }).getByRole("link", { name: "Archive" })).toBeVisible()
  await expect(app.getByRole("button", { name: /a123456789012345678901234567890123456789/ })).toBeVisible()
  await app.getByRole("button", { name: "Use project default", exact: true }).click()
  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveText("Alpha")
  await expect.poll(() => app.locator("body").evaluate(body => body.ownerDocument.location?.hash)).toBe("#review/archive")
})

test("a definitive dossier upload rejection lets the user dismiss and replace the file", async ({ page }) => {
  await page.goto("/epic-app.html?profile=standalone-index")
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("button", { name: "Research brief", exact: true }).click()
  const zone = app.getByRole("button", { name: /Drop Markdown files here or click to browse/ })
  await zone.click()
  const dialog = app.getByRole("dialog", { name: "Upload dossier documents" })
  await dialog.getByLabel("Markdown files").setInputFiles({ name: "Duplicate.md", mimeType: "text/markdown", buffer: Buffer.from("# Duplicate") })
  await dialog.getByRole("button", { name: "Upload", exact: true }).click()
  await expect(dialog.getByRole("alert")).toContainText("filename already exists")
  await expect(dialog.getByRole("button", { name: "Cancel", exact: true })).toBeEnabled()
  await expect(dialog.getByRole("button", { name: "Close", exact: true })).toBeVisible()
  await page.keyboard.press("Escape")
  await expect(dialog).toBeHidden()
  await zone.click()
  await dialog.getByLabel("Markdown files").setInputFiles({ name: "Replacement.md", mimeType: "text/markdown", buffer: Buffer.from("# Replacement") })
  await dialog.getByRole("button", { name: "Upload", exact: true }).click()
  await expect(app.getByRole("status")).toHaveText("Upload complete.")
  const [refused, replacement] = JSON.parse(await page.locator("html").getAttribute("data-dossier-upload-requests") ?? "[]")
  expect(replacement.fileName).toBe("Replacement.md")
  expect(replacement.uploadRevisionId).not.toBe(refused.uploadRevisionId)
})

test("an uncertain dossier drop keeps its request and remaining files across dossier navigation", async ({ page }) => {
  await page.goto("/epic-app.html?profile=standalone-index")
  const app = page.frameLocator("iframe[title=Epic]")
  const open = app.getByRole("button", { name: "Research brief", exact: true })
  await open.click()
  const zone = app.getByRole("button", { name: /Drop Markdown files here or click to browse/ })
  const data = await zone.evaluateHandle(element => {
    const transfer = new (element.ownerDocument.defaultView!.DataTransfer)()
    transfer.items.add(new File(["# Lost"], "Lost.md"))
    transfer.items.add(new File(["# Next"], "Next.md"))
    return transfer
  })
  await zone.dispatchEvent("drop", { dataTransfer: data })
  await expect(app.getByRole("alert")).toContainText("unexpected data")
  await app.getByRole("button", { name: "Activity log", exact: true }).click()
  await app.getByRole("button", { name: "Main overview", exact: true }).click()
  await expect(app.getByRole("button", { name: "Retry upload", exact: true })).toBeEnabled()
  await app.getByRole("button", { name: "Guide", exact: true }).click()
  await open.click()
  await expect(zone).toBeDisabled()
  await expect(app.getByRole("list", { name: "Files to upload" }).getByRole("listitem")).toHaveText(["Lost.md", "Next.md"])
  await app.getByRole("button", { name: "Retry upload", exact: true }).click()
  await expect(app.getByRole("status")).toHaveText("Upload complete.")
  const [first, retry, next] = JSON.parse(await page.locator("html").getAttribute("data-dossier-upload-requests") ?? "[]")
  expect(retry).toEqual(first)
  expect(next.fileName).toBe("Next.md")
  expect(next.uploadRevisionId).not.toBe(first.uploadRevisionId)
})

for (const mode of ["drop", "picker"]) {
  test(`a filename conflict on replay releases the file and keeps the dossier batch (${mode})`, async ({ page }) => {
    await page.goto("/epic-app.html?profile=standalone-index&conflictOnReplay")
    const app = page.frameLocator("iframe[title=Epic]")
    await app.getByRole("button", { name: "Research brief", exact: true }).click()
    const zone = app.getByRole("button", { name: /Drop Markdown files here or click to browse/ })
    if (mode === "drop") {
      const data = await zone.evaluateHandle(element => {
        const transfer = new (element.ownerDocument.defaultView!.DataTransfer)()
        transfer.items.add(new File(["# Lost"], "Lost.md"))
        transfer.items.add(new File(["# Next"], "Next.md"))
        return transfer
      })
      await zone.dispatchEvent("drop", { dataTransfer: data })
    } else {
      await zone.click()
      const dialog = app.getByRole("dialog", { name: "Upload dossier documents" })
      await dialog.getByLabel("Markdown files").setInputFiles(["Lost", "Next"].map(name => ({
        name: name + ".md", mimeType: "text/markdown", buffer: Buffer.from("# " + name),
      })))
      await dialog.getByRole("button", { name: "Upload", exact: true }).click()
    }

    await expect(app.getByRole("alert")).toContainText("unexpected data")
    const remove = app.getByRole("button", { name: "Remove Lost.md", exact: true })
    await expect(remove).toHaveCount(0)
    await app.getByRole("button", { name: "Retry upload", exact: true }).click()
    await expect(app.getByRole("alert")).toContainText("filename already exists")
    await remove.click()
    await expect(app.getByRole("list", { name: "Files to upload" })).toHaveText("Next.md")
    await app.getByRole("button", { name: "Upload", exact: true }).click()
    await expect(app.getByRole("status")).toHaveText("Upload complete.")
    await expect(zone).toBeEnabled()
    const requests = JSON.parse(await page.locator("html").getAttribute("data-dossier-upload-requests") ?? "[]")
    expect(requests.map((request: { fileName: string }) => request.fileName)).toEqual(["Lost.md", "Lost.md", "Next.md"])
    expect(requests[1]).toEqual(requests[0])
  })
}

test("standalone index_open keeps the dossier available after malformed activity and allows a retry", async ({ page }) => {
  await page.goto("/epic-app.html?profile=standalone-index")
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("button", { name: "Research brief", exact: true }).click()
  await app.getByRole("button", { name: "Activity log", exact: true }).click()
  await expect(app.getByRole("alert")).toHaveText("The Epic server returned unexpected data for index_dossier_activity: revisions[0].createdAtUtc must be a valid timestamp.")
  await expect(app.getByRole("heading", { name: "Activity log", exact: true })).toBeVisible()
  await page.evaluate(() => window.dispatchEvent(new Event("restore-activity-time")))
  await app.getByRole("button", { name: "Try again", exact: true }).click()
  await expect(app.getByRole("heading", { name: "Revision 1", exact: true })).toBeVisible()
})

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

test("Designer uses the shared module selector and follows the active workspace", { tag: "@requirement:designer-browser-module-navigation" }, async ({ page }) => {
  await page.setViewportSize({ width: 375, height: 812 })
  await page.goto("/epic-app.html?profile=designer")
  const app = page.frameLocator("iframe")
  const designer = app.locator('[data-epic-module="designer"]')
  const modules = app.getByRole("combobox", { name: "Epic module" })
  const context = designer.getByRole("combobox", { name: "Context definition" })
  const breadcrumb = designer.getByRole("navigation", { name: "breadcrumb" })
  await expect(designer.getByRole("heading", { name: "GES Pricing" })).toBeVisible()
  await expect(context).toHaveText("GES Pricing")
  await expect(breadcrumb.getByRole("combobox", { name: "Switch workspace" })).toHaveText("Zulu")
  await expect(breadcrumb.getByText("GES Pricing")).toBeVisible()
  await expect(designer).toHaveAttribute("data-workspace-id", "workspace-2")
  await expect(modules).toBeVisible()
  await expect(modules.locator("option")).toHaveText(["Workspace", "Index", "Designer"])

  await modules.selectOption("index")
  await expect(app.getByRole("button", { name: "Create index" })).toBeEnabled()
  await modules.selectOption("workspace")
  await expect(modules).toHaveValue("workspace")
  const workspaces = app.getByRole("combobox", { name: "Switch workspace" })
  await expect(workspaces).toHaveText("Zulu")
  await workspaces.click()
  await app.getByRole("option", { name: "Alpha" }).click()
  await modules.selectOption("designer")
  await expect(designer).toHaveAttribute("data-workspace-id", "workspace-1")
  const designerWorkspaces = breadcrumb.getByRole("combobox", { name: "Switch workspace" })
  await expect(designerWorkspaces).toHaveText("Alpha")
  await expect(context).toBeEnabled()
  await expect(context).toHaveText("Select context definition")
  await context.click()
  await expect(app.getByRole("option", { name: "GES Pricing" })).toHaveCount(0)
  await app.getByRole("option", { name: "Settlement" }).click()
  await expect(breadcrumb.getByText("Settlement")).toBeVisible()
  await expect(designer.getByRole("heading", { name: "Settlement" })).toBeVisible()

  await designerWorkspaces.click()
  await app.getByRole("option", { name: "Zulu" }).click()
  await expect(context).toHaveText("GES Pricing")
})

test("Designer-only launch without workspaces prompts within the shared layout", { tag: "@requirement:designer-browser-module-navigation" }, async ({ page }) => {
  await page.goto("/epic-app.html?profile=designer-only")
  const app = page.frameLocator("iframe")
  await expect(app.getByText("Create one in Workspace using the same database", { exact: false })).toBeVisible()
  await expect(app.getByText("./epic.ps1 workspace -Database <absolute-path>", { exact: true })).toBeVisible()
  await expect(app.getByRole("combobox", { name: "Context definition" })).toBeDisabled()
  await expect(app.getByRole("combobox", { name: "Epic module" })).toHaveCount(0)
})

test("Designer explains how to add the first context", { tag: "@requirement:designer-browser-module-navigation" }, async ({ page }) => {
  await page.goto("/epic-app.html?profile=designer-scenarios&noDesignerContexts=1")
  const app = page.frameLocator("iframe")
  await expect(app.getByText("designer_domain_save", { exact: true })).toBeVisible()
  await expect(app.getByText("then refresh Designer to create a process.", { exact: false })).toBeVisible()
})

test("Designer asks for an explicit workspace choice when the requested workspace is unavailable", { tag: "@requirement:designer-browser-module-navigation" }, async ({ page }) => {
  await page.goto("/epic-app.html?profile=designer-scenarios&missingDesignerWorkspace=1")
  const app = page.frameLocator("iframe")
  const selector = app.getByRole("combobox", { name: "Switch workspace" })
  const designer = app.locator('[data-epic-module="designer"]')

  await expect(app.getByRole("alert")).toHaveText("The requested workspace is unavailable.")
  await expect(selector).toHaveText("Select workspace")
  await expect(designer).not.toHaveAttribute("data-workspace-id", /.+/)
  await expect(app.getByRole("combobox", { name: "Context definition" })).toBeDisabled()
  await expect(app.getByRole("button", { name: "Edit scenario" })).toHaveCount(0)

  await selector.click()
  await app.getByRole("option", { name: "Zulu" }).click()
  await expect(designer).toHaveAttribute("data-workspace-id", "workspace-2")
  await expect(app.getByRole("button", { name: "Edit scenario" })).toBeEnabled()
})

test("Designer refreshes scenario data and toggles the sidebar without losing the current view", { tag: "@requirement:designer-browser-refresh-layout" }, async ({ page }) => {
  await page.setViewportSize({ width: 1120, height: 820 })
  await page.goto("/epic-app.html?profile=designer-refresh")
  const app = page.frameLocator("iframe")
  const navigation = app.getByRole("navigation", { name: "Scenarios" })
  const refresh = app.getByRole("button", { name: "Refresh Designer" })
  const theme = refresh.locator("xpath=following-sibling::button[1]")
  const collapse = app.getByRole("button", { name: "Collapse sidebar" })
  const expand = app.getByRole("button", { name: "Expand sidebar" })
  const main = app.getByRole("main")

  await expect(theme).toHaveAccessibleName(/Switch to (light|dark) theme/)
  await navigation.getByRole("button", { name: "External order", exact: true }).click()
  const process = app.getByRole("tab", { name: "Process", exact: true })
  await process.click()
  const steps = app.getByRole("tablist", { name: "Process views" }).getByRole("tab", { name: "Steps" })
  await steps.click()
  await expect(main.getByText("Verify current state", { exact: true })).toBeVisible()
  await expect(collapse).toHaveAttribute("aria-expanded", "true")
  const expandedWidth = (await main.boundingBox())!.width
  await collapse.click()
  await expect(expand).toHaveAttribute("aria-expanded", "false")
  await expect(navigation).toBeHidden()
  await expect.poll(async () => (await main.boundingBox())!.width).toBeGreaterThan(expandedWidth)

  await page.evaluate(() => window.dispatchEvent(new Event("fail-designer-refresh")))
  await refresh.click()
  const refreshError = main.getByRole("alert")
  await expect(refreshError).toHaveText("MOD101: Workspace catalog is unavailable.")
  await expect(main.getByRole("heading", { name: "External order", exact: true })).toBeVisible()
  await expect(process).toHaveAttribute("aria-selected", "true")
  await expect(steps).toHaveAttribute("aria-selected", "true")

  await page.evaluate(() => window.dispatchEvent(new Event("change-designer-fixture")))
  await refresh.click()
  await expect(refreshError).toHaveCount(0)
  await expect(main.getByRole("heading", { name: "External order refreshed" })).toBeVisible()
  await expect(process).toHaveAttribute("aria-selected", "true")
  await expect(steps).toHaveAttribute("aria-selected", "true")
  await expect(main.getByText("Verify refreshed order", { exact: true })).toBeVisible()
  await expect(navigation).toBeHidden()

  await expand.press("Enter")
  await expect(navigation.getByRole("button", { name: "External order refreshed" })).toHaveAttribute("aria-current", "page")
  await page.setViewportSize({ width: 375, height: 812 })
  await expect(navigation).toBeVisible()
  const expandedTop = (await main.boundingBox())!.y
  await collapse.click()
  await expect(navigation).toBeHidden()
  await expect.poll(async () => (await main.boundingBox())!.y).toBeLessThan(expandedTop)
  await expand.click()
  await expect(navigation).toBeVisible()
  await expect(steps).toHaveAttribute("aria-selected", "true")
})

test("Designer opens grouped scenarios and saves new processes and steps in the chosen section", { tag: "@requirement:designer-browser-edit-workflows" }, async ({ page }) => {
  await page.goto("/epic-app.html?profile=designer-scenarios")
  const app = page.frameLocator("iframe")
  const navigation = app.getByRole("navigation", { name: "Scenarios" })
  const opportunity = navigation.getByRole("button", { name: "Opportunity creation", exact: true })
  const opportunityItems = navigation.getByRole("list", { name: "Opportunity creation", exact: true })
  const signingToggle = navigation.getByRole("button", { name: "Customer decision & signing", exact: true })
  const signing = navigation.getByRole("list", { name: "Customer decision & signing", exact: true })
  const intake = opportunityItems.getByRole("button", { name: "Intake", exact: true })
  const intakeItems = opportunityItems.getByRole("list", { name: "Intake", exact: true })
  await expect(opportunity).toHaveAttribute("aria-expanded", "true")
  await expect(signing.locator("[data-sidebar=menu-sub-button]")).toHaveText([
    "Show quotes in MEZ", "Decline quote / ask for later offer", "Signing process", "Validate a foreign IBAN", "New process",
  ])
  await expect(intakeItems.locator("[data-sidebar=menu-sub-button]")).toHaveText(["CRM", "MEZ", "Recontracting", "External order"])
  await signingToggle.focus()
  await signingToggle.press("Enter")
  await expect(signingToggle).toHaveAttribute("aria-expanded", "false")
  await expect(signing).toBeHidden()
  await expect(intakeItems).toBeVisible()
  await signingToggle.press("Space")
  await expect(signingToggle).toHaveAttribute("aria-expanded", "true")
  await expect(signing).toBeVisible()
  await expect(app.getByRole("heading", { name: "CRM", exact: true })).toBeVisible()
  await intake.click()
  await expect(intake).toHaveAttribute("aria-expanded", "false")
  await expect(intakeItems).toBeHidden()
  await expect(opportunityItems.getByRole("button", { name: "New process in Opportunity creation" })).toBeVisible()
  await intake.click()
  await expect(intakeItems.getByRole("button", { name: "CRM", exact: true })).toHaveAttribute("aria-current", "page")
  await opportunity.click()
  await expect(opportunityItems).toBeHidden()
  await expect(signing).toBeVisible()
  await opportunity.click()
  await signing.getByRole("button", { name: "Signing process", exact: true }).click()
  await expect(signing.getByRole("button", { name: "Signing process", exact: true })).toHaveAttribute("aria-current", "page")
  await expect(app.getByRole("heading", { name: "Signing process", exact: true })).toBeVisible()
  await expect(app.getByText("Opportunity & Quote process")).toBeVisible()

  await signing.getByRole("button", { name: "New process in Customer decision & signing" }).click()
  const newProcess = app.getByRole("dialog", { name: "New process" })
  await newProcess.getByLabel("Title").fill("Confirm signature")
  await newProcess.getByLabel("Business purpose").fill("Check that the signature was recorded.")
  await newProcess.getByLabel("Participant").fill("Seller")
  await newProcess.getByLabel("Trigger").fill("The customer signs.")
  await newProcess.getByRole("button", { name: "Create process" }).click()
  await expect(signing.getByRole("button", { name: "Confirm signature", exact: true })).toHaveAttribute("aria-current", "page")

  const process = app.getByRole("tab", { name: "Process", exact: true })
  const steps = app.getByRole("tablist", { name: "Process views" }).getByRole("tab", { name: "Steps" })
  await process.click()
  await steps.click()
  await app.getByRole("button", { name: "Add steps" }).click()
  const editSteps = app.getByRole("dialog", { name: "Edit process steps" })
  await editSteps.getByRole("button", { name: "Add step", exact: true }).click()
  await editSteps.getByLabel("Step 1", { exact: true }).fill("Read the signed quote")
  await editSteps.getByLabel("Step 1 description").fill("Compare the signer with the selected contact.")
  await editSteps.getByRole("button", { name: "Save steps" }).click()
  await expect(app.getByRole("heading", { name: "Read the signed quote" })).toBeVisible()

  await app.getByRole("button", { name: "Edit scenario" }).click()
  const editor = app.getByRole("dialog", { name: "Edit scenario" })
  await editor.getByLabel("Title").fill("Verify the signature")
  await editor.getByRole("button", { name: "Save scenario" }).click()
  await navigation.getByRole("button", { name: "Signing process", exact: true }).click()
  await signing.getByRole("button", { name: "Verify the signature", exact: true }).click()
  await process.click()
  await steps.click()
  await expect(app.getByRole("heading", { name: "Read the signed quote" })).toBeVisible()
})

test("Designer appends the first direct step after a child flow", { tag: "@requirement:designer-browser-append-after-child" }, async ({ page }) => {
  await page.goto("/epic-app.html?profile=designer-scenarios&childOnly=1")
  const app = page.frameLocator("iframe")
  await app.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "External order", exact: true }).click()
  await app.getByRole("tab", { name: "Process", exact: true }).click()
  await app.getByRole("tablist", { name: "Process views" }).getByRole("tab", { name: "Steps" }).click()
  await app.getByRole("button", { name: "Add steps" }).click()
  const editor = app.getByRole("dialog", { name: "Edit process steps" })
  await editor.getByRole("button", { name: "Add step", exact: true }).click()
  await editor.getByLabel("Step 1", { exact: true }).fill("Verify the child result")
  await editor.getByLabel("Step 1 description").fill("Read the output from the nested flow.")
  await editor.getByRole("button", { name: "Save steps" }).click()
  await expect(app.getByRole("heading", { name: "Verify the child result" })).toBeVisible()
})

test("Designer preserves multiline narrative entries when editing the same list or another field", { tag: "@requirement:designer-browser-preserve-narrative-entries" }, async ({ page }) => {
  await page.goto("/epic-app.html?profile=designer-scenarios&multilineNarrative=1")
  const app = page.frameLocator("iframe")
  await app.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "External order", exact: true }).click()
  const original = ["Keep the header\r\n\r\nand footer together.", "Order data is available."]
  const savedNarrative = () => page.evaluate(() => JSON.parse(document.documentElement.dataset.savedNarrative ?? "{}") as ScenarioNarrative)

  await app.getByRole("button", { name: "Edit scenario" }).click()
  const editor = app.getByRole("dialog", { name: "Edit scenario" })
  await editor.getByLabel("Title", { exact: true }).fill("Revised external order")
  const precondition = editor.getByRole("textbox", { name: "Precondition 1", exact: true })
  await precondition.fill("Temporary edit.")
  await precondition.fill(original[0].replaceAll("\r\n", "\n"))
  await editor.getByRole("button", { name: "Save scenario" }).click()
  await expect(app.getByRole("heading", { name: "Revised external order", exact: true })).toBeVisible()
  const unchanged = await savedNarrative()
  expect(unchanged.startingFacts.preconditions).toEqual(original)
  expect(unchanged.businessPurpose).toBe("Acquire an order.\r\nKeep the original.\rCheck the terms.")
  expect(unchanged.interaction.participant).toBe("External\r\ncustomer")
  expect(unchanged.interaction.trigger).toBe("Order\rreceived")

  await app.getByRole("button", { name: "Edit scenario" }).click()
  await editor.getByRole("button", { name: "Add precondition" }).click()
  const newPrecondition = editor.getByRole("textbox", { name: "Precondition 3", exact: true })
  await expect(newPrecondition).toBeFocused()
  await newPrecondition.fill("Verify the delivery point.\nKeep the checked reference.")
  await editor.getByRole("textbox", { name: "Precondition 2", exact: true }).fill("Order data has been checked.")
  await editor.getByRole("button", { name: "Remove outcome 1" }).click()
  await editor.getByRole("button", { name: "Add outcome" }).click()
  await editor.getByLabel("Outcome 1", { exact: true }).fill("Order verified.")
  await editor.getByRole("button", { name: "Add outcome" }).click()
  await editor.getByLabel("Outcome 2", { exact: true }).fill("Receipt sent.")
  await editor.getByRole("button", { name: "Save scenario" }).click()
  await expect(editor).toBeHidden()
  const updated = await savedNarrative()
  expect(updated.startingFacts.preconditions).toEqual([original[0], "Order data has been checked.", "Verify the delivery point.\nKeep the checked reference."])
  expect(updated.successfulOutcome).toEqual(["Order verified.", "Receipt sent."])
})

test("Designer reorders scenarios by dragging in the sidebar and retains the result on reload", { tag: "@requirement:designer-browser-scenario-order" }, async ({ page }) => {
  await page.goto("/epic-app.html?profile=designer-reorder&rejectFirstOrder=1")
  const app = page.frameLocator("iframe")
  const navigation = app.getByRole("navigation", { name: "Scenarios" })
  const signing = navigation.getByRole("list", { name: "Customer decision & signing" })
  const group = signing.getByRole("list", { name: "Quote normalization" })
  const groupHeading = signing.getByRole("button", { name: "Quote normalization", exact: true })
  const groupToggle = signing.getByRole("button", { name: "Quote normalization subpages", exact: true })
  const show = signing.getByRole("button", { name: "Show quotes in MEZ", exact: true })
  const topRows = signing.locator(":scope > li > div > [data-sidebar=menu-sub-button]")
  const start = [
    "Select and send quotes to MEZ", "Quote normalization", "Show quotes in MEZ",
    "Decline quote / ask for later offer", "Signing process", "Validate a foreign IBAN",
  ]
  const afterDrag = [start[0], start[2], start[1], ...start.slice(3)]
  await expect(topRows).toHaveText(start)
  await expect(signing.getByRole("button", { name: "Publish quote to MEZ", exact: true })).toHaveCount(0)
  await groupHeading.click()
  await expect(app.getByRole("heading", { name: "Publish quote to MEZ", exact: true })).toBeVisible()
  await expect(groupHeading).toHaveAttribute("aria-current", "page")
  await groupToggle.click()
  await expect(group).toBeHidden()
  await groupHeading.click()
  await expect(group).toBeHidden()
  await groupToggle.press("Space")
  await expect(group).toBeVisible()
  await expect(show).toHaveAttribute("draggable", "true")
  await show.dragTo(groupHeading, { targetPosition: { x: 24, y: 5 } })
  await expect(navigation.getByRole("alert")).toHaveText("The section's scenarios changed.")
  await expect(topRows).toHaveText(start)

  await show.dragTo(groupHeading, { targetPosition: { x: 24, y: 5 } })
  await expect(topRows).toHaveText(afterDrag)
  await expect(groupHeading).toHaveAttribute("aria-current", "page")
  await show.click()
  await expect(show).toHaveAttribute("aria-current", "page")
  await expect(app.getByRole("heading", { name: "Show quotes in MEZ", exact: true })).toBeVisible()

  const prepare = group.getByRole("button", { name: "Prepare the winning quote", exact: true })
  const normalize = group.getByRole("button", { name: "Normalize prices", exact: true })
  const groupedRows = group.locator("[data-sidebar=menu-sub-button]")
  await normalize.dragTo(prepare, { targetPosition: { x: 10, y: 5 } })
  await expect(groupedRows).toHaveText(["Normalize prices", "Prepare the winning quote"])
  await normalize.press("Alt+ArrowDown")
  await expect(groupedRows).toHaveText(["Prepare the winning quote", "Normalize prices"])
  await expect(show).toHaveAttribute("aria-current", "page")

  await page.reload()
  await expect(topRows).toHaveText(afterDrag)
  await groupHeading.click()
  await expect(app.getByRole("heading", { name: "Publish quote to MEZ", exact: true })).toBeVisible()
  await expect(groupedRows).toHaveText(["Prepare the winning quote", "Normalize prices"])
})

test("Designer opens Process on Visualization and shows the External order decision paths and editable steps", { tag: "@requirement:designer-browser-process-views" }, async ({ page }) => {
  await page.setViewportSize({ width: 320, height: 440 })
  await page.goto("/epic-app.html?profile=designer-scenarios")
  const app = page.frameLocator("iframe")
  await app.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "External order", exact: true }).click()

  const tabs = app.getByRole("tablist", { name: "Scenario views" })
  const overviewTab = tabs.getByRole("tab", { name: "Overview" })
  const processTab = tabs.getByRole("tab", { name: "Process", exact: true })
  await expect(tabs.getByRole("tab")).toHaveText(["Overview", "Process", "Requirements", "Work items"])
  await expect(overviewTab).toHaveAttribute("aria-selected", "true")
  await expect(overviewTab).toHaveCSS("background-color", "rgba(0, 0, 0, 0)")
  const overview = app.getByRole("tabpanel", { name: "Overview" })
  await expect(overview.locator("dt")).toHaveText(["Participant", "Trigger", "Invalid connection"])
  await expect(overview.locator("dd").first()).toHaveText("Sales")
  await expect(overview.locator("dd").nth(1)).toHaveText("A request arrives")
  await expect(overview.getByRole("heading")).toHaveText(["Preconditions", "Successful outcome", "Alternative outcomes", "Open questions", "Index source"])
  await overviewTab.press("ArrowRight")
  await expect(processTab).toHaveAttribute("aria-selected", "true")
  await expect(overview).toBeHidden()
  const process = app.getByRole("tabpanel", { name: "Process", exact: true })
  await expect(process.getByRole("heading", { name: "Process details & visualization", level: 2 })).toBeVisible()
  const processViews = process.getByRole("tablist", { name: "Process views" })
  const visualizationTab = processViews.getByRole("tab", { name: "Visualization" })
  const stepsTab = processViews.getByRole("tab", { name: "Steps" })
  await expect(processViews.getByRole("tab")).toHaveText(["Visualization", "Steps"])
  await expect(visualizationTab).toHaveAttribute("aria-selected", "true")
  await expect(visualizationTab).not.toHaveCSS("background-color", "rgba(0, 0, 0, 0)")
  const preview = process.getByRole("region", { name: "Process flow diagram" })
  const diagram = preview.locator("svg")
  const nodes = diagram.locator(".node")
  await expect(nodes.filter({ hasText: /volumes\s*valid\?/ })).toBeVisible()
  await expect(nodes.filter({ hasText: /Wait\s*for\s*validation/ })).toBeVisible()
  const failedOutcome = nodes.filter({ hasText: "FunctionalError" })
  await expect(failedOutcome).toBeVisible()
  await expect(nodes.filter({ hasText: /create\s*a\s*CRM\s*task/ })).toBeVisible()
  await expect(diagram.locator(".edgeLabel")).toHaveText(["Yes", "No"])

  const bounds = await diagram.evaluate(svg => {
    const root = svg.getRootNode()
    const panel = root instanceof ShadowRoot ? root.host.closest("[role=region]") : null
    if (!panel || !(svg instanceof SVGSVGElement)) throw new Error("Missing flow diagram panel.")
    const chart = svg.getBoundingClientRect()
    const container = panel.getBoundingClientRect()
    return {
      fitsWidth: chart.left >= container.left && chart.right <= container.right,
      fitsHeight: chart.top >= container.top && chart.bottom <= container.bottom,
      horizontalOverflow: panel.scrollWidth - panel.clientWidth,
      verticalOverflow: panel.scrollHeight - panel.clientHeight,
    }
  })
  expect(bounds).toEqual({ fitsWidth: true, fitsHeight: true, horizontalOverflow: 0, verticalOverflow: 0 })
  await failedOutcome.scrollIntoViewIfNeeded()
  await expect(failedOutcome).toBeInViewport({ ratio: fullViewportRatio })

  await visualizationTab.press("ArrowRight")
  await expect(processTab).toHaveAttribute("aria-selected", "true")
  await expect(stepsTab).toHaveAttribute("aria-selected", "true")
  await expect(preview).toBeHidden()
  await expect(process.getByRole("heading", { name: "Verify current state" })).toBeVisible()
  await expect(process.getByRole("button", { name: "Edit steps" })).toBeVisible()

  await overviewTab.click()
  await processTab.click()
  await expect(visualizationTab).toHaveAttribute("aria-selected", "true")
  await expect(preview).toBeVisible()
  await expect(diagram).toBeVisible()
  // The view shares one renderer, so drawing the diagram again does not load Mermaid again.
  await expect(page.locator("body")).toHaveAttribute("data-diagram-renderer-reads", "1")

  await app.getByRole("button", { name: "Edit scenario" }).click()
  const editor = app.getByRole("dialog", { name: "Edit scenario" })
  await expect(editor.getByLabel("Process diagram (Mermaid)")).toHaveValue(/FunctionalError/)
  await editor.getByLabel("Process diagram (Mermaid)").fill("invalid diagram")
  await editor.getByRole("button", { name: "Save scenario" }).click()
  await expect(process.getByRole("alert")).toContainText("The flow diagram could not render")
  await expect(process.getByText("invalid diagram")).toBeVisible()
  await stepsTab.click()
  await expect(process.getByRole("heading", { name: "Verify current state" })).toBeVisible()
})

test("Designer opens direct work items and shows requirement links only where present", { tag: "@requirement:designer-browser-work-items" }, async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 600 })
  await page.goto("/epic-app.html?profile=designer-work-items")
  const app = page.frameLocator("iframe")
  await app.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "External order", exact: true }).click()
  await app.getByRole("tab", { name: "Work items" }).click()
  const workItems = app.getByRole("tabpanel", { name: "Work items" })
  await expect(workItems.getByText("Accept validated orders")).toBeVisible()
  await workItems.getByRole("button", { name: "42", exact: true }).press("Enter")
  await expect(page.locator("body")).toHaveAttribute("data-opened-link", "https://dev.azure.com/example/Orders/_workitems/edit/42")
  const locator = workItems.getByLabel("Work-item ID or URL")
  await locator.fill("43")
  await locator.press("Enter")
  await expect(workItems.getByText("Record the order source")).toBeVisible()
  await expect(locator).toBeFocused()
  await workItems.getByRole("button", { name: "Unlink 43 from example" }).click()
  await expect(workItems.getByText("Record the order source")).toHaveCount(0)
  const host = page.locator("body")
  await expect(host).toHaveAttribute("data-removed-work-item-reference", "ref-d")
  const readsBeforeRefresh = Number(await host.getAttribute("data-work-item-list-reads"))
  await app.getByRole("button", { name: "Refresh Designer" }).click()
  await expect.poll(async () => Number(await host.getAttribute("data-work-item-list-reads"))).toBeGreaterThan(readsBeforeRefresh)
  await expect(workItems.getByText("Accept validated orders")).toBeVisible()
  await expect(workItems.getByText("Record the order source")).toHaveCount(0)

  await app.getByRole("tab", { name: "Requirements" }).click()
  const panel = app.getByRole("tabpanel", { name: "Requirements" })
  const matchingAssessment = app.locator('[data-slot="collapsible"]').filter({ hasText: "Runtime verification is pending." })
  const assessment = panel.locator('[data-slot="collapsible"]').filter({ hasText: "Runtime verification is pending." })
  const requirement = panel.getByRole("listitem").filter({ has: matchingAssessment })
  const links = requirement.getByText("Referenced work-items: 44, 45", { exact: true })
  await expect(links).toBeVisible()
  await expect(assessment.getByText("Referenced work-items:", { exact: false })).toHaveCount(0)
  await expect(links.getByRole("button", { name: "44", exact: true })).toHaveAttribute("title", "Keep the delivery point")
  await expect(panel.getByText("Referenced work-items:", { exact: false })).toHaveCount(2)
  const unlinked = panel.getByRole("listitem").filter({ hasText: "Keep the original order reference." })
  await expect(unlinked).toBeVisible()
  await expect(unlinked.getByText("Referenced work-items:", { exact: false })).toHaveCount(0)

  await assessment.getByRole("button", { name: "Show Git evidence" }).click()
  await expect(assessment.getByText("Src/SignQuote.pa.yaml", { exact: true })).toBeVisible()
  await expect(assessment.getByText("canvas/SignQuote.msapp", { exact: true })).toBeVisible()
  await expect(assessment.getByText("Package last changed in")).toBeVisible()
  const yaml = assessment.getByLabel("Code excerpt from Src/SignQuote.pa.yaml")
  await expect(yaml).toContainText("ValidationState: =IsMatch(IBAN)")
  await expect(yaml.locator(".hljs-attr")).toHaveText("ValidationState:")
})

test("Designer shows links without assessments and offers the URL when the host blocks it", { tag: "@requirement:designer-browser-work-items" }, async ({ page }) => {
  await page.goto("/epic-app.html?profile=designer-work-items&noVisibleAssessments=1&blockWorkItemOpen=1")
  const app = page.frameLocator("iframe")
  await app.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "External order", exact: true }).click()
  await app.getByRole("tab", { name: "Requirements" }).click()
  const panel = app.getByRole("tabpanel", { name: "Requirements" })
  await expect(panel.getByText("No implementation updates are available for this scenario.")).toBeVisible()
  await expect(panel.getByText("Referenced work-items:", { exact: false })).toHaveCount(2)
  await expect(panel.getByRole("button", { name: "Show Git evidence" })).toHaveCount(0)
  await panel.getByRole("button", { name: "44", exact: true }).first().press("Space")
  await expect(panel.getByLabel("Provider URL")).toHaveValue("https://dev.azure.com/example/Orders/_workitems/edit/44")
})

for (const rejected of [false, true]) {
  const outcome = rejected ? "failed" : "successful"
  test("Designer keeps a " + outcome + " work-item write across tab switches", { tag: "@requirement:designer-browser-work-items" }, async ({ page }) => {
    await page.goto("/epic-app.html?profile=designer-work-items&holdWorkItemLink=1" + (rejected ? "&rejectWorkItemLink=1" : ""))
    const app = page.frameLocator("iframe")
    await app.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "External order", exact: true }).click()
    const workItemsTab = app.getByRole("tab", { name: "Work items" })
    const panel = app.getByRole("tabpanel", { name: "Work items" })
    const locator = panel.getByLabel("Work-item ID or URL")
    await workItemsTab.click()
    await locator.fill("43")
    await locator.press("Enter")
    await expect(page.locator("body")).toHaveAttribute("data-pending-work-item-link", "43")
    await expect(locator).toBeFocused()
    await expect(locator).toHaveAttribute("readonly", "")
    await app.getByRole("tab", { name: "Overview" }).click()
    await workItemsTab.click()
    await expect(locator).toHaveValue("43")
    await expect(locator).toHaveAttribute("readonly", "")
    await page.evaluate(() => window.dispatchEvent(new Event("release-work-item-link")))
    if (rejected) {
      await expect(panel.getByRole("alert")).toHaveText("The work item could not be linked.")
      await expect(locator).toHaveValue("43")
      await expect(panel.getByText("Record the order source")).toHaveCount(0)
    } else {
      await expect(panel.getByText("Record the order source")).toBeVisible()
      await expect(locator).toHaveValue("")
    }
  })
}

test("Designer preserves row order for relinks and reads the service order for new work items", { tag: "@requirement:designer-browser-work-items" }, async ({ page }) => {
  await page.goto("/epic-app.html?profile=designer-work-items&orderedWorkItems=1")
  const app = page.frameLocator("iframe")
  await app.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "External order", exact: true }).click()
  await app.getByRole("tab", { name: "Work items" }).click()
  const panel = app.getByRole("tabpanel", { name: "Work items" })
  const input = panel.getByLabel("Work-item ID or URL")
  await expect(panel.getByRole("button", { name: /^(42|99)$/ })).toHaveText(["42", "99"])
  await input.fill("42")
  await input.press("Enter")
  await expect(panel.getByText("Accept updated orders")).toBeVisible()
  await expect(panel.getByRole("button", { name: /^(42|99)$/ })).toHaveText(["42", "99"])
  await input.fill("17")
  await input.press("Enter")
  await expect(panel.getByRole("button", { name: /^(17|42|99)$/ })).toHaveText(["42", "17", "99"])
})

test("Designer identifies the organization when two work items have the same ID and title", { tag: "@requirement:designer-browser-work-items" }, async ({ page }) => {
  await page.goto("/epic-app.html?profile=designer-work-items&multipleWorkItemOrganizations=1")
  const app = page.frameLocator("iframe")
  await app.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "External order", exact: true }).click()
  await app.getByRole("tab", { name: "Work items" }).click()
  const panel = app.getByRole("tabpanel", { name: "Work items" })
  await expect(panel.getByText("Accept validated orders", { exact: true })).toHaveCount(2)
  await expect(panel.getByText("example", { exact: true })).toBeVisible()
  await expect(panel.getByText("other", { exact: true })).toBeVisible()
  await panel.getByRole("button", { name: "Unlink 42 from other", exact: true }).click()
  await expect(panel.getByRole("button", { name: "Unlink 42 from other", exact: true })).toHaveCount(0)
  await expect(panel.getByRole("button", { name: "Unlink 42 from example", exact: true })).toBeVisible()
})

test("Designer explains that work-item linking needs an Azure DevOps connection", { tag: "@requirement:designer-browser-work-items" }, async ({ page }) => {
  await page.goto("/epic-app.html?profile=designer-work-items&noWorkItemProviders=1")
  const app = page.frameLocator("iframe")
  await app.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "External order", exact: true }).click()
  await app.getByRole("tab", { name: "Work items" }).click()
  const panel = app.getByRole("tabpanel", { name: "Work items" })
  await expect(panel.getByText("Connect an Azure DevOps organization to this workspace to link work items.")).toBeVisible()
  await expect(panel.getByRole("button", { name: "Link work item" })).toHaveCount(0)
})

test("Designer interleaves requirements for nested flows and direct steps", { tag: "@requirement:designer-browser-evidence" }, async ({ page }) => {
  await page.goto("/epic-app.html?profile=designer-scenarios&nestedTrace=1")
  const app = page.frameLocator("iframe")
  await app.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "External order", exact: true }).click()
  await app.getByRole("tab", { name: "Requirements" }).click()
  const panel = app.getByRole("tabpanel", { name: "Requirements" })
  await expect(panel.getByRole("heading")).toHaveText(["Verify current state", "Verify nested account", "Validate the connection"])
})

test("Designer highlights a page at a time and copies the full original excerpt", { tag: "@requirement:designer-browser-evidence" }, async ({ page }) => {
  await page.addInitScript(() => {
    Object.defineProperty(navigator, "clipboard", { configurable: true, value: {
      writeText: async (text: string) => { document.body.dataset.copiedExcerpt = text },
    } })
  })
  await page.goto("/epic-app.html?profile=designer-scenarios&largeExcerpt=1")
  const app = page.frameLocator("iframe")
  await app.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "External order", exact: true }).click()
  await app.getByRole("tab", { name: "Requirements" }).click()
  const assessment = app.locator('[data-slot="collapsible"]').filter({ hasText: "The handler preserves the delivery point." })
  await assessment.getByRole("button", { name: "Show Git evidence" }).click()
  const excerpt = assessment.locator("pre")
  await expect(assessment.getByText("Page 1 of 2")).toBeVisible()
  await expect(excerpt).toContainText("var first")
  await expect(excerpt).not.toContainText("return last;")
  expect((await excerpt.textContent())!.length).toBeLessThanOrEqual(8192)
  const next = assessment.getByRole("button", { name: "Next excerpt page" })
  const previous = assessment.getByRole("button", { name: "Previous excerpt page" })
  await next.focus()
  await next.press("Enter")
  await expect(assessment.getByText("Page 2 of 2")).toBeVisible()
  await expect(next).toBeFocused()
  await expect(next).toHaveAttribute("aria-disabled", "true")
  await next.press("Enter")
  await expect(assessment.getByText("Page 2 of 2")).toBeVisible()
  await expect(excerpt).toContainText("return last;")
  await expect(excerpt).not.toContainText("var first")
  await next.press("Shift+Tab")
  await expect(previous).toBeFocused()
  await previous.press("Space")
  await expect(assessment.getByText("Page 1 of 2")).toBeVisible()
  await expect(previous).toBeFocused()
  await expect(previous).toHaveAttribute("aria-disabled", "true")
  await previous.press("Space")
  await expect(assessment.getByText("Page 1 of 2")).toBeVisible()
  await assessment.getByRole("button", { name: "Copy full excerpt from src/Orders/ExternalOrderHandler.cs" }).click()
  const expected = "var first = true;\r\n" + "var record = \"example\";\n".repeat(500) + "return last;\r"
  expect(await app.locator("body").getAttribute("data-copied-excerpt")).toBe(expected)
})

test("Designer lets users select the full excerpt when the embedded launcher blocks copying", { tag: "@requirement:designer-browser-evidence" }, async ({ page }) => {
  const viewUri = "ui://epic/designer"
  const path = "src/Orders.cs"
  const excerpt = "var first = true;\r\n" + "var record = \"example\";\n".repeat(500) + "return last;\r"
  const view = await readFile(new URL("../../dist-mcp/workspace.html", import.meta.url), "utf8")
  const data = {
    epic_open: { enabledModules: ["designer"], module: "designer" },
    designer_workspace_list: { workspaces: [{ id: "workspace", name: "Orders" }] },
    designer_domain_list: { domains: [{ id: "domain", name: "Order context", purpose: "Model orders." }] },
    designer_scenario_list: { scenarios: [{ id: "order", title: "Handle order", version: 0, processFlowId: "flow",
      narrative: { businessPurpose: "Handle an order.", startingFacts: { preconditions: [], assumptions: [] },
        interaction: { participant: "Sales", trigger: "Receive order", informationUsed: [], actions: [] },
        successfulOutcome: [], alternativeOutcomes: [], openQuestions: [], sourceSections: "", placement: null, processDiagram: null } }] },
    designer_scenario_trace: {
      flows: [{ id: "flow", name: "Order", parentFlowId: null, position: null }],
      steps: [{ id: "step", processFlowId: "flow", label: "Read order", position: 0 }],
      requirements: [{ stepId: "step", requirement: { id: "ORDER-01", description: "Handle the order." }, latestUpdates: [{
        id: "update", source: { repositoryName: "Orders" }, assessment: "Implemented", summary: "Reads the order.",
        earlierRequirementWording: false, earlierStepWording: false,
        baseline: { refName: "refs/heads/main", scannedHeadCommit: "1".repeat(40), scannedAtUtc: "2026-11-28T11:00:00Z" },
        gaps: null,
      }] }],
      evidenceUnavailable: false,
      requirementWorkItems: {},
    },
    designer_implementation_update_read: { locations: [{ relativePath: path, archiveEntryPath: null, startLine: 1, endLine: 502,
      lastChangedCommit: "2".repeat(40), explanation: "The complete handler.", excerpt }] },
  }

  class DesignerClient {
    async connect() {}
    async close() {}
    async listTools() {
      return { tools: Object.keys(data).map(name => ({ name,
        _meta: { ui: name === "epic_open" ? { resourceUri: viewUri } : { visibility: ["app"] } } })) }
    }
    async readResource() { return { contents: [{ uri: viewUri, mimeType: "text/html;profile=mcp-app", text: view }] } }
    async callTool({ name }: { name: string }) {
      if (!Object.hasOwn(data, name)) throw new Error("Unexpected Designer tool " + name)
      return { content: [], structuredContent: data[name as keyof typeof data] }
    }
  }

  class FixtureTransport { stderr = { pipe() {} } }

  const launch = await startMcpApp({ publishedHost: "Epic.Mcp.Host.dll", title: "Designer clipboard test", modules: "designer",
    launchers: [{ name: "epic_open" }], Client: DesignerClient, StdioClientTransport: FixtureTransport, rolldown,
    bridgeEntry: import.meta.resolve("@modelcontextprotocol/ext-apps/app-bridge") })
  try {
    await page.goto(launch.url)
    const app = page.frameLocator("iframe")
    await app.getByRole("tab", { name: "Requirements" }).click()
    await app.getByRole("button", { name: "Show Git evidence" }).click()
    await expect(app.getByText("Page 1 of 2")).toBeVisible()
    const frame = page.frames().find(item => item !== page.mainFrame())!
    expect(new URL(frame.url()).origin).not.toBe(new URL(page.url()).origin)
    await app.getByRole("button", { name: "Copy full excerpt from " + path }).click()
    const manualCopy = app.getByRole("textbox", { name: "Full excerpt from " + path })
    await expect(manualCopy).toBeFocused()
    const visibleText = excerpt.replace(/\r\n?/g, "\n")
    await expect(manualCopy).toHaveValue(visibleText)
    expect(await manualCopy.evaluate((field: HTMLTextAreaElement) => field.value.slice(field.selectionStart, field.selectionEnd))).toBe(visibleText)
  } finally {
    await launch.stop()
  }
})

test("Designer traces shared requirements by step and opens Git evidence without widening the panel", { tag: "@requirement:designer-browser-evidence" }, async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 600 })
  await page.goto("/epic-app.html?profile=designer-scenarios")
  const app = page.frameLocator("iframe")
  const navigation = app.getByRole("navigation", { name: "Scenarios" })
  await navigation.getByRole("button", { name: "External order", exact: true }).click()
  const requirements = app.getByRole("tab", { name: "Requirements" })
  await requirements.click()
  const panel = app.getByRole("tabpanel", { name: "Requirements" })
  const count = panel.getByText("1 requirement linked to 2 process steps")
  await expect(count).toBeVisible()
  await expect(count.locator("strong")).toHaveText(["1", "2"])
  await expect(count.locator("strong").first()).toHaveCSS("font-weight", "700")
  await expect(panel.getByRole("heading")).toHaveText(["Verify current state", "Validate the connection"])
  await expect(panel.getByText("ORDER-01", { exact: true })).toHaveCount(2)
  await expect(panel.getByText("Keep the delivery point on the order when validation succeeds.")).toHaveCount(2)
  await expect(panel.getByText("Some implementation evidence could not be loaded.")).toBeVisible()
  for (const [label, tone] of [["Implemented", "emerald"], ["Partially implemented", "orange"], ["Not implemented", "red"]]) {
    const status = panel.getByText(label, { exact: true })
    await expect(status).toBeVisible()
    await expect(status).toHaveClass(new RegExp(`bg-${tone}-50\\b`))
    expect(await status.evaluate(element => {
      const header = element.parentElement!
      const padding = parseFloat(getComputedStyle(header).paddingRight)
      return Math.abs(header.getBoundingClientRect().right - padding - element.getBoundingClientRect().right)
    })).toBeLessThan(1)
  }
  await expect(panel.getByText("Runtime verification is pending.", { exact: false })).toBeVisible()
  await expect(panel.getByText("Reviewed against earlier wording.")).toBeVisible()

  const assessment = panel.locator('[data-slot="collapsible"]').filter({ hasText: "The handler preserves the delivery point." })
  const evidence = assessment.getByRole("button", { name: "Show Git evidence" })
  await expect(evidence).toHaveCSS("background-color", "rgb(224, 242, 254)")
  await expect(evidence).toHaveAttribute("aria-expanded", "false")
  await expect(page.locator("body")).toHaveAttribute("data-implementation-reads", "[]")
  await evidence.press("Enter")
  await expect.poll(() => page.evaluate(() => {
    const reads: string[] = JSON.parse(document.body.dataset.implementationReads ?? "[]")
    return [...new Set(reads)]
  })).toEqual(["order-evidence"])
  await expect(panel.getByText("2f7dc399", { exact: true })).toHaveAttribute("title", "2f7dc399" + "1".repeat(32))
  await expect(panel.getByText("1ea92a64", { exact: true })).toHaveAttribute("title", "1ea92a64" + "2".repeat(32))
  await expect(panel.getByText("src/Orders/ExternalOrderHandler.cs", { exact: true })).toBeVisible()
  await expect(panel.getByText("Lines 24 to 26", { exact: true })).toBeVisible()
  const excerpt = panel.locator("pre")
  await expect(excerpt).toContainText("var preservedDeliveryPoint")
  const keyword = excerpt.locator(".hljs-keyword").filter({ hasText: "return" })
  const string = excerpt.locator(".hljs-string").filter({ hasText: '"contract"' })
  await expect(keyword).toBeVisible()
  await expect(string).toBeVisible()
  const lightKeyword = await keyword.evaluate(element => getComputedStyle(element).color)
  expect(lightKeyword).not.toBe(
    await string.evaluate(element => getComputedStyle(element).color),
  )
  expect(await excerpt.locator("code").textContent()).toContain("\n\nreturn preservedDeliveryPoint;")
  expect(await excerpt.evaluate(element => element.scrollWidth > element.clientWidth)).toBe(true)
  expect(await panel.evaluate(element => element.scrollWidth - element.clientWidth)).toBe(0)
  await app.getByRole("button", { name: "Switch to dark theme" }).click()
  const hideEvidence = panel.getByRole("button", { name: "Hide Git evidence" })
  await expect(hideEvidence).toHaveCSS("background-color", "rgb(32, 56, 71)")
  await expect(keyword).not.toHaveCSS("color", lightKeyword)
  await hideEvidence.click()
  await expect(excerpt).toBeHidden()

  await navigation.getByRole("button", { name: "Signing process", exact: true }).click()
  await expect(app.getByRole("tab", { name: "Overview" })).toHaveAttribute("aria-selected", "true")
  await app.getByRole("tab", { name: "Process", exact: true }).click()
  const process = app.getByRole("tabpanel", { name: "Process", exact: true })
  await expect(process.getByRole("tab", { name: "Visualization" })).toHaveAttribute("aria-selected", "true")
  await expect(process.getByText("No visualization has been added.")).toBeVisible()
  await expect(process.getByRole("tab", { name: "Steps" })).toBeEnabled()
  await requirements.click()
  await expect(panel.getByText("No requirements linked to this scenario.")).toBeVisible()
})

test("Designer aligns the visualization and edit button with the scenario header and fits offset drawings", { tag: "@requirement:designer-browser-diagram-layout" }, async ({ page }) => {
  await page.addInitScript(() => {
    const setAttribute = Element.prototype.setAttribute
    Element.prototype.setAttribute = function (name, value) {
      if (name === "viewBox" && this instanceof SVGSVGElement && this.id.startsWith("epic-diagram-") &&
          this.closest('div[style*="visibility: hidden"]')) {
        const [x, y, width, height] = value.split(/\s+/).map(Number)
        value = `${x - 96} ${y - 96} ${width + 20} ${height + 48}`
      }
      setAttribute.call(this, name, value)
    }
  })
  await page.setViewportSize({ width: 1280, height: 600 })
  await page.goto("/epic-app.html?profile=designer-scenarios")
  const app = page.frameLocator("iframe")
  await app.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "External order", exact: true }).click()
  await app.getByRole("tab", { name: "Process", exact: true }).click()

  const card = app.getByRole("region", { name: "Process flow diagram" })
  const header = app.locator("article > header")
  const svg = card.locator("svg")
  const completion = svg.locator(".node").filter({ hasText: /Order\s*completed/ })
  await expect(completion).toBeVisible()
  const geometry = () => svg.evaluate(root => {
    const scope = root.getRootNode()
    if (!(scope instanceof ShadowRoot)) throw new Error("Missing flow diagram preview.")
    const card = scope.host.closest('[role="region"]')!.getBoundingClientRect()
    const chart = root.getBoundingClientRect()
    const nodes = [...root.querySelectorAll(".node")].map(node => node.getBoundingClientRect())
    return {
      fillsViewport: nodes.every(node =>
        node.left >= chart.left && node.top >= chart.top && node.right <= chart.right && node.bottom <= chart.bottom),
      fillsCard: chart.left >= card.left && chart.top >= card.top && chart.right <= card.right && chart.bottom <= card.bottom,
      sideInset: Math.min(...nodes.map(node => node.left)) - card.left,
      topInset: Math.min(...nodes.map(node => node.top)) - card.top,
    }
  })
  for (const width of [1280, 390]) {
    await page.setViewportSize({ width, height: 600 })
    const [tile, details, title, edit] = await Promise.all([
      card.boundingBox(), header.boundingBox(), header.getByRole("heading", { level: 1 }).boundingBox(),
      header.getByRole("button", { name: "Edit scenario" }).boundingBox(),
    ])
    expect(tile).not.toBeNull()
    expect(details).not.toBeNull()
    expect(tile?.x).toEqual(details?.x)
    expect(tile?.width).toEqual(details?.width)
    expect(edit?.y).toEqual(title?.y)
    expect(edit!.x + edit!.width).toEqual(details!.x + details!.width)
    const bounds = await geometry()
    expect(bounds.fillsViewport).toBe(true)
    expect(bounds.fillsCard).toBe(true)
    expect(bounds.sideInset).toBeLessThan(18)
    expect(bounds.topInset).toBeLessThan(18)
  }
  await completion.scrollIntoViewIfNeeded()
  await expect(completion).toBeInViewport({ ratio: fullViewportRatio })
})

test("retrying a pull request detail keeps the retention receipt and only reads", async ({ page }) => {
  await page.goto("/epic-app.html?profile=workspace-route&retentionRetry")
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("link", { name: "Repositories", exact: true }).first()).toBeVisible()
  await app.locator("body").evaluate(() => { location.hash = "repositories" })
  await app.getByRole("button", { name: "Review", exact: true }).click()
  await expect(app.getByRole("alert")).toContainText("Detail is temporarily unavailable.")
  await page.evaluate(() => window.dispatchEvent(new Event("restore-pr-detail")))
  await app.getByRole("button", { name: "Try again" }).click()
  await expect(app.getByRole("heading", { name: /Retained pull request/ }).first()).toBeVisible()
  await expect(page.locator("html")).toHaveAttribute("data-retention-calls", "1")
})

test("Workspace keeps Settings drafts and theme across module switches", async ({ page }) => {
  await page.goto("/epic-app.html?profile=scoped-workspace")
  const app = page.frameLocator("iframe")
  const module = app.getByRole("combobox", { name: "Epic module" })
  await expect(module).toHaveValue("workspace")
  await app.locator("body").evaluate(() => { location.hash = "settings" })
  const notes = app.getByRole("textbox", { name: "Notes" })
  await expect(notes).toHaveValue("Saved settings")
  await notes.fill("Unsaved settings")
  const previous = Number(await page.locator("html").getAttribute("data-settings-reads"))
  await module.selectOption("index")
  await expect(app.locator('[data-epic-module="index"]')).toBeVisible()
  await module.selectOption("workspace")
  await app.getByRole("button", { name: "Switch to dark theme" }).press("Enter")
  await module.selectOption("index")
  await expect(app.locator("html")).toHaveAttribute("data-theme", "dark")
  await module.selectOption("workspace")
  await expect.poll(async () => Number(await page.locator("html").getAttribute("data-settings-reads"))).toBeGreaterThan(previous)
  await expect(notes).toHaveValue("Unsaved settings")
  await expect(app.locator("html")).toHaveAttribute("data-theme", "dark")
})

test("Designer retains an editor when a pending context refresh fails", { tag: "@requirement:designer-browser-refresh-layout" }, async ({ page }) => {
  await page.goto("/epic-app.html?profile=designer-refresh")
  const app = page.frameLocator("iframe")
  await app.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "External order", exact: true }).click()
  await page.evaluate(() => window.dispatchEvent(new Event("hold-designer-contexts")))
  await app.getByRole("button", { name: "Refresh Designer" }).click()
  await expect(page.locator("html")).toHaveAttribute("data-context-refresh", "pending")
  await app.getByRole("button", { name: "Edit scenario" }).click()
  const draft = app.getByRole("dialog", { name: "Edit scenario" }).getByRole("textbox", { name: "Title", exact: true })
  await draft.fill("Unsaved title")
  await page.evaluate(() => window.dispatchEvent(new Event("release-designer-contexts")))
  await expect(app.getByText("MOD101: Context definitions are temporarily unavailable.")).toBeAttached()
  await expect(draft).toHaveValue("Unsaved title")
})

test("a successful Index reload replaces the previous catalog error", async ({ page }) => {
  await page.goto("/epic-app.html?profile=narrow&failFirstIndexCatalog")
  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("alert")).toHaveText("Index is temporarily unavailable.")
  await app.getByRole("combobox", { name: "Epic module" }).selectOption("workspace")
  await expect(app.getByRole("heading", { name: "Create your first workspace" })).toBeVisible()
  await page.evaluate(() => window.dispatchEvent(new Event("restore-index-catalog")))
  await app.getByRole("combobox", { name: "Epic module" }).selectOption("index")
  await app.getByRole("navigation", { name: "Indexes", exact: true }).getByRole("button", { name: "Guide", exact: true }).click()
  await app.getByRole("button", { name: "Sources", exact: true }).click()
  await expect(app.getByRole("heading", { name: "Sources", exact: true })).toBeVisible()
  await expect(app.getByRole("alert")).toHaveCount(0)
})

for (const [profile, error] of [["recovery", "Workspace capability denied."], ["recovery-invalid", /unexpected data for Workspace entry/]] as const) test(`a failed default Workspace launch still lets the caller open Index (${profile})`, async ({ page }) => {
  await page.goto(`/epic-app.html?profile=${profile}`)
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("alert")).toHaveText(error)
  await app.getByRole("combobox", { name: "Epic module" }).selectOption("index")
  await expect(app.getByRole("button", { name: "Create index" })).toBeEnabled()
})

test("dashboard groups load independently and retry only their own index", async ({ page }) => {
  await page.goto("/epic-app.html?profile=dashboard-reads")
  const app = page.frameLocator("iframe")
  const host = page.locator("html")
  const guide = app.getByRole("region", { name: "Guide", exact: true })
  const slow = app.getByRole("region", { name: "Slow index", exact: true })
  const retry = app.getByRole("region", { name: "Retry index", exact: true })

  await expect(guide.getByRole("button", { name: "Research brief" })).toBeVisible()
  await expect(slow.getByRole("status")).toHaveText("Loading dossiers…")
  await expect(retry.getByRole("alert")).toHaveText("Dossier list unavailable.")
  const initialReads: string[] = JSON.parse(await host.getAttribute("data-dossier-list-reads") ?? "[]")
  expect(new Set(initialReads)).toEqual(new Set(["GUIDE", "SLOW", "RETRY"]))
  await page.evaluate(() => window.dispatchEvent(new Event("restore-dossier-list")))
  await retry.getByRole("button", { name: "Try again" }).click()
  await expect(retry.getByRole("button", { name: "Recovered dossier" })).toBeVisible()
  await expect(guide.getByRole("button", { name: "Research brief" })).toBeVisible()
  await expect(slow.getByRole("status")).toHaveText("Loading dossiers…")
  await expect(host).toHaveAttribute("data-dossier-list-reads", JSON.stringify([...initialReads, "RETRY"]))
  expect(await host.getAttribute("data-index-source-reads")).toBeNull()

  await page.evaluate(() => window.dispatchEvent(new Event("release-slow-dossiers")))
  await expect(slow.getByRole("button", { name: "Delayed dossier" })).toBeVisible()
  await guide.getByRole("button", { name: "Sources", exact: true }).click()
  await expect(host).toHaveAttribute("data-index-source-reads", '[{"workspaceId":"workspace-1","shortKey":"GUIDE"}]')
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

test("switching through Designer preserves workspace and dossier drafts", { tag: "@requirement:designer-browser-draft-retention" }, async ({ page }) => {
  await page.goto("/epic-app.html?profile=drafts")
  const app = page.frameLocator("iframe")
  const modules = app.getByRole("combobox", { name: "Epic module" })
  await app.getByRole("button", { name: "Create dossier" }).click()
  await app.getByLabel("Dossier title").fill("An unfinished dossier")
  await app.getByLabel("Executive summary").fill("Summary in progress")
  await modules.selectOption("designer")
  await expect(app.getByRole("heading", { name: "Designer", exact: true })).toBeVisible()
  await modules.selectOption("workspace")
  await app.getByRole("textbox", { name: "Workspace name" }).fill("An unfinished workspace")
  await modules.selectOption("designer")
  await expect(app.getByRole("heading", { name: "Designer", exact: true })).toBeVisible()
  await modules.selectOption("index")
  await expect(app.getByLabel("Dossier title")).toHaveValue("An unfinished dossier")
  await expect(app.getByLabel("Executive summary")).toHaveValue("Summary in progress")
  await modules.selectOption("workspace")
  await expect(app.getByRole("textbox", { name: "Workspace name" })).toHaveValue("An unfinished workspace")
})

test("workspace and index navigation wait while a dossier draft is open", { tag: "@requirement:designer-browser-draft-retention" }, async ({ page }) => {
  await page.goto("/epic-app.html?profile=draft-scope")
  const app = page.frameLocator("iframe")
  const modules = app.getByRole("combobox", { name: "Epic module" })
  await app.getByRole("button", { name: "Create dossier" }).click()
  await app.getByLabel("Dossier title").fill("Still editing Alpha")
  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toBeDisabled()
  await expect(app.getByRole("button", { name: "Research index", exact: true })).toBeDisabled()
  await modules.selectOption("workspace")
  await expect(app.getByRole("combobox", { name: "Epic module" })).toHaveValue("workspace")
  await modules.selectOption("index")
  await expect(app.getByLabel("Dossier title")).toHaveValue("Still editing Alpha")
  await app.getByRole("button", { name: "Cancel", exact: true }).click()
  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toBeEnabled()
  await app.getByRole("button", { name: "Create index" }).click()
  const dialog = app.getByRole("dialog", { name: "Create index" })
  await expect(dialog.getByRole("combobox", { name: "Workspace" })).toContainText("Zulu")
})

test("Settings reconciles untouched fields and retains a pending save across route visits", async ({ page }) => {
  await page.goto("/epic-app.html?profile=scoped-workspace&settingsWriteRace")
  const app = page.frameLocator("iframe")
  const host = page.locator("html")
  const notes = app.getByRole("textbox", { name: "Notes" })
  const url = app.getByRole("textbox", { name: "Service URL" })
  const save = app.getByRole("button", { name: "Save settings" })
  const route = (hash: string) => app.locator("body").evaluate((_, next) => { location.hash = next }, hash)

  await expect(app.getByRole("combobox", { name: "Epic module" })).toHaveValue("workspace")
  await route("settings")
  await expect(notes).toHaveValue("Saved settings")
  await url.fill("https://edited.example.test/")
  await url.fill("")
  await notes.fill("My draft")
  const previous = Number(await host.getAttribute("data-settings-reads"))
  await page.evaluate(() => { document.documentElement.dataset.settingsRefresh = "held" })
  await route("repositories")
  await expect(notes).toBeHidden()
  await route("settings")
  await expect.poll(async () => Number(await host.getAttribute("data-settings-reads"))).toBeGreaterThan(previous)
  await expect(notes).toHaveValue("My draft")
  await expect(notes).toBeEditable()
  await expect(save).toBeDisabled()
  await page.evaluate(() => {
    document.documentElement.dataset.settingsRefresh = "released"
    window.dispatchEvent(new Event("release-settings-refresh"))
  })
  await expect(url).toHaveValue("https://fresh.example.test/")
  await save.click()
  await expect(host).toHaveAttribute("data-settings-writes", "1")

  await route("repositories")
  await expect(notes).toBeHidden()
  await route("settings")
  await expect(app.getByRole("button", { name: "Saving..." })).toBeDisabled()
  await expect(notes).toBeDisabled()
  await expect(host).toHaveAttribute("data-settings-writes", "1")
  await page.evaluate(() => window.dispatchEvent(new Event("release-settings-save")))
  await expect(app.getByText("Settings saved.")).toBeVisible()
  expect(JSON.parse(await host.getAttribute("data-saved-settings") ?? "{}")).toEqual({
    notes: "My draft", url: "https://fresh.example.test/",
  })
})

test("a dossier opens when sources fail and the editor refreshes cached sources without losing selections", async ({ page }) => {
  await page.goto("/epic-app.html?profile=standalone-index&dossierSourceRecovery")
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("button", { name: "Research brief", exact: true }).click()
  await expect(app.getByRole("heading", { name: "Research brief", exact: true })).toBeVisible()
  await expect(app.getByText("Summary", { exact: true })).toBeVisible()
  await expect(app.getByRole("alert")).toContainText("Sources unavailable.")
  await app.getByRole("button", { name: "Retry sources" }).click()
  await expect(app.getByRole("alert")).toHaveCount(0)

  await app.getByRole("button", { name: "Edit dossier" }).click()
  const cached = app.getByRole("checkbox", { name: "Cached.md" })
  const fresh = app.getByRole("checkbox", { name: "New.md" })
  await cached.check()
  await expect(fresh).toHaveCount(0)
  await page.evaluate(() => window.dispatchEvent(new Event("release-dossier-sources")))
  await expect(fresh).toBeVisible()
  await expect(cached).toBeChecked()
})

test("a retained pull request reply cannot navigate a different workspace on the repositories route", async ({ page }) => {
  await page.goto("/epic-app.html?profile=workspace-route&retainedVisitRace")
  const app = page.frameLocator("iframe")
  const workspace = app.getByRole("combobox", { name: "Switch workspace" })
  await expect(workspace).toHaveText("Zulu")
  await app.locator("body").evaluate(() => { location.hash = "repositories" })
  await app.getByRole("button", { name: "Review", exact: true }).click()
  await expect(page.locator("html")).toHaveAttribute("data-retention-calls", "1")
  await workspace.click()
  await app.getByRole("option", { name: "Alpha", exact: true }).click()
  await app.getByRole("dialog").getByRole("button", { name: "Link workspace", exact: true }).click()
  await expect(workspace).toHaveText("Alpha")

  await page.evaluate(() => new Promise<void>(resolve => {
    const frame = document.querySelector("iframe")!.contentWindow!
    const delivered = (event: MessageEvent) => {
      if (event.data?.result?.structuredContent?.identity?.reference !== "number:42") return
      frame.removeEventListener("message", delivered)
      frame.setTimeout(resolve, 0)
    }
    frame.addEventListener("message", delivered)
    window.dispatchEvent(new Event("release-retention"))
  }))
  await expect.poll(() => app.locator("body").evaluate(() => location.hash)).toBe("#repositories")
  await expect(app.getByRole("heading", { name: "Repositories", exact: true })).toBeVisible()
})

test("an installed host with no permitted Workspace keeps the module switcher", async ({ page }) => {
  await page.goto("/epic-app.html?profile=workspace-unavailable")
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("status")).toHaveText("No workspace is available to this Epic host.")
  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveCount(0)
  await app.getByRole("combobox", { name: "Epic module" }).selectOption("index")
  await expect(app.getByRole("button", { name: "Create index" })).toBeVisible()
})
