import { expect, test, type Page } from "@playwright/test"

// Chromium quantizes the intersection of fractional CSS pixels.
const fullViewportRatio = 0.99999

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

test("Designer preserves multiline narrative entries when editing other fields", { tag: "@requirement:designer-browser-preserve-narrative-entries" }, async ({ page }) => {
  await page.goto("/epic-app.html?profile=designer-scenarios&multilineNarrative=1")
  const app = page.frameLocator("iframe")
  await app.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "External order", exact: true }).click()
  const original = ["Keep the header\r\n\r\nand footer together.", "Order data is available."]
  const savedNarrative = () => page.evaluate(() => JSON.parse(document.documentElement.dataset.savedNarrative ?? "{}"))

  await app.getByRole("button", { name: "Edit scenario" }).click()
  const editor = app.getByRole("dialog", { name: "Edit scenario" })
  await editor.getByLabel("Title", { exact: true }).fill("Revised external order")
  await editor.getByRole("button", { name: "Save scenario" }).click()
  await expect(app.getByRole("heading", { name: "Revised external order", exact: true })).toBeVisible()
  const unchanged = await savedNarrative()
  expect(unchanged.startingFacts.preconditions).toEqual(original)
  expect(unchanged.businessPurpose).toBe("Acquire an order.\r\nKeep the original.\rCheck the terms.")
  expect(unchanged.interaction.participant).toBe("External\r\ncustomer")
  expect(unchanged.interaction.trigger).toBe("Order\rreceived")

  await app.getByRole("button", { name: "Edit scenario" }).click()
  await editor.getByLabel("Successful outcome").fill("Order verified.\nReceipt sent.")
  await editor.getByRole("button", { name: "Save scenario" }).click()
  await expect(editor).toBeHidden()
  const updated = await savedNarrative()
  expect(updated.startingFacts.preconditions).toEqual(original)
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
  await expect(tabs.getByRole("tab")).toHaveText(["Overview", "Process"])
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
