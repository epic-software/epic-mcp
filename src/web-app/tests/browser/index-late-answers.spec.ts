import { expect, type FrameLocator, type Page } from "@playwright/test"
import { test } from "./fixtures/test"
import { answerLocalCopy, releaseAnswers } from "./fixtures/local-copy-host"

// A write of Index takes time: the file is read before the call, and the answer comes after it. The person can leave
// meanwhile with Back, which a dialog does not hold. A write that the person discarded before it was sent is not sent,
// and an answer that still comes moves nobody to another page.

const research = { id: "workspace-1", code: "RSH", name: "Research" }
const guide = { workspaceId: research.id, shortKey: "GUIDE", title: "Guide", description: "" }
const evidence = { id: "folder-1", workspaceId: guide.workspaceId, indexKey: guide.shortKey, name: "Evidence" }

const hash = (app: FrameLocator) => app.locator("body").evaluate(body => body.ownerDocument.location.hash)
const leaveBy = (app: FrameLocator, entries: number) =>
  app.locator("body").evaluate((body, count) => body.ownerDocument.defaultView?.history.go(-count), entries)
const guard = (app: FrameLocator) => app.getByRole("dialog", { name: "Discard drafts?" })
const rail = (app: FrameLocator) => app.getByRole("navigation", { name: "Indexes", exact: true })

/** The host has the index Guide with one folder, and this PC has no index. */
const places = () => ({
  host: { catalog: { workspaces: [research], indexes: [guide] }, sources: { folders: [evidence], documents: [] } },
  pc: { catalog: { workspaces: [research], indexes: [] } },
})

/** Every file that the app reads waits for `release-file-read`. The app document says how far the reading is. */
async function holdFileReads(page: Page) {
  await page.addInitScript(() => {
    const host = window.top
    if (!host || host === window) return
    const read = Blob.prototype.arrayBuffer
    const released = new Promise<void>(resolve => host.addEventListener("release-file-read", () => resolve(), { once: true }))
    Blob.prototype.arrayBuffer = async function (this: Blob) {
      document.documentElement.dataset.fileRead = "held"
      await released
      const content = await read.call(this)
      document.documentElement.dataset.fileRead = "read"
      return content
    }
  })
}

/** Opens the Local indexes page and from there the index Guide in Connected indexes, two history entries further. */
async function openConnectedGuide(page: Page) {
  await page.goto("/epic-app.html?guide&connected&initial=research&page=" + encodeURIComponent("#/index/local"))
  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByText("This workspace has no indexes yet.")).toBeVisible()
  await app.getByRole("navigation", { name: "Epic pages" }).getByRole("link", { name: "Connected indexes" }).click()
  await rail(app).getByRole("button", { name: "Guide", exact: true }).click()
  await expect.poll(() => hash(app)).toBe("#/index/workspace-1/GUIDE")
  return app
}

async function openSources(app: FrameLocator) {
  await app.getByRole("button", { name: "Sources", exact: true }).click()
  await expect.poll(() => hash(app)).toBe("#/index/workspace-1/GUIDE/sources")
}

async function uploadEvidence(app: FrameLocator) {
  await app.getByRole("button", { name: "Upload", exact: true }).click()
  const dialog = app.getByRole("dialog", { name: "Upload Markdown" })
  await dialog.getByLabel("Markdown file").setInputFiles({ name: "Evidence.md", mimeType: "text/markdown", buffer: Buffer.from("Uploaded evidence") })
  await dialog.getByRole("button", { name: "Upload Markdown", exact: true }).click()
}

/** Goes back to Local indexes, which asks about the open dialog, and discards it. */
async function discardToLocal(app: FrameLocator, entries: number) {
  await leaveBy(app, entries)
  await expect(guard(app)).toContainText("Leaving this page discards the open draft in Index.")
  await guard(app).getByRole("button", { name: "Discard drafts" }).click()
  await expect.poll(() => hash(app)).toBe("#/index/local")
  await expect(app.getByText("This workspace has no indexes yet.")).toBeVisible()
}

/** Reads the catalog once more, so whatever the page still sends by itself was sent before this returns. */
async function refresh(app: FrameLocator, catalogReads: () => Promise<number>) {
  const button = app.getByRole("button", { name: "Refresh Index", exact: true })
  await expect(button).not.toHaveAttribute("aria-disabled", "true")
  const before = await catalogReads()
  await button.click()
  await expect.poll(catalogReads).toBeGreaterThan(before)
  await expect(button).toHaveAttribute("aria-busy", "false")
}

test("a file that the person discards while Epic reads it never reaches the host", async ({ page }) => {
  const calls = await answerLocalCopy(page, places())
  await holdFileReads(page)
  const app = await openConnectedGuide(page)
  await openSources(app)
  await uploadEvidence(app)
  await expect(app.locator("html")).toHaveAttribute("data-file-read", "held")

  await discardToLocal(app, 3)
  await page.evaluate(() => { window.dispatchEvent(new Event("release-file-read")) })
  await expect(app.locator("html")).toHaveAttribute("data-file-read", "read")
  await refresh(app, async () => (await calls("index_catalog")).length)

  expect(await calls("index_upload")).toEqual([])
  expect(await hash(app)).toBe("#/index/local")
})

test("an index that is created after the person discarded its dialog takes nobody back to its page", async ({ page }) => {
  const calls = await answerLocalCopy(page, { ...places(), held: ["index_create"] })
  const app = await openConnectedGuide(page)
  await app.getByRole("button", { name: "Create index" }).click()
  const dialog = app.getByRole("dialog", { name: "Create index" })
  await dialog.getByLabel("Short key").fill("NOTES")
  await dialog.getByLabel("Title").fill("Notes")
  await dialog.getByRole("button", { name: "Create index" }).click()
  await expect.poll(async () => (await calls("index_create")).length).toBe(1)

  await discardToLocal(app, 2)
  await releaseAnswers(page)
  await refresh(app, async () => (await calls("index_catalog")).length)

  expect(await hash(app)).toBe("#/index/local")
  await expect(guard(app)).toHaveCount(0)
})

test("an upload that is confirmed while the person is in another module stays in Index and takes nobody there", async ({ page }) => {
  const calls = await answerLocalCopy(page, { ...places(), held: ["index_upload"] })
  await page.goto("/epic-app.html?guide&connected&initial=research&view=index&views=workspace,index")
  const app = page.frameLocator("iframe[title=Epic]")
  const modules = app.getByRole("combobox", { name: "Epic module" })
  await expect(rail(app).getByRole("button", { name: "Guide", exact: true })).toBeVisible()
  await modules.selectOption("workspace")
  await expect.poll(() => hash(app)).toMatch(/^#\/workspace/)
  const workspacePage = await hash(app)
  await modules.selectOption("index")
  await rail(app).getByRole("button", { name: "Guide", exact: true }).click()
  await expect.poll(() => hash(app)).toBe("#/index/workspace-1/GUIDE")
  await openSources(app)
  await uploadEvidence(app)
  await expect.poll(async () => (await calls("index_upload")).length).toBe(1)

  await leaveBy(app, 3)
  await expect(modules).toHaveValue("workspace")
  const reads = (await calls("index_sources")).length
  await releaseAnswers(page)
  // The page in the background reads its sources again, and only then is the answer done with.
  await expect.poll(async () => (await calls("index_sources")).length).toBeGreaterThan(reads)
  expect(await hash(app)).toBe(workspacePage)
  await expect(modules).toHaveValue("workspace")

  await modules.selectOption("index")
  await expect(app.getByRole("button", { name: "Evidence.md", exact: true })).toBeVisible()
  await expect(app.getByRole("dialog")).toHaveCount(0)
})

test("an upload that is confirmed after Back leaves the person on the page they went to", async ({ page }) => {
  const calls = await answerLocalCopy(page, { ...places(), held: ["index_upload"] })
  const app = await openConnectedGuide(page)
  await openSources(app)
  await uploadEvidence(app)
  await expect.poll(async () => (await calls("index_upload")).length).toBe(1)

  // The dialog keeps its page on screen until the upload is done.
  await leaveBy(app, 1)
  await expect.poll(() => hash(app)).toBe("#/index/workspace-1/GUIDE")
  await expect(app.getByRole("dialog", { name: "Upload Markdown" })).toBeVisible()
  await releaseAnswers(page)
  await expect(app.getByRole("dialog")).toHaveCount(0)
  await refresh(app, async () => (await calls("index_catalog")).length)
  expect(await hash(app)).toBe("#/index/workspace-1/GUIDE")
})
