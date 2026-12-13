import { expect, type FrameLocator } from "@playwright/test"
import { test } from "./fixtures/test"
import { answerStorages, type StorageCall } from "./fixtures/index-storages"

// The storage on the host has workspaces of its own. Its pages follow the workspace selected on this PC when the host
// has that workspace too, and only the catalog of the host can tell. The pages wait for that answer: they read for the
// workspace it gives, once, and never for the first workspace of the host before the selected one is known.
// Each case ends with a read that the person starts, so every read of the launch has been sent before the calls are compared.

const hash = (app: FrameLocator) => app.locator("body").evaluate(body => body.ownerDocument.location.hash)
const rail = (app: FrameLocator) => app.getByRole("navigation", { name: "Indexes", exact: true })
const picker = (app: FrameLocator) => app.getByRole("combobox", { name: "Switch workspace" })

/** The calls that name an index, as tool and index. */
const indexReads = (calls: StorageCall[]) => calls.filter(call => call.workspaceId !== undefined)
  .map(call => `${call.tool} ${call.workspaceId}/${call.shortKey}`)

async function openSources(app: FrameLocator, address: string) {
  await app.getByRole("button", { name: "Sources", exact: true }).click()
  await expect.poll(() => hash(app)).toBe(address)
  await expect(app.getByText("Create a folder to start uploading Markdown.")).toBeVisible()
}

// The host of these cases lists Research before Operations, and each has an index with the key GUIDE.
for (const selection of [
  { launch: "zulu", name: "Operations", id: "workspace-2", index: "Operations guide", position: "after the first workspace of the host" },
  { launch: "research", name: "Research", id: "workspace-1", index: "Guide", position: "as the first workspace of the host" },
]) {
  test(`the Connected indexes dashboard reads once, and only for the selected workspace, when the host lists it ${selection.position}`, async ({ page }) => {
    const storages = await answerStorages(page)
    await page.goto(`/epic-app.html?guide&collisionIndex&connected&initial=${selection.launch}`)
    const app = page.frameLocator("iframe[title=Epic]")
    await expect(picker(app)).toHaveText(selection.name)
    await expect(rail(app).getByRole("button", { name: selection.index, exact: true })).toBeVisible()

    await openSources(app, `#/index/${selection.id}/GUIDE/sources`)

    const reads = indexReads(await storages.calls())
    expect(reads.filter(read => !read.endsWith(` ${selection.id}/GUIDE`))).toEqual([])
    expect(reads).toEqual([...new Set(reads)])
    expect(reads).toContain(`index_sources ${selection.id}/GUIDE`)
  })
}

test("a Connected indexes address of an index in the first workspace of the host asks nothing of that index when another workspace is selected", async ({ page }) => {
  const storages = await answerStorages(page)
  await page.goto(`/epic-app.html?guide&collisionIndex&connected&initial=zulu&page=${encodeURIComponent("#/index/workspace-1/GUIDE/sources")}`)
  const app = page.frameLocator("iframe[title=Epic]")
  await expect(picker(app)).toHaveText("Operations")
  await expect(app.getByRole("heading", { name: "Index not found" })).toBeVisible()

  await rail(app).getByRole("button", { name: "Operations guide", exact: true }).click()
  await expect.poll(() => hash(app)).toBe("#/index/workspace-2/GUIDE")
  await openSources(app, "#/index/workspace-2/GUIDE/sources")

  const reads = indexReads(await storages.calls())
  expect(reads.filter(read => !read.endsWith(" workspace-2/GUIDE"))).toEqual([])
  expect(reads).toContain("index_sources workspace-2/GUIDE")
})
