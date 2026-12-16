import { expect, type FrameLocator } from "@playwright/test"
import { test } from "./fixtures/test"

// The way back from Settings to the page it was opened from. The other exits of a Settings draft are in draft-lifetimes.spec.ts.

const tag = "@requirement:epic-shell-browser-settings-return"
const app = "/epic-app.html?view=workspace&views=workspace,index&twoWorkspaces"
const finding = "#/workspace/review/findings/scoped-finding"
const onFinding = `${app}&reviews&findingDraft&page=${encodeURIComponent(finding)}`

const hash = (frame: FrameLocator) => frame.locator("body").evaluate(body => body.ownerDocument.location?.hash)
const gear = (frame: FrameLocator) => frame.getByRole("banner").getByRole("link", { name: "Settings", exact: true })
const back = (frame: FrameLocator) => frame.getByRole("button", { name: "Back", exact: true })
const modules = (frame: FrameLocator) => frame.getByRole("combobox", { name: "Epic module" })
const guard = (frame: FrameLocator) => frame.getByRole("dialog", { name: "Discard drafts?" })
const edit = (frame: FrameLocator) => frame.getByRole("checkbox", { name: "Ask before linking" })

async function openSettings(frame: FrameLocator) {
  await gear(frame).click()
  await expect(edit(frame)).toBeVisible()
}

for (const [name, way] of [["Back", back], ["the Settings icon", gear]] as const) {
  test(`${name} returns from Settings to the page it was opened from`, { tag }, async ({ page }) => {
    await page.goto(onFinding)
    const frame = page.frameLocator("iframe")
    await expect(frame.getByRole("button", { name: "Open issue", exact: true })).toBeVisible()
    await openSettings(frame)

    await way(frame).click()

    await expect.poll(() => hash(frame)).toBe(finding)
    await expect(frame.getByRole("button", { name: "Open issue", exact: true })).toBeVisible()
  })

  test(`${name} returns from Settings to the open dossier in Index`, { tag }, async ({ page }) => {
    await page.goto("/epic-app.html?view=index&views=index,workspace&guide&dossier&initial=research&workspaceDetails")
    const frame = page.frameLocator("iframe")
    await frame.getByRole("button", { name: "Guide", exact: true }).click()
    await frame.getByRole("button", { name: /Research brief/ }).click()
    await expect(frame.getByRole("heading", { name: "Research brief" })).toBeVisible()
    await openSettings(frame)
    await expect(modules(frame)).toHaveValue("workspace")

    await way(frame).click()

    await expect(modules(frame)).toHaveValue("index")
    await expect(frame.getByRole("heading", { name: "Research brief" })).toBeVisible()
  })

  test(`${name} asks before it discards an unsaved edit in Settings`, { tag }, async ({ page }) => {
    await page.goto(`${app}&initial=zulu`)
    const frame = page.frameLocator("iframe")
    await modules(frame).selectOption("index")
    await openSettings(frame)
    await edit(frame).check()

    await way(frame).click()
    await expect(guard(frame)).toContainText("Leaving this page discards the open draft in Workspace linking.")
    await guard(frame).getByRole("button", { name: "Keep drafts" }).click()
    await expect(guard(frame)).toHaveCount(0)
    expect(await hash(frame)).toBe("#/workspace/settings")
    await expect(edit(frame)).toBeChecked()

    await way(frame).click()
    await guard(frame).getByRole("button", { name: "Discard drafts" }).click()
    await expect.poll(() => hash(frame)).toBe("#/index")
    await openSettings(frame)
    await expect(edit(frame)).not.toBeChecked()
  })
}

test("Back opens the start page when Settings is the first page", { tag }, async ({ page }) => {
  await page.goto(`${app}&initial=zulu&page=${encodeURIComponent("#/workspace/settings")}`)
  const frame = page.frameLocator("iframe")
  await expect(edit(frame)).toBeVisible()

  await back(frame).click()

  await expect.poll(() => hash(frame)).toBe("#/workspace/changes")
})

test("Back opens the list in the new workspace after a workspace change in Settings", { tag }, async ({ page }) => {
  await page.goto(onFinding)
  const frame = page.frameLocator("iframe")
  await expect(frame.getByRole("button", { name: "Open issue", exact: true })).toBeVisible()
  await openSettings(frame)
  const workspaces = frame.getByRole("combobox", { name: "Switch workspace" })
  await workspaces.click()
  await frame.getByRole("option", { name: /^Alpha\b/ }).click()
  await frame.getByRole("dialog", { name: "Link Alpha?" }).getByRole("button", { name: "Open without linking" }).click()
  await expect(workspaces).toHaveText("Alpha")
  await expect.poll(() => hash(frame)).toBe("#/workspace/settings")

  await back(frame).click()

  await expect.poll(() => hash(frame)).toBe("#/workspace/review")
})

test("the app selector reopens Workspace on its last page before Settings", { tag }, async ({ page }) => {
  await page.goto(onFinding)
  const frame = page.frameLocator("iframe")
  await expect(frame.getByRole("button", { name: "Open issue", exact: true })).toBeVisible()
  await openSettings(frame)
  await modules(frame).selectOption("index")
  await expect.poll(() => hash(frame)).toBe("#/index")
  await modules(frame).selectOption("workspace")
  await expect.poll(() => hash(frame)).toBe(finding)
})

test("the app selector opens the start page of Workspace when only Settings was open there", { tag }, async ({ page }) => {
  await page.goto("/epic-app.html?view=index&views=index,workspace&twoWorkspaces&initial=zulu&workspaceDetails")
  const frame = page.frameLocator("iframe")
  await openSettings(frame)
  await modules(frame).selectOption("index")
  await expect.poll(() => hash(frame)).toBe("#/index")
  await modules(frame).selectOption("workspace")
  await expect.poll(() => hash(frame)).toBe("#/workspace/changes")
})

test("the app selector reopens Settings while it holds an unsaved edit", { tag }, async ({ page }) => {
  await page.goto(onFinding)
  const frame = page.frameLocator("iframe")
  await expect(frame.getByRole("button", { name: "Open issue", exact: true })).toBeVisible()
  await openSettings(frame)
  await edit(frame).check()
  await modules(frame).selectOption("index")
  await expect.poll(() => hash(frame)).toBe("#/index")
  await modules(frame).selectOption("workspace")
  await expect.poll(() => hash(frame)).toBe("#/workspace/settings")
  await expect(edit(frame)).toBeChecked()
})
