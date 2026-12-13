import { expect, type FrameLocator, type Page } from "@playwright/test"
import { test } from "./fixtures/test"
import { answerStorages } from "./fixtures/index-storages"

// A connected installation has the indexes on the host and the indexes on this PC, each with drafts of its own.
// A page link from one storage to the other asks before it discards a draft. Back and Forward take the same exit
// without a link, so they ask the same question, and until the person answers the draft and its storage stay.

const hash = (app: FrameLocator) => app.locator("body").evaluate(body => body.ownerDocument.location.hash)
const back = (app: FrameLocator) => app.locator("body").evaluate(body => body.ownerDocument.defaultView?.history.back())
const guard = (app: FrameLocator) => app.getByRole("dialog", { name: "Discard drafts?" })
const pages = (app: FrameLocator) => app.getByRole("navigation", { name: "Epic pages" })
const rail = (app: FrameLocator) => app.getByRole("navigation", { name: "Indexes", exact: true })
const title = (app: FrameLocator) => app.getByLabel("Dossier title")

/** Opens the Local indexes page from the Connected indexes page, so Back leads to the other storage, and starts a dossier there. */
async function draftInLocal(page: Page) {
  await page.goto("/epic-app.html?guide&connected&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  await expect(rail(app).getByRole("button", { name: "Guide", exact: true })).toBeVisible()
  await pages(app).getByRole("link", { name: "Local indexes" }).click()
  await expect.poll(() => hash(app)).toBe("#/index/local")
  await app.getByRole("button", { name: "Create dossier" }).click()
  await title(app).fill("Local draft")
  return app
}

test("Back from a dossier draft in Local indexes to Connected indexes asks first, and Keep keeps the draft in its storage", async ({ page }) => {
  const storages = await answerStorages(page)
  const app = await draftInLocal(page)

  await back(app)

  await expect(guard(app)).toContainText("Leaving this page discards the open draft in Index.")
  await guard(app).getByRole("button", { name: "Keep drafts" }).click()
  await expect(guard(app)).toHaveCount(0)
  await expect(title(app)).toHaveValue("Local draft")
  // The address names the storage of the draft again, so the page navigation and the next save agree with the editor.
  await expect.poll(() => hash(app)).toBe("#/index/local")
  await expect(pages(app).getByRole("link", { name: "Local indexes" })).toHaveAttribute("aria-current", "page")

  await app.getByLabel("Executive summary").fill("Summary")
  await app.getByLabel("Page title").first().fill("Overview")
  await app.getByRole("button", { name: "Save dossier" }).click()
  await expect(app.getByRole("heading", { name: "Local draft", exact: true })).toBeVisible()
  expect(await storages.saves()).toEqual([{ storage: "local", workspaceId: "workspace-1", shortKey: "notes", title: "Local draft" }])
})

test("Back from a dossier draft in Local indexes opens Connected indexes once the person discards the draft", async ({ page }) => {
  const storages = await answerStorages(page)
  const app = await draftInLocal(page)

  await back(app)

  await expect(guard(app)).toContainText("Leaving this page discards the open draft in Index.")
  // Until the person answers, the editor of the local storage stays on screen.
  await expect(title(app)).toHaveValue("Local draft")
  await guard(app).getByRole("button", { name: "Discard drafts" }).click()
  await expect.poll(() => hash(app)).toBe("#/index")
  await expect(pages(app).getByRole("link", { name: "Connected indexes" })).toHaveAttribute("aria-current", "page")
  await expect(rail(app).getByRole("button", { name: "Guide", exact: true })).toBeVisible()
  await expect(title(app)).toHaveCount(0)

  // No draft is left, so the way back to the local storage asks nothing and shows no editor.
  await back(app)
  await expect.poll(() => hash(app)).toBe("#/index/local")
  await expect(rail(app).getByRole("button", { name: "Own notes", exact: true })).toBeVisible()
  await expect(guard(app)).toHaveCount(0)
  await expect(title(app)).toHaveCount(0)
  expect(await storages.saves()).toEqual([])
})
