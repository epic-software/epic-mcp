import { readFile } from "node:fs/promises"
import { expect, type Page } from "@playwright/test"
import { test } from "./fixtures/test"
import { moduleMenu, moduleTitle, openModuleHome, switchModule } from "./fixtures/modules"
import { rolldown } from "rolldown"
import { startMcpApp } from "../../../../scripts/browser/start-mcp-app.mts"
import type { ScenarioNarrative } from "../../src/features/designer/scenario-model"

// Chromium quantizes the intersection of fractional CSS pixels.
const fullViewportRatio = 0.99999

// Launch presets that cases extend with their own flags. Designer opens on Zulu, whose GES Pricing context holds the
// scenarios. A Reviews route opens a pull request in Zulu, with Alpha as the other workspace.
const designerScenarios = (views = "workspace,index,designer") =>
  `/epic-app.html?view=designer&views=${views}&twoWorkspaces&linked=zulu&scenarios`
const reviewsRoute = "/epic-app.html?view=workspace&reviews&twoWorkspaces"

for (const width of [375, 1100]) {
  test(`the Epic header keeps navigation and app controls in order at ${width}px`, { tag: "@requirement:epic-shell-browser-header-navigation" }, async ({ page }) => {
    await page.setViewportSize({ width, height: 812 })
    await page.goto(`${reviewsRoute}&views=workspace,index,designer`)
    const app = page.frameLocator("iframe[title=Epic]")
    const header = app.getByRole("banner")
    const menu = header.getByRole("navigation", { name: "Epic pages" })
    await expect(menu.getByRole("link")).toHaveText(["Repositories", "Reviews", "Changes"])
    const logo = await moduleTitle(app).boundingBox()
    const menuBox = await menu.boundingBox()
    if (!logo || !menuBox) throw new Error("The title and page menu are not visible.")
    if (width >= 640) expect(menuBox.x - (logo.x + logo.width)).toBeGreaterThanOrEqual(60)
    else expect(menuBox.y).toBeGreaterThan(logo.y)

    const settings = header.getByRole("link", { name: "Settings", exact: true })
    const theme = header.getByRole("button", { name: /Switch to .* theme/ })
    const [settingsBox, themeBox] = await Promise.all([settings.boundingBox(), theme.boundingBox()])
    if (!settingsBox || !themeBox) throw new Error("The header controls are not all visible.")
    expect(logo.x + logo.width).toBeLessThanOrEqual(settingsBox.x)
    expect(settingsBox.x + settingsBox.width).toBeLessThanOrEqual(themeBox.x)
    expect(logo.y + logo.height / 2).toBeCloseTo(settingsBox.y + settingsBox.height / 2, 0)
    expect(settingsBox.y).toBeCloseTo(themeBox.y, 0)
    await expect(header.getByRole("combobox")).toHaveCount(0)

    await switchModule(app, "index")
    await expect(app.getByRole("button", { name: "Create index" })).toBeVisible()
    await settings.click()
    await expect(app.getByRole("heading", { name: "Settings", exact: true })).toBeVisible()
    await expect(settings).toHaveAttribute("aria-current", "page")
  })
}

test("the EPIC title names the open module and switches modules from a menu below it", { tag: "@requirement:epic-shell-browser-header-navigation" }, async ({ page }) => {
  await page.goto("/epic-app.html?view=index&views=workspace,index,designer")
  const app = page.frameLocator("iframe[title=Epic]")
  const title = moduleTitle(app)
  const menu = moduleMenu(app)
  await expect(app.getByRole("button", { name: "Create index" })).toBeEnabled()
  await expect(title).toHaveAccessibleName("Epic Index")
  await expect(title).toHaveText("Index")
  const drawn = await title.evaluate(button => {
    const [wordmark, chevron] = button.querySelectorAll("svg")
    const name = getComputedStyle(button.querySelector("span") ?? button)
    return {
      wordmark: wordmark.getBoundingClientRect().height, size: Number.parseFloat(name.fontSize), family: name.fontFamily, weight: name.fontWeight,
      loaded: document.fonts.check(`${name.fontSize} Silkscreen`), chevron: chevron?.classList.contains("lucide-chevron-down"),
    }
  })
  expect(drawn).toEqual({ wordmark: drawn.size, size: drawn.size, family: expect.stringMatching(/^"?Silkscreen/), weight: "400", loaded: true, chevron: true })

  // The open menu hides the rest of the page from assistive technology, so the title is measured first.
  const titleBox = await title.boundingBox()
  await title.locator("svg").first().click()
  await expect(menu).toBeVisible()
  await menu.evaluate(element => Promise.all(element.getAnimations().map(animation => animation.finished)))
  const menuBox = await menu.boundingBox()
  if (!titleBox || !menuBox) throw new Error("The title and its menu are not visible.")
  expect(menuBox.x).toBeCloseTo(titleBox.x, 0)
  expect(menuBox.y).toBeGreaterThanOrEqual(titleBox.y + titleBox.height)
  expect(menuBox.y).toBeLessThanOrEqual(titleBox.y + titleBox.height + 8)
  await expect(menu.getByRole("menuitemradio")).toHaveText(["Workspace", "Index", "Designer"])
  await expect(menu.getByRole("menuitemradio", { checked: true })).toHaveText("Index")
  await expect(menu.locator("svg.lucide-check")).toHaveCount(1)
  await expect(menu.getByRole("menuitemradio", { checked: true }).locator("svg.lucide-check")).toBeVisible()
  await menu.getByRole("menuitemradio", { name: "Designer", exact: true }).click()
  await expect(menu).toHaveCount(0)
  await expect(title).toHaveAccessibleName("Epic Designer")
  await expect(app.locator('[data-epic-module="designer"]')).toBeVisible()

  await title.focus()
  await page.keyboard.press("Enter")
  await expect(menu.getByRole("menuitemradio", { name: "Workspace", exact: true })).toBeFocused()
  await page.keyboard.press("ArrowDown")
  await expect(menu.getByRole("menuitemradio", { name: "Index", exact: true })).toBeFocused()
  await page.keyboard.press("Escape")
  await expect(menu).toHaveCount(0)
  await expect(title).toBeFocused()
  await expect(title).toHaveAccessibleName("Epic Designer")
  await page.keyboard.press("ArrowDown")
  await page.keyboard.press("Enter")
  await expect(menu).toHaveCount(0)
  await expect(title).toHaveAccessibleName("Epic Workspace")
  await expect(app.getByRole("heading", { name: "Create your first workspace" })).toBeVisible()
})

test("the workspace picker starts the page breadcrumb", { tag: "@requirement:epic-shell-browser-workspace-breadcrumb" }, async ({ page }) => {
  await page.goto("/epic-app.html?view=workspace&views=workspace,index&twoWorkspaces&initial=zulu")
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("banner").getByRole("link", { name: "Settings", exact: true }).click()
  const breadcrumb = app.getByRole("navigation", { name: "breadcrumb", exact: true })
  const picker = breadcrumb.getByRole("combobox", { name: "Switch workspace" })
  const currentPage = breadcrumb.getByRole("link", { name: "Settings", exact: true })
  await expect(breadcrumb).toHaveCount(1)
  await expect(picker).toHaveText("Zulu")
  await expect(picker.locator("svg")).toHaveClass(/lucide-chevron-down/)
  await expect(breadcrumb.locator('[data-slot="breadcrumb-item"] + [data-slot="breadcrumb-separator"] > svg'))
    .toHaveClass(/lucide-chevron-right/)
  await expect(currentPage).toHaveAttribute("aria-current", "page")

  await picker.click()
  const options = app.getByRole("listbox")
  await expect(options.getByRole("option")).toHaveText(["Alpha", "Zulu"])
  await options.getByRole("option", { name: "Alpha", exact: true }).click()
  await expect(picker).toHaveText("Alpha")
  await expect(currentPage).toBeVisible()
})

async function openIndexHomeWhileCatalogLoads(page: Page) {
  const app = page.frameLocator("iframe")
  await expect(page.locator("html")).toHaveAttribute("data-catalog-requested", "true")
  await expect(app.getByRole("status")).toHaveText("Loading Index…")
  await openModuleHome(app)
  await page.evaluate(() => window.dispatchEvent(new Event("release-index-catalog")))
}

test("a malformed Index reply becomes an operation error and Workspace stays accessible", async ({ page }) => {
  await page.goto("/epic-app.html?views=workspace,index&guide&initial=research&invalidIndexCatalog")
  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("alert")).toContainText("The Epic server returned unexpected data for index_catalog:")
  await switchModule(app, "workspace")
  await expect(app.getByRole("heading", { name: "Create your first workspace" })).toBeVisible()
})

for (const outcome of ["cancel", "failed", "confirmed", "unlinked"]) {
  test(`Workspace switching preserves the open pull request until commit (${outcome})`, async ({ page }) => {
    await page.goto(`${reviewsRoute}${outcome === "failed" ? "&linkFailure" : ""}`)
    const app = page.frameLocator("iframe[title=Epic]")
    const pullRequest = app.getByRole("heading", { name: /Retained pull request/ }).first()
    await expect(pullRequest).toBeVisible()
    await app.getByRole("combobox", { name: "Switch workspace" }).click()
    await app.getByRole("option", { name: /^Alpha\b/ }).click()
    if (outcome === "failed") {
      await expect(app.getByText("Workspace link failed.", { exact: true })).toBeVisible()
    } else {
      const dialog = app.getByRole("dialog")
      await expect(dialog).toBeVisible()
      await expect.poll(() => app.locator("body").evaluate(body => body.ownerDocument.location?.hash))
        .toBe("#/workspace/repositories/repository/pull-requests/github/owner/repository/number%3A42")
      await dialog.getByRole("button", { name: outcome === "cancel" ? "Cancel" : outcome === "confirmed" ? "Link workspace" : "Open without linking", exact: true }).click()
      await expect(dialog).toHaveCount(0)
    }
    const committed = outcome === "confirmed" || outcome === "unlinked"
    await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveText(committed ? "Alpha" : "Zulu")
    if (committed) {
      await expect.poll(() => app.locator("body").evaluate(body => body.ownerDocument.location?.hash)).toBe("#/workspace/repositories/pull-requests")
      await expect(pullRequest).toHaveCount(0)
    } else await expect(pullRequest).toBeVisible()
  })
}

const launchWorkspace = { draftId: "10000000-0000-0000-0000-000000000051", name: "Saved workspace", repositories: [] }
const linkSavedWorkspace = { workspaceId: "10000000-0000-0000-0000-000000000051", context: { authority: "test", threadId: "thread-1" }, scope: "thread" }

async function setupWorkspace(page: Page, linkFailure = false) {
  await page.goto("/epic-app.html?view=workspace&setup" + (linkFailure ? "&linkFailure" : ""))
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("textbox", { name: "Workspace name" }).fill("Saved workspace")
  await app.getByRole("button", { name: "Launch workspace" }).click()
  return app
}

test("Workspace setup retries a cancelled link without creating a second workspace", async ({ page }) => {
  const app = await setupWorkspace(page)
  const dialog = app.getByRole("dialog")
  await dialog.getByRole("button", { name: "Cancel", exact: true }).click()
  await expect(app.getByRole("button", { name: "Open without linking", exact: true })).toBeEnabled()

  await app.getByRole("button", { name: "Retry linking workspace", exact: true }).click()
  await dialog.getByRole("button", { name: "Link workspace", exact: true }).click()

  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveText("Saved workspace")
  await expect(page.locator("body")).toHaveAttribute("data-workspace-launches", JSON.stringify([launchWorkspace]))
  const links = await page.locator("body").getAttribute("data-workspace-links")
  expect(JSON.parse(links ?? "null")).toEqual([linkSavedWorkspace, linkSavedWorkspace, { ...linkSavedWorkspace, confirmed: true }])
})

for (const [failure, preset] of [["a failed result read", "launchReadbackFailure"], ["an unreadable reply", "launchUnreadableResult"]]) {
  test(`Workspace setup checks the same registration after ${failure}`, async ({ page }) => {
    await page.goto(`/epic-app.html?view=workspace&setup&${preset}`)
    const app = page.frameLocator("iframe[title=Epic]")
    const name = app.getByRole("textbox", { name: "Workspace name" })
    await name.fill("Saved workspace")
    await app.getByRole("button", { name: "Launch workspace" }).evaluate(element => {
      const button = element as HTMLButtonElement
      button.form?.requestSubmit(button)
      button.form?.requestSubmit(button)
    })
    if (preset === "launchUnreadableResult") await expect(app.getByRole("alert")).toContainText("code must be text")
    const check = app.getByRole("button", { name: "Check workspace registration" })
    await expect(check).toBeEnabled()
    await expect(name).toBeDisabled()
    await check.click()
    await expect(app.getByRole("dialog")).toBeVisible()
    await expect(page.locator("body")).toHaveAttribute("data-workspace-launches", JSON.stringify([launchWorkspace, launchWorkspace]))
  })
}

test("Workspace setup opens the saved workspace after a failed link", async ({ page }) => {
  const app = await setupWorkspace(page, true)
  await expect(app.getByText("Workspace link failed.", { exact: true })).toBeVisible()
  await expect(app.getByRole("button", { name: "Retry linking workspace", exact: true })).toBeEnabled()

  await app.getByRole("button", { name: "Open without linking", exact: true }).click()

  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveText("Saved workspace")
  await expect(page.locator("body")).toHaveAttribute("data-workspace-launches", JSON.stringify([launchWorkspace]))
  const links = await page.locator("body").getAttribute("data-workspace-links")
  expect(JSON.parse(links ?? "null")).toEqual([linkSavedWorkspace])
})

test("the Workspace setup footer opens the configured home route", async ({ page }) => {
  await page.goto("/epic-app.html?view=workspace&setup")
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("link", { name: /proceed to empty epicness/i }).click()
  await expect.poll(() => app.locator("body").evaluate(body => body.ownerDocument.location?.hash)).toBe("#/workspace/changes")
  await expect(app.getByRole("status")).toHaveText("No workspace is available to this Epic host.")
})

test("a pending workspace launch keeps the workspace switcher closed until it opens the result", async ({ page }) => {
  await page.goto("/epic-app.html?view=workspace&setup&twoWorkspaces&holdWorkspaceLaunch")
  const app = page.frameLocator("iframe")
  await app.getByRole("textbox", { name: "Workspace name" }).fill("Saved workspace")
  await app.getByRole("button", { name: "Launch workspace" }).click()
  await expect(page.locator("html")).toHaveAttribute("data-held-workspace-launch", "true")
  const workspaces = app.getByRole("combobox", { name: "Switch workspace" })
  await expect(workspaces).toBeDisabled()
  await page.evaluate(() => window.dispatchEvent(new Event("release-workspace-launch")))
  await app.getByRole("dialog", { name: "Link Saved workspace?" }).getByRole("button", { name: "Link workspace", exact: true }).click()
  await expect(workspaces).toHaveText("Saved workspace")
  await expect(workspaces).toBeEnabled()
})

test("Workspace setup takes precedence over Settings and keeps a registration completed in another module", async ({ page }) => {
  await page.goto(`/epic-app.html?view=workspace&views=workspace,index&setup&twoWorkspaces&holdWorkspaceLaunch&page=${encodeURIComponent("#/workspace/settings")}`)
  const app = page.frameLocator("iframe")
  await app.getByRole("textbox", { name: "Workspace name" }).fill("Saved workspace")
  await app.getByRole("button", { name: "Launch workspace" }).click()
  await expect(page.locator("html")).toHaveAttribute("data-held-workspace-launch", "true")
  await switchModule(app, "index")
  await page.evaluate(() => window.dispatchEvent(new Event("release-workspace-launch")))
  await expect(page.locator("body")).toHaveAttribute("data-workspace-launches", /Saved workspace/)
  const workspaces = app.getByRole("combobox", { name: "Switch workspace" })
  await expect(workspaces).toBeEnabled()
  await switchModule(app, "workspace")
  await expect(app.getByRole("status")).toHaveText("Saved workspace is ready.")
  await workspaces.click()
  await expect(app.getByRole("option", { name: /^Saved workspace\b/ })).toBeVisible()
  await page.keyboard.press("Escape")
  await expect(page.locator("body")).not.toHaveAttribute("data-workspace-links", /./)
  await app.getByRole("button", { name: "Open without linking" }).click()
  await expect(workspaces).toHaveText("Saved workspace")
})

test("the setup footer asks before leaving a draft when one workspace is registered", { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
  await page.goto("/epic-app.html?view=workspace&setup&oneWorkspaceSetup")
  const app = page.frameLocator("iframe")
  const name = app.getByRole("textbox", { name: "Workspace name" })
  await name.fill("Unfinished workspace")
  const proceed = app.getByRole("link", { name: /proceed to empty epicness/i })
  await proceed.click()
  const guard = app.getByRole("dialog", { name: "Discard drafts?" })
  await expect(guard).toContainText("Workspace setup")
  await guard.getByRole("button", { name: "Keep drafts" }).click()
  await expect(name).toHaveValue("Unfinished workspace")
  await proceed.click()
  await guard.getByRole("button", { name: "Discard drafts" }).click()
  await expect(name).toHaveCount(0)
  await expect(app.getByRole("heading", { name: "Changes", exact: true })).toBeVisible()
  await expect(app.getByRole("alert")).toHaveCount(0)
  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveText("Research")
  await expect(page.locator("body")).toHaveAttribute("data-context-links", /"workspaceId":"workspace-1".*"scope":"thread"/)
})

test("a workspace switch after setup keeps the Settings route", async ({ page }) => {
  await page.goto("/epic-app.html?view=workspace&setup&twoWorkspaces")
  const app = page.frameLocator("iframe")
  const picker = app.getByRole("combobox", { name: "Switch workspace" })
  await picker.click()
  await app.getByRole("option", { name: "Alpha" }).click()
  await expect(app.getByRole("heading", { name: "Changes", exact: true })).toBeVisible()
  await app.getByRole("banner").getByRole("link", { name: "Settings", exact: true }).click()
  await expect(app.getByRole("heading", { name: "Settings", exact: true })).toBeVisible()
  await picker.click()
  await app.getByRole("option", { name: "Zulu" }).click()
  await expect(picker).toHaveText("Zulu")
  await expect(app.getByRole("heading", { name: "Settings", exact: true })).toBeVisible()
})

test("repository setup cannot select the last successful folder after a browse fails", {
  tag: "@requirement:workspace-folder-browser-display",
}, async ({ page }) => {
  await page.goto("/epic-app.html?view=workspace&setup&folderPicker")
  const app = page.frameLocator("iframe")
  await app.getByRole("button", { name: /add repository/i }).click()
  const picker = app.getByRole("dialog", { name: "Select repository folder" })
  const folder = picker.getByRole("button", { name: "private", exact: true })
  await folder.click()
  await expect(picker.getByRole("alert")).toContainText("Cannot read this folder.")
  await expect(folder).toBeVisible()
  await expect(picker.getByRole("button", { name: "Parent folder" })).toBeEnabled()
  const select = picker.getByRole("button", { name: "Use this folder" })
  await expect(select).toBeDisabled()
  await picker.getByRole("textbox", { name: "Folder path" }).fill("/projects")
  await picker.getByRole("button", { name: "Go", exact: true }).click()
  await select.click()
  await expect(picker).toHaveCount(0)
})

test("opening Workspace after Index links the only workspace as an implicit choice", async ({ page }) => {
  await page.goto("/epic-app.html?view=index&views=index,workspace&projectContext&implicitWorkspace")
  const app = page.frameLocator("iframe")
  await switchModule(app, "workspace")
  await expect(page.locator("body")).toHaveAttribute("data-context-links", /"workspaceId":"workspace-1".*"scope":"thread"/)
  expect(await page.locator("body").getAttribute("data-workspace-opened")).toBeNull()
})

for (const source of ["none", "project"] as const) {
  test(`opening Epic on the only workspace ${source === "none" ? "links an unlinked chat once" : "leaves an inherited project selection unlinked"}`, async ({ page }) => {
    await page.goto(`/epic-app.html?view=workspace&unlinkedLaunch=${source}`)
    const app = page.frameLocator("iframe")
    const links = () => page.locator("body").evaluate(body => JSON.parse(body.dataset.contextLinks ?? "[]") as unknown[])
    await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveText("Research")
    if (source === "none") await expect.poll(links).toHaveLength(1)
    // A later read is answered after any duplicate link request.
    await app.getByRole("link", { name: "Settings", exact: true }).click()
    await expect(app.getByRole("checkbox", { name: "Ask before linking" })).toBeVisible()
    expect(await links()).toEqual(source === "none"
      ? [{ workspaceId: "workspace-1", context: { authority: "test", threadId: "thread-1" }, scope: "thread" }] : [])
  })
}

test("a workspace opened without linking is restored on the next Epic launch", {
  tag: "@requirement:epic-shell-browser-recent-workspace",
}, async ({ page }) => {
  const options = "views=workspace,index&twoWorkspaces&workspaceDetails&rememberWorkspace"
  await page.goto(`/epic-app.html?view=workspace&${options}&confirmLaunchLink`)
  const app = page.frameLocator("iframe")
  const picker = app.getByRole("combobox", { name: "Switch workspace" })
  await expect(picker).toHaveText("Select workspace")
  await picker.click()
  await app.getByRole("option", { name: "Zulu" }).click()
  await app.getByRole("dialog", { name: "Link Zulu?" }).getByRole("button", { name: "Open without linking" }).click()
  await expect(picker).toHaveText("Zulu")
  await expect.poll(() => page.evaluate(() => sessionStorage.getItem("fixture-recent-workspace"))).toBe("workspace-2")
  // Each view the person has opened keeps its own header, so the marker is read from the view on screen.
  const restored = app.getByText("Last opened", { exact: true }).filter({ visible: true })

  await page.reload()
  await expect(picker).toHaveText("Zulu")
  await expect(restored).toHaveCount(1)
  await expect(page.locator("body")).not.toHaveAttribute("data-context-links", /./)

  await page.goto(`/epic-app.html?view=index&${options}`)
  await expect(picker).toHaveText("Zulu")
  await switchModule(app, "workspace")
  await expect(picker).toHaveText("Zulu")
  // The host restores the last selection for the Workspace view too, so the shell names no workspace of its own.
  await expect(restored).toHaveCount(1)
  expect(await page.locator("body").getAttribute("data-workspace-opened")).toBeNull()
  await expect(page.locator("body")).not.toHaveAttribute("data-context-links", /./)
})

test("the user can link the recently restored Workspace in place", {
  tag: "@requirement:epic-shell-browser-recent-workspace",
}, async ({ page }) => {
  await page.addInitScript(() => {
    if (window === window.top) sessionStorage.setItem("fixture-recent-workspace", "workspace-2")
  })
  await page.goto("/epic-app.html?view=workspace&views=workspace,index&twoWorkspaces&workspaceDetails&rememberWorkspace&confirmLaunchLink")
  const app = page.frameLocator("iframe[title=Epic]")
  const picker = app.getByRole("combobox", { name: "Switch workspace" })
  await expect(picker).toHaveText("Zulu")
  await expect(app.getByText("Last opened", { exact: true })).toBeVisible()
  await expect(page.locator("body")).not.toHaveAttribute("data-context-links", /./)
  await app.getByRole("link", { name: "Settings", exact: true }).click()
  const draft = app.getByRole("checkbox", { name: "Ask before linking" })
  await draft.check()
  await app.getByRole("button", { name: "Link this workspace", exact: true }).click()
  const confirmation = app.getByRole("dialog", { name: "Link Zulu?" })
  await expect(confirmation).toBeVisible()
  await expect(app.getByRole("dialog", { name: "Discard drafts?" })).toHaveCount(0)
  await confirmation.getByRole("button", { name: "Link workspace", exact: true }).click()
  await expect(confirmation).toHaveCount(0)
  await expect(app.getByText("Last opened", { exact: true })).toHaveCount(0)
  await expect(picker).toHaveText("Zulu")
  await expect(draft).toBeChecked()
  await expect(app.getByRole("button", { name: "Save settings" })).toBeEnabled()
  const links = await page.locator("body").evaluate(body => JSON.parse(body.dataset.contextLinks ?? "[]") as unknown[])
  expect(links).toEqual([
    { workspaceId: "workspace-2", context: { authority: "test", threadId: "thread-1" }, scope: "thread" },
    { workspaceId: "workspace-2", context: { authority: "test", threadId: "thread-1" }, scope: "thread", confirmed: true },
  ])
})

test("a refused launch link stays quiet and a user-requested link reports the refusal", {
  tag: "@requirement:epic-shell-browser-workspace-link-errors",
}, async ({ page }) => {
  await page.goto("/epic-app.html?view=workspace&unlinkedLaunch=none&projectContext&holdWorkspaceLink&unavailableWorkspaceBinding")
  const app = page.frameLocator("iframe")
  const workspace = app.getByRole("combobox", { name: "Switch workspace" })
  const setDefault = app.getByRole("button", { name: "Set project default" })
  await expect(page.locator("html")).toHaveAttribute("data-held-workspace-link", "true")
  await expect(setDefault).toBeDisabled()
  await page.evaluate(() => window.dispatchEvent(new Event("release-workspace-link")))
  await expect(setDefault).toBeEnabled()
  await expect(workspace).toHaveText("Research")
  await expect(app.getByRole("alert")).toHaveCount(0)

  await setDefault.click()
  await expect(app.getByRole("alert")).toContainText("The existing workspace binding is not available to this Epic host.")
  await expect(workspace).toHaveText("Research")
})

test("the Workspace header home link opens the configured home route", async ({ page }) => {
  await page.goto(reviewsRoute)
  const app = page.frameLocator('iframe[title="Epic"]')
  const home = app.getByRole("link", { name: "Epic Workspace home", exact: true })
  await expect(home).toHaveAttribute("href", "#/workspace/changes")
  await home.press("Enter")
  await expect.poll(() => app.locator("body").evaluate(body => body.ownerDocument.location?.hash)).toBe("#/workspace/changes")
  await expect(app.getByText("Page not found", { exact: true })).toHaveCount(0)
})

test("a held Finding reply cannot replace evidence after switching workspaces", async ({ page }) => {
  await page.goto(`${reviewsRoute}&findingScopeRace`)
  const app = page.frameLocator('iframe[title="Epic"]')
  const host = page.locator("html")
  await expect(host).toHaveAttribute("data-pending-finding", "workspace-2")

  const workspace = app.getByRole("combobox", { name: "Switch workspace" })
  await workspace.click()
  await app.getByRole("option", { name: /^Alpha\b/ }).click()
  await app.getByRole("dialog").getByRole("button", { name: "Link workspace", exact: true }).click()
  await expect(workspace).toHaveText("Alpha")
  await app.locator("body").evaluate(body => { body.ownerDocument.defaultView!.location.hash = "#/workspace/review/findings/scoped-finding" })
  const currentEvidence = app.getByRole("heading", { name: "Alpha evidence", exact: true })
  await expect(currentEvidence).toBeVisible()

  await page.evaluate(() => window.dispatchEvent(new Event("release-late-finding")))
  await expect(host).toHaveAttribute("data-released-finding", "workspace-2")
  await expect(currentEvidence).toBeVisible()
  await expect(app.getByRole("heading", { name: "Zulu evidence", exact: true })).toHaveCount(0)
})

test("a contradictory link confirmation keeps the current workspace and pull request", async ({ page }) => {
  await page.goto(`${reviewsRoute}&linkMismatch`)
  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("heading", { name: /Retained pull request/ }).first()).toBeVisible()
  await app.getByRole("combobox", { name: "Switch workspace" }).click()
  await app.getByRole("option", { name: /^Alpha\b/ }).click()
  const dialog = app.getByRole("dialog")
  await dialog.getByRole("button", { name: "Link workspace", exact: true }).click()
  await expect(dialog.getByRole("alert")).toHaveText("Epic confirmed a different workspace. The current workspace is still open.")
  await dialog.getByRole("button", { name: "Cancel", exact: true }).click()
  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveText("Zulu")
  await expect(app.getByRole("heading", { name: /Retained pull request/ }).first()).toBeVisible()
})

test("the link confirmation explains the project default for a chat and for a project", async ({ page }) => {
  await page.goto(`${reviewsRoute}&archiveFlag`)
  const app = page.frameLocator("iframe")
  const workspaces = app.getByRole("combobox", { name: "Switch workspace" })
  await expect(workspaces).toHaveText("Zulu")
  await workspaces.click()
  await app.getByRole("option", { name: /^Alpha\b/ }).click()
  const chat = app.getByRole("dialog", { name: "Link Alpha?" })
  await expect(chat).toContainText("Link this chat to the workspace. Also use it as the project default if the project has no default yet.")
  await chat.getByRole("button", { name: "Cancel", exact: true }).click()
  await app.getByRole("button", { name: "Set project default", exact: true }).click()
  const project = app.getByRole("dialog", { name: "Link Zulu?" })
  await expect(project).toContainText("Use this workspace as the project default. Existing chat exceptions will keep their linked workspace.")
  await project.getByRole("button", { name: "Cancel", exact: true }).click()
  await expect(workspaces).toHaveText("Zulu")
})

test("restoring a project default returns an archived Flag to Archive", async ({ page }) => {
  await page.goto(`${reviewsRoute}&archiveFlag`)
  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("navigation", { name: "breadcrumb" }).getByRole("link", { name: "Archive" })).toBeVisible()
  await expect(app.getByRole("button", { name: /a123456789012345678901234567890123456789/ })).toBeVisible()
  await app.getByRole("button", { name: "Use project default", exact: true }).click()
  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveText("Alpha")
  await expect.poll(() => app.locator("body").evaluate(body => body.ownerDocument.location?.hash)).toBe("#/workspace/review/archive")
})

test("a definitive dossier upload rejection lets the user dismiss and replace the file", async ({ page }) => {
  await page.goto("/epic-app.html?guide&dossier&initial=research")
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
  await page.goto("/epic-app.html?guide&dossier&initial=research")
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
    await page.goto("/epic-app.html?guide&dossier&initial=research&conflictOnReplay")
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

test("Index-only Epic keeps the dossier available after malformed activity and allows a retry", async ({ page }) => {
  await page.goto("/epic-app.html?guide&dossier&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("button", { name: "Research brief", exact: true }).click()
  await app.getByRole("button", { name: "Activity log", exact: true }).click()
  await expect(app.getByRole("alert")).toHaveText("The Epic server returned unexpected data for index_dossier_activity: revisions[0].createdAtUtc must be a valid timestamp.")
  await expect(app.getByRole("heading", { name: "Activity log", exact: true })).toBeVisible()
  await page.evaluate(() => window.dispatchEvent(new Event("restore-activity-time")))
  await app.getByRole("button", { name: "Try again", exact: true }).click()
  await expect(app.getByRole("heading", { name: "Revision 1", exact: true })).toBeVisible()
})

test("Index-only opens Index with its own controls and a title without a module menu", { tag: "@requirement:epic-shell-browser-header-navigation" }, async ({ page }) => {
  await page.goto("/epic-app.html")
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("button", { name: "Create index" })).toBeEnabled()
  const title = app.getByRole("banner").getByRole("link", { name: "Epic Index home", exact: true })
  await expect(title).toHaveText("Index")
  await expect(title.locator("svg")).toHaveCount(1)
  await expect(moduleTitle(app)).toHaveCount(0)
  await expect(app.getByRole("link", { name: "Settings", exact: true })).toHaveCount(0)
  await app.getByRole("button", { name: "Create index" }).click()
  await expect(app.getByRole("dialog", { name: "Create index" })).toBeVisible()
})

test("multiple modules show the requested Index and can switch to Workspace and back", async ({ page }) => {
  await page.goto("/epic-app.html?views=workspace,index")
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("button", { name: "Create index" })).toBeEnabled()
  await expect(moduleTitle(app)).toHaveAccessibleName("Epic Index")
  await moduleTitle(app).click()
  await expect(moduleMenu(app).getByRole("menuitemradio")).toHaveText(["Workspace", "Index"])
  await page.keyboard.press("Escape")
  await switchModule(app, "workspace")
  await expect(app.getByRole("heading", { name: "Create your first workspace" })).toBeVisible()
  await switchModule(app, "index")
  await expect(app.getByRole("button", { name: "Create index" })).toBeEnabled()
})

test("Designer uses the shared module menu and follows the active workspace", { tag: "@requirement:designer-browser-module-navigation" }, async ({ page }) => {
  await page.setViewportSize({ width: 375, height: 812 })
  await page.goto("/epic-app.html?view=designer&views=workspace,index,designer&twoWorkspaces&linked=zulu&workspaceDetails")
  const app = page.frameLocator("iframe")
  const designer = app.locator('[data-epic-module="designer"]')
  const context = designer.getByRole("combobox", { name: "Context definition" })
  const breadcrumb = designer.getByRole("navigation", { name: "breadcrumb" })
  await expect(designer.getByRole("heading", { name: "GES Pricing" })).toBeVisible()
  await expect(context).toHaveText("GES Pricing")
  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveText("Zulu")
  await expect(breadcrumb.getByRole("combobox", { name: "Switch workspace" })).toHaveText("Zulu")
  await expect(breadcrumb.getByText("GES Pricing")).toBeVisible()
  await expect(designer).toHaveAttribute("data-workspace-id", "workspace-2")
  await moduleTitle(app).click()
  await expect(moduleMenu(app).getByRole("menuitemradio")).toHaveText(["Workspace", "Index", "Designer"])
  await page.keyboard.press("Escape")

  await switchModule(app, "index")
  await expect(app.getByRole("button", { name: "Create index" })).toBeEnabled()
  await switchModule(app, "workspace")
  await expect(moduleTitle(app)).toHaveAccessibleName("Epic Workspace")
  const workspaces = app.getByRole("combobox", { name: "Switch workspace" })
  await expect(workspaces).toHaveText("Zulu")
  await workspaces.click()
  await app.getByRole("option", { name: "Alpha" }).click()
  await switchModule(app, "designer")
  await expect(designer).toHaveAttribute("data-workspace-id", "workspace-1")
  const designerWorkspaces = app.getByRole("combobox", { name: "Switch workspace" })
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
  await page.goto("/epic-app.html?view=designer&empty")
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("status")).toHaveText("No workspace is available to this Epic host.")
  await expect(app.getByRole("combobox", { name: "Context definition" })).toHaveCount(0)
  await expect(app.getByRole("link", { name: "Epic Designer home", exact: true })).toBeVisible()
  await expect(moduleTitle(app)).toHaveCount(0)
  await page.evaluate(() => window.dispatchEvent(new Event("register-first-workspace")))
  await app.getByRole("button", { name: "Refresh workspaces" }).click()
  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveText("Research")
  await expect(app.getByRole("combobox", { name: "Context definition" })).toBeVisible()
})

test("a definitive Designer read rejection clears the editable scope", { tag: "@requirement:designer-browser-refresh-layout" }, async ({ page }) => {
  await page.goto(designerScenarios())
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("button", { name: "Edit scenario" })).toBeEnabled()
  await page.evaluate(() => window.dispatchEvent(new Event("reject-designer-read")))
  await app.getByRole("button", { name: "Refresh Designer" }).click()
  await expect(app.getByRole("alert")).toHaveText("Designer access is not authorized.")
  await expect(app.getByRole("button", { name: "Edit scenario" })).toHaveCount(0)
})

test("a read-only Designer host can switch workspaces without writing a link", { tag: "@requirement:designer-browser-module-navigation" }, async ({ page }) => {
  await page.goto(`${designerScenarios()}&readOnly`)
  const app = page.frameLocator("iframe")
  const picker = app.getByRole("combobox", { name: "Switch workspace" })
  await picker.click()
  await app.getByRole("option", { name: "Alpha" }).click()
  await expect(picker).toHaveText("Alpha")
  await expect(page.locator("body")).not.toHaveAttribute("data-context-links", /./)
})

test("lazy Workspace keeps an explicit Index launch local to the app", async ({ page }) => {
  await page.goto("/epic-app.html?view=index&views=index,workspace&explicitLazy&initial=research")
  const app = page.frameLocator("iframe")
  await switchModule(app, "workspace")
  await expect(page.locator("body")).toHaveAttribute("data-workspace-opened", "workspace-1")
  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveText("Research")
  await expect(page.locator("body")).not.toHaveAttribute("data-context-links", /./)
})

test("lazy Workspace adopts the first registration made after Index opened", async ({ page }) => {
  await page.goto("/epic-app.html?view=index&views=index,workspace&empty&externalRegistration")
  const app = page.frameLocator("iframe")
  await page.evaluate(() => window.dispatchEvent(new Event("register-first-workspace")))
  await switchModule(app, "workspace")
  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveText("Research")
  await expect(app.getByText("This workspace has no registered repositories.")).toBeVisible()
})

test("Designer explains how to add the first context", { tag: "@requirement:designer-browser-module-navigation" }, async ({ page }) => {
  await page.goto(`${designerScenarios()}&noDesignerContexts=1`)
  const app = page.frameLocator("iframe")
  await expect(app.getByText("designer_domain_save", { exact: true })).toBeVisible()
  await expect(app.getByText("then refresh Designer to create a process.", { exact: false })).toBeVisible()
})

test("Designer asks for an explicit workspace choice when the requested workspace is unavailable", { tag: "@requirement:designer-browser-module-navigation" }, async ({ page }) => {
  await page.goto(`${designerScenarios()}&missingDesignerWorkspace=1`)
  const app = page.frameLocator("iframe")
  const selector = app.getByRole("combobox", { name: "Switch workspace" })
  const designer = app.locator('[data-epic-module="designer"]')

  await expect(app.getByRole("alert")).toHaveText("The requested workspace is unavailable.")
  await expect(selector).toHaveText("Select workspace")
  await expect(designer).not.toHaveAttribute("data-workspace-id", /.+/)
  await expect(app.getByRole("combobox", { name: "Context definition" })).toHaveCount(0)
  await expect(app.getByRole("button", { name: "Edit scenario" })).toHaveCount(0)

  await selector.click()
  await app.getByRole("option", { name: "Zulu" }).click()
  await expect(designer).toHaveAttribute("data-workspace-id", "workspace-2")
  await expect(app.getByRole("button", { name: "Edit scenario" })).toBeEnabled()
})

test("the theme button keeps one icon in both themes", { tag: "@requirement:epic-shell-browser-header-navigation" }, async ({ page }) => {
  await page.goto(reviewsRoute)
  const theme = page.frameLocator("iframe").getByRole("button", { name: /^Switch to .* theme$/ })
  const name = await theme.getAttribute("aria-label") ?? ""
  const icon = await theme.innerHTML()
  await theme.click()
  await expect(theme).not.toHaveAccessibleName(name)
  expect(await theme.innerHTML()).toBe(icon)
})

test("Designer refreshes scenario data and toggles the sidebar without losing the current view", { tag: "@requirement:designer-browser-refresh-layout" }, async ({ page }) => {
  await page.setViewportSize({ width: 1120, height: 820 })
  await page.goto(`${designerScenarios()}&refresh`)
  const app = page.frameLocator("iframe")
  const navigation = app.getByRole("navigation", { name: "Scenarios" })
  const refresh = app.getByRole("button", { name: "Refresh Designer" })
  const theme = app.getByRole("banner").getByRole("button", { name: /Switch to/ })
  const breadcrumb = app.getByRole("navigation", { name: "breadcrumb", exact: true })
  const collapse = breadcrumb.getByRole("button", { name: "Collapse sidebar" })
  const expand = breadcrumb.getByRole("button", { name: "Expand sidebar" })
  const main = app.locator("[data-epic-page-content]")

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
  await page.goto(designerScenarios())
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
  await page.goto(`${designerScenarios()}&childOnly=1`)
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

test("Designer retains process steps while browser history moves to another scenario", { tag: "@requirement:designer-browser-draft-retention" }, async ({ page }) => {
  await page.goto(designerScenarios())
  const app = page.frameLocator("iframe")
  const scenarios = app.getByRole("navigation", { name: "Scenarios" })
  await scenarios.getByRole("button", { name: "External order", exact: true }).click()
  await app.getByRole("tab", { name: "Process", exact: true }).click()
  await app.getByRole("tablist", { name: "Process views" }).getByRole("tab", { name: "Steps" }).click()
  await app.getByRole("button", { name: "Edit steps" }).click()
  const editor = app.getByRole("dialog", { name: "Edit process steps" })
  const step = editor.getByLabel("Step 1", { exact: true })
  const hash = () => app.locator("body").evaluate(body => body.ownerDocument.location.hash)
  const editingHash = await hash()
  await step.fill("Read the entire order")
  await app.locator("body").evaluate(body => body.ownerDocument.defaultView?.history.back())
  await expect.poll(hash).not.toBe(editingHash)
  await expect(step).toHaveValue("Read the entire order")
  await app.locator("body").evaluate(body => body.ownerDocument.defaultView?.history.forward())
  await expect.poll(hash).toBe(editingHash)
  await expect(step).toHaveValue("Read the entire order")
})

test("Designer protects process steps after browser Back to Index", { tag: "@requirement:designer-browser-draft-retention" }, async ({ page }) => {
  await page.goto(designerScenarios())
  const app = page.frameLocator("iframe")
  const scenario = app.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "External order", exact: true })
  await scenario.click()
  await switchModule(app, "index")
  await expect(app.getByRole("button", { name: "Create index" })).toBeVisible()
  await switchModule(app, "designer")
  await app.getByRole("tab", { name: "Process", exact: true }).click()
  await app.getByRole("tablist", { name: "Process views" }).getByRole("tab", { name: "Steps" }).click()
  await app.getByRole("button", { name: "Edit steps" }).click()
  const step = app.getByRole("dialog", { name: "Edit process steps" }).getByLabel("Step 1", { exact: true })
  await step.fill("Keep the hidden steps")
  await app.locator("body").evaluate(body => body.ownerDocument.defaultView?.history.back())
  await expect(moduleTitle(app)).toHaveAccessibleName("Epic Index")
  await app.getByRole("combobox", { name: "Switch workspace" }).click()
  await app.getByRole("option", { name: "Alpha" }).click()
  const guard = app.getByRole("dialog", { name: "Discard drafts?" })
  await expect(guard).toContainText("Designer")
  await guard.getByRole("button", { name: "Keep drafts" }).click()
  await switchModule(app, "designer")
  await expect(step).toHaveValue("Keep the hidden steps")
})

const originalPreconditions = ["Keep the header\r\n\r\nand footer together.", "Order data is available."]
const originalOutcomes = ["Order verified.\r\nKeep the review record.", "Temporary outcome.", "Receipt sent.\rTrack delivery."]

async function openMultilineScenarioEditor(page: Page) {
  await page.goto(`${designerScenarios()}&multilineNarrative=1`)
  const app = page.frameLocator("iframe")
  await app.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "External order", exact: true }).click()
  await app.getByRole("button", { name: "Edit scenario" }).click()
  return app.getByRole("dialog", { name: "Edit scenario" })
}

function savedNarrative(page: Page) {
  return page.evaluate(() => JSON.parse(document.documentElement.dataset.savedNarrative ?? "{}") as ScenarioNarrative)
}

test("Designer preserves narrative line endings on an unrelated save", { tag: "@requirement:designer-browser-preserve-narrative-entries" }, async ({ page }) => {
  const editor = await openMultilineScenarioEditor(page)
  await editor.getByLabel("Title", { exact: true }).fill("Revised external order")

  await editor.getByRole("button", { name: "Save scenario" }).click()

  await expect(page.frameLocator("iframe").getByRole("heading", { name: "Revised external order", exact: true })).toBeVisible()
  const narrative = await savedNarrative(page)
  expect(narrative.startingFacts.preconditions).toEqual(originalPreconditions)
  expect(narrative.successfulOutcome).toEqual(originalOutcomes)
  expect(narrative.businessPurpose).toBe("Acquire an order.\r\nKeep the original.\rCheck the terms.")
  expect(narrative.interaction.participant).toBe("External\r\ncustomer")
  expect(narrative.interaction.trigger).toBe("Order\rreceived")
})

test("Designer preserves the original bytes when an entry's visible text is restored", { tag: "@requirement:designer-browser-preserve-narrative-entries" }, async ({ page }) => {
  const editor = await openMultilineScenarioEditor(page)
  const precondition = editor.getByRole("textbox", { name: "Precondition 1", exact: true })
  await precondition.fill("Temporary edit.")
  await precondition.fill(originalPreconditions[0].replaceAll("\r\n", "\n"))

  await editor.getByRole("button", { name: "Save scenario" }).click()

  await expect(editor).toBeHidden()
  expect((await savedNarrative(page)).startingFacts.preconditions).toEqual(originalPreconditions)
})

test("Designer saves one multiline list entry while preserving its neighbors", { tag: "@requirement:designer-browser-preserve-narrative-entries" }, async ({ page }) => {
  const editor = await openMultilineScenarioEditor(page)
  await editor.getByRole("button", { name: "Add precondition" }).click()
  const added = editor.getByRole("textbox", { name: "Precondition 3", exact: true })
  await expect(added).toBeFocused()
  await added.fill("Verify the delivery point.\nKeep the checked reference.")

  await editor.getByRole("button", { name: "Save scenario" }).click()

  await expect(editor).toBeHidden()
  expect((await savedNarrative(page)).startingFacts.preconditions)
    .toEqual([...originalPreconditions, "Verify the delivery point.\nKeep the checked reference."])
})

test("Designer edits one precondition while preserving the other entry", { tag: "@requirement:designer-browser-preserve-narrative-entries" }, async ({ page }) => {
  const editor = await openMultilineScenarioEditor(page)
  await editor.getByRole("textbox", { name: "Precondition 2", exact: true }).fill("Order data has been checked.")

  await editor.getByRole("button", { name: "Save scenario" }).click()

  await expect(editor).toBeHidden()
  expect((await savedNarrative(page)).startingFacts.preconditions)
    .toEqual([originalPreconditions[0], "Order data has been checked."])
})

test("Designer appends a successful outcome without rewriting the existing outcomes", { tag: "@requirement:designer-browser-preserve-narrative-entries" }, async ({ page }) => {
  const editor = await openMultilineScenarioEditor(page)
  await editor.getByRole("button", { name: "Add outcome", exact: true }).click()
  await editor.getByLabel("Outcome 4", { exact: true }).fill("Record the delivery status.")

  await editor.getByRole("button", { name: "Save scenario" }).click()

  await expect(editor).toBeHidden()
  expect((await savedNarrative(page)).successfulOutcome).toEqual([...originalOutcomes, "Record the delivery status."])
})

test("Designer deletes one middle outcome while preserving the ordered neighbors", { tag: "@requirement:designer-browser-preserve-narrative-entries" }, async ({ page }) => {
  const editor = await openMultilineScenarioEditor(page)
  await editor.getByRole("button", { name: "Remove outcome 2", exact: true }).click()

  await editor.getByRole("button", { name: "Save scenario" }).click()

  await expect(editor).toBeHidden()
  expect((await savedNarrative(page)).successfulOutcome).toEqual([originalOutcomes[0], originalOutcomes[2]])
})

test("Designer reorders scenarios by dragging in the sidebar and retains the result on reload", { tag: "@requirement:designer-browser-scenario-order" }, async ({ page }) => {
  await page.goto(`${designerScenarios()}&reorder&rejectFirstOrder=1`)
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
  await page.goto(designerScenarios())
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
  await page.goto(`${designerScenarios()}&workItems`)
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
  await page.goto(`${designerScenarios()}&workItems&noVisibleAssessments=1&blockWorkItemOpen=1`)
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
    await page.goto(`${designerScenarios()}&workItems&holdWorkItemLink=1${rejected ? "&rejectWorkItemLink=1" : ""}`)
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
  await page.goto(`${designerScenarios()}&workItems&orderedWorkItems=1`)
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
  await page.goto(`${designerScenarios()}&workItems&multipleWorkItemOrganizations=1`)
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

test("Designer shows Work items only when the workspace has a work-item provider", { tag: "@requirement:designer-browser-work-items" }, async ({ page }) => {
  await page.goto(`${designerScenarios()}&workItems&noWorkItemProviders=1`)
  const app = page.frameLocator("iframe")
  await app.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "External order", exact: true }).click()
  const tabs = app.getByRole("tablist", { name: "Scenario views" })
  // The tab is also absent while the providers are still being read. Opening Requirements, which reads
  // more after that answer arrived, shows what the scenario settled on.
  const host = page.locator("body")
  await expect(host).toHaveAttribute("data-work-item-provider-reads", /^\d+$/)
  await tabs.getByRole("tab", { name: "Requirements" }).click()
  await expect(app.getByRole("tabpanel", { name: "Requirements" }).getByText("Keep the original order reference.")).toBeVisible()
  await expect(tabs.getByRole("tab")).toHaveText(["Overview", "Process", "Requirements"])
  await expect(app.getByRole("tabpanel", { name: "Work items" })).toHaveCount(0)
  await expect(host).not.toHaveAttribute("data-work-item-list-reads")

  // Another scenario of the same workspace asks nothing again.
  const reads = await host.getAttribute("data-work-item-provider-reads")
  await app.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "Signing process", exact: true }).click()
  await expect(app.getByRole("heading", { name: "Signing process", exact: true })).toBeVisible()
  await expect(app.getByRole("tablist", { name: "Scenario views" }).getByRole("tab")).toHaveText(["Overview", "Process", "Requirements"])
  await expect(host).toHaveAttribute("data-work-item-provider-reads", reads!)
})

test("Designer interleaves requirements for nested flows and direct steps", { tag: "@requirement:designer-browser-evidence" }, async ({ page }) => {
  await page.goto(`${designerScenarios()}&nestedTrace=1`)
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
  await page.goto(`${designerScenarios()}&largeExcerpt=1`)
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
  const view = await readFile(new URL("../../dist-mcp/epic.html", import.meta.url), "utf8")
  const data = {
    epic_open: { enabledModules: ["designer"], module: "designer", reviewsAvailable: false, canLinkWorkspaces: false,
      workspaceId: "workspace", selectionSource: null, workspaceContext: null, catalogError: null,
      workspaces: [{ id: "workspace", code: "orders", name: "Orders" }] },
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
    async callTool({ name }: { name: keyof typeof data }) {
      if (!(name in data)) throw new Error("Unexpected Designer tool " + name)
      return { content: [], structuredContent: data[name] }
    }
  }

  class FixtureTransport { stderr = { pipe() {} } }

  const launch = await startMcpApp({ publishedHost: "Epic.Mcp.Host.dll", title: "Designer clipboard test", modules: "designer",
    launcher: { name: "epic_open" }, Client: DesignerClient, StdioClientTransport: FixtureTransport, rolldown,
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
  await page.goto(designerScenarios())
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
  await page.goto(designerScenarios())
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

test("Index refresh rereads dossiers when the last catalog is kept", { tag: "@requirement:epic-shell-browser-index-refresh" }, async ({ page }) => {
  await page.goto("/epic-app.html?view=index&guide&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  await expect(page.locator("html")).toHaveAttribute("data-dossier-reads", /^[1-9]/)
  await page.evaluate(() => window.dispatchEvent(new Event("fail-index-catalog")))
  await app.getByRole("button", { name: "Refresh Index" }).click()
  await expect(app.getByRole("alert")).toHaveText("Index is temporarily unavailable.")
  await expect(page.locator("html")).toHaveAttribute("data-dossiers-after-failed-catalog", "true")
})

test("a successful Index reload replaces the previous catalog error", async ({ page }) => {
  await page.goto("/epic-app.html?views=workspace,index&guide&initial=research&failFirstIndexCatalog")
  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("alert")).toHaveText("Index is temporarily unavailable.")
  await switchModule(app, "workspace")
  await expect(app.getByRole("heading", { name: "Create your first workspace" })).toBeVisible()
  await page.evaluate(() => window.dispatchEvent(new Event("restore-index-catalog")))
  await switchModule(app, "index")
  await app.getByRole("navigation", { name: "Indexes", exact: true }).getByRole("button", { name: "Guide", exact: true }).click()
  await app.getByRole("button", { name: "Sources", exact: true }).click()
  await expect(app.getByRole("heading", { name: "Sources", exact: true })).toBeVisible()
  await expect(app.getByRole("alert")).toHaveCount(0)
})

test("a stale workspace on the default launch still lets the caller open an authorized Index and its Changes", async ({ page }) => {
  await page.goto("/epic-app.html?view=workspace&views=workspace,index&staleWorkspaceLaunch&researchIndex")
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("alert")).toHaveText("The workspace is not registered in this installation.")
  await switchModule(app, "index")
  const picker = app.getByRole("combobox", { name: "Switch workspace" })
  await expect(picker).toHaveText("Select workspace")
  await picker.click()
  await app.getByRole("option", { name: /^Research\b/ }).click()
  await expect(picker).toHaveText("Research")
  await expect(app.getByRole("navigation", { name: "Indexes", exact: true }).getByRole("button", { name: "Research index" })).toBeVisible()
  await switchModule(app, "workspace")
  await expect(app.getByText("This workspace has no registered repositories.")).toBeVisible()
  await expect(app.getByRole("alert")).toHaveCount(0)
  await expect(page.locator("body")).toHaveAttribute("data-workspace-opened", "workspace-1")
})

async function arrangeIndexUpload(page: Page, readback: "holdUploadRefresh" | "omitUploadedDocument" | "uncertainUpload") {
  await page.goto("/epic-app.html?views=workspace,index&guide&initial=research&" + readback)
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("navigation", { name: "Indexes", exact: true }).getByRole("button", { name: "Guide", exact: true }).click()
  await app.getByRole("button", { name: "Sources", exact: true }).click()
  const upload = app.getByRole("button", { name: "Upload", exact: true })
  await upload.click()
  const dialog = app.getByRole("dialog", { name: "Upload Markdown" })
  await dialog.getByLabel("Markdown file").setInputFiles({ name: "Evidence.md", mimeType: "text/markdown", buffer: Buffer.from("Uploaded evidence") })
  return { app, dialog, upload }
}

test("Index finishes the confirmed upload refresh before allowing another upload", async ({ page }) => {
  const { app, dialog, upload } = await arrangeIndexUpload(page, "holdUploadRefresh")

  await dialog.getByRole("button", { name: "Upload Markdown", exact: true }).click()
  await expect(page.locator("html")).toHaveAttribute("data-upload-catalog-pending", "true")
  await expect(upload).toBeDisabled()
  await page.evaluate(() => window.dispatchEvent(new Event("release-upload-catalog")))
  await expect(app.getByRole("button", { name: "Evidence.md", exact: true })).toBeVisible()
  await expect(upload).toBeEnabled()
})

test("Index retries the readback when the catalog omits the confirmed upload", async ({ page }) => {
  const { app, dialog } = await arrangeIndexUpload(page, "omitUploadedDocument")
  await dialog.getByRole("button", { name: "Upload Markdown", exact: true }).click()
  const retry = app.getByRole("button", { name: "Refresh uploaded document", exact: true })
  await expect(app.getByRole("button", { name: "Upload", exact: true })).toBeEnabled()
  await expect(retry).toBeEnabled()
  await expect(app.getByRole("button", { name: "Evidence.md", exact: true })).toHaveCount(0)
  await page.evaluate(() => window.dispatchEvent(new Event("include-uploaded-document")))

  await retry.click()

  await expect(app.getByRole("button", { name: "Evidence.md", exact: true })).toBeVisible()
  await expect(retry).toHaveCount(0)
})

test("Sources keeps the sidebar toggle and workspace switcher usable at 375 pixels", {
  tag: "@requirement:epic-shell-browser-index-sidebar",
}, async ({ page }) => {
  await page.setViewportSize({ width: 375, height: 812 })
  await page.goto("/epic-app.html?views=workspace,index&guide&initial=research")
  const app = page.frameLocator("iframe")
  await app.getByRole("button", { name: "Sources" }).click()
  await expect(app.getByRole("heading", { name: "Sources" })).toBeVisible()
  await expect(moduleTitle(app)).toBeVisible()
  const breadcrumb = app.getByRole("navigation", { name: "breadcrumb", exact: true })
  const picker = breadcrumb.getByRole("combobox", { name: "Switch workspace" })
  await expect(breadcrumb).toHaveCount(1)
  const collapse = breadcrumb.getByRole("button", { name: "Collapse sidebar" })
  const expand = breadcrumb.getByRole("button", { name: "Expand sidebar" })
  const control = await collapse.getAttribute("aria-controls")
  expect(control).toBeTruthy()
  const sidebar = app.locator(`[id="${control}"]`)
  const folders = sidebar.getByRole("navigation", { name: "Source folders and documents" })
  await expect(folders).toBeVisible()
  await collapse.press("Enter")
  await expect(expand).toBeFocused()
  await expect(expand).toHaveAttribute("aria-expanded", "false")
  await expect(sidebar).toBeHidden()
  await expect(app.getByRole("heading", { name: "Sources" })).toBeVisible()
  await expand.press("Space")
  await expect(collapse).toHaveAttribute("aria-expanded", "true")
  await expect(folders).toBeVisible()
  await picker.click()
  await app.getByRole("option", { name: "Operations" }).click()
  await expect(picker).toHaveText("Operations")
})

test("Index keeps the sidebar collapsed when opening a dossier", {
  tag: "@requirement:epic-shell-browser-index-sidebar",
}, async ({ page }) => {
  await page.setViewportSize({ width: 1120, height: 820 })
  await page.goto("/epic-app.html?guide&dossier&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  const breadcrumb = app.getByRole("navigation", { name: "breadcrumb", exact: true })
  const indexNavigation = app.getByRole("navigation", { name: "Indexes", exact: true })
  const dossierNavigation = app.getByRole("complementary", { name: "Dossier navigation" })
  const main = app.locator("[data-epic-page-content]")
  await expect(indexNavigation).toBeVisible()
  const expandedWidth = (await main.boundingBox())!.width
  await breadcrumb.getByRole("button", { name: "Collapse sidebar" }).click()
  await expect(indexNavigation).toBeHidden()
  await expect.poll(async () => (await main.boundingBox())!.width).toBeGreaterThan(expandedWidth)
  await app.getByRole("button", { name: "Research brief", exact: true }).click()
  await expect(main.getByRole("heading", { name: "Research brief", exact: true })).toBeVisible()
  const expand = breadcrumb.getByRole("button", { name: "Expand sidebar" })
  await expect(expand).toHaveAttribute("aria-expanded", "false")
  await expect(dossierNavigation).toBeHidden()
  await expand.click()
  await expect(dossierNavigation).toBeVisible()
})

test("Index chosen in the module menu while the catalog loads keeps the overview and Create index in Zulu", async ({ page }) => {
  await page.goto("/epic-app.html?views=workspace,index&twoWorkspaces&initial=zulu&holdCatalog")
  const app = page.frameLocator("iframe")
  await openIndexHomeWhileCatalogLoads(page)
  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveText("Zulu")
  await app.getByRole("button", { name: "Create index" }).click()
  const dialog = app.getByRole("dialog", { name: "Create index" })
  await expect(dialog.getByRole("combobox", { name: "Workspace" })).toHaveText("Zulu (ZUL)")
})

test("an unavailable Index workspace leaves ownership unselected until the user chooses", async ({ page }) => {
  await page.goto("/epic-app.html?views=workspace,index&guide&initial=missing&readOnly&holdCatalog")
  const app = page.frameLocator("iframe")
  await openIndexHomeWhileCatalogLoads(page)
  const selector = app.getByRole("combobox", { name: "Switch workspace" })
  const guide = app.getByRole("button", { name: "Guide", exact: true })
  await expect(selector).toHaveText("Select workspace")
  await expect(guide).toHaveCount(0)
  await app.getByRole("button", { name: "Create index" }).click()
  const dialog = app.getByRole("dialog", { name: "Create index" })
  await expect(dialog.getByRole("combobox", { name: "Workspace" })).toHaveText("Choose a workspace")
  await expect(dialog.getByRole("button", { name: "Create index" })).toBeDisabled()
  await dialog.getByRole("button", { name: "Cancel" }).click()
  await selector.click()
  await app.getByRole("option", { name: "Research" }).click()
  await expect(guide).toBeVisible()
  await guide.click()
  await app.getByRole("button", { name: "Sources", exact: true }).click()
  await expect(app.getByRole("heading", { name: "Sources" })).toBeVisible()
})

test("no modules show setup guidance and no module switcher", async ({ page }) => {
  await page.goto("/epic-app.html?emptyViews")
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("status")).toContainText("No Epic app modules are enabled")
  await expect(moduleTitle(app)).toHaveCount(0)
})

for (const [view, scope] of [["index", "initial=zulu"], ["workspace", "initial=zulu"], ["index", "linked=zulu"]]) {
  test(`creating an index from ${view} with ${scope} saves it to the active workspace`, async ({ page }) => {
    await page.goto(`/epic-app.html?view=${view}&views=workspace,index&twoWorkspaces&${scope}`)
    const app = page.frameLocator("iframe")
    if (view === "workspace") {
      await switchModule(app, "index")
    }
    await app.getByRole("button", { name: "Create index" }).click()
    const dialog = app.getByRole("dialog", { name: "Create index" })
    await expect(dialog.getByRole("combobox", { name: "Workspace" })).toContainText("Zulu")
    await expect(dialog.getByRole("combobox", { name: "Workspace" })).toBeDisabled()
    await dialog.getByLabel("Short key").fill("my-index")
    await dialog.getByLabel("Title").fill("Zulu index")
    await dialog.getByRole("button", { name: "Create index" }).click()
    await expect(dialog).not.toBeVisible()
    await expect(page.locator("html")).toHaveAttribute("data-saved-workspace", "workspace-2")
  })
}

for (const home of ["Dashboard", "Index in the module menu"]) {
  test(`unlinked Index still asks for an owner after navigating to ${home}`, async ({ page }) => {
    await page.goto("/epic-app.html?views=workspace,index&guide&initial=research&unlinked")
    const app = page.frameLocator("iframe")
    await expect(app.getByRole("combobox", { name: "Switch workspace" })).toBeVisible()
    if (home === "Dashboard") await app.getByRole("button", { name: home, exact: true }).click()
    else await openModuleHome(app)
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

test("switching through Designer preserves workspace and dossier drafts", { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
  await page.goto("/epic-app.html?views=workspace,index,designer&researchIndex")
  const app = page.frameLocator("iframe")
  await app.getByRole("button", { name: "Create dossier" }).click()
  await app.getByLabel("Dossier title").fill("An unfinished dossier")
  await app.getByLabel("Executive summary").fill("Summary in progress")
  await switchModule(app, "designer")
  await expect(app.getByRole("heading", { name: "Designer", exact: true })).toBeVisible()
  await switchModule(app, "workspace")
  await app.getByRole("textbox", { name: "Workspace name" }).fill("An unfinished workspace")
  await switchModule(app, "designer")
  await expect(app.getByRole("heading", { name: "Designer", exact: true })).toBeVisible()
  await switchModule(app, "index")
  await expect(app.getByLabel("Dossier title")).toHaveValue("An unfinished dossier")
  await expect(app.getByLabel("Executive summary")).toHaveValue("Summary in progress")
  await switchModule(app, "workspace")
  await expect(app.getByRole("textbox", { name: "Workspace name" })).toHaveValue("An unfinished workspace")
})

test("workspace switching asks before discarding a dossier draft", { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
  await page.goto("/epic-app.html?views=workspace,index&twoWorkspaces&researchIndex&initial=research&workspaceDetails")
  const app = page.frameLocator("iframe")
  await app.getByRole("button", { name: "Create dossier" }).click()
  await app.getByLabel("Dossier title").fill("Still editing Alpha")
  const workspaces = app.getByRole("combobox", { name: "Switch workspace" })
  await workspaces.click()
  await app.getByRole("option", { name: "Zulu" }).click()
  const guard = app.getByRole("dialog", { name: "Discard drafts?" })
  await expect(guard).toContainText("Index")
  await guard.getByRole("button", { name: "Keep drafts" }).click()
  await expect(app.getByLabel("Dossier title")).toHaveValue("Still editing Alpha")
  await switchModule(app, "workspace")
  await expect(moduleTitle(app)).toHaveAccessibleName("Epic Workspace")
  await switchModule(app, "index")
  await expect(app.getByLabel("Dossier title")).toHaveValue("Still editing Alpha")
  await workspaces.click()
  await app.getByRole("option", { name: "Zulu" }).click()
  await guard.getByRole("button", { name: "Discard drafts" }).click()
  await expect(workspaces).toHaveText("Zulu")
  await app.getByRole("button", { name: "Create index" }).click()
  const dialog = app.getByRole("dialog", { name: "Create index" })
  await expect(dialog.getByRole("combobox", { name: "Workspace" })).toContainText("Zulu")
})

test("an installed host with no permitted Workspace keeps the module switcher", async ({ page }) => {
  await page.goto("/epic-app.html?view=workspace&views=workspace,index&workspaceEmpty")
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("status")).toHaveText("No workspace is available to this Epic host.")
  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveCount(0)
  await switchModule(app, "index")
  await expect(app.getByRole("button", { name: "Create index" })).toBeVisible()
})

test("a Designer draft survives a view change and blocks a workspace change until confirmed", { tag: "@requirement:designer-browser-draft-retention" }, async ({ page }) => {
  await page.goto(designerScenarios())
  const app = page.frameLocator("iframe")
  const workspaces = app.getByRole("combobox", { name: "Switch workspace" })
  await app.getByRole("button", { name: "Edit scenario" }).click()
  const draft = app.getByRole("dialog", { name: "Edit scenario" })
  await draft.getByLabel("Title", { exact: true }).fill("Unfinished Designer draft")

  await switchModule(app, "index")
  await expect(draft).toBeHidden()
  await workspaces.click()
  await app.getByRole("option", { name: "Alpha" }).click()
  const guard = app.getByRole("dialog", { name: "Discard drafts?" })
  await expect(guard).toContainText("Designer")
  await guard.getByRole("button", { name: "Keep drafts" }).click()
  await expect(workspaces).toHaveText("Zulu")

  await switchModule(app, "designer")
  await expect(draft.getByLabel("Title", { exact: true })).toHaveValue("Unfinished Designer draft")
  await switchModule(app, "index")
  await workspaces.click()
  await app.getByRole("option", { name: "Alpha" }).click()
  await guard.getByRole("button", { name: "Discard drafts" }).click()
  await expect(workspaces).toHaveText("Alpha")
  await switchModule(app, "designer")
  await expect(draft).toHaveCount(0)
  await expect(app.getByRole("combobox", { name: "Context definition" })).toHaveText("Select context definition")
})

test("switching workspace asks before discarding a Workspace setup draft", { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
  await page.goto("/epic-app.html?view=workspace&setup&twoWorkspaces")
  const app = page.frameLocator("iframe")
  const name = app.getByRole("textbox", { name: "Workspace name" })
  const workspaces = app.getByRole("combobox", { name: "Switch workspace" })
  await name.fill("Unfinished workspace")
  await workspaces.click()
  await app.getByRole("option", { name: /^Alpha\b/ }).click()
  const guard = app.getByRole("dialog", { name: "Discard drafts?" })
  await expect(guard).toContainText("Workspace setup")
  await guard.getByRole("button", { name: "Keep drafts" }).click()
  await expect(name).toHaveValue("Unfinished workspace")
  await workspaces.click()
  await app.getByRole("option", { name: /^Alpha\b/ }).click()
  await guard.getByRole("button", { name: "Discard drafts" }).click()
  await expect(workspaces).toHaveText("Alpha")
  await expect(name).toHaveCount(0)
})

test("Workspace setup shows no page links that would leave its draft", { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
  await page.goto("/epic-app.html?view=workspace&setup&twoWorkspaces")
  const app = page.frameLocator("iframe")
  const name = app.getByRole("textbox", { name: "Workspace name" })
  await name.fill("Unfinished workspace")
  await expect(app.getByRole("main")).toHaveCount(1)
  await expect(app.getByRole("navigation", { name: "Epic pages" })).toHaveCount(0)
  await expect(app.getByRole("link", { name: "Settings", exact: true })).toHaveCount(0)
  await app.getByRole("link", { name: "Epic Workspace home", exact: true }).click()
  await expect(app.getByRole("dialog")).toHaveCount(0)
  await expect(name).toHaveValue("Unfinished workspace")
})

test("a page link asks before discarding a Settings draft", { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
  await page.goto("/epic-app.html?view=workspace&views=workspace,index&initial=zulu")
  const app = page.frameLocator("iframe")
  const hash = () => app.locator("body").evaluate(body => body.ownerDocument.location?.hash)
  await app.getByRole("link", { name: "Settings", exact: true }).click()
  const checkbox = app.getByRole("checkbox", { name: "Ask before linking" })
  await checkbox.check()
  const changes = app.getByRole("link", { name: "Changes", exact: true })
  await changes.click()
  const guard = app.getByRole("dialog", { name: "Discard drafts?" })
  await expect(guard).toContainText("Leaving this page discards the open draft in Workspace linking.")
  await guard.getByRole("button", { name: "Keep drafts" }).click()
  await expect(guard).toHaveCount(0)
  expect(await hash()).toBe("#/workspace/settings")
  await expect(checkbox).toBeChecked()
  await switchModule(app, "index")
  await switchModule(app, "workspace")
  await expect(checkbox).toBeChecked()
  await changes.click()
  await guard.getByRole("button", { name: "Discard drafts" }).click()
  await expect.poll(hash).toBe("#/workspace/changes")
  await app.getByRole("link", { name: "Settings", exact: true }).click()
  await expect(checkbox).not.toBeChecked()
})

test("Designer chosen in the module menu asks before discarding an open editor draft", { tag: "@requirement:designer-browser-draft-retention" }, async ({ page }) => {
  await page.goto(`${designerScenarios("designer,index")}&anotherContext&page=${encodeURIComponent("#/designer/pricing")}`)
  const app = page.frameLocator("iframe")
  const hash = () => app.locator("body").evaluate(body => body.ownerDocument.location?.hash)
  await app.getByRole("button", { name: "Edit scenario" }).click()
  const draft = app.getByRole("dialog", { name: "Edit scenario" })
  await draft.getByLabel("Title", { exact: true }).fill("Draft stays in Pricing")
  await openModuleHome(app)
  const guard = app.getByRole("dialog", { name: "Discard drafts?" })
  await expect(guard).toContainText("Leaving this page discards the open draft in Designer.")
  await guard.getByRole("button", { name: "Keep drafts" }).click()
  await expect(draft.getByLabel("Title", { exact: true })).toHaveValue("Draft stays in Pricing")
  expect(await hash()).toBe("#/designer/pricing")
  await openModuleHome(app)
  await guard.getByRole("button", { name: "Discard drafts" }).click()
  await expect.poll(hash).toBe("#/designer")
  await expect(draft).toHaveCount(0)
  await expect(app.locator("[data-epic-draft]")).toHaveCount(0)
})

test("switching workspace asks before discarding a Reviews comment", { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
  await page.goto(`${reviewsRoute}&findingDraft`)
  const app = page.frameLocator("iframe")
  await app.getByRole("button", { name: "Comment FND-1", exact: true }).click()
  await app.getByRole("button", { name: "Edit comment", exact: true }).click()
  const comment = app.getByRole("textbox", { name: "Comment text" })
  const workspaces = app.getByRole("combobox", { name: "Switch workspace" })
  await comment.fill("Unpublished review comment")
  await workspaces.click()
  await app.getByRole("option", { name: /^Alpha\b/ }).click()
  const guard = app.getByRole("dialog", { name: "Discard drafts?" })
  await expect(guard).toContainText("Reviews comment")
  await guard.getByRole("button", { name: "Keep drafts" }).click()
  await expect(workspaces).toHaveText("Zulu")
  await expect(comment).toHaveValue("Unpublished review comment")
  await workspaces.click()
  await app.getByRole("option", { name: /^Alpha\b/ }).click()
  await guard.getByRole("button", { name: "Discard drafts" }).press("Enter")
  await app.getByRole("button", { name: "Link workspace", exact: true }).press("Enter")
  await expect(workspaces).toHaveText("Alpha")
  await expect(comment).toHaveCount(0)
})

test("switching workspace asks before discarding a Reviews issue", { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
  await page.goto(`${reviewsRoute}&findingDraft&page=${encodeURIComponent("#/workspace/review/findings/scoped-finding")}`)
  const app = page.frameLocator("iframe")
  await app.getByRole("button", { name: "Open issue", exact: true }).click()
  const title = app.getByRole("textbox", { name: "Issue title" })
  const workspaces = app.getByRole("combobox", { name: "Switch workspace" })
  await title.fill("Unpublished issue title")
  await workspaces.click()
  await app.getByRole("option", { name: /^Alpha\b/ }).click()
  const guard = app.getByRole("dialog", { name: "Discard drafts?" })
  await expect(guard).toContainText("Reviews issue")
  await guard.getByRole("button", { name: "Keep drafts" }).click()
  await expect(title).toHaveValue("Unpublished issue title")
  await workspaces.click()
  await app.getByRole("option", { name: /^Alpha\b/ }).click()
  await guard.getByRole("button", { name: "Discard drafts" }).click()
  await app.getByRole("button", { name: "Link workspace", exact: true }).click()
  await expect(workspaces).toHaveText("Alpha")
  await expect(title).toHaveCount(0)
})

for (const control of ["breadcrumb", "next"] as const) {
  test(`Review ${control} protects an edited issue after its dialog closes`, { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
    await page.goto(`${reviewsRoute}&findingDraft&twoFindings&page=${encodeURIComponent("#/workspace/review/findings/scoped-finding")}`)
    const app = page.frameLocator("iframe")
    await app.getByRole("button", { name: "Open issue", exact: true }).click()
    const title = app.getByRole("textbox", { name: "Issue title" })
    await title.fill("Unpublished issue title")
    await app.getByRole("button", { name: "Close", exact: true }).click()
    const leave = control === "breadcrumb" ? app.getByRole("link", { name: "Findings", exact: true })
      : app.getByRole("button", { name: "Next finding" })
    const guard = app.getByRole("dialog", { name: "Discard drafts?" })
    await leave.click()
    await expect(guard).toContainText("Reviews issue")
    await guard.getByRole("button", { name: "Keep drafts" }).click()
    await app.getByRole("button", { name: "Open issue", exact: true }).click()
    await expect(title).toHaveValue("Unpublished issue title")
    await app.getByRole("button", { name: "Close", exact: true }).click()
    await leave.click()
    await guard.getByRole("button", { name: "Discard drafts" }).click()
    const hash = () => app.locator("body").evaluate(body => body.ownerDocument.location.hash)
    await expect.poll(hash).toBe(control === "breadcrumb" ? "#/workspace/review" : "#/workspace/review/findings/next-finding")
  })
}

test("unknown Epic routes offer home and an unavailable Reviews route offers its enable page", async ({ page }) => {
  const app = page.frameLocator("iframe")
  await page.goto(`${reviewsRoute}&page=${encodeURIComponent("#/workspace/domain")}`)
  await expect(app.getByRole("link", { name: "Go to Workspace home" })).toHaveAttribute("href", "#/workspace/changes")
  await app.getByRole("link", { name: "Go to Workspace home" }).click()
  await expect(app.getByRole("heading", { name: "Changes" })).toBeVisible()
  await page.goto(`${reviewsRoute}&noReviews&page=${encodeURIComponent("#/workspace/review/flags")}`)
  await expect(app.getByText("Enable the Reviews module to open this page.")).toBeVisible()
  await expect(app.getByRole("link", { name: "Reviews", exact: true })).toHaveCount(0)
})

test("a saved workspace stays in the picker after switching away", async ({ page }) => {
  await page.goto("/epic-app.html?view=workspace&setup&twoWorkspaces")
  const app = page.frameLocator("iframe")
  await app.getByRole("textbox", { name: "Workspace name" }).fill("Saved workspace")
  await app.getByRole("button", { name: "Launch workspace" }).click()
  await app.getByRole("button", { name: "Link workspace", exact: true }).click()
  const picker = app.getByRole("combobox", { name: "Switch workspace" })
  await expect(picker).toHaveText("Saved workspace")
  await picker.click()
  await app.getByRole("option", { name: /^Alpha\b/ }).click()
  await expect(picker).toHaveText("Alpha")
  await picker.click()
  await expect(app.getByRole("option", { name: /^Saved workspace\b/ })).toBeVisible()
})

test("a workspace link pauses editing and commits on the current view", async ({ page }) => {
  await page.goto("/epic-app.html?view=workspace&views=workspace,index&twoWorkspaces&initial=zulu&workspaceDetails&researchIndex&holdWorkspaceLink")
  const app = page.frameLocator("iframe")
  const picker = app.getByRole("combobox", { name: "Switch workspace" })
  await picker.click()
  await app.getByRole("option", { name: /^Alpha\b/ }).click()
  await expect(page.locator("html")).toHaveAttribute("data-held-workspace-link", "true")
  await switchModule(app, "index")
  await expect(app.locator('[data-epic-module="index"] [inert] [data-epic-page-content]')).toHaveCount(1)
  await expect(picker).toBeDisabled()
  expect(await app.getByRole("button", { name: "Create index" }).evaluate(button => {
    button.focus()
    return button === document.activeElement
  })).toBe(false)
  await page.evaluate(() => window.dispatchEvent(new Event("release-workspace-link")))
  await expect(picker).toHaveText("Alpha")
  await expect(moduleTitle(app)).toHaveAccessibleName("Epic Index")
  await expect(app.getByRole("button", { name: "Create dossier" })).toBeVisible()
})

test("a transient Workspace entry error can be retried", async ({ page }) => {
  await page.goto("/epic-app.html?view=index&views=index,workspace&twoWorkspaces&initial=zulu&workspaceDetails&failWorkspaceRead")
  const app = page.frameLocator("iframe")
  await switchModule(app, "workspace")
  await expect(app.getByRole("alert")).toContainText("Workspace temporarily unavailable.")
  await app.getByRole("button", { name: "Try again", exact: true }).click()
  await expect(app.getByText("This workspace has no registered repositories.")).toBeVisible()
})

test("Settings can be saved again after interrupting a save with a view change", async ({ page }) => {
  await page.goto("/epic-app.html?view=workspace&views=workspace,index&initial=zulu&holdSettingsSave")
  const app = page.frameLocator("iframe")
  await app.getByRole("link", { name: "Settings", exact: true }).click()
  const checkbox = app.getByRole("checkbox", { name: "Ask before linking" })
  await checkbox.check()
  const save = app.getByRole("button", { name: "Save settings", exact: true })
  await save.click()
  await expect(page.locator("html")).toHaveAttribute("data-held-settings-save", "true")
  await switchModule(app, "index")
  await switchModule(app, "workspace")
  await expect(checkbox).toBeEnabled()
  await expect(checkbox).toBeChecked()
  await expect(save).toBeEnabled()
  await page.evaluate(() => window.dispatchEvent(new Event("release-settings-save")))
  await save.click()
  await expect(app.getByText("Settings saved.", { exact: true })).toBeVisible()
})

test("Reviews keeps a pending Flag decision and the search after a Settings discard", { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
  await page.goto(`${reviewsRoute}&findingDraft&holdFlagDecision`)
  const app = page.frameLocator("iframe")
  const review = app.getByRole("link", { name: "Reviews", exact: true })
  const changes = app.getByRole("link", { name: "Changes", exact: true })
  const search = app.getByRole("searchbox", { name: "Search findings" })
  await search.fill("Zulu")
  await changes.click()
  await review.click()
  await expect(search).toHaveValue("Zulu")
  await search.clear()
  const flags = app.getByRole("tab", { name: /Flags/ })
  await flags.click()
  await search.fill("Archived")
  const flag = app.getByRole("link", { name: "FLG-0042", exact: true })
  await flag.click()
  const accept = app.getByRole("button", { name: "Accept", exact: true })
  const dismiss = app.getByRole("button", { name: "Dismiss", exact: true })
  await accept.click()
  await expect(page.locator("html")).toHaveAttribute("data-held-flag-decision", "true")
  await app.getByRole("link", { name: "Settings", exact: true }).click()
  await app.getByRole("checkbox", { name: "Ask before linking" }).check()
  await changes.click()
  await app.getByRole("button", { name: "Discard drafts" }).click()
  await review.click()
  await expect(search).toHaveValue("Archived")
  await flags.click()
  await flag.click()
  await expect(dismiss).toBeDisabled()
  await expect(accept).toBeDisabled()
  await expect(app.getByRole("button", { name: "Check decision status", exact: true })).toBeVisible()
  await page.evaluate(() => window.dispatchEvent(new Event("release-flag-decision")))
})

test("a Finding with a PR and no GitHub link shows comments and keeps the source Flag ID", async ({ page }) => {
  await page.goto(reviewsRoute + "&findingDraft&noGithubProvider")
  const app = page.frameLocator("iframe")
  await app.getByRole("button", { name: "Quickview FND-1", exact: true }).click()
  const quickview = app.getByRole("dialog")
  await expect(quickview.getByRole("heading", { name: "Suggested comment:", exact: true })).toBeVisible()
  await quickview.getByRole("link", { name: "Open finding", exact: true }).click()
  await expect(app.getByRole("heading", { name: "Review comment", exact: true })).toBeVisible()
  await expect(app.getByRole("button", { name: "Open issue", exact: true })).toHaveCount(0)
  const record = app.getByRole("complementary", { name: "Finding record" })
  await record.getByRole("button", { name: "Record details", exact: true }).click()
  await expect(record.getByText("Source Flag", { exact: true })).toBeVisible()
  await expect(record.getByText("FLG-0042", { exact: true })).toBeVisible()
  await expect(record.getByText(/Accepted Flag/)).toHaveCount(0)
})

test("the app reports its open page to the host and starts on the page in its address", { tag: "@requirement:epic-shell-browser-reload-page" }, async ({ page }) => {
  await page.goto(`${reviewsRoute}&page=${encodeURIComponent("#/workspace/review/flags")}`)
  const app = page.frameLocator("iframe")
  const reported = page.locator("body")
  await expect(app.getByRole("tab", { name: /^Flags/ })).toHaveAttribute("aria-selected", "true")
  await expect(reported).toHaveAttribute("data-reported-page", "#/workspace/review/flags")
  await app.getByRole("link", { name: "Changes", exact: true }).click()
  await expect(reported).toHaveAttribute("data-reported-page", /^#\/workspace\/changes/)
})

test("the first launch opens the page in its address in that page's module, and a later launch opens its own", { tag: "@requirement:epic-shell-browser-reload-page" }, async ({ page }) => {
  const reported = page.locator("body")
  await page.goto(`${reviewsRoute}&views=workspace,designer&page=${encodeURIComponent("#/designer")}`)
  await expect(reported).toHaveAttribute("data-reported-page", "#/designer")
  await page.evaluate(() => window.dispatchEvent(new Event("relaunch")))
  await expect(reported).toHaveAttribute("data-reported-page", /^#\/workspace\//)

  // A page of a module that is not enabled opens the launched module, not the first enabled one.
  await page.goto(`/epic-app.html?view=index&views=workspace,index&page=${encodeURIComponent("#/designer")}`)
  await expect(reported).toHaveAttribute("data-reported-page", /^#\/index/)
})

/** The host asks for a page, as the browser launcher does for a page typed into its address. Resolves once the app has handled it. */
const askForPage = (page: Page, hash: string) => page.evaluate(detail => new Promise<void>(resolve => {
  window.addEventListener("page-asked", () => resolve(), { once: true })
  window.dispatchEvent(new CustomEvent("open-page", { detail }))
}), hash)

test("a page the host asks for takes the exit of a page link out of a Reviews comment", { tag: "@requirement:epic-shell-browser-reload-page" }, async ({ page }) => {
  await page.goto(`${reviewsRoute}&views=workspace,index&findingDraft`)
  const app = page.frameLocator("iframe")
  const reported = page.locator("body")
  const guard = app.getByRole("dialog", { name: "Discard drafts?" })
  const comment = app.getByRole("textbox", { name: "Comment text" })
  await app.getByRole("button", { name: "Comment FND-1", exact: true }).click()
  await app.getByRole("button", { name: "Edit comment", exact: true }).click()
  await comment.fill("Unsent review comment")

  // A page of a module that is not enabled, or of none, shows as not found in place of the draft, so it asks too.
  for (const asked of ["#/workspace/changes", "#/designer", "#/nowhere"]) {
    await askForPage(page, asked)
    await expect(guard).toContainText("Leaving this page discards the open draft in Reviews comment.")
    await guard.getByRole("button", { name: "Keep drafts" }).click()
    await expect(guard).toHaveCount(0)
    await expect(comment).toHaveValue("Unsent review comment")
    await expect(reported).toHaveAttribute("data-reported-page", "#/workspace/review")
  }

  // Another module keeps the draft, so its page opens at once and the open question goes away. The second round visits both again.
  for (let round = 0; round < 2; round++) {
    await askForPage(page, "#/workspace/changes")
    await expect(guard).toBeVisible()
    await askForPage(page, "#/index")
    await expect(reported).toHaveAttribute("data-reported-page", "#/index")
    await expect(guard).toHaveCount(0)
    await askForPage(page, "#/workspace/review")
    await expect(comment).toHaveValue("Unsent review comment")
  }

  // The question of a workspace switch goes first.
  await app.getByRole("combobox", { name: "Switch workspace" }).click()
  await app.getByRole("option", { name: /^Alpha\b/ }).click()
  await expect(guard).toContainText("Switching workspaces")
  await askForPage(page, "#/workspace/changes")
  await guard.getByRole("button", { name: "Keep drafts" }).click()
  await expect(guard).toHaveCount(0)
  await expect(comment).toHaveValue("Unsent review comment")

  // The last page of several in a row opens.
  await askForPage(page, "#/workspace/settings")
  await askForPage(page, "#/workspace/changes")
  await guard.getByRole("button", { name: "Discard drafts" }).click()
  await expect(reported).toHaveAttribute("data-reported-page", "#/workspace/changes")
  await askForPage(page, "#/workspace/review")
  await expect(app.getByRole("button", { name: "Comment FND-1", exact: true })).toBeVisible()
  await expect(comment).toHaveCount(0)
})

test("the page that is open stays as it is when the host asks for it", { tag: "@requirement:epic-shell-browser-reload-page" }, async ({ page }) => {
  await page.goto(`${reviewsRoute}&page=${encodeURIComponent("#/workspace/review")}`)
  const app = page.frameLocator("iframe")
  await app.getByRole("link", { name: "Settings", exact: true }).click()
  await expect(page.locator("body")).toHaveAttribute("data-reported-page", "#/workspace/settings")
  // A link to Settings on Settings is the way back to the page before it.
  await askForPage(page, "#/workspace/settings")
  expect(await app.locator("body").evaluate(body => body.ownerDocument.location.hash)).toBe("#/workspace/settings")
})

test("a page the host asks for before the launch opens in its own module", { tag: "@requirement:epic-shell-browser-reload-page" }, async ({ page }) => {
  const reported = page.locator("body")
  await page.goto(`${reviewsRoute}&views=workspace,index&holdEntry&page=${encodeURIComponent("#/workspace/changes")}`)
  await expect(reported).toHaveAttribute("data-reported-page", "#/workspace/changes")
  await askForPage(page, "#/index")
  await expect(reported).toHaveAttribute("data-reported-page", "#/index")
  await page.evaluate(() => window.dispatchEvent(new Event("release-entry")))
  await expect(page.frameLocator("iframe").getByRole("button", { name: "Create index" })).toBeVisible()
  await expect(reported).toHaveAttribute("data-reported-page", "#/index")
})

test("a Finding opened from a scrolled list starts at the top and keeps its record navigation in view", async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 600 })
  await page.goto(`${reviewsRoute}&findingDraft&page=${encodeURIComponent("#/workspace/review")}`)
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("link", { name: "Details FND-1" })).toBeVisible()
  const frame = page.frames().find(item => item !== page.mainFrame())
  if (!frame) throw new Error("The Epic frame is missing.")
  // The fixture has one Finding; a tall block after the app stands in for a long list.
  await frame.evaluate(() => {
    const spacer = document.createElement("div")
    spacer.style.height = "4000px"
    document.body.append(spacer)
    window.scrollTo(0, 1500)
  })
  await frame.evaluate(() => document.querySelector<HTMLAnchorElement>('a[aria-label="Details FND-1"]')?.click())
  await expect(app.getByRole("button", { name: "Open issue", exact: true })).toBeVisible()
  await expect.poll(() => frame.evaluate(() => window.scrollY)).toBe(0)
  await frame.evaluate(() => window.scrollTo(0, 200))
  const navigation = app.getByRole("navigation", { name: "Finding navigation" })
  expect(await navigation.evaluate(element => element.getBoundingClientRect().top)).toBeGreaterThanOrEqual(0)
  // 1rem below the page header, which is 49 px tall with its border.
  await expect(app.getByRole("complementary", { name: "Finding record" })).toHaveCSS("top", "65px")
})

test("a paused uncertain Index upload stays recoverable when keeping drafts", async ({ page }) => {
  const { app, dialog } = await arrangeIndexUpload(page, "uncertainUpload")
  await dialog.getByRole("button", { name: "Upload Markdown" }).click()
  await dialog.getByRole("button", { name: "Pause upload" }).click()
  const picker = app.getByRole("combobox", { name: "Switch workspace" })
  await picker.click()
  await app.getByRole("option", { name: /^Operations\b/ }).click()
  const guard = app.getByRole("dialog", { name: "Discard drafts?" })
  await expect(guard).toContainText("Index")
  await guard.getByRole("button", { name: "Keep drafts" }).click()
  await app.getByRole("button", { name: "Resume upload", exact: true }).click()
  await expect(dialog.getByRole("button", { name: "Retry upload", exact: true })).toBeEnabled()
})

test("retained dossier activity shows each older revision once", async ({ page }) => {
  await page.goto("/epic-app.html?view=index&views=index,workspace&twoWorkspaces&initial=research&researchIndex&dossier&workspaceDetails&pagedActivity")
  const app = page.frameLocator("iframe")
  await app.getByRole("button", { name: "Research brief", exact: true }).click()
  await app.getByRole("button", { name: "Activity log", exact: true }).click()
  await app.getByRole("button", { name: "Load older revisions", exact: true }).click()
  const older = app.getByRole("heading", { name: "Revision 1" })
  await expect(older).toHaveCount(1)
  const readsBeforeSwitch = Number(await page.locator("html").getAttribute("data-activity-reads"))
  await switchModule(app, "workspace")
  await switchModule(app, "index")
  await expect.poll(async () => Number(await page.locator("html").getAttribute("data-activity-reads"))).toBeGreaterThan(readsBeforeSwitch)
  await expect(app.getByText("Loading dossier activity…", { exact: true })).toHaveCount(0)
  await expect(app.getByRole("list", { name: "Dossier revisions" }).getByRole("heading")).toHaveText(["Revision 2", "Revision 1"])
})

test("an unborn repository breadcrumb reports the empty HEAD", async ({ page }) => {
  await page.goto("/epic-app.html?view=workspace&initial=zulu&unbornRepository&twoWorkspaces")
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("navigation", { name: "breadcrumb" }).getByText("No commits yet")).toBeVisible()
  await expect(app.getByText("Reading commit...", { exact: true })).toHaveCount(0)
})

test("Designer protects the open editor from context changes", { tag: "@requirement:designer-browser-draft-retention" }, async ({ page }) => {
  await page.goto(`${designerScenarios("designer,index")}&anotherContext&page=${encodeURIComponent("#/designer/pricing")}`)
  const app = page.frameLocator("iframe")
  const context = app.getByRole("combobox", { name: "Context definition" })
  await expect(context).toBeEnabled()
  await app.getByRole("button", { name: "Edit scenario" }).click()
  const draft = app.getByRole("dialog", { name: "Edit scenario" })
  await draft.getByLabel("Title", { exact: true }).fill("Draft stays in Pricing")
  await expect(context).toBeDisabled()
  await expect(draft.getByLabel("Title", { exact: true })).toHaveValue("Draft stays in Pricing")
  await draft.getByRole("button", { name: "Cancel", exact: true }).click()
  await expect(context).toBeEnabled()
})

test("Designer merges a late reorder with a saved edit in another section", { tag: "@requirement:designer-browser-scenario-order" }, async ({ page }) => {
  await page.goto(`${designerScenarios("designer,index")}&reorder&holdScenarioOrder`)
  const app = page.frameLocator("iframe")
  const navigation = app.getByRole("navigation", { name: "Scenarios" })
  const signing = navigation.getByRole("list", { name: "Customer decision & signing" })
  await signing.getByRole("button", { name: "Show quotes in MEZ", exact: true })
    .dragTo(signing.getByRole("button", { name: "Quote normalization", exact: true }), { targetPosition: { x: 24, y: 5 } })
  await expect(page.locator("html")).toHaveAttribute("data-held-scenario-order", "true")
  await navigation.getByRole("button", { name: "CRM", exact: true }).click()
  await app.getByRole("button", { name: "Edit scenario" }).click()
  const draft = app.getByRole("dialog", { name: "Edit scenario" })
  await draft.getByLabel("Title", { exact: true }).fill("CRM updated")
  await draft.getByRole("button", { name: "Save scenario", exact: true }).click()
  await expect(navigation.getByRole("button", { name: "CRM updated", exact: true })).toBeVisible()
  await page.evaluate(() => window.dispatchEvent(new Event("release-scenario-order")))
  await expect(navigation.getByText("Scenario order saved.", { exact: true })).toBeVisible()
  await expect(navigation.getByRole("button", { name: "CRM updated", exact: true })).toBeVisible()
})

test("a cancelled launch link asks once across module switches", { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
  await page.goto("/epic-app.html?view=workspace&views=workspace,index&unlinkedLaunch=none&confirmLaunchLink")
  const app = page.frameLocator("iframe")
  const link = app.getByRole("dialog", { name: "Link Research?" })
  await link.getByRole("button", { name: "Cancel", exact: true }).click()
  await switchModule(app, "index")
  await expect(app.getByRole("button", { name: "Create index" })).toBeEnabled()
  await switchModule(app, "workspace")
  await app.getByRole("link", { name: "Settings", exact: true }).click()
  await expect(app.getByRole("checkbox", { name: "Ask before linking" })).toBeVisible()
  expect(JSON.parse(await page.locator("body").getAttribute("data-context-links") ?? "[]")).toHaveLength(1)
  await expect(link).toHaveCount(0)
})

test("Designer retains a scenario editor through an internal host error on re-show", { tag: "@requirement:designer-browser-draft-retention" }, async ({ page }) => {
  await page.goto(designerScenarios("designer,index"))
  const app = page.frameLocator("iframe")
  await app.getByRole("button", { name: "Edit scenario" }).click()
  const draft = app.getByRole("dialog", { name: "Edit scenario" })
  await draft.getByLabel("Title", { exact: true }).fill("Keep this title")
  await switchModule(app, "index")
  await expect(app.getByRole("button", { name: "Create index" })).toBeEnabled()
  await page.evaluate(() => window.dispatchEvent(new Event("lose-designer-read")))
  await switchModule(app, "designer")
  await expect(page.locator("html")).toHaveAttribute("data-lost-designer-read", "true")
  await expect(draft.getByLabel("Title", { exact: true })).toHaveValue("Keep this title")
  const refresh = app.getByRole("button", { name: "Refresh Designer" })
  await expect(refresh).toBeVisible()
  expect(await refresh.evaluate(button => {
    button.focus()
    return button === document.activeElement
  })).toBe(false)
  await expect(app.getByRole("navigation", { name: "breadcrumb", exact: true })
    .getByRole("combobox", { name: "Switch workspace" })).toBeEnabled()
})

test("the Findings list shows retained locations and pins every action on narrow screens", async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await page.goto(reviewsRoute + "&findingDraft&findingLocations")
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("link", { name: "Reviews", exact: true }).click()
  const table = app.getByRole("table", { name: "Findings", exact: true })
  const row = table.getByRole("row").filter({ has: app.getByRole("link", { name: "FND-1", exact: true }) })
  await expect(row.getByRole("cell").first()).toContainText("Low")
  await expect(row.getByText("src/Orders/Queue.cs", { exact: true })).toBeVisible()
  await expect(row.getByText("Lines 3-4", { exact: true })).toBeVisible()
  await expect(table.getByRole("columnheader", { name: "Category draft" })).toHaveCount(0)

  const quickview = row.getByRole("button", { name: "Quickview FND-1" })
  const comment = row.getByRole("button", { name: "Comment FND-1" })
  const details = row.getByRole("link", { name: "Details FND-1" })
  for (const action of [quickview, comment, details]) await expect(action).toBeInViewport({ ratio: 0.99 })
  const scroller = app.getByRole("region", { name: "Findings table, scroll horizontally for all columns" })
  expect(await scroller.evaluate(element => element.scrollLeft)).toBe(0)
  await app.getByRole("button", { name: "View", exact: true }).click()
  await expect(app.getByRole("menuitemcheckbox", { name: "Category draft" })).toHaveCount(0)
  await page.keyboard.press("Escape")
  await quickview.click()
  await expect(app.getByRole("dialog")).toBeVisible()
})

test("Open finding asks only for an edited quickview comment", { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
  await page.goto(reviewsRoute + "&findingDraft")
  const app = page.frameLocator("iframe")
  const open = app.getByRole("link", { name: "Open finding" })
  const guard = app.getByRole("dialog", { name: "Discard drafts?" })
  await app.getByRole("button", { name: "Comment FND-1" }).click()
  await app.getByRole("button", { name: "Edit comment", exact: true }).click()
  await open.click()
  await expect(app.getByRole("button", { name: "Open issue", exact: true })).toBeVisible()
  await expect(guard).toHaveCount(0)
  await app.getByRole("link", { name: "Reviews", exact: true }).click()
  await app.getByRole("button", { name: "Comment FND-1" }).click()
  await app.getByRole("button", { name: "Edit comment", exact: true }).click()
  const comment = app.getByRole("textbox", { name: "Comment text" })
  await comment.fill("Retain this comment")
  await open.click()
  await guard.getByRole("button", { name: "Keep drafts" }).click()
  await expect(comment).toHaveValue("Retain this comment")
  await open.click()
  await guard.getByRole("button", { name: "Discard drafts" }).click()
  await expect(app.getByRole("button", { name: "Open issue", exact: true })).toBeVisible()
})

for (const fromIndex of [false, true]) test(`a closed issue editor guards Settings ${fromIndex ? "from Index" : "after a module round trip"}`, { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
  const finding = encodeURIComponent("#/workspace/review/findings/scoped-finding")
  await page.goto(reviewsRoute + "&findingDraft&views=workspace,index&page=" + finding)
  const app = page.frameLocator("iframe")
  const issue = app.getByRole("button", { name: "Open issue", exact: true })
  const title = app.getByRole("textbox", { name: "Issue title" })
  await issue.click()
  await title.fill("Retain this closed draft")
  await app.getByRole("button", { name: "Close", exact: true }).click()
  await switchModule(app, "index")
  await expect(app.getByRole("button", { name: "Create index" })).toBeVisible()
  if (!fromIndex) await switchModule(app, "workspace")
  await app.getByRole("link", { name: "Settings", exact: true }).click()
  const guard = app.getByRole("dialog", { name: "Discard drafts?" })
  await expect(guard).toContainText("Reviews issue")
  await guard.getByRole("button", { name: "Keep drafts" }).click()
  if (fromIndex) await switchModule(app, "workspace")
  await issue.click()
  await expect(title).toHaveValue("Retain this closed draft")
})

test("a lost comment reply guards workspace changes from a Finding page", { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
  await page.goto(reviewsRoute + "&findingDraft&lostComment")
  const app = page.frameLocator("iframe")
  await app.getByRole("button", { name: "Comment FND-1" }).click()
  await app.getByRole("button", { name: "Edit comment", exact: true }).click()
  await app.getByRole("textbox", { name: "Comment text" }).fill("Keep this exact attempt")
  await app.getByRole("button", { name: "Post to PR" }).click()
  await expect(app.getByRole("button", { name: "Check posting status" })).toBeVisible()
  await app.getByRole("link", { name: "Open finding" }).click()
  await expect(app.getByRole("button", { name: "Open issue", exact: true })).toBeVisible()
  const guard = app.getByRole("dialog", { name: "Discard drafts?" })
  await expect(guard).toHaveCount(0)
  await app.getByRole("combobox", { name: "Switch workspace" }).click()
  await app.getByRole("option", { name: /^Alpha\b/ }).click()
  await expect(guard).toContainText("Reviews comment")
})

test("an edited issue stops guarding navigation after publication and close", { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
  const finding = encodeURIComponent("#/workspace/review/findings/scoped-finding")
  await page.goto(reviewsRoute + "&findingDraft&publishIssue&page=" + finding)
  const app = page.frameLocator("iframe")
  await app.getByRole("button", { name: "Open issue", exact: true }).click()
  await app.getByRole("textbox", { name: "Issue title" }).fill("Confirmed title")
  await app.getByRole("button", { name: "Publish issue" }).click()
  await expect(app.getByText("Issue #55 opened.")).toBeVisible()
  await app.getByRole("button", { name: "Close", exact: true }).click()
  await app.getByRole("link", { name: "Settings", exact: true }).click()
  await expect(app.getByRole("checkbox", { name: "Ask before linking" })).toBeVisible()
  await expect(app.getByRole("dialog", { name: "Discard drafts?" })).toHaveCount(0)
})

test("Designer home shows a stale catalog error beside the context selector", { tag: "@requirement:designer-browser-refresh-layout" }, async ({ page }) => {
  await page.goto(designerScenarios("designer") + "&anotherContext&refresh")
  const app = page.frameLocator("iframe")
  const context = app.getByRole("combobox", { name: "Context definition" })
  await expect(context).toBeEnabled()
  await page.evaluate(() => window.dispatchEvent(new Event("fail-designer-refresh")))
  await app.getByRole("button", { name: "Refresh Designer" }).click()
  await expect(app.getByRole("alert")).toHaveText("MOD101: Workspace catalog is unavailable.")
  await expect(context).toBeEnabled()
})

test("Designer distinguishes a failed launch catalog from an unavailable workspace", { tag: "@requirement:designer-browser-module-navigation" }, async ({ page }) => {
  await page.goto("/epic-app.html?view=designer&noCatalog&failedCatalog")
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("alert")).toHaveText("The Workspace database is unavailable.")
  await expect(app.getByRole("button", { name: "Refresh workspaces" })).toBeVisible()
})

for (const discovery of ["single", "multiple"] as const) {
  test("refreshing Designer preserves the completed setup and its repository (" + discovery + ")",
    { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
      await page.goto("/epic-app.html?view=workspace&views=workspace,designer&setup&holdWorkspaceLaunch&discoverSaved=" + discovery)
      const app = page.frameLocator("iframe")
      await app.getByRole("textbox", { name: "Workspace name" }).fill("Saved workspace")
      await app.getByRole("button", { name: "Launch workspace" }).click()
      await expect(page.locator("html")).toHaveAttribute("data-held-workspace-launch", "true")
      await switchModule(app, "designer")
      await page.evaluate(() => window.dispatchEvent(new Event("release-workspace-launch")))
      await expect(app.getByRole("combobox", { name: "Switch workspace" })).toBeEnabled()
      await app.getByRole("button", { name: "Refresh workspaces" }).click()
      if (discovery === "single") await expect(app.getByRole("button", { name: "Refresh Designer" })).toBeVisible()
      else {
        await app.getByRole("combobox", { name: "Switch workspace" }).click()
        await expect(app.getByRole("option", { name: /Research/ })).toBeVisible()
        await page.keyboard.press("Escape")
      }
      await switchModule(app, "workspace")
      await expect(app.getByRole("status")).toHaveText("Saved workspace is ready.")
      await app.getByRole("button", { name: "Open without linking" }).click()
      await expect(app.getByRole("combobox", { name: "Repository", exact: true })).toHaveText("Saved checkout")
    })
}
