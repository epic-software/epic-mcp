import { expect, type FrameLocator, type Page } from "@playwright/test"
import { test } from "./fixtures/test"

// The lifetime matrix of the drafts that a scope holds. Each kind of draft has a driver, and the kinds take the same
// exits from the page that shows the draft: a view switch, a page link, Back, Forward and a workspace switch.
// One rule per direction. A draft survives an exit, or the exit asks first and Keep keeps it.
// A discarded draft is gone after every exit, and no exit asks about it.
// An exit that a page cannot take is left out for that kind. A modal editor that holds its page keeps the chrome out of reach:
// an exit that starts in the chrome is taken after Back to another view, and no page link is followed while the editor is open.
// Every kind of draft that the app holds in a scope has a driver here: tests/draft-sites.test.ts fails when one is missing.
//
// epic-app.spec.ts keeps three hand-written cases that cells of this matrix repeat: "Designer retains process steps while
// browser history moves to another scenario", "switching workspace asks before discarding a Workspace setup draft" and
// "a page link asks before discarding a Settings draft". They stay until the prompts change, because each holds an
// assertion of its own (for example that Discard completes the page link). A change of a prompt edits both places.

test.use({ viewport: { width: 1920, height: 1080 } })

const exits = ["a view switch", "a page link", "Back", "Forward", "a workspace switch"] as const
type Exit = typeof exits[number]

interface Driver {
  kind: string
  /** The kind as the scope knows it: the key of the draft up to the first colon. */
  draft: string
  requirement: string
  url: string
  /** The view that shows the draft. */
  view: string
  /** Another view, where a view switch goes. */
  away: string
  /** The page a view switch comes back on when no draft is open. Left out when that is the page of the draft. */
  withoutDraft?: string
  /** Goes to the page of the draft and opens its editor. The page gets a history entry of its own, so Back has a page to go to. */
  open(app: FrameLocator): Promise<void>
  fill(app: FrameLocator): Promise<void>
  expectDraft(app: FrameLocator): Promise<void>
  /** `switched` says that a workspace change was committed since the draft was discarded. */
  expectNoDraft(app: FrameLocator, switched: boolean): Promise<void>
  /** Ends the draft the way its own page offers. */
  discard(app: FrameLocator): Promise<void>
  /** Follows a link to another page of the same view. Left out when the page of the draft shows no such link: the kind then takes no page link exit. */
  followLink?(app: FrameLocator): Promise<void>
  /** Goes to the page of the draft by a link, from another page of the same or another view. */
  returnByLink(app: FrameLocator): Promise<void>
  /**
   * Set when the open editor is modal and holds its page: the chrome and the page links are out of reach,
   * and Back or Forward moves the address while the editor stays on screen.
   * It goes Back to a page of another view, which hides the editor and frees the chrome. The draft stays open.
   */
  releaseChrome?(app: FrameLocator): Promise<void>
  /** What an exit asks while the draft is open. An exit that is not listed asks nothing. */
  asks: Partial<Record<Exit, string>>
  /** The title of the cell that confirms an exit, where the browser cannot see the draft after it. */
  confirmed?: Partial<Record<Exit, string>>
}

const hash = (app: FrameLocator) => app.locator("body").evaluate(body => body.ownerDocument.location?.hash)
const back = (app: FrameLocator) => app.locator("body").evaluate(body => body.ownerDocument.defaultView?.history.back())
const forward = (app: FrameLocator) => app.locator("body").evaluate(body => body.ownerDocument.defaultView?.history.forward())
const views = (app: FrameLocator) => app.getByRole("combobox", { name: "Epic module" })
const workspaces = (app: FrameLocator) => app.getByRole("combobox", { name: "Switch workspace" })
const guard = (app: FrameLocator) => app.getByRole("dialog", { name: "Discard drafts?" })

async function leaveWithBack(app: FrameLocator) {
  const shown = await hash(app)
  await back(app)
  await expect.poll(() => hash(app)).not.toBe(shown)
}

const setupName = (app: FrameLocator) => app.getByRole("textbox", { name: "Workspace name" })
const workspaceSetup: Driver = {
  kind: "Workspace setup",
  draft: "workspace.setup",
  requirement: "@requirement:epic-shell-browser-draft-retention",
  url: "/epic-app.html?view=workspace&views=workspace,index&setup&twoWorkspaces",
  view: "workspace",
  away: "index",
  // Setup shows on every page of the Workspace view, so the page before it is the Index view.
  async open(app) {
    await views(app).selectOption("index")
    await expect.poll(() => hash(app)).toBe("#/index")
    await views(app).selectOption("workspace")
    await expect(setupName(app)).toBeVisible()
  },
  fill: app => setupName(app).fill("Unfinished workspace"),
  expectDraft: app => expect(setupName(app)).toHaveValue("Unfinished workspace"),
  // A committed workspace change leaves setup, with or without a draft.
  async expectNoDraft(app, switched) {
    if (switched) await expect(setupName(app)).toHaveCount(0)
    else await expect(setupName(app)).toHaveValue("")
  },
  // Setup has no Cancel. Blank input is no draft.
  discard: app => setupName(app).fill(""),
  // Setup hides the page links of its view, so it has no page link exit. epic-app.spec.ts pins that the home link stays on setup.
  async returnByLink(app) { await views(app).selectOption("workspace") },
  asks: { "a workspace switch": "Switching workspaces discards the open draft in Workspace setup." },
  // Setup does not show again after a committed workspace change, so the browser sees that setup is left, not that the draft is gone.
  // shell-scopes.test.ts pins that the commit discards the draft.
  confirmed: { "a workspace switch": "a workspace switch leaves Workspace setup once the user confirms" },
}

const askBeforeLinking = (app: FrameLocator) => app.getByRole("checkbox", { name: "Ask before linking" })
// The breadcrumb names the current page too, so a page link is taken from the page navigation.
const pageLink = (app: FrameLocator, name: string) => app.getByRole("navigation", { name: "Epic pages" }).getByRole("link", { name, exact: true })
const settingsLink = (app: FrameLocator) => app.getByRole("banner").getByRole("link", { name: "Settings", exact: true })
const settingsPage = (app: FrameLocator) => app.getByRole("combobox", { name: "Settings page" })
const saveSettings = (app: FrameLocator) => app.getByRole("button", { name: "Save settings", exact: true })
/** On Settings the link is the way back, so it is followed from another page only. */
async function returnToSettings(app: FrameLocator) {
  if (await hash(app) !== "#/workspace/settings") await settingsLink(app).click()
  await expect.poll(() => hash(app)).toBe("#/workspace/settings")
}
const settings: Driver = {
  kind: "Settings",
  draft: "settings",
  requirement: "@requirement:epic-shell-browser-draft-retention",
  url: "/epic-app.html?view=workspace&views=workspace,index&twoWorkspaces&initial=zulu",
  view: "workspace",
  away: "index",
  withoutDraft: "#/workspace/changes",
  async open(app) {
    await settingsLink(app).click()
    await expect(askBeforeLinking(app)).toBeVisible()
  },
  fill: app => askBeforeLinking(app).check(),
  expectDraft: app => expect(askBeforeLinking(app)).toBeChecked(),
  // Workspace linking is a page of the installation. It belongs to no workspace, so it shows the same saved value after a workspace change.
  async expectNoDraft(app) {
    await expect(askBeforeLinking(app)).toBeVisible()
    await expect(askBeforeLinking(app)).not.toBeChecked()
    await expect(app.getByRole("button", { name: "Save settings", exact: true })).toBeDisabled()
  },
  // Settings has no Cancel. A value set back to what Epic saved is no draft.
  discard: app => askBeforeLinking(app).uncheck(),
  followLink: app => pageLink(app, "Changes").click(),
  returnByLink: returnToSettings,
  asks: { "a page link": "Leaving this page discards the open draft in Workspace linking." },
}

const workspaceFolder = (app: FrameLocator) => app.getByRole("textbox", { name: "Folder for the repositories and worktrees of this workspace", exact: true })
/** Settings opens on its first page, or on the page that holds a draft. So the folder page is selected by its id. */
async function showWorkspaceFolder(app: FrameLocator) {
  await settingsPage(app).selectOption("workspace.folder")
  await expect(workspaceFolder(app)).toBeVisible()
}
// A settings page that belongs to one workspace. Its draft is in the workspace scope, so it takes the exits of a Settings draft
// and one more: a workspace switch asks about it.
const workspaceSettings: Driver = {
  kind: "Workspace settings",
  draft: "settings.workspace",
  requirement: "@requirement:epic-shell-browser-draft-retention",
  url: "/epic-app.html?view=workspace&views=workspace,index&twoWorkspaces&initial=zulu&allSettings",
  view: "workspace",
  away: "index",
  withoutDraft: "#/workspace/changes",
  async open(app) {
    await settingsLink(app).click()
    await showWorkspaceFolder(app)
  },
  fill: app => workspaceFolder(app).fill("/projects/zulu"),
  // Settings opens again on the page that holds the draft, so the folder shows without a selection.
  expectDraft: app => expect(workspaceFolder(app)).toHaveValue("/projects/zulu"),
  // Zulu has no saved folder, before and after a change to Alpha and back.
  async expectNoDraft(app) {
    await showWorkspaceFolder(app)
    await expect(workspaceFolder(app)).toHaveValue("")
    await expect(saveSettings(app)).toBeDisabled()
  },
  // Settings has no Cancel. A value set back to what Epic saved is no draft.
  discard: app => workspaceFolder(app).fill(""),
  followLink: app => pageLink(app, "Changes").click(),
  returnByLink: returnToSettings,
  asks: {
    "a page link": "Leaving this page discards the open draft in Workspace folder.",
    "a workspace switch": "Switching workspaces discards the open draft in Workspace folder.",
  },
}

const scenarios = (app: FrameLocator) => app.getByRole("navigation", { name: "Scenarios" })
const stepEditor = (app: FrameLocator) => app.getByRole("dialog", { name: "Edit process steps" })
// The open editor hides the page behind it from the accessibility tree, so the page heading is read from the DOM.
const scenarioHeading = (app: FrameLocator) => app.locator("[data-epic-module=designer] h1")
const designerStep: Driver = {
  kind: "Designer step",
  draft: "designer.steps",
  requirement: "@requirement:designer-browser-draft-retention",
  url: "/epic-app.html?view=designer&views=workspace,index,designer&twoWorkspaces&linked=zulu&scenarios",
  view: "designer",
  // The open editor is left by Back to the Index view, so the view switch goes to the third view.
  away: "workspace",
  // The Index view comes before Designer in history: Back from the scenario stays in Designer, the next Back leaves it.
  async open(app) {
    await views(app).selectOption("index")
    await expect.poll(() => hash(app)).toBe("#/index")
    await views(app).selectOption("designer")
    await expect.poll(() => hash(app)).not.toBe("#/index")
    await scenarios(app).getByRole("button", { name: "External order", exact: true }).click()
    await expect.poll(() => hash(app)).toBe("#/designer/pricing/External%20order")
    await app.getByRole("tab", { name: "Process", exact: true }).click()
    await app.getByRole("tablist", { name: "Process views" }).getByRole("tab", { name: "Steps" }).click()
    await app.getByRole("button", { name: "Edit steps" }).click()
    await expect(stepEditor(app)).toBeVisible()
  },
  fill: app => stepEditor(app).getByLabel("Step 1", { exact: true }).fill("Unsaved step text"),
  expectDraft: app => expect(stepEditor(app).getByLabel("Step 1", { exact: true })).toHaveValue("Unsaved step text"),
  // A scenario page that mounts with a draft opens its editor. So the page is opened again: without a draft it shows its first tab.
  async expectNoDraft(app) {
    await scenarios(app).getByRole("button", { name: "MEZ", exact: true }).click()
    await expect(scenarioHeading(app)).toHaveText("MEZ")
    await scenarios(app).getByRole("button", { name: "External order", exact: true }).click()
    await expect(scenarioHeading(app)).toHaveText("External order")
    await expect(app.getByRole("tab", { name: "Overview", exact: true })).toHaveAttribute("aria-selected", "true")
    await expect(stepEditor(app)).toHaveCount(0)
  },
  async discard(app) {
    await stepEditor(app).getByRole("button", { name: "Cancel", exact: true }).click()
    await expect(stepEditor(app)).toHaveCount(0)
  },
  // The first Back moves the address inside Designer and the editor stays. The second one shows the Index view.
  async releaseChrome(app) {
    await leaveWithBack(app)
    await expect(stepEditor(app)).toBeVisible()
    await back(app)
    await expect.poll(() => hash(app)).toBe("#/index")
  },
  async followLink(app) {
    await scenarios(app).getByRole("button", { name: "MEZ", exact: true }).click()
    await expect(scenarioHeading(app)).toHaveText("MEZ")
  },
  async returnByLink(app) {
    await views(app).selectOption("designer")
    await scenarios(app).getByRole("button", { name: "External order", exact: true }).click()
    await expect(scenarioHeading(app)).toHaveText("External order")
  },
  asks: { "a workspace switch": "Switching workspaces discards the open draft in Designer." },
}

type Answer = "Keep drafts" | "Discard drafts"

/**
 * Takes one exit from the page of the draft, and returns to that page where the exit left it.
 * `open` says whether the draft is open. `answer` is what the user says when the exit asks. Without it the exit must ask nothing.
 */
async function takeExit(app: FrameLocator, driver: Driver, exit: Exit, { open, answer }: { open: boolean; answer?: Answer }) {
  const asked = answer ? driver.asks[exit] : undefined
  const kept = asked !== undefined && answer === "Keep drafts"
  // An open editor that holds its page stays on screen while the address moves, and keeps the chrome out of reach.
  const held = open && driver.releaseChrome !== undefined
  async function prompt() {
    if (asked === undefined) return expect(guard(app)).toHaveCount(0)
    await expect(guard(app)).toContainText(asked)
    await guard(app).getByRole("button", { name: answer }).click()
    await expect(guard(app)).toHaveCount(0)
  }
  if (exit === "a view switch") {
    if (held) await driver.releaseChrome?.(app)
    const shown = await hash(app)
    await views(app).selectOption(driver.away)
    await expect.poll(() => hash(app)).not.toBe(shown)
    await views(app).selectOption(driver.view)
    // A view comes back on the page it showed, and Settings without a draft gives way to the page before it.
    // A held page comes back with its editor, which hides the chrome again: the draft on screen is then the sign that the view is back.
    const passed = open ? undefined : driver.withoutDraft
    if (!held) await expect.poll(() => hash(app)).toBe(passed ?? shown)
    await prompt()
    if (passed !== undefined) await driver.returnByLink(app)
  } else if (exit === "a page link") {
    await driver.followLink?.(app)
    await prompt()
    if (!kept) await driver.returnByLink(app)
  } else if (exit === "Back") {
    await leaveWithBack(app)
    await prompt()
    if (!held) await driver.returnByLink(app)
  } else if (exit === "Forward") {
    const shown = await hash(app)
    await leaveWithBack(app)
    await forward(app)
    await expect.poll(() => hash(app)).toBe(shown)
    await prompt()
  } else {
    if (held) await driver.releaseChrome?.(app)
    await workspaces(app).click()
    await app.getByRole("option", { name: /^Alpha\b/ }).click()
    await prompt()
    if (kept) {
      await expect(workspaces(app)).not.toHaveText("Alpha")
      if (held) await views(app).selectOption(driver.view)
    } else await expect(workspaces(app)).toHaveText("Alpha")
  }
}

/** After a committed workspace change, the way back asks nothing: a draft that is gone left nothing behind. */
async function switchBack(app: FrameLocator, driver: Driver) {
  await workspaces(app).click()
  await app.getByRole("option", { name: /^Zulu\b/ }).click()
  await expect(guard(app)).toHaveCount(0)
  await expect(workspaces(app)).toHaveText("Zulu")
  await driver.returnByLink(app)
}

for (const driver of [workspaceSetup, settings, workspaceSettings, designerStep]) {
  for (const exit of exits) {
    if (exit === "a page link" && !driver.followLink) continue
    const asked = driver.asks[exit]
    const switches = exit === "a workspace switch"
    // An editor that holds its page keeps the page links out of reach, so no page link is followed while its draft is open.
    const reachable = exit !== "a page link" || !driver.releaseChrome

    if (reachable) test(asked ? `${exit} asks about a ${driver.kind} draft, and Keep keeps it` : `a ${driver.kind} draft survives ${exit}`,
      { tag: driver.requirement }, async ({ page }) => {
        await page.goto(driver.url)
        const app = page.frameLocator("iframe")
        await driver.open(app)
        await driver.fill(app)

        await takeExit(app, driver, exit, { open: true, answer: "Keep drafts" })

        await driver.expectDraft(app)
      })

    if (asked) test(driver.confirmed?.[exit] ?? `${exit} discards a ${driver.kind} draft once the user confirms`, { tag: driver.requirement }, async ({ page }) => {
      await page.goto(driver.url)
      const app = page.frameLocator("iframe")
      await driver.open(app)
      await driver.fill(app)

      await takeExit(app, driver, exit, { open: true, answer: "Discard drafts" })

      if (switches) await switchBack(app, driver)
      await driver.expectNoDraft(app, switches)
    })

    test(`a discarded ${driver.kind} draft is gone after ${exit}`, { tag: driver.requirement }, async ({ page }) => {
      await page.goto(driver.url)
      const app = page.frameLocator("iframe")
      await driver.open(app)
      await driver.fill(app)
      await driver.discard(app)

      await takeExit(app, driver, exit, { open: false })

      if (switches) await switchBack(app, driver)
      await driver.expectNoDraft(app, switches)
    })
  }
}

// A save belongs to its draft, so it has the lifetime of the draft and not of the editor that sent it.
// The host holds the save of these cases until the case releases it.

const stepList = (app: FrameLocator) => app.locator("section[aria-labelledby=process-steps] ol h4")
const saveSteps = (app: FrameLocator) => stepEditor(app).locator("button[type=submit]")
const firstStep = (app: FrameLocator) => stepEditor(app).getByLabel("Step 1", { exact: true })

async function expectSaving(app: FrameLocator) {
  await expect(saveSteps(app)).toHaveText("Saving…")
  await expect(saveSteps(app)).toBeDisabled()
  await expect(firstStep(app)).toBeDisabled()
  await expect(firstStep(app)).toHaveValue("Unsaved step text")
}

/** The save has answered: the page shows the saved steps, one save was sent, and the next edit opens on the saved version. */
async function expectSavedOnce(page: Page, app: FrameLocator) {
  await expect(stepEditor(app)).toHaveCount(0)
  await expect(stepList(app)).toHaveText(["Unsaved step text", "Validate the connection"])
  expect(await page.evaluate(() => document.documentElement.dataset.flowSaves)).toBe("1")
  await app.getByRole("button", { name: "Edit steps" }).click()
  await firstStep(app).fill("Saved again")
  await saveSteps(app).click()
  await expect(stepEditor(app)).toHaveCount(0)
  await expect(stepList(app)).toHaveText(["Saved again", "Validate the connection"])
}

test("a Designer step save that is on its way holds through Back and Forward", { tag: designerStep.requirement }, async ({ page }) => {
  await page.goto(`${designerStep.url}&holdFlowSave`)
  const app = page.frameLocator("iframe")
  await designerStep.open(app)
  await designerStep.fill(app)
  await saveSteps(app).click()
  await expectSaving(app)

  const shown = await hash(app)
  await leaveWithBack(app)
  await expectSaving(app)
  await forward(app)
  await expect.poll(() => hash(app)).toBe(shown)
  await expectSaving(app)

  await page.evaluate(() => window.dispatchEvent(new Event("release-flow-save")))
  await expectSavedOnce(page, app)
})

for (const completedBeforeReturn of [false, true]) test(`a Designer step save that completes ${completedBeforeReturn ? "before" : "after"} remount is shown by the returning page`, { tag: designerStep.requirement }, async ({ page }) => {
  await page.goto(`${designerStep.url}&holdFlowSave`)
  const app = page.frameLocator("iframe")
  await designerStep.open(app)
  await designerStep.fill(app)
  await saveSteps(app).click()
  await expectSaving(app)

  // A rejected read of the context list takes the Designer page away, and the editor with it, while the save is on its way.
  await designerStep.releaseChrome?.(app)
  await page.evaluate(() => window.dispatchEvent(new Event("reject-designer-read")))
  await forward(app)
  await expect(app.getByRole("alert")).toHaveText("Designer access is not authorized.")
  await expect(stepEditor(app)).toHaveCount(0)
  if (completedBeforeReturn) {
    await page.evaluate(() => window.dispatchEvent(new Event("release-flow-save")))
    await expect.poll(() => hostFlag(page, "completedFlowSave")).toBe("true")
  }
  await page.evaluate(() => window.dispatchEvent(new Event("restore-designer-read")))
  await app.getByRole("button", { name: "Refresh Designer" }).click()
  await forward(app)
  await expect.poll(() => hash(app)).toBe("#/designer/pricing/External%20order")

  // The page that returns shows the save of the draft: nothing can be typed, and nothing can be sent a second time.
  if (!completedBeforeReturn) {
    await expectSaving(app)
    const shown = await hash(app)
    await leaveWithBack(app)
    await expectSaving(app)
    await forward(app)
    await expect.poll(() => hash(app)).toBe(shown)
    await expectSaving(app)
    await page.evaluate(() => window.dispatchEvent(new Event("release-flow-save")))
  }
  await expectSavedOnce(page, app)
})

// A page reads what it shows when it mounts, and Designer reads again when its view shows again.
// A draft does not wait for that read: it shows at once, and it stays when the read fails.
// A failed read is no exit of the matrix: a page without a draft shows the error, so only the draft has something to assert.

test("a Designer step draft stays open when its steps cannot be read again", { tag: designerStep.requirement }, async ({ page }) => {
  await page.goto(designerStep.url)
  const app = page.frameLocator("iframe")
  await designerStep.open(app)
  await designerStep.fill(app)

  await designerStep.releaseChrome?.(app)
  await page.evaluate(() => window.dispatchEvent(new Event("fail-flow-read")))
  await forward(app)

  await expect(app.locator("section[aria-labelledby=process-steps] [role=alert]")).toHaveText("MOD101: The process steps could not be read.")
  await designerStep.expectDraft(app)
  // The draft carries the flow it was opened against, so it saves without the read.
  await saveSteps(app).click()
  await expect(stepEditor(app)).toHaveCount(0)
  // The editor held the page of its scenario. Without it the page follows the address, so the scenario is opened again.
  await page.evaluate(() => window.dispatchEvent(new Event("restore-flow-read")))
  await forward(app)
  await expect.poll(() => hash(app)).toBe("#/designer/pricing/External%20order")
  await app.getByRole("tab", { name: "Process", exact: true }).click()
  await app.getByRole("tablist", { name: "Process views" }).getByRole("tab", { name: "Steps" }).click()
  await expect(stepList(app)).toHaveText(["Unsaved step text", "Validate the connection"])
})

const hostFlag = (page: Page, name: string) => page.evaluate(flag => document.documentElement.dataset[flag], name)

/** Leaves Settings with Back and returns with Forward, so the page mounts again and reads again. */
async function remountSettings(app: FrameLocator) {
  await leaveWithBack(app)
  await expect(settingsPage(app)).toHaveCount(0)
  await forward(app)
  await expect.poll(() => hash(app)).toBe("#/workspace/settings")
}

test("a Settings edit uses the refreshed value of an untouched field", { tag: settings.requirement }, async ({ page }) => {
  await page.goto(`${settings.url}&allSettings`)
  const app = page.frameLocator("iframe")
  await settingsLink(app).click()
  await app.getByLabel("Comment writing style").fill("Keep this style")
  await page.evaluate(() => {
    window.dispatchEvent(new Event("change-ado-organization"))
    window.dispatchEvent(new Event("hold-settings-read"))
  })
  await remountSettings(app)

  await expect.poll(() => hostFlag(page, "heldSettingsRead")).toBe("true")
  await expect(app.getByLabel("Comment writing style")).toHaveValue("Keep this style")
  await expect(saveSettings(app)).toBeDisabled()
  await page.evaluate(() => window.dispatchEvent(new Event("release-settings-read")))
  await expect(app.getByLabel("Organization URL")).toHaveValue("https://dev.azure.com/updated")
  await expect(app.getByLabel("Comment writing style")).toHaveValue("Keep this style")
  await saveSettings(app).click()
  await expect(app.getByText("Settings saved.", { exact: true })).toBeVisible()
  await expect(app.getByLabel("Organization URL")).toHaveValue("https://dev.azure.com/updated")
})

test("leaving Settings names both edited pages before discarding them", { tag: settings.requirement }, async ({ page }) => {
  await page.goto(`${settings.url}&allSettings`)
  const app = page.frameLocator("iframe")
  await settingsLink(app).click()
  await app.getByLabel("Comment writing style").fill("Keep this style")
  await settingsPage(app).selectOption("workspace.context")
  await settings.fill(app)

  await pageLink(app, "Changes").click()
  await expect(guard(app)).toContainText("Azure DevOps, Workspace linking")
  await guard(app).getByRole("button", { name: "Discard drafts" }).click()
  await settingsLink(app).click()
  await expect(app.getByLabel("Comment writing style")).toHaveValue("")
  await settingsPage(app).selectOption("workspace.context")
  await expect(askBeforeLinking(app)).not.toBeChecked()
})

test("a definitively denied flow read closes the retained editor", { tag: designerStep.requirement }, async ({ page }) => {
  await page.goto(designerStep.url)
  const app = page.frameLocator("iframe")
  await designerStep.open(app)
  await designerStep.fill(app)
  await designerStep.releaseChrome?.(app)
  await page.evaluate(() => window.dispatchEvent(new Event("deny-flow-read")))
  await forward(app)
  await expect.poll(() => hostFlag(page, "deniedFlowRead")).toBe("true")
  await expect(stepEditor(app)).toHaveCount(0)
  await forward(app)
  await expect.poll(() => hash(app)).toBe("#/designer/pricing/External%20order")
  await app.getByRole("tab", { name: "Process", exact: true }).click()
  await app.getByRole("tablist", { name: "Process views" }).getByRole("tab", { name: "Steps" }).click()
  await expect(app.getByRole("alert")).toHaveText("Designer access is not authorized.")
  await expect(stepEditor(app)).toHaveCount(0)
})

test("a Settings draft survives the settings page selector, and Settings opens again on the settings page that holds it", { tag: settings.requirement }, async ({ page }) => {
  await page.goto(`${settings.url}&allSettings`)
  const app = page.frameLocator("iframe")
  await settingsLink(app).click()
  await expect(settingsPage(app)).toHaveValue("connector.ado")
  await settingsPage(app).selectOption("workspace.context")
  await settings.fill(app)

  await settingsPage(app).selectOption("connector.ado")
  await expect(askBeforeLinking(app)).toHaveCount(0)
  await settingsPage(app).selectOption("workspace.context")
  await settings.expectDraft(app)

  await remountSettings(app)
  await expect(settingsPage(app)).toHaveValue("workspace.context")
  await settings.expectDraft(app)
})

test("a Settings draft shows at once while its values are read again", { tag: settings.requirement }, async ({ page }) => {
  await page.goto(settings.url)
  const app = page.frameLocator("iframe")
  await settings.open(app)
  await settings.fill(app)

  await page.evaluate(() => window.dispatchEvent(new Event("hold-settings-read")))
  await remountSettings(app)

  await expect.poll(() => hostFlag(page, "heldSettingsRead")).toBe("true")
  await settings.expectDraft(app)
  await expect(saveSettings(app)).toBeDisabled()
  await page.evaluate(() => window.dispatchEvent(new Event("release-settings-read")))
  await expect.poll(() => hostFlag(page, "heldSettingsRead")).toBe("false")
  await settings.expectDraft(app)
  await expect(saveSettings(app)).toBeEnabled()
})

test("a Settings draft stays editable when refresh fails and can save after retry", { tag: settings.requirement }, async ({ page }) => {
  await page.goto(settings.url)
  const app = page.frameLocator("iframe")
  await settings.open(app)
  await settings.fill(app)

  await page.evaluate(() => window.dispatchEvent(new Event("fail-settings-read")))
  await remountSettings(app)

  await expect.poll(() => hostFlag(page, "failedSettingsReads")).toBeDefined()
  await settings.expectDraft(app)
  await expect(app.getByRole("alert")).toHaveText("The settings could not be read.")
  await expect(saveSettings(app)).toBeDisabled()
  await page.evaluate(() => window.dispatchEvent(new Event("restore-settings-read")))
  await app.getByRole("button", { name: "Try again", exact: true }).click()
  await saveSettings(app).click()
  await expect(app.getByText("Settings saved.", { exact: true })).toBeVisible()
  await settings.expectDraft(app)
  await expect(saveSettings(app)).toBeDisabled()
})

test("a save that Epic normalizes ends the Settings draft and shows what Epic saved", { tag: settings.requirement }, async ({ page }) => {
  await page.goto(`${settings.url}&allSettings`)
  const app = page.frameLocator("iframe")
  await settingsLink(app).click()
  const organization = app.getByRole("textbox", { name: "Organization URL" })
  await expect(organization).toHaveValue("https://dev.azure.com/example")
  await organization.fill("https://dev.azure.com/other/")
  await saveSettings(app).click()

  await expect(app.getByText("Settings saved.", { exact: true })).toBeVisible()
  await expect(organization).toHaveValue("https://dev.azure.com/other")
  await expect(saveSettings(app)).toBeDisabled()
  // No draft is left, so the page link that asks about a Settings draft asks nothing.
  await pageLink(app, "Changes").click()
  await expect(guard(app)).toHaveCount(0)
  await expect.poll(() => hash(app)).toBe("#/workspace/changes")
})
