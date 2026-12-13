import { expect, type Page } from "@playwright/test"
import { test } from "./fixtures/test"
import type { DossierDraft, DossierRead } from "../../src/features/index/dossier-model"

// Records the tools the app calls through the test host, in order.
async function recordToolCalls(page: Page) {
  await page.addInitScript(() => {
    if (window !== window.top) return
    const calls: string[] = []
    Object.assign(window, { toolCalls: calls })
    window.addEventListener("message", event => {
      const data = event.data as { method?: string; params?: { name?: string } } | undefined
      if (data?.method === "tools/call") calls.push(String(data.params?.name))
    })
  })
  return (name: string) => page.evaluate(tool => (window as unknown as { toolCalls: string[] }).toolCalls
    .filter(call => call === tool).length, name)
}

async function answerTools(page: Page, replies: Record<string, unknown>) {
  await page.addInitScript(config => {
    if (window !== window.top) return
    window.addEventListener("message", event => {
      const request = event.data as { jsonrpc?: string; id?: number; method?: string; params?: { name?: string; arguments?: Record<string, unknown> } }
      const name = request.params?.name
      if (request.jsonrpc !== "2.0" || request.method !== "tools/call" || !name || !Object.hasOwn(config, name)) return
      event.stopImmediatePropagation()
      if (typeof request.params?.arguments?.workspaceId === "string")
        document.body.dataset.scopedWorkspaceRead = request.params.arguments.workspaceId
      ;(event.source as Window).postMessage({ jsonrpc: "2.0", id: request.id, result: { content: [], structuredContent: config[name] } }, { targetOrigin: location.origin })
    }, true)
  }, replies)
}

type HostLog = {
  saves: { workspaceId: string; shortKey: string; title: string }[]
  savedReads: { workspaceId: string; shortKey: string; revisionId: string | null }[]
  uploads: { fileName: string; workspaceId: string }[]
}

// Retains the saved dossier for later reads and holds the upload of Held.md until release().
async function interceptDossierWrites(page: Page) {
  await page.addInitScript(() => {
    if (window !== window.top) return
    const log: HostLog = { saves: [], savedReads: [], uploads: [] }
    const held: MessageEvent[] = []
    let saved: { workspaceId: string; shortKey: string; view: DossierRead } | undefined
    let released = false
    const replayed = new WeakSet<MessageEvent>()
    Object.assign(window, {
      hostLog: log,
      releaseHeld() {
        released = true
        for (const event of held.splice(0)) {
          const copy = new MessageEvent("message", { data: event.data, source: event.source, origin: event.origin })
          replayed.add(copy)
          window.dispatchEvent(copy)
        }
      },
    })
    window.addEventListener("message", event => {
      const data = event.data as { jsonrpc?: string; id?: number; method?: string; params?: { name?: string; arguments?: Record<string, unknown> } }
      if (data?.jsonrpc !== "2.0" || data.method !== "tools/call" || replayed.has(event)) return
      const args = data.params?.arguments ?? {}
      if (data.params?.name === "index_dossier_upload") {
        log.uploads.push({ fileName: String(args.fileName), workspaceId: String(args.workspaceId) })
        if (args.fileName === "Held.md" && !released) {
          event.stopImmediatePropagation()
          held.push(event)
        }
      }
      if (data.params?.name === "index_dossier_save") {
        event.stopImmediatePropagation()
        const draft = args.draft as DossierDraft
        const workspaceId = String(args.workspaceId)
        const shortKey = String(args.shortKey)
        const dossier = { id: draft.dossierId, revisionId: draft.revisionId, title: draft.title, description: draft.description }
        saved = { workspaceId, shortKey, view: { dossier, executiveSummary: draft.executiveSummary,
          mainPage: { ...draft.mainPage, revisionId: draft.revisionId, statements: [] }, subpages: [], sources: [] } }
        log.saves.push({ workspaceId, shortKey, title: draft.title })
        ;(event.source as Window).postMessage({ jsonrpc: "2.0", id: data.id, result: { content: [], structuredContent: dossier } }, { targetOrigin: location.origin })
      }
      if (data.params?.name === "index_dossier_read" && saved && args.dossierId === saved.view.dossier.id
        && args.workspaceId === saved.workspaceId && args.shortKey === saved.shortKey) {
        event.stopImmediatePropagation()
        log.savedReads.push({ workspaceId: saved.workspaceId, shortKey: saved.shortKey,
          revisionId: typeof args.revisionId === "string" ? args.revisionId : null })
        ;(event.source as Window).postMessage({ jsonrpc: "2.0", id: data.id, result: { content: [], structuredContent: saved.view } }, { targetOrigin: location.origin })
      }
    }, true)
  })
  return {
    log: () => page.evaluate(() => (window as unknown as { hostLog: HostLog }).hostLog),
    release: () => page.evaluate(() => (window as unknown as { releaseHeld: () => void }).releaseHeld()),
  }
}

async function dropFiles(page: Page, names: string[]) {
  const zone = page.frameLocator("iframe[title=Epic]").getByRole("button", { name: /Drop Markdown files here or click to browse/ })
  const files = await zone.evaluateHandle((element, fileNames) => {
    const transfer = new (element.ownerDocument.defaultView as Window & typeof globalThis).DataTransfer()
    for (const name of fileNames) transfer.items.add(new File(["# " + name], name))
    return transfer
  }, names)
  await zone.dispatchEvent("drop", { dataTransfer: files })
}

function appHash(page: Page) {
  return () => page.frameLocator("iframe[title=Epic]").locator("body").evaluate(body => body.ownerDocument.location.hash)
}

test("a failed dossier source lookup offers retry while the dossier stays readable", async ({ page }) => {
  await page.goto("/epic-app.html?guide&dossier&initial=research&failedDossierSources")
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("button", { name: "Guide", exact: true }).click()
  await app.getByRole("button", { name: /Research brief/ }).click()

  await expect(app.getByRole("heading", { name: "Research brief" })).toHaveCount(1)
  await expect(app.getByRole("alert")).toContainText("Index sources are temporarily unavailable")
  await page.evaluate(() => { document.body.dataset.allowDossierSources = "true" })
  await app.getByRole("button", { name: "Retry sources" }).click()
  await expect(app.getByRole("alert")).toHaveCount(0)
  await expect(app.getByRole("button", { name: /Drop Markdown files here or click to browse/ })).toBeVisible()
})

test("an Index navigation that changes the route reads each dossier list once", async ({ page }) => {
  const calls = await recordToolCalls(page)
  await page.goto("/epic-app.html?guide&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  const rail = app.getByRole("navigation", { name: "Indexes", exact: true })
  const settled = async () => {
    await expect(app.getByText("0 dossiers")).toBeVisible()
    return calls("index_dossier_list")
  }
  const start = await settled()

  // The hash stays #/index, so this click shows what one panel mount reads.
  await rail.getByRole("button", { name: "Dashboard", exact: true }).click()
  const dashboard = await settled()
  const mount = dashboard - start
  expect(mount).toBeGreaterThan(0)

  await rail.getByRole("button", { name: "Guide", exact: true }).click()
  await expect.poll(appHash(page)).toBe("#/index/workspace-1/GUIDE")
  const guide = await settled()
  expect(guide - dashboard).toBe(mount)

  await rail.getByRole("button", { name: "Dashboard", exact: true }).click()
  await expect.poll(appHash(page)).toBe("#/index")
  expect(await settled() - guide).toBe(mount)
})

test("Refresh Index keeps focus while recovering the catalog and its first dossier list", {
  tag: "@requirement:epic-shell-browser-index-refresh",
}, async ({ page }) => {
  const calls = await recordToolCalls(page)
  await page.goto("/epic-app.html?guide&initial=research&failFirstIndexCatalog")
  const app = page.frameLocator("iframe[title=Epic]")
  const refresh = app.getByRole("button", { name: "Refresh Index", exact: true })
  await expect(app.getByRole("alert")).toHaveText("Index is temporarily unavailable.")
  const dossierReads = await calls("index_dossier_list")
  await page.evaluate(() => {
    window.dispatchEvent(new Event("hold-dossier-list"))
    window.dispatchEvent(new Event("restore-index-catalog"))
  })
  await refresh.press("Enter")
  await expect(app.getByRole("navigation", { name: "Indexes", exact: true }).getByRole("button", { name: "Guide" })).toBeVisible()
  await expect(refresh).toBeFocused()
  await expect(refresh).toHaveAttribute("aria-busy", "true")
  await expect(app.getByRole("status").filter({ hasText: "Refreshing Index…" })).toHaveCount(1)
  await expect.poll(() => calls("index_dossier_list")).toBe(dossierReads + 1)
  await page.evaluate(() => window.dispatchEvent(new Event("release-dossier-list")))
  await expect(app.getByText("0 dossiers")).toBeVisible()
  await expect(refresh).toHaveAttribute("aria-busy", "false")
  await expect(refresh).toBeFocused()
  await expect(app.getByRole("alert")).toHaveCount(0)
  expect(await calls("index_dossier_list")).toBe(dossierReads + 1)
})

test("Refresh Index retries the visible dossier lists when the catalog fails", {
  tag: "@requirement:epic-shell-browser-index-refresh",
}, async ({ page }) => {
  const calls = await recordToolCalls(page)
  await page.goto("/epic-app.html?guide&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  const refresh = app.getByRole("button", { name: "Refresh Index", exact: true })
  await expect(app.getByText("0 dossiers")).toBeVisible()
  const catalogReads = await calls("index_catalog")
  const dossierReads = await calls("index_dossier_list")
  await page.evaluate(() => {
    window.dispatchEvent(new Event("hold-dossier-list"))
    window.dispatchEvent(new Event("fail-index-catalog"))
  })
  await refresh.press("Enter")
  await expect(app.getByRole("alert")).toHaveText("Index is temporarily unavailable.")
  await expect(app.getByText("0 dossiers")).toBeVisible()
  await expect.poll(() => calls("index_dossier_list")).toBe(dossierReads + 1)
  await expect(refresh).toHaveAttribute("aria-busy", "true")
  await page.evaluate(() => window.dispatchEvent(new Event("release-dossier-list")))
  await expect(refresh).toHaveAttribute("aria-busy", "false")
  await expect(refresh).toBeFocused()
  expect(await calls("index_catalog")).toBe(catalogReads + 1)
  expect(await calls("index_dossier_list")).toBe(dossierReads + 1)
})

test("Refresh Index reloads dossier lists and Sources in place", { tag: "@requirement:epic-shell-browser-index-refresh" }, async ({ page }) => {
  const calls = await recordToolCalls(page)
  await page.goto("/epic-app.html?guide&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  const hash = appHash(page)
  const refresh = app.getByRole("button", { name: "Refresh Index", exact: true })

  await expect(app.getByText("0 dossiers")).toBeVisible()
  const catalogReads = await calls("index_catalog")
  const dossierReads = await calls("index_dossier_list")
  await app.getByRole("searchbox", { name: "Search dossiers" }).fill("quarterly")
  await refresh.click()
  await expect.poll(() => calls("index_catalog")).toBe(catalogReads + 1)
  await expect.poll(() => calls("index_dossier_list")).toBe(dossierReads + 1)
  await expect(app.getByRole("searchbox", { name: "Search dossiers" })).toHaveValue("quarterly")
  await expect.poll(hash).toBe("#/index")

  await app.getByRole("navigation", { name: "Indexes", exact: true }).getByRole("button", { name: "Guide" }).click()
  await expect.poll(hash).toBe("#/index/workspace-1/GUIDE")
  await expect(refresh).toBeVisible()
  await app.getByRole("button", { name: "Sources", exact: true }).click()
  await expect(app.getByRole("heading", { name: "Sources", exact: true })).toBeVisible()
  await expect(app.getByText("Create a folder to start uploading Markdown.")).toBeVisible()
  const sourceReads = await calls("index_sources")
  await refresh.click()
  await expect.poll(() => calls("index_sources")).toBe(sourceReads + 1)
  await expect.poll(hash).toBe("#/index/workspace-1/GUIDE/sources")
})

test("Refresh Index stays busy and keeps focus until the dossier lists have reloaded", { tag: "@requirement:epic-shell-browser-index-refresh" }, async ({ page }) => {
  const calls = await recordToolCalls(page)
  await page.goto("/epic-app.html?guide&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  const refresh = app.getByRole("button", { name: "Refresh Index", exact: true })
  await expect(app.getByText("0 dossiers")).toBeVisible()
  const dossierReads = await calls("index_dossier_list")
  await page.evaluate(() => window.dispatchEvent(new Event("hold-dossier-list")))

  await refresh.press("Enter")

  // The catalog has answered once the dossier lists are read again; the refresh is still running then.
  await expect.poll(() => calls("index_dossier_list")).toBe(dossierReads + 1)
  await expect(refresh).toHaveAttribute("aria-busy", "true")
  await expect(app.getByRole("status")).toHaveText("Refreshing Index…")
  await expect(refresh).toBeFocused()
  await page.evaluate(() => window.dispatchEvent(new Event("release-dossier-list")))
  await expect(refresh).toHaveAttribute("aria-busy", "false")
  await expect(app.getByRole("status")).toHaveCount(0)
  await expect(refresh).toBeFocused()
})

test("Refresh Index reloads the open source document", { tag: "@requirement:epic-shell-browser-index-refresh" }, async ({ page }) => {
  const calls = await recordToolCalls(page)
  await page.goto("/epic-app.html?guide&initial=research&storedIndexSource")
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("button", { name: "Sources", exact: true }).click()
  const evidence = app.getByRole("button", { name: "Evidence.md", exact: true })
  await expect(evidence).toBeVisible()
  const sourceReads = await calls("index_sources")
  await evidence.click()
  await expect(app.getByText("Uploaded evidence", { exact: true })).toBeVisible()
  expect(await calls("index_sources")).toBe(sourceReads)
  const readCount = await calls("index_document_read")
  const hash = appHash(page)
  const openDocument = await hash()

  await app.getByRole("button", { name: "Refresh Index", exact: true }).click()
  await expect.poll(() => calls("index_document_read")).toBe(readCount + 1)
  expect(await calls("index_sources")).toBe(sourceReads + 1)
  await expect.poll(hash).toBe(openDocument)
  await expect(app.getByText("Uploaded evidence", { exact: true })).toBeVisible()
})

type StorageCatalog = { workspaces: { id: string; code: string; name: string }[]; indexes: { workspaceId: string; shortKey: string; title: string; description: string }[] }

// Answers the Index reads of the local storage with an index of this PC, and records which storage each read named.
// With a catalog for the host, every other read is answered with it; without one the test host answers them.
async function answerLocalStorage(page: Page, host?: StorageCatalog) {
  await page.addInitScript(hostCatalog => {
    if (window !== window.top) return
    const reads: string[] = []
    Object.assign(window, { storageReads: reads })
    const local: StorageCatalog = {
      workspaces: [{ id: "workspace-1", code: "RSH", name: "Research" }],
      indexes: [{ workspaceId: "workspace-1", shortKey: "notes", title: "Own notes", description: "" }],
    }
    window.addEventListener("message", event => {
      const request = event.data as { jsonrpc?: string; id?: number; method?: string; params?: { name?: string; arguments?: Record<string, unknown> } }
      const name = request?.params?.name
      if (request?.jsonrpc !== "2.0" || request.method !== "tools/call" || !name?.startsWith("index_")) return
      const storage = request.params?.arguments?.storage
      reads.push(name + ":" + (typeof storage === "string" ? storage : "own"))
      const catalog = storage === "local" ? local : hostCatalog
      if (!catalog) return
      event.stopImmediatePropagation()
      const structuredContent = name === "index_catalog" ? catalog
        : name === "index_dossier_list" ? { dossiers: [] } : { folders: [], documents: [] }
      ;(event.source as Window).postMessage({ jsonrpc: "2.0", id: request.id, result: { content: [], structuredContent } }, { targetOrigin: location.origin })
    }, true)
  }, host)
  return () => page.evaluate(() => (window as unknown as { storageReads: string[] }).storageReads)
}

test("a connected installation shows the indexes of the host and the local ones on pages of their own", async ({ page }) => {
  const reads = await answerLocalStorage(page)
  await page.goto("/epic-app.html?guide&connected&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  const hash = appHash(page)
  const pages = app.getByRole("navigation", { name: "Epic pages" })
  const rail = app.getByRole("navigation", { name: "Indexes", exact: true })

  // The launch opens the indexes of the host, and each of its reads names the connected storage.
  await expect(pages.getByRole("link")).toHaveText(["Connected indexes", "Local indexes"])
  await expect(pages.getByRole("link", { name: "Connected indexes" })).toHaveAttribute("aria-current", "page")
  await expect(rail.getByRole("button", { name: "Guide", exact: true })).toBeVisible()
  expect((await reads()).length).toBeGreaterThan(0)
  expect((await reads()).filter(read => !read.endsWith(":connected"))).toEqual([])

  await pages.getByRole("link", { name: "Local indexes" }).click()
  await expect.poll(hash).toBe("#/index/local")
  await expect(pages.getByRole("link", { name: "Local indexes" })).toHaveAttribute("aria-current", "page")
  await expect(pages.getByRole("link", { name: "Connected indexes" })).not.toHaveAttribute("aria-current", "page")
  await expect(rail.getByRole("button", { name: "Own notes", exact: true })).toBeVisible()
  await expect(rail.getByRole("button", { name: "Guide", exact: true })).toHaveCount(0)

  // An index of the local storage keeps its storage in the address, and so do its sources.
  await rail.getByRole("button", { name: "Own notes", exact: true }).click()
  await expect.poll(hash).toBe("#/index/local/workspace-1/notes")
  await app.getByRole("button", { name: "Sources", exact: true }).click()
  await expect.poll(hash).toBe("#/index/local/workspace-1/notes/sources")
  await expect(pages.getByRole("link", { name: "Local indexes" })).toHaveAttribute("aria-current", "page")
  const local = (await reads()).filter(read => read.endsWith(":local")).map(read => read.split(":")[0])
  expect(new Set(local)).toEqual(new Set(["index_catalog", "index_dossier_list", "index_sources"]))

  await pages.getByRole("link", { name: "Connected indexes" }).click()
  await expect.poll(hash).toBe("#/index")
  await expect(rail.getByRole("button", { name: "Guide", exact: true })).toBeVisible()
  await expect(rail.getByRole("button", { name: "Own notes", exact: true })).toHaveCount(0)
})

test("the Connected indexes page starts at a workspace of the host when the host does not have the one selected on this PC", async ({ page }) => {
  await answerLocalStorage(page, {
    workspaces: [{ id: "host-1", code: "SHR", name: "Shared team" }, { id: "host-2", code: "PRT", name: "Partners" }],
    indexes: [{ workspaceId: "host-1", shortKey: "handbook", title: "Handbook", description: "" }],
  })
  // The launch selects Research, a workspace of this PC that the host does not know.
  await page.goto("/epic-app.html?guide&connected&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  const pages = app.getByRole("navigation", { name: "Epic pages" })
  const rail = app.getByRole("navigation", { name: "Indexes", exact: true })
  const picker = app.getByRole("combobox", { name: "Switch workspace" })

  await expect(rail.getByRole("button", { name: "Handbook", exact: true })).toBeVisible()
  await expect(picker).toHaveText("Shared team")
  await expect(app.getByText("The requested workspace is unavailable.")).toHaveCount(0)

  // The Local indexes page follows the selection of this PC.
  await pages.getByRole("link", { name: "Local indexes" }).click()
  await expect(rail.getByRole("button", { name: "Own notes", exact: true })).toBeVisible()
  await expect(picker).toHaveText("Research")

  await pages.getByRole("link", { name: "Connected indexes" }).click()
  await expect(rail.getByRole("button", { name: "Handbook", exact: true })).toBeVisible()
  await expect(picker).toHaveText("Shared team")
})

test("an installation without a host has no Connected indexes and Local indexes entries", async ({ page }) => {
  const reads = await answerLocalStorage(page)
  await page.goto("/epic-app.html?guide&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")

  await expect(app.getByRole("navigation", { name: "Indexes", exact: true }).getByRole("button", { name: "Guide", exact: true })).toBeVisible()
  await expect(app.getByRole("navigation", { name: "Epic pages" })).toHaveCount(0)
  expect((await reads()).filter(read => !read.endsWith(":own"))).toEqual([])
})

test("Back to an index of the previous workspace keeps the selected workspace and finds no index", async ({ page }) => {
  await page.goto("/epic-app.html?guide&collisionIndex&dossier&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  const hash = appHash(page)
  const picker = app.getByRole("combobox", { name: "Switch workspace" })
  await expect(picker).toHaveText("Research")
  await app.getByRole("button", { name: "Guide", exact: true }).click()
  await expect.poll(hash).toBe("#/index/workspace-1/GUIDE")
  await app.getByRole("button", { name: "Sources", exact: true }).click()
  await expect.poll(hash).toBe("#/index/workspace-1/GUIDE/sources")
  await picker.click()
  await app.getByRole("option", { name: "Operations" }).click()
  await expect(app.getByRole("button", { name: "Operations guide" })).toBeVisible()

  await app.locator("body").evaluate(body => body.ownerDocument.defaultView?.history.back())
  await expect.poll(hash).toBe("#/index/workspace-1/GUIDE")
  await expect(picker).toHaveText("Operations")
  await expect(app.getByRole("heading", { name: "Index not found" })).toBeVisible()
  await expect(app.getByRole("region", { name: "Research dossiers" })).toHaveCount(0)
  await expect(app.getByRole("button", { name: "Create dossier" })).toHaveCount(0)
})

test("Back during a dossier draft waits for Save and then shows the saved dossier, and Epic home asks first", async ({ page }) => {
  const host = await interceptDossierWrites(page)
  await page.goto("/epic-app.html?guide&dossier&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  const hash = appHash(page)
  await app.getByRole("button", { name: "Guide", exact: true }).click()
  await expect.poll(hash).toBe("#/index/workspace-1/GUIDE")
  await app.getByRole("button", { name: "Create dossier" }).click()
  await app.getByLabel("Dossier title").fill("Saved after home")
  await app.getByRole("link", { name: "Epic home", exact: true }).click()
  const guard = app.getByRole("dialog", { name: "Discard drafts?" })
  await guard.getByRole("button", { name: "Keep drafts" }).click()
  expect(await hash()).toBe("#/index/workspace-1/GUIDE")
  await app.locator("body").evaluate(body => body.ownerDocument.defaultView?.history.back())
  await expect.poll(hash).toBe("#/index")
  await expect(app.getByLabel("Dossier title")).toHaveValue("Saved after home")

  await app.getByLabel("Executive summary").fill("Summary")
  await app.getByLabel("Page title").first().fill("Overview")
  await app.getByRole("button", { name: "Save dossier" }).click()
  await expect.poll(async () => (await host.log()).saves).toEqual([{ workspaceId: "workspace-1", shortKey: "GUIDE", title: "Saved after home" }])
  await expect.poll(async () => (await host.log()).savedReads).toEqual([{ workspaceId: "workspace-1", shortKey: "GUIDE", revisionId: null }])
  await expect(app.getByRole("heading", { name: "Saved after home", exact: true })).toBeVisible()
  await expect(app.getByRole("button", { name: "Edit dossier" })).toBeVisible()
  await expect(app.getByRole("button", { name: "Dashboard", exact: true })).toHaveCount(0)
  expect(await hash()).toBe("#/index")
  await app.getByRole("link", { name: "Epic home", exact: true }).click()
  await expect(app.getByRole("button", { name: "Dashboard", exact: true })).toBeVisible()
})

test("Discard drafts on a workspace switch stops a dossier batch before its next file", async ({ page }) => {
  const host = await interceptDossierWrites(page)
  await page.goto("/epic-app.html?guide&dossier&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("button", { name: "Research brief", exact: true }).click()
  await dropFiles(page, ["First.md", "Held.md", "Last.md"])
  const sent = async () => (await host.log()).uploads.map(upload => upload.fileName)
  await expect.poll(sent).toEqual(["First.md", "Held.md"])

  const picker = app.getByRole("combobox", { name: "Switch workspace" })
  await picker.click()
  await app.getByRole("option", { name: "Operations" }).click()
  const guard = app.getByRole("dialog", { name: "Discard drafts?" })
  await expect(guard).toContainText("Index")
  await guard.getByRole("button", { name: "Discard drafts" }).click()
  await expect(picker).toHaveText("Operations")
  await app.locator("body").evaluate(body => {
    const frame = body.ownerDocument.defaultView!
    const onReply = (event: MessageEvent) => {
      if (!event.data?.result?.structuredContent?.revisionId) return
      frame.removeEventListener("message", onReply)
      frame.setTimeout(() => { body.dataset.heldUploadReply = "true" }, 0)
    }
    frame.addEventListener("message", onReply)
  })
  await host.release()
  await expect(app.locator("body")).toHaveAttribute("data-held-upload-reply", "true")
  expect(await sent()).toEqual(["First.md", "Held.md"])
})

test("an index-only host without a workspace catalog lets Index choose among the index_catalog workspaces", async ({ page }) => {
  const calls = await recordToolCalls(page)
  await page.goto("/epic-app.html?view=index&views=index,designer&guide&noCatalog")
  const app = page.frameLocator("iframe[title=Epic]")
  const hash = appHash(page)
  const create = app.getByRole("button", { name: "Create index" })
  await expect(create).toBeEnabled()
  expect(await calls("index_catalog")).toBeGreaterThan(0)
  await app.getByRole("button", { name: "Guide", exact: true }).click()
  await expect.poll(hash).toBe("#/index/workspace-1/GUIDE")
  await expect(app.getByRole("region", { name: "Research dossiers" })).toBeVisible()

  const workspaces = app.getByRole("combobox", { name: "Switch workspace" })
  await expect(workspaces).toHaveText("Research")
  await workspaces.click()
  await app.getByRole("option", { name: "Operations" }).click()
  await expect.poll(hash).toBe("#/index")
  await expect(app.getByText("This workspace has no indexes yet.")).toBeVisible()
  await create.click()
  const dialog = app.getByRole("dialog", { name: "Create index" })
  await expect(dialog.getByRole("combobox", { name: "Workspace" })).toHaveText("Operations (OPS)")
  await dialog.getByLabel("Short key").fill("ops")
  await dialog.getByLabel("Title").fill("Operations index")
  await dialog.getByRole("button", { name: "Create index" }).click()
  await expect(page.locator("html")).toHaveAttribute("data-saved-workspace", "workspace-2")
  await expect(app.getByRole("button", { name: "Operations index", exact: true })).toBeVisible()
})

test("a recently restored Workspace is a suggested Index owner", {
  tag: "@requirement:epic-shell-browser-recent-workspace",
}, async ({ page }) => {
  await page.addInitScript(() => {
    if (window === window.top) sessionStorage.setItem("fixture-recent-workspace", "workspace-2")
  })
  await page.goto("/epic-app.html?view=index&views=workspace,index&guide&twoWorkspaces&workspaceDetails&rememberWorkspace")
  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveText("Zulu")
  await app.getByRole("button", { name: "Create index", exact: true }).click()
  const dialog = app.getByRole("dialog", { name: "Create index" })
  const owner = dialog.getByRole("combobox", { name: "Workspace" })
  await expect(owner).toContainText("Zulu")
  await expect(owner).toBeEnabled()
  await owner.click()
  await app.getByRole("option", { name: /^Alpha/ }).click()
  await dialog.getByLabel("Short key").fill("alpha-2026")
  await dialog.getByLabel("Title").fill("Alpha index")
  await dialog.getByRole("button", { name: "Create index" }).click()
  await expect(page.locator("html")).toHaveAttribute("data-saved-workspace", "workspace-1")
  await expect(app.getByRole("button", { name: "Alpha index", exact: true })).toBeVisible()
  await expect(page.locator("body")).not.toHaveAttribute("data-context-links", /./)
})

for (const owner of ["Research", "Operations"] as const) {
  test("Index keeps " + owner + " as the owner after a successful creation", { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
    await page.goto("/epic-app.html?view=index&guide&noCatalog")
    const app = page.frameLocator("iframe")
    const create = app.getByRole("button", { name: "Create index", exact: true })
    await create.click()
    const dialog = app.getByRole("dialog", { name: "Create index" })
    const workspace = dialog.getByRole("combobox", { name: "Workspace" })
    await workspace.click()
    await app.getByRole("option", { name: new RegExp("^" + owner) }).click()
    await dialog.getByLabel("Short key").fill("created")
    await dialog.getByLabel("Title").fill("Created index")
    await dialog.getByRole("button", { name: "Create index" }).click()
    await expect(app.getByRole("button", { name: "Created index", exact: true })).toBeVisible()
    await expect(app.getByRole("dialog", { name: "Discard drafts?" })).toHaveCount(0)
    await create.click()
    await expect(workspace).toContainText(owner)
    await expect(workspace).toBeDisabled()
  })
}

test("a failed default Workspace launch still lets the caller open Index", async ({ page }) => {
  const calls = await recordToolCalls(page)
  await page.goto("/epic-app.html?view=workspace&views=workspace,index&noCatalog&deniedWorkspace")
  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("alert")).toHaveText("Workspace access is not authorized.")
  await app.getByRole("combobox", { name: "Epic module" }).selectOption("index")
  await expect(app.getByRole("button", { name: "Create index" })).toBeEnabled()
  expect(await calls("index_catalog")).toBeGreaterThan(0)
})

test("Index honors an explicit second workspace without the Workspace catalog", async ({ page }) => {
  await page.goto("/epic-app.html?view=index&noCatalog&guide&initial=zulu")
  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("combobox", { name: "Switch workspace" })).toHaveText("Operations")
  await expect(app.getByRole("button", { name: "Guide", exact: true })).toHaveCount(0)
})

for (const project of [false, true]) {
  test(`Index can browse outside the Workspace catalog without linking in ${project ? "a project" : "an empty installation"}`, async ({ page }) => {
    const calls = await recordToolCalls(page)
    await page.goto(`/epic-app.html?view=index&views=index,workspace&foreignIndex&guide${project ? "&projectContext" : ""}`)
    const app = page.frameLocator("iframe[title=Epic]")
    const picker = app.getByRole("combobox", { name: "Switch workspace" })
    const setDefault = app.getByRole("button", { name: "Set project default" })
    if (project) await expect(setDefault).toBeVisible()
    await picker.click()
    await app.getByRole("option", { name: "Operations" }).click()
    await expect(picker).toHaveText("Operations")
    await expect(setDefault).toHaveCount(0)
    expect(await calls("workspace_context_link_app")).toBe(0)
  })
}

test("Discard drafts stops an upload still preparing its bytes", async ({ page }) => {
  const host = await interceptDossierWrites(page)
  await page.goto("/epic-app.html?guide&dossier&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("button", { name: "Research brief", exact: true }).click()
  await app.locator("body").evaluate(body => {
    const frame = body.ownerDocument.defaultView as Window & typeof globalThis
    const read = frame.File.prototype.arrayBuffer
    frame.File.prototype.arrayBuffer = async function () {
      body.dataset.preparingUpload = "true"
      await new Promise<void>(resolve => frame.addEventListener("resume-prepare-upload", () => resolve(), { once: true }))
      const bytes = await read.call(this)
      frame.setTimeout(() => { body.dataset.finishedPreparingUpload = "true" }, 0)
      return bytes
    }
  })
  await dropFiles(page, ["Preparing.md"])
  await expect(app.locator("body")).toHaveAttribute("data-preparing-upload", "true")
  const picker = app.getByRole("combobox", { name: "Switch workspace" })
  await picker.click()
  await app.getByRole("option", { name: "Operations" }).click()
  await app.getByRole("button", { name: "Discard drafts" }).click()
  await expect(picker).toHaveText("Operations")
  await app.locator("body").evaluate(body => body.ownerDocument.defaultView?.dispatchEvent(new Event("resume-prepare-upload")))
  await expect(app.locator("body")).toHaveAttribute("data-finished-preparing-upload", "true")
  expect((await host.log()).uploads).toEqual([])
})

test("an Index reader Back to top link scrolls without changing the app route", async ({ page }) => {
  await page.goto("/epic-app.html?guide&dossier&readerTopLink&initial=research")
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("button", { name: "Research brief", exact: true }).click()
  const link = app.getByRole("link", { name: "Back to top" })
  await link.scrollIntoViewIfNeeded()
  const scrollTop = () => app.locator("body").evaluate(body => body.ownerDocument.defaultView?.scrollY)
  expect(await scrollTop()).toBeGreaterThan(0)
  const hash = await appHash(page)()
  await link.click()
  await expect.poll(scrollTop).toBe(0)
  expect(await appHash(page)()).toBe(hash)
})

test("creating an Index in the browsed owner keeps its failed dossier batch without a launch catalog", { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
  await page.goto("/epic-app.html?view=index&views=index,designer&guide&dossier&noCatalog")
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("button", { name: "Research brief", exact: true }).click()
  await dropFiles(page, ["Duplicate.md", "Still queued.md"])
  await expect(app.getByRole("button", { name: "Retry upload" })).toBeVisible()
  await app.getByRole("button", { name: "Guide", exact: true }).click()
  await app.getByRole("button", { name: "Create index" }).click()
  const dialog = app.getByRole("dialog", { name: "Create index" })
  await dialog.getByRole("combobox", { name: "Workspace" }).click()
  await app.getByRole("option", { name: "Research (RSH)" }).click()
  await dialog.getByLabel("Short key").fill("second")
  await dialog.getByLabel("Title").fill("Second index")
  await dialog.getByRole("button", { name: "Create index" }).click()
  await expect(app.getByRole("button", { name: "Second index", exact: true })).toBeVisible()
  await app.getByRole("button", { name: "Research brief", exact: true }).first().click()
  await expect(app.getByRole("button", { name: "Retry upload" })).toBeVisible()
  await expect(app.getByText("Still queued.md")).toBeVisible()
})

test("returning from Index browsing to a project default guards the draft without linking", { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
  const calls = await recordToolCalls(page)
  await page.goto("/epic-app.html?view=index&views=index,workspace&foreignIndex&guide&dossier&collisionIndex&projectContext&linked=research&projectDefault")
  const app = page.frameLocator("iframe[title=Epic]")
  const picker = app.getByRole("combobox", { name: "Switch workspace" })
  await expect(app.getByText("Project default", { exact: true })).toBeVisible()
  await picker.click()
  await app.getByRole("option", { name: "Operations", exact: true }).click()
  await app.getByRole("button", { name: "Create dossier" }).click()
  await app.getByLabel("Dossier title").fill("Workspace draft")
  await picker.click()
  await app.getByRole("option", { name: /Research/ }).click()
  const guard = app.getByRole("dialog", { name: "Discard drafts?" })
  await guard.getByRole("button", { name: "Keep drafts" }).click()
  await expect(app.getByLabel("Dossier title")).toHaveValue("Workspace draft")
  await picker.click()
  await app.getByRole("option", { name: /Research/ }).click()
  await guard.getByRole("button", { name: "Discard drafts" }).click()
  await expect(app.getByText("Project default", { exact: true })).toBeVisible()
  await expect(app.getByLabel("Dossier title")).toHaveCount(0)
  expect(await calls("workspace_context_link_app")).toBe(0)
})


test("an active dossier batch completes while Index is hidden", { tag: "@requirement:epic-shell-browser-draft-retention" }, async ({ page }) => {
  const host = await interceptDossierWrites(page)
  await page.goto("/epic-app.html?view=index&views=index,workspace&guide&dossier&initial=research&workspaceDetails")
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("button", { name: "Research brief", exact: true }).click()
  await dropFiles(page, ["Held.md", "Last.md"])
  const sent = async () => (await host.log()).uploads.map(upload => upload.fileName)
  await expect.poll(sent).toEqual(["Held.md"])
  const modules = app.getByRole("combobox", { name: "Epic module" })
  await modules.selectOption("workspace")
  await expect(app.getByRole("heading", { name: "Changes", exact: true })).toBeVisible()
  await host.release()
  await expect.poll(sent).toEqual(["Held.md", "Last.md"])
  await expect(modules).toHaveValue("workspace")
  await modules.selectOption("index")
  await expect(app.getByRole("list", { name: "Files to upload" })).toHaveCount(0)
})


test("when a chat unlinks without a project default, Index prompts for an owner", async ({ page }) => {
  await answerTools(page, { workspace_context_unlink: {
    workspaceId: null, source: null, context: { authority: "test", threadId: "thread-1", projectId: "project-1" },
  } })
  await page.goto("/epic-app.html?view=index&views=workspace,index&twoWorkspaces&linked=zulu&projectContext")
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("button", { name: "Use project default", exact: true }).click()
  await expect(app.getByText("Select a workspace.", { exact: true })).toBeVisible()
  await app.getByRole("button", { name: "Create index", exact: true }).click()
  const owner = app.getByRole("dialog", { name: "Create index" }).getByRole("combobox", { name: "Workspace" })
  await expect(owner).toHaveText("Choose a workspace")
  await expect(owner).toBeEnabled()
})

test("Designer discovery hydrates the selected workspace's repositories", { tag: "@requirement:designer-browser-module-navigation" }, async ({ page }) => {
  const discovered = { id: "discovered", code: "NEW", name: "Discovered workspace" }
  const workspace = { ...discovered, repositories: [{ id: "discovered-repo", name: "Discovered checkout" }] }
  await answerTools(page, {
    designer_workspace_list: { workspaces: [discovered, { id: "other", code: "OTHER", name: "Other workspace" }] },
    workspace_repositories_list: { folder: null, canWrite: false, canCheckout: false, untracked: [], operations: [],
      repositories: [{ ...workspace.repositories[0], checkoutName: "Discovered checkout", placement: "external",
        shortKey: null, state: "ready", canAdopt: false, canClone: false }] },
    workspace_open: { mode: "workspace", firstWorkspace: false, draftId: null,
      workspace, workspaces: [workspace], selectionSource: "explicit", reviewsAvailable: false, canLinkWorkspaces: true },
  })
  await page.goto("/epic-app.html?view=workspace&views=workspace,designer&workspaceEmpty")
  const app = page.frameLocator("iframe[title=Epic]")
  const modules = app.getByRole("combobox", { name: "Epic module" })
  await modules.selectOption("designer")
  await app.getByRole("button", { name: "Refresh workspaces" }).click()
  await app.getByRole("combobox", { name: "Switch workspace" }).click()
  await app.getByRole("option", { name: "Discovered workspace" }).click()
  await modules.selectOption("workspace")
  await expect(page.locator("body")).toHaveAttribute("data-scoped-workspace-read", discovered.id)
  await expect(app.getByRole("combobox", { name: "Repository", exact: true })).toHaveText("Discovered checkout")
})
