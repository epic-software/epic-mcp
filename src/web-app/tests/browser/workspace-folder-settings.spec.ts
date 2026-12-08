import { expect, type FrameLocator } from "@playwright/test"
import { test } from "./fixtures/test"

// The Settings page of one workspace: the workspace folder. Its values belong to the selected workspace,
// and the fake host keeps them per workspace. The fake refuses a workspace argument on a page of the installation
// and a missing one on this page, so every case here also proves which calls name the workspace.
// The exits of its draft are cells of the lifetime matrix (draft-lifetimes.spec.ts, "Workspace settings").
// Two cases here repeat the workspace switch prompt of that matrix, because each holds an assertion of its own:
// the other workspace shows its own folder, and a draft of an installation page stays. A change of the prompt edits both places.

const url = "/epic-app.html?view=workspace&views=workspace,index&twoWorkspaces&allSettings"
const zulu = `${url}&initial=zulu`

const settingsLink = (app: FrameLocator) => app.getByRole("banner").getByRole("link", { name: "Settings", exact: true })
const settingsPage = (app: FrameLocator) => app.getByRole("combobox", { name: "Settings page" })
const saveSettings = (app: FrameLocator) => app.getByRole("button", { name: "Save settings", exact: true })
const saved = (app: FrameLocator) => app.getByText("Settings saved.", { exact: true })
const workspaces = (app: FrameLocator) => app.getByRole("combobox", { name: "Switch workspace" })
const guard = (app: FrameLocator) => app.getByRole("dialog", { name: "Discard drafts?" })
const folder = (app: FrameLocator) => app.getByRole("textbox", { name: "Folder for the repositories and worktrees of this workspace", exact: true })
/** The row of the read-only folder state: its label and the badge with the state. */
const folderState = (app: FrameLocator) => app.getByText("Folder state", { exact: true }).locator("..")
const folderBadge = (app: FrameLocator) => folderState(app).locator("[data-slot=badge]")
const owner = (app: FrameLocator) => app.getByText(/^These settings belong to the workspace /)

async function showFolderPage(app: FrameLocator) {
  await settingsPage(app).selectOption("workspace.folder")
  await expect(folder(app)).toBeVisible()
}

async function openFolderPage(app: FrameLocator) {
  await settingsLink(app).click()
  await showFolderPage(app)
}

async function switchWorkspace(app: FrameLocator, name: "Alpha" | "Zulu") {
  await workspaces(app).click()
  await app.getByRole("option", { name: new RegExp(`^${name}\\b`) }).click()
}

test("the workspace folder page shows the folder of the selected workspace, and a saved folder shows as ready", { tag: "@requirement:workspace-folder-browser-display" }, async ({ page }) => {
  await page.goto(zulu)
  const app = page.frameLocator("iframe")
  await openFolderPage(app)

  await expect(owner(app)).toHaveText("These settings belong to the workspace Zulu.")
  await expect(folder(app)).toHaveValue("")
  await expect(folderState(app)).toContainText("Not set")
  await expect(folderBadge(app)).toHaveAttribute("data-variant", "outline")
  await expect(saveSettings(app)).toBeDisabled()

  await folder(app).fill("  /projects/zulu ")
  await saveSettings(app).click()

  await expect(saved(app)).toBeVisible()
  await expect(folder(app)).toHaveValue("/projects/zulu")
  await expect(folderState(app)).toContainText("Ready")
  await expect(folderBadge(app)).toHaveAttribute("data-variant", "default")
  await expect(saveSettings(app)).toBeDisabled()

  // The other workspace has a folder of its own, and the change asks nothing: no draft is left.
  await switchWorkspace(app, "Alpha")
  await expect(guard(app)).toHaveCount(0)
  await expect(workspaces(app)).toHaveText("Alpha")
  await showFolderPage(app)
  await expect(owner(app)).toHaveText("These settings belong to the workspace Alpha.")
  await expect(folder(app)).toHaveValue("")
  await expect(folderState(app)).toContainText("Not set")

  await switchWorkspace(app, "Zulu")
  await expect(workspaces(app)).toHaveText("Zulu")
  await showFolderPage(app)
  await expect(folder(app)).toHaveValue("/projects/zulu")
  await expect(folderState(app)).toContainText("Ready")
})

test("a saved workspace folder is cleared by saving an empty one", async ({ page }) => {
  await page.goto(zulu)
  const app = page.frameLocator("iframe")
  await openFolderPage(app)
  await folder(app).fill("/projects/zulu")
  await saveSettings(app).click()
  await expect(folderState(app)).toContainText("Ready")

  await folder(app).fill("")
  await saveSettings(app).click()

  await expect(saved(app)).toBeVisible()
  await expect(folder(app)).toHaveValue("")
  await expect(folderState(app)).toContainText("Not set")
})

test("a folder that Epic refuses shows the reason, and the draft stays to correct", async ({ page }) => {
  await page.goto(zulu)
  const app = page.frameLocator("iframe")
  await openFolderPage(app)
  await folder(app).fill("/projects/shared")
  await saveSettings(app).click()
  await expect(folderState(app)).toContainText("Ready")
  await switchWorkspace(app, "Alpha")
  await expect(workspaces(app)).toHaveText("Alpha")
  await showFolderPage(app)

  await folder(app).fill("/projects/shared")
  await saveSettings(app).click()

  await expect(app.getByRole("alert")).toHaveText("This folder is the same as, inside or around the folder of another workspace. Choose a folder that no workspace uses.")
  await expect(saved(app)).toHaveCount(0)
  await expect(folder(app)).toHaveValue("/projects/shared")
  await expect(folderState(app)).toContainText("Not set")

  await folder(app).fill("/projects/alpha")
  await saveSettings(app).click()
  await expect(saved(app)).toBeVisible()
  await expect(folderState(app)).toContainText("Ready")
  await expect(app.getByRole("alert")).toHaveCount(0)
})

test("Browse selects the current folder only after a successful listing", {
  tag: "@requirement:workspace-folder-browser-display",
}, async ({ page }) => {
  await page.goto(`${zulu}&folderPicker`)
  const app = page.frameLocator("iframe")
  await openFolderPage(app)
  await folder(app).fill("/typed")

  await app.getByRole("button", { name: "Browse", exact: true }).click()
  const picker = app.getByRole("dialog", { name: "Select folder" })
  await expect(picker.getByRole("button", { name: "private", exact: true })).toBeVisible()
  // The address bar of the picker is a form of its own: its submit browses, and saves no settings.
  await picker.getByRole("textbox", { name: "Folder path" }).press("Enter")
  await expect(picker.getByRole("button", { name: "private", exact: true })).toBeVisible()
  await expect(saved(app)).toHaveCount(0)
  await picker.getByRole("button", { name: "private", exact: true }).click()
  await expect(picker.getByRole("alert")).toBeVisible()
  await expect(picker.getByRole("button", { name: "Use this folder" })).toBeDisabled()
  await picker.getByRole("textbox", { name: "Folder path" }).fill("/projects")
  await picker.getByRole("button", { name: "Go", exact: true }).click()
  await picker.getByRole("button", { name: "Use this folder" }).click()

  await expect(picker).toHaveCount(0)
  await expect(folder(app)).toHaveValue("/projects")
  await expect(folderState(app)).toContainText("Not set")
  await saveSettings(app).click()
  await expect(saved(app)).toBeVisible()
  await expect(folder(app)).toHaveValue("/projects")
  await expect(folderState(app)).toContainText("Ready")
})

test("a workspace switch ends a workspace folder draft, and the other workspace shows its own folder", { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
  await page.goto(zulu)
  const app = page.frameLocator("iframe")
  await openFolderPage(app)
  await folder(app).fill("/projects/unsaved")

  await switchWorkspace(app, "Alpha")
  await expect(guard(app)).toContainText("Switching workspaces discards the open draft in Workspace folder.")
  await guard(app).getByRole("button", { name: "Keep drafts" }).click()
  await expect(workspaces(app)).toHaveText("Zulu")
  await expect(folder(app)).toHaveValue("/projects/unsaved")

  await switchWorkspace(app, "Alpha")
  await guard(app).getByRole("button", { name: "Discard drafts" }).click()
  await expect(workspaces(app)).toHaveText("Alpha")
  await showFolderPage(app)
  await expect(owner(app)).toHaveText("These settings belong to the workspace Alpha.")
  await expect(folder(app)).toHaveValue("")
  await expect(saveSettings(app)).toBeDisabled()

  // Nothing of the draft is left: the way back asks nothing and shows what Epic saved for Zulu.
  await switchWorkspace(app, "Zulu")
  await expect(guard(app)).toHaveCount(0)
  await expect(workspaces(app)).toHaveText("Zulu")
  await showFolderPage(app)
  await expect(folder(app)).toHaveValue("")
})

test("a draft of an installation page survives a workspace switch that ends a workspace folder draft", { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
  await page.goto(zulu)
  const app = page.frameLocator("iframe")
  await settingsLink(app).click()
  await app.getByLabel("Comment writing style").fill("Keep this style")
  await showFolderPage(app)
  await folder(app).fill("/projects/unsaved")

  // Only the draft that the switch ends is named.
  await switchWorkspace(app, "Alpha")
  await expect(guard(app)).toContainText("Switching workspaces discards the open draft in Workspace folder.")
  await expect(guard(app)).not.toContainText("Azure DevOps")
  await guard(app).getByRole("button", { name: "Discard drafts" }).click()
  await expect(workspaces(app)).toHaveText("Alpha")

  await settingsPage(app).selectOption("connector.ado")
  await expect(app.getByLabel("Comment writing style")).toHaveValue("Keep this style")
  await showFolderPage(app)
  await expect(folder(app)).toHaveValue("")
})

for (const [state, variant] of [["Missing", "secondary"], ["Invalid", "destructive"]]) {
  test(`the workspace folder shows ${state} with its own status treatment`, { tag: "@requirement:workspace-folder-browser-display" }, async ({ page }) => {
    await page.goto(zulu + "&folderState=" + state)
    const app = page.frameLocator("iframe")
    await openFolderPage(app)
    await expect(folderBadge(app)).toHaveText(state)
    await expect(folderBadge(app)).toHaveAttribute("data-variant", variant)
  })
}

test("the missing workspace layout can be repaired without editing its folder", { tag: "@requirement:workspace-folder-browser-display" }, async ({ page }) => {
  await page.goto(zulu + "&folderState=Missing")
  const app = page.frameLocator("iframe")
  await openFolderPage(app)
  await expect(folder(app)).toHaveValue("/projects/zulu")
  await app.getByRole("button", { name: "Repair workspace folder" }).click()
  await expect(folderState(app)).toContainText("Ready")
  await expect(folder(app)).toHaveValue("/projects/zulu")
})

test("the folder settings prompt for a workspace when the catalog has choices", { tag: "@requirement:workspace-folder-browser-display" }, async ({ page }) => {
  await page.goto(url + "&chooseWorkspace")
  const app = page.frameLocator("iframe")
  await settingsLink(app).click()
  await settingsPage(app).selectOption("workspace.folder")
  await expect(app.getByText("Select a workspace to see these settings. They belong to one workspace.", { exact: true })).toBeVisible()
  await expect(folder(app)).toHaveCount(0)
  await switchWorkspace(app, "Zulu")
  await showFolderPage(app)
  await expect(folder(app)).toBeVisible()
})

// The launch names a workspace that this installation no longer has. The host lists the workspaces, and none is selected.
test("without a selected workspace the workspace folder page says why it has no form, and gets one once a workspace is selected", async ({ page }) => {
  await page.goto(`${url}&staleWorkspaceLaunch`)
  const app = page.frameLocator("iframe")
  await settingsLink(app).click()

  await settingsPage(app).selectOption("workspace.folder")
  await expect(app.getByText("The workspace is not registered in this installation.", { exact: true })).toBeVisible()
  await expect(folder(app)).toHaveCount(0)
  await expect(saveSettings(app)).toHaveCount(0)

  await switchWorkspace(app, "Zulu")
  await expect(workspaces(app)).toHaveText("Zulu")
  await showFolderPage(app)
  await expect(owner(app)).toHaveText("These settings belong to the workspace Zulu.")
  await expect(folder(app)).toHaveValue("")
})

test("a host without a workspace still saves a page of the installation, and shows no workspace folder form", async ({ page }) => {
  await page.goto("/epic-app.html?view=workspace&views=workspace,index&workspaceEmpty&allSettings")
  const app = page.frameLocator("iframe")
  await settingsLink(app).click()

  await expect(settingsPage(app)).toHaveValue("connector.ado")
  const organization = app.getByRole("textbox", { name: "Organization URL" })
  await organization.fill("https://dev.azure.com/other")
  await saveSettings(app).click()
  await expect(saved(app)).toBeVisible()
  await expect(organization).toHaveValue("https://dev.azure.com/other")

  await settingsPage(app).selectOption("workspace.folder")

  await expect(app.getByText("No workspace is available to this Epic host.", { exact: true })).toBeVisible()
  await expect(folder(app)).toHaveCount(0)
  await expect(saveSettings(app)).toHaveCount(0)
})
