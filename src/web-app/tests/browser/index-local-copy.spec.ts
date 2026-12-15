import { expect, type FrameLocator } from "@playwright/test"
import { test } from "./fixtures/test"
import { answerLocalCopy, releaseAnswers } from "./fixtures/local-copy-host"
import { comparison, step, thing, transfer } from "../index-local-copy-fixtures"

// A connected installation has each index in two places. The page of the host gets a local copy of an index, and the
// page of this PC marks what differs and publishes it. Nothing is sent, joined or replaced before the person says so.

const research = { id: "workspace-1", code: "RSH", name: "Research" }
const shared = { id: "host-1", code: "SHR", name: "Shared team" }
const guide = { workspaceId: research.id, shortKey: "GUIDE", title: "Guide", description: "" }
const copy = { workspaceId: guide.workspaceId, shortKey: guide.shortKey }
const briefId = "20000000-0000-0000-0000-000000000001"
const brief = { id: briefId, revisionId: "30000000-0000-0000-0000-000000000001", title: "Brief", description: "" }
const empty = { catalog: { workspaces: [research], indexes: [] } }
const held = { catalog: { workspaces: [research], indexes: [guide] } }

const hash = (app: FrameLocator) => app.locator("body").evaluate(body => body.ownerDocument.location.hash)
const rail = (app: FrameLocator) => app.getByRole("navigation", { name: "Indexes", exact: true })
const pages = (app: FrameLocator) => app.getByRole("navigation", { name: "Epic pages" })
const picker = (app: FrameLocator) => app.getByRole("combobox", { name: "Switch workspace" })
const notice = (app: FrameLocator) => app.getByRole("region", { name: "Compared with the host" })
const localPage = "/epic-app.html?guide&connected&initial=research&page=" + encodeURIComponent("#/index/local/workspace-1/GUIDE")

test("a host that offers no dossiers says so once for all its indexes and is not asked again by a refresh", async ({ page }) => {
  const message = "This Index operation is not available for connected indexes yet. The host does not offer it."
  const indexes = ["KB", "GUIDE", "NOTES"].map(shortKey => ({ workspaceId: shared.id, shortKey, title: shortKey, description: "" }))
  const calls = await answerLocalCopy(page, { host: { catalog: { workspaces: [shared], indexes }, dossiers: { refused: message, member: "operation" } }, pc: empty })
  await page.goto("/epic-app.html?guide&connected&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")

  await expect(app.getByText(message)).toHaveCount(1)
  await expect(app.getByRole("button", { name: "Sources", exact: true })).toHaveCount(3)
  await expect(app.getByText("Loading dossiers…")).toHaveCount(0)
  expect(await calls("index_dossier_list")).toHaveLength(1)

  const catalogReads = (await calls("index_catalog")).length
  await app.getByRole("button", { name: "Refresh Index", exact: true }).click()
  await expect.poll(async () => (await calls("index_catalog")).length).toBe(catalogReads + 1)
  await expect(app.getByRole("button", { name: "Refresh Index", exact: true })).toHaveAttribute("aria-busy", "false")
  await expect(app.getByText(message)).toHaveCount(1)
  expect(await calls("index_dossier_list")).toHaveLength(1)
})

test("Work on a local copy brings the index to this PC, opens it there and names what was left", async ({ page }) => {
  const calls = await answerLocalCopy(page, {
    host: held, pc: empty,
    comparisons: [comparison({ index: copy, onThisPc: false }), comparison({ index: copy })],
    fetches: [transfer({ index: copy, steps: [step("index", "Guide"), step("document", "Evidence.md"), step("dossier", "Handbook", "left", "It names a source that was left.")] })],
  })
  await page.goto("/epic-app.html?guide&connected&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  await rail(app).getByRole("button", { name: "Guide", exact: true }).click()
  await app.getByRole("button", { name: "Work on a local copy" }).click()

  await expect.poll(() => hash(app)).toBe("#/index/local/workspace-1/GUIDE")
  const arrival = app.getByRole("region", { name: "Local copy", exact: true })
  await expect(arrival.getByRole("region", { name: "Brought to this PC" })).toContainText("Evidence.md")
  await expect(arrival.getByRole("region", { name: "Left as it is" })).toContainText("It names a source that was left.")
  await expect(app.getByRole("dialog")).toHaveCount(0)
  await expect(notice(app)).toContainText("Every folder, document and dossier on this PC is on the host.")
  expect(await calls("index_local_copy_fetch")).toEqual([copy])
  expect(await calls("workspace_launch")).toEqual([])

  await arrival.getByRole("button", { name: "Close this message" }).click()
  await expect(arrival).toHaveCount(0)
})

for (const exit of [
  { name: "Cancel", leave: (app: FrameLocator) => app.getByRole("dialog").getByRole("button", { name: "Cancel" }).click(), address: "#/index/workspace-1/GUIDE" },
  { name: "Escape", leave: (app: FrameLocator) => app.getByRole("dialog").press("Escape"), address: "#/index/workspace-1/GUIDE" },
  { name: "Back", leave: (app: FrameLocator) => app.locator("body").evaluate(body => body.ownerDocument.defaultView?.history.back()), address: "#/index" },
]) {
  test(`Work on a local copy writes nothing to this PC after ${exit.name} while it compares`, async ({ page }) => {
    const calls = await answerLocalCopy(page, {
      host: held, pc: empty, comparisons: [comparison({ index: copy, onThisPc: false })],
      fetches: [transfer({ index: copy, steps: [step("index", "Guide")] })], held: ["index_local_copy_compare"],
    })
    await page.goto("/epic-app.html?guide&connected&initial=research")
    const app = page.frameLocator("iframe[title=Epic]")
    await rail(app).getByRole("button", { name: "Guide", exact: true }).click()
    await expect.poll(() => hash(app)).toBe("#/index/workspace-1/GUIDE")
    await app.getByRole("button", { name: "Work on a local copy" }).click()
    await expect(app.getByRole("dialog")).toContainText("Comparing this PC with the host…")

    await exit.leave(app)
    await expect(app.getByRole("dialog")).toHaveCount(0)
    await releaseAnswers(page)
    // A read that the person starts is sent after whatever the late answer would have started.
    const reads = (await calls("index_catalog")).length
    await app.getByRole("button", { name: "Refresh Index", exact: true }).click()
    await expect.poll(async () => (await calls("index_catalog")).length).toBeGreaterThan(reads)

    expect(await calls("index_local_copy_compare")).toEqual([{ ...copy, forFetch: true }])
    expect(await calls("index_local_copy_fetch")).toEqual([])
    expect(await hash(app)).toBe(exit.address)
  })
}

test("a fetch that ends while an upload is paused keeps its result on screen until the copy opens", async ({ page }) => {
  const folder = { id: "folder-1", workspaceId: guide.workspaceId, indexKey: guide.shortKey, name: "Evidence" }
  await answerLocalCopy(page, {
    host: { ...held, sources: { folders: [folder], documents: [] } }, pc: empty,
    comparisons: [comparison({ index: copy, onThisPc: false }), comparison({ index: copy })],
    fetches: [transfer({ index: copy, steps: [step("index", "Guide"), step("document", "Evidence.md")] })], lost: ["index_upload"],
  })
  await page.goto("/epic-app.html?guide&connected&initial=research&page=" + encodeURIComponent("#/index/workspace-1/GUIDE/sources"))
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("button", { name: "Upload", exact: true }).click()
  const upload = app.getByRole("dialog", { name: "Upload Markdown" })
  await upload.getByLabel("Markdown file").setInputFiles({ name: "Notes.md", mimeType: "text/markdown", buffer: Buffer.from("Notes") })
  await upload.getByRole("button", { name: "Upload Markdown", exact: true }).click()
  await upload.getByRole("button", { name: "Pause upload" }).click()
  await expect(app.getByRole("button", { name: "Resume upload" })).toBeVisible()

  await app.getByRole("button", { name: "Work on a local copy" }).click()
  const guard = app.getByRole("dialog", { name: "Discard drafts?" })
  await guard.getByRole("button", { name: "Keep drafts" }).click()
  const dialog = app.getByRole("dialog", { name: "Work on a local copy of Guide" })
  await expect(dialog.getByRole("region", { name: "Brought to this PC" })).toContainText("Evidence.md")
  expect(await hash(app)).toBe("#/index/workspace-1/GUIDE/sources")

  await dialog.getByRole("button", { name: "Open the local copy" }).click()
  await guard.getByRole("button", { name: "Discard drafts" }).click()
  await expect.poll(() => hash(app)).toBe("#/index/local/workspace-1/GUIDE")
  await expect(app.getByRole("region", { name: "Local copy", exact: true })).toContainText("Evidence.md")
  await expect(app.getByRole("dialog")).toHaveCount(0)
})

const back = (app: FrameLocator, entries = 1) => app.locator("body").evaluate((body, count) => body.ownerDocument.defaultView?.history.go(-count), entries)

test("a publish that is on its way keeps its dialog when the person goes back to the host, and tells there what it did", async ({ page }) => {
  const planned = comparison({ index: copy, things: [thing("dossier", briefId, "onlyLocal", { name: "Brief", localRevision: brief.revisionId })], plan: "plan-1",
    wouldSend: [{ ...step("dossier", briefId), name: "Brief" }] })
  const calls = await answerLocalCopy(page, {
    host: held, pc: { ...held, dossiers: [brief] }, comparisons: [planned], held: ["index_local_copy_publish"],
    publishes: [transfer({ index: copy, steps: [{ ...step("dossier", briefId), name: "Brief" }] })],
  })
  await page.goto("/epic-app.html?guide&connected&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  await rail(app).getByRole("button", { name: "Guide", exact: true }).click()
  await expect.poll(() => hash(app)).toBe("#/index/workspace-1/GUIDE")
  await pages(app).getByRole("link", { name: "Local indexes", exact: true }).click()
  await expect.poll(() => hash(app)).toBe("#/index/local")
  await rail(app).getByRole("button", { name: "Guide", exact: true }).click()
  await app.getByRole("button", { name: "Publish", exact: true }).click()
  const dialog = app.getByRole("dialog", { name: "Publish Guide" })
  await dialog.getByRole("button", { name: "Publish", exact: true }).click()
  await expect.poll(async () => (await calls("index_local_copy_publish")).length).toBe(1)

  const hostReads = async () => (await calls("index_dossier_list")).filter(args => args.storage === "connected").length
  const before = await hostReads()
  await back(app, 2)
  await expect.poll(() => hash(app)).toBe("#/index/workspace-1/GUIDE")
  await expect(dialog).toContainText("Publishing…")
  // The page reads its dossiers once when it opens.
  await expect.poll(hostReads).toBe(before + 1)
  await releaseAnswers(page)
  await expect(dialog.getByRole("region", { name: "Sent" })).toContainText("Brief")
  // The page of the host is the one on screen, so it reads what the publish changed.
  await expect.poll(hostReads).toBe(before + 2)
  expect(await hash(app)).toBe("#/index/workspace-1/GUIDE")
})

test("a fetch that is on its way keeps its dialog on the pages of this PC, and opens the copy there when the person asks for it", async ({ page }) => {
  const calls = await answerLocalCopy(page, {
    host: held, pc: empty, comparisons: [comparison({ index: copy, onThisPc: false }), comparison({ index: copy })],
    fetches: [transfer({ index: copy, steps: [step("index", "Guide")] })], held: ["index_local_copy_fetch"],
  })
  await page.goto("/epic-app.html?guide&connected&initial=research&page=" + encodeURIComponent("#/index/local"))
  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByText("This workspace has no indexes yet.")).toBeVisible()
  await pages(app).getByRole("link", { name: "Connected indexes", exact: true }).click()
  await rail(app).getByRole("button", { name: "Guide", exact: true }).click()
  await app.getByRole("button", { name: "Work on a local copy" }).click()
  await expect.poll(async () => (await calls("index_local_copy_fetch")).length).toBe(1)

  await back(app, 2)
  await expect.poll(() => hash(app)).toBe("#/index/local")
  const dialog = app.getByRole("dialog", { name: "Work on a local copy of Guide" })
  await expect(dialog).toContainText("Bringing it to this PC…")
  await releaseAnswers(page)
  await expect(dialog.getByRole("region", { name: "Brought to this PC" })).toContainText("Guide")
  expect(await hash(app)).toBe("#/index/local")

  // The catalog of this page is from before the fetch, so it was read again.
  await dialog.getByRole("button", { name: "Open the local copy" }).click()
  await expect.poll(() => hash(app)).toBe("#/index/local/workspace-1/GUIDE")
  await expect(rail(app).getByRole("button", { name: "Guide", exact: true })).toHaveAttribute("aria-current", "page")
  await expect(app.getByRole("region", { name: "Local copy", exact: true })).toBeVisible()
  await expect(app.getByRole("dialog")).toHaveCount(0)
})

test("a workspace of the host joins this PC only after the person agrees, and the copy opens without selecting it", async ({ page }) => {
  const handbook = { workspaceId: shared.id, shortKey: "handbook", title: "Handbook", description: "" }
  const target = { workspaceId: handbook.workspaceId, shortKey: handbook.shortKey }
  const calls = await answerLocalCopy(page, {
    host: { catalog: { workspaces: [shared], indexes: [handbook] } }, pc: empty,
    comparisons: [comparison({ index: target, onThisPc: false, workspaceOnThisPc: false }), comparison({ index: target })],
    fetches: [transfer({ index: target, steps: [step("index", "Handbook")] })],
  })
  await page.goto("/epic-app.html?guide&connected&initial=research&view=index&views=workspace,index")
  const app = page.frameLocator("iframe[title=Epic]")
  await rail(app).getByRole("button", { name: "Handbook", exact: true }).click()
  await app.getByRole("button", { name: "Work on a local copy" }).click()

  const dialog = app.getByRole("dialog", { name: "Work on a local copy of Handbook" })
  await expect(dialog).toContainText("This PC does not have the workspace Shared team of the host yet")
  expect(await calls("workspace_launch")).toEqual([])
  expect(await calls("index_local_copy_fetch")).toEqual([])

  await dialog.getByRole("button", { name: "Add the workspace and continue" }).click()
  await expect.poll(() => hash(app)).toBe("#/index/local/host-1/handbook")
  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveText("Shared team")
  await expect(rail(app).getByRole("button", { name: "Handbook", exact: true })).toHaveAttribute("aria-current", "page")
  expect(await calls("workspace_launch")).toEqual([{ draftId: shared.id, name: shared.name, repositories: [] }])
  expect(await calls("index_local_copy_fetch")).toEqual([target])
})

test("a workspace that the person selects after a fetch is shown, also while the message of the fetch was still open", async ({ page }) => {
  const operations = { id: "workspace-2", code: "OPS", name: "Operations" }
  const runbook = { workspaceId: operations.id, shortKey: "RUN", title: "Runbook", description: "" }
  await answerLocalCopy(page, {
    host: held, pc: { catalog: { workspaces: [research, operations], indexes: [runbook] } },
    comparisons: [comparison({ index: copy, onThisPc: false }), comparison({ index: copy })],
    fetches: [transfer({ index: copy, steps: [step("index", "Guide")] })],
  })
  await page.goto("/epic-app.html?guide&connected&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  await rail(app).getByRole("button", { name: "Guide", exact: true }).click()
  await app.getByRole("button", { name: "Work on a local copy" }).click()
  await expect(app.getByRole("region", { name: "Local copy", exact: true })).toBeVisible()

  await picker(app).click()
  await app.getByRole("option", { name: "Operations" }).click()
  await expect(picker(app)).toHaveText("Operations")
  await expect.poll(() => hash(app)).toBe("#/index/local")
  await expect(rail(app).getByRole("button", { name: "Runbook", exact: true })).toBeVisible()
  await expect(rail(app).getByRole("button", { name: "Guide", exact: true })).toHaveCount(0)
  await expect(app.getByRole("region", { name: "Local copy", exact: true })).toHaveCount(0)
})

test("the link to the host opens the index in its own workspace, and the start pages keep the selected one", async ({ page }) => {
  const handbook = { workspaceId: shared.id, shortKey: "handbook", title: "Handbook", description: "" }
  const target = { workspaceId: handbook.workspaceId, shortKey: handbook.shortKey }
  await answerLocalCopy(page, {
    host: { catalog: { workspaces: [research, shared], indexes: [handbook] } }, pc: empty,
    comparisons: [comparison({ index: target, onThisPc: false, workspaceOnThisPc: false }),
      comparison({ index: target, things: [thing("index", "handbook", "same", { name: "Handbook" }), thing("dossier", briefId, "onlyOnHost", { name: "Brief" })] })],
    fetches: [transfer({ index: target, steps: [step("index", "Handbook")] })],
  })
  await page.goto("/epic-app.html?guide&connected&initial=research&view=index&views=workspace,index")
  const app = page.frameLocator("iframe[title=Epic]")
  const current = rail(app).getByRole("button", { name: "Handbook", exact: true })
  await expect(picker(app)).toHaveText("Research")
  await picker(app).click()
  await app.getByRole("option", { name: "Shared team" }).click()
  await current.click()
  await app.getByRole("button", { name: "Work on a local copy" }).click()
  await app.getByRole("dialog").getByRole("button", { name: "Add the workspace and continue" }).click()
  await expect.poll(() => hash(app)).toBe("#/index/local/host-1/handbook")

  await notice(app).getByRole("link", { name: "Open in Connected indexes" }).click()
  await expect.poll(() => hash(app)).toBe("#/index/host-1/handbook")
  await expect(picker(app)).toHaveText("Shared team")
  await expect(current).toHaveAttribute("aria-current", "page")
  await expect(app.getByRole("heading", { name: "Index not found" })).toHaveCount(0)

  // Back leads to the copy that the fetch opened, which is in the same workspace.
  await app.locator("body").evaluate(body => body.ownerDocument.defaultView?.history.back())
  await expect.poll(() => hash(app)).toBe("#/index/local/host-1/handbook")
  await expect(current).toHaveAttribute("aria-current", "page")

  // The start page of each storage follows the workspace that is selected on this PC, which the copy did not change.
  for (const name of ["Connected indexes", "Local indexes"]) {
    await pages(app).getByRole("link", { name, exact: true }).click()
    await expect(picker(app)).toHaveText("Research")
  }
})

test("Back from a new local copy leads to the index on the host in its workspace, until the person chooses another one", async ({ page }) => {
  const handbook = { workspaceId: shared.id, shortKey: "handbook", title: "Handbook", description: "" }
  const target = { workspaceId: handbook.workspaceId, shortKey: handbook.shortKey }
  await answerLocalCopy(page, {
    host: { catalog: { workspaces: [research, shared], indexes: [handbook] } }, pc: { catalog: { workspaces: [research, shared], indexes: [] } },
    comparisons: [comparison({ index: target, onThisPc: false }), comparison({ index: target })],
    fetches: [transfer({ index: target, steps: [step("index", "Handbook")] })],
  })
  await page.goto("/epic-app.html?guide&connected&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  const current = rail(app).getByRole("button", { name: "Handbook", exact: true })
  const choose = async (workspace: string) => {
    await picker(app).click()
    await app.getByRole("option", { name: workspace }).click()
    await expect(picker(app)).toHaveText(workspace)
  }
  await expect(picker(app)).toHaveText("Research")
  await choose("Shared team")
  await current.click()
  await expect.poll(() => hash(app)).toBe("#/index/host-1/handbook")
  await app.getByRole("button", { name: "Work on a local copy" }).click()
  await expect.poll(() => hash(app)).toBe("#/index/local/host-1/handbook")

  await back(app)
  await expect.poll(() => hash(app)).toBe("#/index/host-1/handbook")
  await expect(current).toHaveAttribute("aria-current", "page")
  await expect(picker(app)).toHaveText("Shared team")
  await expect(app.getByRole("heading", { name: "Index not found" })).toHaveCount(0)

  // After a choice of another workspace an address from before it changes nothing, as in an installation without a host.
  await pages(app).getByRole("link", { name: "Local indexes", exact: true }).click()
  await expect(picker(app)).toHaveText("Research")
  await choose("Shared team")
  await choose("Research")
  await back(app)
  await expect.poll(() => hash(app)).toBe("#/index/host-1/handbook")
  await expect(picker(app)).toHaveText("Research")
  await expect(app.getByRole("heading", { name: "Index not found" })).toBeVisible()
})

test("the local page marks what is not published, and Publish sends only after the person's yes to the question of the server", async ({ page }) => {
  const things = [thing("index", "GUIDE", "same", { name: "Guide" }), thing("dossier", briefId, "onlyLocal", { name: "Brief", localRevision: brief.revisionId })]
  const planned = comparison({ index: copy, things, plan: "plan-1",
    wouldSend: [{ ...step("dossier", briefId), name: "Brief" }], wouldLeave: [step("dossier", "Handbook", "left", "The host is ahead. Fetch first.")] })
  const question = "Publish 1 dossier from the index \"Guide\" (GUIDE) to the host? Dossier: Brief. Not sent: 1 dossier. Everyone who signs in to the host can read what is sent."
  const published = comparison({ index: copy, things: things.map(item => ({ ...item, state: "same", hostRevision: item.localRevision })) })
  const calls = await answerLocalCopy(page, {
    host: held, pc: { ...held, dossiers: [brief] },
    // The page compares, the dialog compares, and the page compares again after the publish.
    comparisons: [planned, planned, published],
    publishes: [transfer({ index: copy, complete: false, requiresConfirmation: true, question }),
      transfer({ index: copy, steps: [{ ...step("dossier", briefId), name: "Brief" }] })],
  })
  await page.goto(localPage)
  const app = page.frameLocator("iframe[title=Epic]")
  const row = app.getByRole("button", { name: /^Brief/ })
  await expect(row).toContainText("Not published")
  await expect(notice(app)).toContainText("Not published yet: 1 dossier.")

  await app.getByRole("button", { name: "Publish", exact: true }).click()
  const dialog = app.getByRole("dialog", { name: "Publish Guide" })
  await expect(dialog.getByRole("region", { name: "Will be sent" })).toContainText("Brief")
  await expect(dialog.getByRole("region", { name: "Will be left as it is" })).toContainText("The host is ahead. Fetch first.")
  expect(await calls("index_local_copy_publish")).toEqual([])

  await dialog.getByRole("button", { name: "Publish", exact: true }).click()
  await expect(dialog.getByRole("alert")).toContainText(question)
  await expect(dialog.getByRole("alert")).toContainText("Nothing was sent yet.")
  // The click on Publish asked the server. The server's question gets an answer of its own.
  await expect(dialog.getByRole("button", { name: "Publish", exact: true })).toHaveCount(0)
  expect(await calls("index_local_copy_publish")).toEqual([{ plan: "plan-1" }])

  await dialog.getByRole("button", { name: "Yes, publish" }).click()
  await expect(dialog.getByRole("region", { name: "Sent" })).toContainText("Brief")
  expect(await calls("index_local_copy_publish")).toEqual([{ plan: "plan-1" }, { plan: "plan-1", confirmed: true }])
  await dialog.getByRole("button", { name: "Close" }).first().click()
  await expect(notice(app)).toContainText("Every folder, document and dossier on this PC is on the host.")
  await expect(row).not.toContainText("Not published")
  await expect(app.getByRole("button", { name: "Publish", exact: true })).toBeDisabled()
})

test("the list of a publish shows what goes along with a document, and which of two files with one name it is", async ({ page }) => {
  const readme = (id: string, folder: string) => thing("document", id, "onlyLocal", { name: "README.md", folder })
  const things = [{ ...readme("7k3m9q2d", "Decisions"), title: "Why we chose this", description: "Names the people who decided." }, readme("9q2d7k3m", "Evidence")]
  await answerLocalCopy(page, {
    host: held, pc: held, comparisons: [comparison({ index: copy, things, plan: "plan-1",
      wouldSend: things.map(item => ({ ...step("document", item.id), name: item.name, folder: item.folder })) })],
  })
  await page.goto(localPage)
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("button", { name: "Publish", exact: true }).click()
  const rows = app.getByRole("dialog", { name: "Publish Guide" }).getByRole("region", { name: "Will be sent" }).getByRole("listitem")
  await expect(rows).toHaveText(["Document README.md (Decisions)Title: Why we chose thisDescription: Names the people who decided.", "Document README.md (Evidence)"])
})

test("Cancel at the question of the server sends nothing", async ({ page }) => {
  const things = [thing("dossier", briefId, "onlyLocal", { name: "Brief", localRevision: brief.revisionId })]
  const calls = await answerLocalCopy(page, {
    host: held, pc: { ...held, dossiers: [brief] },
    comparisons: [comparison({ index: copy, things, plan: "plan-1", wouldSend: [{ ...step("dossier", briefId), name: "Brief" }] })],
    publishes: [transfer({ index: copy, complete: false, requiresConfirmation: true, question: "Publish 1 dossier to the host?" })],
  })
  await page.goto(localPage)
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("button", { name: "Publish", exact: true }).click()
  const dialog = app.getByRole("dialog", { name: "Publish Guide" })
  await dialog.getByRole("button", { name: "Publish", exact: true }).click()
  await expect(dialog.getByRole("alert")).toContainText("Publish 1 dossier to the host?")

  await dialog.getByRole("button", { name: "Cancel" }).click()
  await expect(app.getByRole("dialog")).toHaveCount(0)
  expect(await calls("index_local_copy_publish")).toEqual([{ plan: "plan-1" }])
  await expect(app.getByRole("button", { name: "Publish", exact: true })).toBeEnabled()
})

test("a document whose answer was lost is shown apart from what was left, and a next publish finds out", async ({ page }) => {
  const notes = thing("document", "7k3m9q2d", "onlyLocal", { name: "Notes.md", folder: "Evidence" })
  const planned = comparison({ index: copy, things: [notes], plan: "plan-1", wouldSend: [{ ...step("document", notes.id), name: "Notes.md" }] })
  const reason = "The host did not answer, so it may or may not be stored there."
  // The document turned out to be stored. What is left to send has a plan of its own.
  const found = comparison({ index: copy, things: [{ ...notes, state: "same" }], plan: "plan-2", wouldSend: [step("dossier", "Handbook")] })
  const calls = await answerLocalCopy(page, {
    // The page compares, the dialog compares, and both compare again after the publish.
    host: held, pc: held, comparisons: [planned, planned, found],
    publishes: [transfer({ index: copy, complete: false, stopped: "The host did not answer.",
      steps: [{ ...step("document", notes.id, "unconfirmed", reason), name: "Notes.md" }, step("dossier", "Handbook", "left", "The run stopped before this step.")] })],
  })
  await page.goto(localPage)
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("button", { name: "Publish", exact: true }).click()
  const dialog = app.getByRole("dialog", { name: "Publish Guide" })
  await dialog.getByRole("button", { name: "Publish", exact: true }).click()

  const lost = dialog.getByRole("region", { name: "Not confirmed" })
  await expect(lost).toContainText("Notes.md")
  await expect(lost).toContainText(reason)
  await expect(dialog.getByRole("region", { name: "Left as it is" })).not.toContainText("Notes.md")
  await expect(dialog.getByRole("region", { name: "Sent", exact: true })).toHaveCount(0)
  await dialog.getByRole("button", { name: "Publish the rest" }).click()
  await expect(dialog.getByRole("region", { name: "Will be sent" })).toContainText("Handbook")
  await expect(dialog.getByRole("region", { name: "Will be sent" })).not.toContainText("Notes.md")
  await dialog.getByRole("button", { name: "Publish", exact: true }).click()
  await expect.poll(() => calls("index_local_copy_publish")).toEqual([{ plan: "plan-1" }, { plan: "plan-2" }])
})

test("a publish whose answer never came compares again and says that some of it may be on the host", async ({ page }) => {
  const things = [thing("folder", "Evidence", "onlyLocal"), thing("folder", "Notes", "onlyLocal")]
  const planned = comparison({ index: copy, things, plan: "plan-1", wouldSend: [step("folder", "Evidence"), step("folder", "Notes")] })
  const differs = comparison({ index: copy, things: [things[1]], plan: "plan-2", wouldSend: [step("folder", "Notes")] })
  await answerLocalCopy(page, { host: held, pc: held, comparisons: [planned, planned, differs], lost: ["index_local_copy_publish"], publishes: [transfer({ index: copy })] })
  await page.goto(localPage)
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("button", { name: "Publish", exact: true }).click()
  const dialog = app.getByRole("dialog", { name: "Publish Guide" })
  await dialog.getByRole("button", { name: "Publish", exact: true }).click()

  await expect(dialog).toContainText("The answer to the last publish was lost, so some of it may be on the host. This is what differs now.")
  await expect(dialog.getByRole("alert")).toContainText("The answer was lost.")
  await expect(dialog.getByRole("region", { name: "Will be sent" })).not.toContainText("Evidence")
  await expect(dialog).not.toContainText("nothing was sent")
})

test("a dialog that the page opens gives the focus back to the button that the person used", async ({ page }) => {
  const things = [thing("folder", "Evidence", "onlyLocal")]
  await answerLocalCopy(page, { host: held, pc: held, comparisons: [comparison({ index: copy, things, plan: "plan-1", wouldSend: [step("folder", "Evidence")] })] })
  await page.goto(localPage + encodeURIComponent("/sources"))
  const app = page.frameLocator("iframe[title=Epic]")
  for (const [name, title] of [["Publish", "Publish Guide"], ["New folder", "Create folder"]]) {
    const button = app.getByRole("button", { name, exact: true })
    const dialog = app.getByRole("dialog", { name: title })
    await button.click()
    await dialog.getByRole("button", { name: "Cancel" }).click()
    await expect(dialog).toHaveCount(0)
    await expect(button).toBeFocused()
    // The keyboard opens and closes it too.
    await button.press("Enter")
    await expect(dialog).toBeVisible()
    await dialog.press("Escape")
    await expect(dialog).toHaveCount(0)
    await expect(button).toBeFocused()
  }
})

test("a new folder is not published yet, and Publish can send it without a refresh", async ({ page }) => {
  const same = thing("index", "GUIDE", "same", { name: "Guide" })
  const calls = await answerLocalCopy(page, {
    host: held, pc: held,
    comparisons: [comparison({ index: copy, things: [same] }),
      comparison({ index: copy, things: [same, thing("folder", "Evidence", "onlyLocal")], plan: "plan-1", wouldSend: [step("folder", "Evidence")] })],
  })
  await page.goto(localPage + encodeURIComponent("/sources"))
  const app = page.frameLocator("iframe[title=Epic]")
  const publish = app.getByRole("button", { name: "Publish", exact: true })
  await expect(notice(app)).toContainText("Every folder, document and dossier on this PC is on the host.")
  await expect(publish).toBeDisabled()

  await app.getByRole("button", { name: "New folder", exact: true }).click()
  const dialog = app.getByRole("dialog", { name: "Create folder" })
  await dialog.getByLabel("Folder name").fill("Evidence")
  await dialog.getByRole("button", { name: "Create folder" }).click()

  await expect(notice(app)).toContainText("Not published yet: 1 folder.")
  await expect(publish).toBeEnabled()
  expect(await calls("index_local_copy_compare")).toEqual([copy, copy])
})

test("a dossier that changed in both places waits for the person's choice of a version", async ({ page }) => {
  const both = [thing("dossier", briefId, "changedInBoth", { name: "Brief", localRevision: brief.revisionId, hostRevision: "30000000-0000-0000-0000-000000000002" })]
  const calls = await answerLocalCopy(page, {
    host: held, pc: { ...held, dossiers: [brief] },
    comparisons: [comparison({ index: copy, things: both })],
    dossierComparisons: [comparison({ index: copy, dossierId: briefId, things: both, plan: "plan-mine", wouldSend: [{ ...step("dossier", briefId), name: "Brief" }] })],
    fetches: [transfer({ index: copy, dossierId: briefId, steps: [{ ...step("dossier", briefId), name: "Brief" }] })],
    publishes: [transfer({ index: copy, dossierId: briefId, steps: [{ ...step("dossier", briefId), name: "Brief" }] })],
  })
  await page.goto(localPage)
  const app = page.frameLocator("iframe[title=Epic]")
  const attention = notice(app).getByRole("list", { name: "Needs your attention" })
  await expect(attention).toContainText("The other one stays readable as an earlier revision.")

  await attention.getByRole("button", { name: "Take the version of the host" }).click()
  const taking = app.getByRole("dialog", { name: "Take the version of the host for Brief" })
  await expect(taking).toContainText("Your version stays readable as an earlier revision.")
  expect(await calls("index_local_copy_fetch")).toEqual([])
  await taking.getByRole("button", { name: "Take the version of the host" }).click()
  await expect(taking.getByRole("region", { name: "Brought to this PC" })).toContainText("Brief")
  expect(await calls("index_local_copy_fetch")).toEqual([{ ...copy, dossierId: briefId, takeHost: true }])
  await taking.getByRole("button", { name: "Close" }).first().click()

  await attention.getByRole("button", { name: "Publish mine" }).click()
  const mine = app.getByRole("dialog", { name: "Publish your version of Brief" })
  await mine.getByRole("button", { name: "Publish", exact: true }).click()
  await expect(mine.getByRole("region", { name: "Sent" })).toContainText("Brief")
  expect((await calls("index_local_copy_compare")).filter(args => args.dossierId)).toEqual([{ ...copy, dossierId: briefId, publishMine: true }])
  expect(await calls("index_local_copy_publish")).toEqual([{ plan: "plan-mine" }])
})

test("two dossiers with one title that changed in both places each have a choice of their own", async ({ page }) => {
  const otherId = "20000000-0000-0000-0000-000000000002"
  const both = [briefId, otherId].map(id => thing("dossier", id, "changedInBoth", { name: "Brief", localRevision: brief.revisionId, hostRevision: "30000000-0000-0000-0000-000000000002" }))
  const calls = await answerLocalCopy(page, {
    host: held, pc: { ...held, dossiers: [brief, { ...brief, id: otherId }] },
    comparisons: [comparison({ index: copy, things: both })],
    fetches: [transfer({ index: copy, dossierId: otherId, steps: [{ ...step("dossier", otherId), name: "Brief" }] })],
  })
  await page.goto(localPage)
  const app = page.frameLocator("iframe[title=Epic]")
  const rows = notice(app).getByRole("list", { name: "Needs your attention" }).getByRole("listitem")
  await expect(rows).toHaveCount(2)
  await expect(rows.first()).toContainText(`Brief (${briefId})`)

  const other = rows.filter({ hasText: otherId })
  await expect(other.getByRole("button", { name: "Publish mine" })).toHaveAccessibleDescription(`Dossier Brief (${otherId})`)
  await other.getByRole("button", { name: "Take the version of the host" }).click()
  const dialog = app.getByRole("dialog", { name: `Take the version of the host for Brief (${otherId})` })
  await dialog.getByRole("button", { name: "Take the version of the host" }).click()
  await expect(dialog.getByRole("region", { name: "Brought to this PC" })).toContainText("Brief")
  expect(await calls("index_local_copy_fetch")).toEqual([{ ...copy, dossierId: otherId, takeHost: true }])
})

test("a document that clashes shows its note on the Sources page and offers no choice", async ({ page }) => {
  const note = "The host holds another Notes.md in Evidence."
  const folder = { id: "folder-1", workspaceId: guide.workspaceId, indexKey: guide.shortKey, name: "Evidence" }
  const notes = { id: "7k3m9q2d", folderId: folder.id, title: "Notes", description: "", originalFileName: "Notes.md" }
  await answerLocalCopy(page, {
    host: held, pc: { ...held, sources: { folders: [folder], documents: [notes] } },
    comparisons: [comparison({ index: copy, things: [thing("document", notes.id, "clash", { name: "Notes.md", folder: "Evidence", note })] })],
  })
  await page.goto(localPage + encodeURIComponent("/sources"))
  const app = page.frameLocator("iframe[title=Epic]")
  const row = app.getByRole("navigation", { name: "Source folders and documents" }).getByRole("button", { name: /^Notes\.md/ })
  await expect(row).toHaveAccessibleName(/Clashes with the host/)
  const attention = notice(app).getByRole("list", { name: "Needs your attention" })
  await expect(attention).toContainText(note)
  await expect(attention).toContainText("You can upload the text again under another filename.")
  await expect(attention.getByRole("button")).toHaveCount(0)
})

test("an index on this PC stays in use when the comparison fails, and shows nothing of a host that does not exist", async ({ page }) => {
  await answerLocalCopy(page, {
    host: held, pc: { ...held, dossiers: [brief] },
    comparisons: [{ refused: "The host says that this index is not connected to a host group." }, { refused: "There is no host.", member: "connection" }],
  })
  await page.goto(localPage)
  const app = page.frameLocator("iframe[title=Epic]")
  await expect(notice(app)).toContainText("Could not compare with the host. The host says that this index is not connected to a host group.")
  await expect(app.getByRole("button", { name: /^Brief/ })).toBeEnabled()

  await notice(app).getByRole("button", { name: "Compare with the host again" }).click()
  await expect(notice(app)).toHaveCount(0)
  await expect(app.getByRole("button", { name: "Publish", exact: true })).toHaveCount(0)
  await expect(app.getByRole("button", { name: /^Brief/ })).toBeEnabled()
})
