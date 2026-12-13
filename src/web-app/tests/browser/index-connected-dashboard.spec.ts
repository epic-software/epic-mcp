import { expect, type FrameLocator } from "@playwright/test"
import { test } from "./fixtures/test"
import { answerStorages } from "./fixtures/index-storages"

// The storage on the host keeps indexes, folders and documents. It has no dossiers yet and refuses their tools, so a
// page of that storage asks for no dossier list and shows no dossier control: an error with a retry that cannot help
// would be all it gets. The way to the sources of each index stays. The test host refuses as the real store does.

const hash = (app: FrameLocator) => app.locator("body").evaluate(body => body.ownerDocument.location.hash)
const rail = (app: FrameLocator) => app.getByRole("navigation", { name: "Indexes", exact: true })
const pages = (app: FrameLocator) => app.getByRole("navigation", { name: "Epic pages" })
const refresh = (app: FrameLocator) => app.getByRole("button", { name: "Refresh Index", exact: true })
const sourcesLinks = (app: FrameLocator) => app.getByRole("button", { name: "Sources", exact: true })

const host = {
  workspaces: [{ id: "host-1", code: "SHR", name: "Shared team" }],
  indexes: [
    { workspaceId: "host-1", shortKey: "handbook", title: "Handbook", description: "" },
    { workspaceId: "host-1", shortKey: "minutes", title: "Minutes", description: "" },
  ],
}

async function expectNoDossierControls(app: FrameLocator) {
  await expect(app.getByRole("alert")).toHaveCount(0)
  await expect(app.getByRole("button", { name: "Try again" })).toHaveCount(0)
  await expect(app.getByRole("button", { name: "Create dossier" })).toHaveCount(0)
  await expect(app.getByRole("searchbox", { name: "Search dossiers" })).toHaveCount(0)
  await expect(app.getByText("Loading dossiers…")).toHaveCount(0)
}

test("the Connected indexes pages ask for no dossier list and keep the way to the sources of each index", async ({ page }) => {
  const storages = await answerStorages(page, host)
  await page.goto("/epic-app.html?guide&connected&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  const dossierReads = async (storage: string) => (await storages.calls())
    .filter(call => call.tool === "index_dossier_list" && call.storage === storage).length

  // The dashboard lists both indexes of the host, each with its link to Sources and nothing about dossiers.
  await expect(rail(app).getByRole("button", { name: "Handbook", exact: true })).toBeVisible()
  await expect(app.getByRole("heading", { name: "Handbook", exact: true })).toBeVisible()
  await expect(app.getByRole("heading", { name: "Minutes", exact: true })).toBeVisible()
  await expect(sourcesLinks(app)).toHaveCount(2)
  await expectNoDossierControls(app)

  // A refresh reads the catalog again and still asks for no dossier list.
  const catalogReads = (await storages.calls()).filter(call => call.tool === "index_catalog").length
  await refresh(app).click()
  await expect.poll(async () => (await storages.calls()).filter(call => call.tool === "index_catalog").length).toBe(catalogReads + 1)
  await expect(refresh(app)).toHaveAttribute("aria-busy", "false")
  await expect(sourcesLinks(app)).toHaveCount(2)
  await expectNoDossierControls(app)

  // The page of one index shows the same for that index, and its link opens the sources.
  await rail(app).getByRole("button", { name: "Handbook", exact: true }).click()
  await expect.poll(() => hash(app)).toBe("#/index/host-1/handbook")
  await expect(sourcesLinks(app)).toHaveCount(1)
  await expectNoDossierControls(app)
  await sourcesLinks(app).click()
  await expect.poll(() => hash(app)).toBe("#/index/host-1/handbook/sources")
  await expect(app.getByRole("heading", { name: "Sources", exact: true })).toBeVisible()
  expect(await dossierReads("connected")).toBe(0)

  // The local storage has dossiers, so its pages read the lists and offer the controls as before.
  await pages(app).getByRole("link", { name: "Local indexes" }).click()
  await expect.poll(() => hash(app)).toBe("#/index/local")
  await expect(app.getByText("0 dossiers")).toBeVisible()
  await expect(app.getByRole("button", { name: "Create dossier" })).toBeEnabled()
  await expect(app.getByRole("searchbox", { name: "Search dossiers" })).toBeVisible()
  expect(await dossierReads("local")).toBeGreaterThan(0)
  expect(await dossierReads("connected")).toBe(0)
})
