import { expect, type FrameLocator, type Page, type Request } from "@playwright/test"
import { test } from "./fixtures/test"

// Some clients show the app but run none of its calls. When the launch carries a host view, the app reads the
// connected indexes from the host itself and keeps following the host while it is in view. Here a route stands in for
// the host at https://host.example. Only that host lists the index "Host only", so a page that shows it read the host.

const origin = "https://host.example"
const ticket = "browser_ticket_0123456789"
const workspace = { id: "30000000-0000-0000-0000-000000000001", code: "RSH", name: "Research" }
const documentId = "40000000-0000-0000-0000-000000000001"
const entry = (shortKey: string, title: string) => ({ workspaceId: workspace.id, shortKey, title, description: "" })
const catalogPath = "/api/view/index/catalog?maxBytes=1048576"

/** Records the name of every tool call that the app sends to the client. */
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
  return () => page.evaluate(() => (window as unknown as { toolCalls: string[] }).toolCalls)
}

/**
 * The read-only view surface of a host, with one folder and one document for each index it lists. `hold` keeps the
 * answers to the next request for a part (by default the catalog) back until the returned function releases them; such
 * an answer holds what the host had when the request came. `fail` makes the host answer requests for a part, or for the
 * dossier list of one index, with a failure of its own. `refuse` makes it answer every later request with 401.
 */
async function routeHost(page: Page, { status: initial = 200 }: { status?: number } = {}) {
  let status = initial
  const indexes = [entry("host", "Host only")]
  const requests: { method: string; path: string; authorization?: string; request: Request }[] = []
  const held = new Map<string, Promise<void>>()
  const failures = new Map<string, { status: number; body?: unknown }>()
  let documentName = "host-notes.md"
  let waiting = 0
  const cors = { "Access-Control-Allow-Origin": "*", "Access-Control-Allow-Headers": "Authorization", "Access-Control-Allow-Methods": "GET" }
  await page.context().route(origin + "/**", async route => {
    const request = route.request()
    const url = new URL(request.url())
    if (request.method() === "OPTIONS") return route.fulfill({ status: 204, headers: cors })
    requests.push({ method: request.method(), path: url.pathname + url.search, authorization: await request.headerValue("authorization") ?? undefined, request })
    if (status !== 200) return route.fulfill({ status, headers: { ...cors, "Content-Length": "0" }, body: "" })
    const json = (body: unknown) => route.fulfill({ status: 200, headers: cors, contentType: "application/json", body: JSON.stringify(body) })
    const [, key, part, id] = /^\/api\/view\/index(?:\/[0-9a-f-]{36}\/([a-z0-9-]+))?\/(catalog|sources|dossiers|documents)(?:\/([^/]+))?$/
      .exec(url.pathname) ?? []
    const failure = failures.get(part === "dossiers" ? "dossiers/" + key : part ?? "")
    if (failure) return route.fulfill({ status: failure.status, headers: cors, contentType: "application/json",
      body: failure.body === undefined ? "" : JSON.stringify(failure.body) })
    const answer = part === "catalog" ? { workspaces: [workspace], indexes: [...indexes], next: null }
      : part === "sources" ? {
        folders: [{ id: "folder-" + key, workspaceId: workspace.id, indexKey: key, name: "Host folder" }],
        documents: [{ id: documentId, folderId: "folder-" + key, title: "Host notes", description: "", size: 20, originalFileName: documentName }],
        next: null,
      } : undefined
    const wait = held.get(part ?? "")
    held.delete(part ?? "")
    waiting++
    await wait
    waiting--
    if (answer) return json(answer)
    if (part === "dossiers") return json({ dossiers: [], next: null })
    if (part === "documents" && id === documentId)
      return route.fulfill({ status: 200, headers: cors, contentType: "text/markdown", body: "# Read from the host\n\nCurrent text." })
    return route.fulfill({ status: 404, headers: cors, contentType: "application/json",
      body: JSON.stringify({ code: "MOD104", failure: "NotFound", message: "Not on this host.", writeOutcome: null }) })
  })
  return {
    requests,
    /** The requests that the page did not cancel. In development React mounts twice and cancels the reads of the first mount. */
    answered: () => requests.filter(({ request }) => request.failure() === null),
    indexes,
    add: (shortKey: string, title: string) => { indexes.push(entry(shortKey, title)) },
    rename: (name: string) => { documentName = name },
    /** The number of answers that are held back. */
    waiting: () => waiting,
    hold(part = "catalog") {
      let release = () => {}
      held.set(part, new Promise(resolve => { release = resolve }))
      return () => { release() }
    },
    fail(part: string, status: number, body?: unknown) { failures.set(part, { status, body }) },
    heal(part: string) { failures.delete(part) },
    refuse() { status = 401 },
    /** The paths of the dossier-list requests that the page did not cancel. */
    lists: () => requests.filter(({ request, path }) => request.failure() === null && path.includes("/dossiers")).map(({ path }) => path),
  }
}

const rail = (app: FrameLocator) => app.getByRole("navigation", { name: "Indexes", exact: true })

/** The requests of one background re-read of the dashboard: the catalog, then the dossier list of every index it shows. */
const rereadOf = (shortKeys: string[]) => [catalogPath,
  ...shortKeys.map(key => `/api/view/index/${workspace.id}/${key}/dossiers?maxBytes=1048576`).sort()]
const pathsAfter = (host: Awaited<ReturnType<typeof routeHost>>, start: number) => {
  const paths = host.requests.slice(start).map(request => request.path)
  return [paths[0], ...paths.slice(1).sort()]
}

test("a client without server tools reads the Connected indexes from the host and keeps them current", { tag: "@requirement:epic-shell-browser-host-reads" }, async ({ page }) => {
  const toolCalls = await recordToolCalls(page)
  const host = await routeHost(page)
  await page.clock.install({ time: new Date("2026-12-15T10:30:00Z") })

  await page.goto("/epic-app.html?guide&connected&noServerTools&launchAnswers&hostView&initial=research")

  const app = page.frameLocator("iframe[title=Epic]")
  await expect(rail(app).getByRole("button", { name: "Host only", exact: true })).toBeVisible()
  await expect(rail(app).getByRole("button", { name: "Launch brief", exact: true })).toHaveCount(0)
  await expect(app.getByRole("region", { name: "Host only", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()
  const notice = app.getByRole("status").filter({ hasText: "This client does not offer Epic its tools." })
  await expect(notice).toContainText("Epic reads connected indexes from the host itself.")
  await expect(notice).toContainText("Local indexes show what Epic read at")
  await expect(notice).toContainText("Changes need a request in the chat.")
  await expect(notice.locator("time")).toHaveAttribute("datetime", "2026-12-15T10:00:00+00:00")
  expect(host.requests.every(request => request.method === "GET" && request.authorization === "EpicView " + ticket)).toBe(true)
  expect(host.requests.map(request => request.path)).toContain(catalogPath)

  // Opening the index shows its sources and its documents as the host has them.
  await rail(app).getByRole("button", { name: "Host only", exact: true }).click()
  await app.getByRole("button", { name: "Sources", exact: true }).click()
  const sources = app.getByRole("navigation", { name: "Source folders and documents" })
  await expect(sources.getByRole("button", { name: "Host folder" })).toBeVisible()
  await sources.getByRole("button", { name: "host-notes.md" }).click()
  await expect(app.getByRole("heading", { name: "Read from the host" })).toBeVisible()
  await expect(app.getByText("Current text.")).toBeVisible()

  // Refresh reads the host again.
  await rail(app).getByRole("button", { name: "Dashboard" }).click()
  host.add("added", "Added before refresh")
  await app.getByRole("button", { name: "Refresh Index" }).click()
  await expect(rail(app).getByRole("button", { name: "Added before refresh", exact: true })).toBeVisible()
  await expect(app.getByRole("region", { name: "Added before refresh", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()

  // A minute after opening the dashboard reads the host again by itself. While it waits for the host it keeps what it
  // shows, with no placeholder, and the re-read asks for the catalog and the dossier list of each index it shows.
  host.add("later", "Added a minute later")
  const release = host.hold()
  const beforeTick = host.requests.length
  await page.clock.runFor(30_000)
  expect(host.requests.length).toBe(beforeTick)
  await page.clock.runFor(31_000)
  await expect.poll(() => host.requests.length).toBe(beforeTick + 1)
  await expect(rail(app).getByRole("button", { name: "Host only", exact: true })).toBeVisible()
  await expect(app.getByText("Loading Index…")).toHaveCount(0)
  await expect(app.getByText("Loading dossiers…")).toHaveCount(0)
  await expect(rail(app).getByRole("button", { name: "Added a minute later", exact: true })).toHaveCount(0)
  release()
  await expect(rail(app).getByRole("button", { name: "Added a minute later", exact: true })).toBeVisible()
  await expect(app.getByRole("region", { name: "Added a minute later", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()
  expect(pathsAfter(host, beforeTick)).toEqual(rereadOf(["host", "added", "later"]))

  // Coming back to the window within 30 seconds of that re-read reads nothing; later it reads the host again.
  host.add("focus", "Added before focus")
  const beforeFocus = host.requests.length
  const focus = () => app.locator("body").evaluate(body => body.ownerDocument.defaultView?.dispatchEvent(new Event("focus")))
  await focus()
  await page.clock.runFor(1_000)
  expect(host.requests.length).toBe(beforeFocus)
  await page.clock.runFor(30_000)
  await focus()
  await expect(rail(app).getByRole("button", { name: "Added before focus", exact: true })).toBeVisible()
  await expect(app.getByRole("region", { name: "Added before focus", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()
  expect(pathsAfter(host, beforeFocus)).toEqual(rereadOf(["host", "added", "later", "focus"]))

  expect(await toolCalls()).toEqual([])
})

// 401: the ticket is unknown or ended. 403 without a body: the ticket is valid, but its person is no longer admitted.
for (const { status, refusal } of [{ status: 401, refusal: "refuses the ticket" }, { status: 403, refusal: "no longer admits the person" }])
test(`a client without server tools shows that Epic's access to the host has ended when the host ${refusal}`, { tag: "@requirement:epic-shell-browser-host-reads" }, async ({ page }) => {
  const toolCalls = await recordToolCalls(page)
  const host = await routeHost(page, { status })
  await page.clock.install({ time: new Date("2026-12-15T10:30:00Z") })

  await page.goto("/epic-app.html?guide&connected&noServerTools&hostView&initial=research")

  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("alert").filter({ hasText: "Epic's access to the host has ended. Ask in the chat to open Epic again." })).toBeVisible()
  await expect(app.getByRole("status").filter({ hasText: "Epic reads connected indexes from the host itself." })).toBeVisible()
  // Every later read ends without a request: Refresh, and the re-read a minute later.
  await app.getByRole("button", { name: "Refresh Index" }).click()
  await page.clock.runFor(61_000)
  await expect(app.getByRole("alert").filter({ hasText: "Epic's access to the host has ended." })).toBeVisible()
  expect(host.answered().map(request => request.path)).toEqual([catalogPath])
  expect(host.requests.every(request => request.path === catalogPath)).toBe(true)
  await expect(app.locator("body")).not.toContainText(ticket)
  expect(await toolCalls()).toEqual([])
})

test("a client without server tools stops reading the host five minutes after the ticket's expiry", { tag: "@requirement:epic-shell-browser-host-reads" }, async ({ page }) => {
  const host = await routeHost(page)
  host.add("second", "Second index")
  await page.clock.install({ time: new Date("2026-12-15T10:30:00Z") })

  await page.goto("/epic-app.html?guide&connected&noServerTools&hostView&hostViewExpires=2026-12-15T10:31:00Z&initial=research")

  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("region", { name: "Host only", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()
  await expect(app.getByRole("region", { name: "Second index", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()
  // The host decides when the ticket ends, so the page reads on after the expiry for a clock that is behind: each minute
  // the catalog and the dossier lists of its two indexes. The clock moves a minute at a time, so that no read outlasts its time limit.
  const minute = async (reads: number) => {
    const before = host.requests.length
    await page.clock.runFor(60_000)
    await expect.poll(() => host.requests.length).toBe(before + reads)
  }
  await minute(3) // 10:31, the expiry
  await minute(3)
  await minute(3)
  await minute(3)
  await minute(3) // 10:35
  await expect(app.getByRole("alert")).toHaveCount(0)

  await minute(0) // 10:36, five minutes after the expiry
  await expect(app.getByRole("alert").filter({ hasText: "Epic's access to the host has ended. Ask in the chat to open Epic again." })).toBeVisible()
  const ended = host.requests.length
  await page.clock.runFor(3 * 60_000)
  await app.getByRole("button", { name: "Refresh Index" }).click()
  await expect(app.getByRole("button", { name: "Refresh Index" })).not.toHaveAttribute("aria-busy", "true")
  // No list can be read any more, so the page says so once, and offers no list a retry that cannot succeed.
  await expect(app.getByRole("alert")).toHaveCount(1)
  await expect(app.getByRole("alert")).toHaveText("Epic's access to the host has ended. Ask in the chat to open Epic again.")
  await expect(app.getByRole("button", { name: "Try again" })).toHaveCount(0)
  expect(host.requests.length).toBe(ended)
  await expect(rail(app).getByRole("button", { name: "Host only", exact: true })).toBeVisible()
  await expect(rail(app).getByRole("button", { name: "Second index", exact: true })).toBeVisible()
})

test("a client without server tools does not read the host while its page is hidden", { tag: "@requirement:epic-shell-browser-host-reads" }, async ({ page }) => {
  const host = await routeHost(page)
  await page.clock.install({ time: new Date("2026-12-15T10:30:00Z") })

  await page.goto("/epic-app.html?guide&connected&noServerTools&hostView&initial=research")

  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("region", { name: "Host only", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()
  const visibility = (state: "hidden" | "visible") => app.locator("body").evaluate((body, state) => {
    const document = body.ownerDocument
    Object.defineProperty(document, "visibilityState", { configurable: true, get: () => state })
    document.dispatchEvent(new Event("visibilitychange"))
  }, state)
  await visibility("hidden")
  host.add("hidden", "Added while hidden")
  const hidden = host.requests.length
  await page.clock.runFor(3 * 60_000)
  expect(host.requests.length).toBe(hidden)
  await expect(rail(app).getByRole("button", { name: "Added while hidden", exact: true })).toHaveCount(0)

  // Shown again, the page reads the host at once.
  await visibility("visible")
  await expect(rail(app).getByRole("button", { name: "Added while hidden", exact: true })).toBeVisible()
})

test("a client with server tools reads the Connected indexes through its calls and never asks the host itself", { tag: "@requirement:epic-shell-browser-host-reads" }, async ({ page }) => {
  const toolCalls = await recordToolCalls(page)
  const host = await routeHost(page)

  await page.goto("/epic-app.html?guide&connected&hostView&initial=research")

  const app = page.frameLocator("iframe[title=Epic]")
  await expect(rail(app).getByRole("button", { name: "Guide", exact: true })).toBeVisible()
  // This host offers no dossiers for its indexes, so the dossier reads have ended once its refusal shows.
  await expect(app.getByRole("status").filter({ hasText: "The host that this installation is connected to does not offer it." })).toBeVisible()
  await expect(rail(app).getByRole("button", { name: "Host only", exact: true })).toHaveCount(0)
  await expect(app.getByRole("status").filter({ hasText: "does not offer Epic its tools" })).toHaveCount(0)
  await app.getByRole("button", { name: "Refresh Index" }).click()
  await expect(app.getByRole("status").filter({ hasText: "The host that this installation is connected to does not offer it." })).toBeVisible()
  expect(await toolCalls()).toContain("index_catalog")
  expect(host.requests).toEqual([])
})

test("a background re-read gives an index it found its dossier list, or a failure to try again", { tag: "@requirement:epic-shell-browser-host-reads" }, async ({ page }) => {
  const host = await routeHost(page)
  await page.clock.install({ time: new Date("2026-12-15T10:30:00Z") })

  await page.goto("/epic-app.html?guide&connected&noServerTools&hostView&initial=research")

  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("region", { name: "Host only", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()
  host.add("broken", "Broken list")
  host.add("fine", "Fine list")
  host.fail("dossiers/broken", 500, { message: "The list is broken.", traceId: "trace-1", writeOutcome: null })
  host.fail("dossiers/host", 500, { message: "A shown list failed.", traceId: "trace-2", writeOutcome: null })
  await page.clock.runFor(60_000)

  const broken = app.getByRole("region", { name: "Broken list", exact: true })
  await expect(broken.getByRole("alert")).toHaveText("The list is broken. Trace: trace-1.")
  await expect(app.getByRole("region", { name: "Fine list", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()
  // The list that was shown stays shown when its background re-read fails.
  await expect(app.getByRole("region", { name: "Host only", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()
  await expect(app.getByRole("alert")).toHaveCount(1)

  host.heal("dossiers/broken")
  await broken.getByRole("button", { name: "Try again" }).click()
  await expect(broken.getByText("This index has no dossiers yet.")).toBeVisible()
})

for (const { status, body, message } of [
  { status: 429, body: undefined, message: "The host is handling too many requests from you. Try again in a minute." },
  { status: 500, body: { message: "The host is down for a moment.", traceId: "trace-9", writeOutcome: null }, message: "The host is down for a moment. Trace: trace-9." },
  { status: 503, body: undefined, message: "Epic could not reach the host." },
])
test(`a refresh that the host answers with ${status} keeps the indexes shown and says why`, { tag: "@requirement:epic-shell-browser-host-reads" }, async ({ page }) => {
  const host = await routeHost(page)
  await page.clock.install({ time: new Date("2026-12-15T10:30:00Z") })

  await page.goto("/epic-app.html?guide&connected&noServerTools&hostView&initial=research")

  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("region", { name: "Host only", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()
  host.fail("catalog", status, body)
  await app.getByRole("button", { name: "Refresh Index" }).click()

  await expect(app.getByText(message)).toBeVisible()
  await expect(rail(app).getByRole("button", { name: "Host only", exact: true })).toBeVisible()
  await expect(app.getByRole("region", { name: "Host only", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()
})

test("a refresh during a background re-read keeps its newer answer when the older one arrives", { tag: "@requirement:epic-shell-browser-host-reads" }, async ({ page }) => {
  const host = await routeHost(page)
  await page.clock.install({ time: new Date("2026-12-15T10:30:00Z") })

  await page.goto("/epic-app.html?guide&connected&noServerTools&hostView&initial=research")

  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("region", { name: "Host only", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()

  // On the dashboard: the catalog of the background re-read is held, and Refresh reads a newer one.
  const releaseCatalog = host.hold("catalog")
  await page.clock.runFor(60_000)
  await expect.poll(() => host.waiting()).toBe(1)
  host.add("newer", "Newer index")
  await app.getByRole("button", { name: "Refresh Index" }).click()
  await expect(rail(app).getByRole("button", { name: "Newer index", exact: true })).toBeVisible()
  releaseCatalog()
  await expect.poll(() => host.waiting()).toBe(0)
  await page.clock.runFor(1_000)
  await expect(rail(app).getByRole("button", { name: "Newer index", exact: true })).toBeVisible()

  // On the sources of an index: the sources of the background re-read are held, and Refresh reads newer ones.
  await rail(app).getByRole("button", { name: "Host only", exact: true }).click()
  await app.getByRole("button", { name: "Sources", exact: true }).click()
  const sources = app.getByRole("navigation", { name: "Source folders and documents" })
  await expect(sources.getByRole("button", { name: "host-notes.md" })).toBeVisible()
  const releaseSources = host.hold("sources")
  await page.clock.runFor(60_000)
  await expect.poll(() => host.waiting()).toBe(1)
  host.rename("renamed-notes.md")
  await app.getByRole("button", { name: "Refresh Index" }).click()
  await expect(sources.getByRole("button", { name: "renamed-notes.md" })).toBeVisible()
  releaseSources()
  await expect.poll(() => host.waiting()).toBe(0)
  await page.clock.runFor(1_000)
  await expect(sources.getByRole("button", { name: "renamed-notes.md" })).toBeVisible()
  await expect(sources.getByRole("button", { name: "host-notes.md" })).toHaveCount(0)
})

test("a launch replayed long after its ticket expired reads nothing from the host and says so once", { tag: "@requirement:epic-shell-browser-host-reads" }, async ({ page }) => {
  const host = await routeHost(page)
  await page.clock.install({ time: new Date("2026-12-15T10:30:00Z") })

  await page.goto("/epic-app.html?guide&connected&noServerTools&hostView&hostViewExpires=2026-12-01T00:00:00Z&initial=research")

  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("alert").filter({ hasText: "Epic's access to the host has ended. Ask in the chat to open Epic again." })).toBeVisible()
  await page.clock.runFor(60_000)
  await expect(app.getByRole("alert")).toHaveCount(1)
  expect(host.requests).toEqual([])
})
const endedText = "Epic's access to the host has ended. Ask in the chat to open Epic again."
/** The page after the end of the access: one alert that says so, no retry, and no progress that cannot end. */
async function expectEnded(app: FrameLocator) {
  await expect(app.getByRole("alert")).toHaveCount(1)
  await expect(app.getByRole("alert")).toHaveText(endedText)
  await expect(app.getByRole("button", { name: /Try again|Retry/ })).toHaveCount(0)
  await expect(app.getByRole("status").filter({ hasText: /Loading/ })).toHaveCount(0)
}

const listPath = (key: string) => `/api/view/index/${workspace.id}/${key}/dossiers?maxBytes=1048576`

test("with more than 20 indexes a background re-read reads only the lists that were never asked for", { tag: "@requirement:epic-shell-browser-host-reads" }, async ({ page }) => {
  const host = await routeHost(page)
  for (let number = 1; number <= 20; number++) host.add("i" + String(number).padStart(2, "0"), "Index " + String(number).padStart(2, "0"))
  host.fail("dossiers/i05", 500, { message: "This list failed.", traceId: "trace-5", writeOutcome: null })
  await page.clock.install({ time: new Date("2026-12-15T10:30:00Z") })

  await page.goto("/epic-app.html?guide&connected&noServerTools&hostView&initial=research")

  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("region", { name: "Index 20", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()
  await expect(app.getByRole("region", { name: "Index 05", exact: true }).getByRole("alert")).toHaveText("This list failed. Trace: trace-5.")
  expect(host.lists()).toHaveLength(21)

  // A minute later: the catalog only. The lists that are shown, and the one that failed, are not read again.
  const before = host.requests.length
  await page.clock.runFor(60_000)
  await expect.poll(() => host.requests.length).toBe(before + 1)
  expect(host.requests[before].path).toBe(catalogPath)

  // An index that the host added gets its list, and only its list.
  host.add("i21", "Index 21")
  const added = host.requests.length
  await page.clock.runFor(60_000)
  await expect(app.getByRole("region", { name: "Index 21", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()
  expect(host.requests.slice(added).map(request => request.path)).toEqual([catalogPath, listPath("i21")])
})

test("when the host says there are too many requests the dashboard sends none of the lists it has not sent yet", { tag: "@requirement:epic-shell-browser-host-reads" }, async ({ page }) => {
  const host = await routeHost(page)
  for (const key of ["b", "c", "d", "e", "f", "g", "h"]) host.add(key, "Index " + key.toUpperCase())
  host.fail("dossiers/host", 429)
  await page.clock.install({ time: new Date("2026-12-15T10:30:00Z") })

  await page.goto("/epic-app.html?guide&connected&noServerTools&hostView&initial=research")

  const app = page.frameLocator("iframe[title=Epic]")
  const throttledText = "The host is handling too many requests from you. Try again in a minute."
  // The first list is read alone, to learn whether the host offers dossiers; the three that wait with it in the first
  // batch of four go out after it. The other four are not sent and show the same failure, with a retry.
  await expect(app.getByRole("alert").filter({ hasText: throttledText })).toHaveCount(5)
  await expect(app.getByRole("button", { name: "Try again" })).toHaveCount(5)
  await expect(app.getByRole("region", { name: "Index B", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()
  expect(host.lists().sort()).toEqual(["host", "b", "c", "d"].map(listPath).sort())
})

test("a dossier list that first meets the end of the access shows it at once, and a failed list loses its retry", { tag: "@requirement:epic-shell-browser-host-reads" }, async ({ page }) => {
  const host = await routeHost(page)
  host.add("second", "Second index")
  host.add("third", "Third index")
  host.fail("dossiers/third", 500, { message: "This list failed.", traceId: "trace-3", writeOutcome: null })
  await page.clock.install({ time: new Date("2026-12-15T10:30:00Z") })

  await page.goto("/epic-app.html?guide&connected&noServerTools&hostView&initial=research")

  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("region", { name: "Second index", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()
  await expect(app.getByRole("region", { name: "Third index", exact: true }).getByRole("button", { name: "Try again" })).toBeVisible()

  // The catalog still answers; the first list of the re-read is refused. The clock does not move on after this re-read.
  host.fail("dossiers/host", 401)
  await page.clock.runFor(60_000)
  await expect(app.getByRole("alert").filter({ hasText: endedText })).toBeVisible()
  await expectEnded(app)
  const ended = host.requests.length
  // What was read stays shown; the list that failed shows that it was not read.
  await expect(app.getByRole("region", { name: "Second index", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()
  await expect(app.getByRole("region", { name: "Third index", exact: true }).getByText("Not read.")).toBeVisible()
  await page.clock.runFor(60_000)
  await expectEnded(app)
  expect(host.requests.length).toBe(ended)
})

test("after the end of the access an index, its sources and a document that were never read show that, without a request", { tag: "@requirement:epic-shell-browser-host-reads" }, async ({ page }) => {
  const host = await routeHost(page)
  await page.clock.install({ time: new Date("2026-12-15T10:30:00Z") })

  await page.goto("/epic-app.html?guide&connected&noServerTools&hostView&initial=research")

  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("region", { name: "Host only", exact: true }).getByText("This index has no dossiers yet.")).toBeVisible()
  // On index A, Refresh finds index B; the index page reads the list of A only.
  await rail(app).getByRole("button", { name: "Host only", exact: true }).click()
  await app.getByRole("button", { name: "Sources", exact: true }).click()
  const sources = app.getByRole("navigation", { name: "Source folders and documents" })
  await expect(sources.getByRole("button", { name: "host-notes.md" })).toBeVisible()
  await rail(app).getByRole("button", { name: "Host only", exact: true }).click()
  host.add("other", "Other index")
  await app.getByRole("button", { name: "Refresh Index" }).click()
  await expect(rail(app).getByRole("button", { name: "Other index", exact: true })).toBeVisible()
  expect(host.lists()).not.toContain(listPath("other"))

  // The host ends the access; the background re-read meets it.
  host.refuse()
  await page.clock.runFor(60_000)
  await expect(app.getByRole("alert").filter({ hasText: endedText })).toBeVisible()
  await expectEnded(app)
  const ended = host.requests.length

  // Index B, whose list was never read.
  await rail(app).getByRole("button", { name: "Other index", exact: true }).click()
  await expect(app.getByRole("region", { name: "Other index", exact: true }).getByText("Not read.")).toBeVisible()
  await expectEnded(app)

  // The sources of index B, which were never read.
  await app.getByRole("button", { name: "Sources", exact: true }).click()
  await expect(app.getByText("Not read.")).toBeVisible()
  await expectEnded(app)

  // A document of index A, whose sources were read but whose text was not.
  await rail(app).getByRole("button", { name: "Host only", exact: true }).click()
  await app.getByRole("button", { name: "Sources", exact: true }).click()
  await sources.getByRole("button", { name: "host-notes.md" }).click()
  await expect(app.getByRole("article", { name: "Host notes" }).getByText("Not read.")).toBeVisible()
  await expectEnded(app)
  expect(host.requests.length).toBe(ended)
})