import assert from "node:assert/strict"
import { test } from "node:test"
import { createToolClient, provideToolStandIn, ToolError, type ToolResult } from "../src/tools/tool-client.ts"
import { createHostReads, hostViewEndedCode } from "../src/features/index/host-reads.ts"

// The host reads stand in for the Index read tools of the connected storage, for a client that does not run the
// app's calls. Each case gives the view surface the answers it needs and records every request the reads send.

const ticket = "ticket_0123456789-abcdefghij"
const view = { origin: "https://host.example", ticket, expiresAt: "2026-12-15T11:00:00Z" }
const before = Date.parse("2026-12-15T10:00:00Z")
const base = "https://host.example/api/view/index"
const ws = "10000000-0000-0000-0000-000000000010"
const doc = "ab12cd34"
const dos = "20000000-0000-0000-0000-000000000002"
const rev = "20000000-0000-0000-0000-000000000003"
const pg = "20000000-0000-0000-0000-000000000004"
const src = "0wxyz987"
const endedMessage = "Epic's access to the host has ended. Ask in the chat to open Epic again."

type Sent = { url: string; init: RequestInit }
type Answer = Response | (() => Response | Promise<Response>)

const json = (body: unknown, status = 200, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json; charset=utf-8", ...headers } })
const markdown = (text: string) => new Response(text, { status: 200, headers: { "Content-Type": "text/markdown; charset=utf-8" } })

/** A view surface that answers each URL it is given and refuses every other one, as a test failure. */
function surface(answers: Record<string, Answer> = {}, { now = () => before } = {}) {
  const sent: Sent[] = []
  const reads = createHostReads(view, {
    now,
    async fetch(url, init) {
      sent.push({ url, init })
      const answer = Object.hasOwn(answers, url) ? answers[url] : undefined
      if (!answer) throw new Error("Unexpected request: " + url)
      return typeof answer === "function" ? answer() : answer
    },
  })
  const answer = (tool: string, args: Record<string, unknown>, options: { signal?: AbortSignal; timeout?: number } = {}) =>
    reads.answer(tool, args, { timeout: 60_000, ...options })
  return { sent, reads, answer }
}

/** A tool client for a bridge that runs no calls, with the host reads of the surface as its stand-in. */
function clientOf(reads: ReturnType<typeof surface>["reads"]) {
  const bridge = { async callServerTool(): Promise<ToolResult> { assert.fail("The bridge was asked.") } }
  provideToolStandIn(bridge, reads)
  return createToolClient(bridge)
}

const passThrough = (value: unknown) => value

function structured(result: ToolResult | undefined) {
  assert.ok(result?.structuredContent, "The read gave no structured content.")
  return result.structuredContent as Record<string, unknown>
}

async function rejection(promise: Promise<unknown>) {
  try {
    await promise
  } catch (failure) {
    assert.ok(failure instanceof ToolError, String(failure))
    assert.ok(!failure.message.includes(ticket), "The message names the ticket.")
    return { kind: failure.kind, message: failure.message, code: failure.code, member: failure.member }
  }
  assert.fail("The read succeeded.")
}

const catalogUrl = base + "/catalog?maxBytes=1048576"
const emptyCatalog = { workspaces: [], indexes: [], next: null }

test("the catalog is read from the catalog route of the view surface", async () => {
  const host = surface({ [catalogUrl]: json(emptyCatalog) })

  await host.answer("index_catalog", { storage: "connected" })

  assert.deepEqual(host.sent.map(({ url }) => url), [catalogUrl])
})

test("a read sends the ticket in the Authorization header and nothing that identifies the page", async () => {
  const host = surface({ [catalogUrl]: json(emptyCatalog) })

  await host.answer("index_catalog", { storage: "connected" })

  const { signal: _signal, ...init } = host.sent[0].init
  assert.deepEqual(init, {
    method: "GET", headers: { Authorization: "EpicView " + ticket }, credentials: "omit", cache: "no-store",
    redirect: "error", referrerPolicy: "no-referrer",
  })
})

test("the catalog answers as the index_catalog tool does, without the cursor", async () => {
  const workspace = { id: ws, code: "fixture-workspace", name: "Fixture workspace" }
  const index = { workspaceId: ws, shortKey: "wire", title: "Wire contracts", description: "Frontend examples" }
  const host = surface({ [catalogUrl]: json({ workspaces: [workspace], indexes: [index], next: null }) })

  assert.deepEqual(await host.answer("index_catalog", { storage: "connected" }),
    { content: [], structuredContent: { workspaces: [workspace], indexes: [index] } })
})

test("the catalog follows the cursor of the host to the last page and encodes it in the query", async () => {
  const cursor = "page 2+/="
  const second = catalogUrl + "&after=" + encodeURIComponent(cursor)
  const host = surface({
    [catalogUrl]: json({ workspaces: [{ id: "a", code: "A", name: "A" }], indexes: [], next: cursor }),
    [second]: json({ workspaces: [{ id: "b", code: "B", name: "B" }], indexes: [], next: null }),
  })

  const result = await host.answer("index_catalog", { storage: "connected" })

  assert.deepEqual(host.sent.map(({ url }) => url), [catalogUrl, second])
  assert.deepEqual((structured(result).workspaces as { id: string }[]).map(({ id }) => id), ["a", "b"])
})

test("the catalog orders workspaces by name and then ID, in code-unit order", async () => {
  const host = surface({ [catalogUrl]: json({ indexes: [], next: null, workspaces: [
    { id: "3", code: "c", name: "b" }, { id: "2", code: "b", name: "a" }, { id: "1", code: "a", name: "B" }, { id: "0", code: "d", name: "b" },
  ] }) })

  const result = await host.answer("index_catalog", { storage: "connected" })

  assert.deepEqual((structured(result).workspaces as { id: string }[]).map(({ id }) => id), ["1", "2", "0", "3"])
})

test("the catalog orders indexes by title, short key and workspace, in code-unit order", async () => {
  const entry = (workspaceId: string, shortKey: string, title: string) => ({ workspaceId, shortKey, title, description: "" })
  const host = surface({ [catalogUrl]: json({ workspaces: [], next: null, indexes: [
    entry("w2", "k", "t"), entry("w1", "k", "t"), entry("w1", "a", "t"), entry("w1", "z", "T"), entry("w1", "z", "ä"),
  ] }) })

  const result = await host.answer("index_catalog", { storage: "connected" })

  assert.deepEqual((structured(result).indexes as { workspaceId: string; shortKey: string; title: string }[])
    .map(({ workspaceId, shortKey, title }) => title + "/" + shortKey + "/" + workspaceId), ["T/z/w1", "t/a/w1", "t/k/w1", "t/k/w2", "ä/z/w1"])
})

test("a list whose host repeats a cursor is refused as an invalid response", async () => {
  const second = catalogUrl + "&after=again"
  const host = surface({ [catalogUrl]: json({ ...emptyCatalog, next: "again" }), [second]: () => json({ ...emptyCatalog, next: "again" }) })

  assert.deepEqual(await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough)),
    { kind: "invalid-response", message: "The host sent an answer that Epic cannot use.", code: undefined, member: undefined })
  assert.equal(host.sent.length, 2)
})

test("a list stops after 50 pages and is refused as an invalid response", async () => {
  const answers: Record<string, Answer> = { [catalogUrl]: json({ ...emptyCatalog, next: "c1" }) }
  for (let page = 1; page <= 60; page++) answers[catalogUrl + "&after=c" + page] = json({ ...emptyCatalog, next: "c" + (page + 1) })
  const host = surface(answers)

  assert.equal((await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))).kind, "invalid-response")
  assert.equal(host.sent.length, 50)
})

test("a list whose cursor is longer than 256 characters is refused as an invalid response", async () => {
  const host = surface({ [catalogUrl]: json({ ...emptyCatalog, next: "c".repeat(257) }) })

  assert.equal((await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))).kind, "invalid-response")
  assert.equal(host.sent.length, 1)
})

test("a list page without one of its lists is refused as an invalid response", async () => {
  const host = surface({ [catalogUrl]: json({ workspaces: [], next: null }) })

  assert.equal((await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))).kind, "invalid-response")
})

test("the sources of an index are read from its sources route", async () => {
  const url = base + "/" + ws + "/wire/sources?maxBytes=1048576"
  const host = surface({ [url]: json({ folders: [], documents: [], next: null }) })

  await host.answer("index_sources", { workspaceId: ws, shortKey: "wire", storage: "connected" })

  assert.deepEqual(host.sent.map(({ url }) => url), [url])
})

test("the sources join their pages and order folders by name and ID and documents by title and ID", async () => {
  const url = base + "/" + ws + "/wire/sources?maxBytes=1048576"
  const folder = (id: string, name: string) => ({ id, workspaceId: ws, indexKey: "wire", name })
  const document = (id: string, title: string) => ({ id, folderId: "1", title, description: "", size: 1, originalFileName: id + ".md" })
  const host = surface({
    [url]: json({ folders: [folder("2", "b")], documents: [document("d2", "x")], next: "n" }),
    [url + "&after=n"]: json({ folders: [folder("3", "b"), folder("1", "B")], documents: [document("d1", "x"), document("d0", "X")], next: null }),
  })

  const result = await host.answer("index_sources", { workspaceId: ws, shortKey: "wire", storage: "connected" })

  assert.deepEqual(result?.structuredContent, {
    folders: [folder("1", "B"), folder("2", "b"), folder("3", "b")],
    documents: [document("d0", "X"), document("d1", "x"), document("d2", "x")],
  })
})

test("a document is read whole from its document route", async () => {
  const url = base + "/" + ws + "/wire/documents/" + doc
  const host = surface({ [url]: markdown("# Evidence\r\n") })

  const result = await host.answer("index_document_read", { workspaceId: ws, shortKey: "wire", documentId: doc, storage: "connected" })

  assert.deepEqual(host.sent.map(({ url }) => url), [url])
  assert.deepEqual(result, { content: [], structuredContent: { markdown: "# Evidence\r\n" } })
})

test("a document read from offset 0 reads the whole text", async () => {
  const url = base + "/" + ws + "/wire/documents/" + doc
  const host = surface({ [url]: markdown("text") })

  const result = await host.answer("index_document_read", { workspaceId: ws, shortKey: "wire", documentId: doc, offset: 0, storage: "connected" })

  assert.deepEqual(result?.structuredContent, { markdown: "text" })
})

test("a document read from a later offset fails without a request, as a request the host cannot serve", async () => {
  const host = surface()

  const failure = await rejection(clientOf(host.reads).call("index_document_read",
    { workspaceId: ws, shortKey: "wire", documentId: doc, offset: 10, storage: "connected" }, passThrough))

  assert.deepEqual(host.sent, [])
  assert.deepEqual(failure, { kind: "rejected", code: "EPICVIEW400", member: "offset",
    message: "The host sends the whole text at once, so it has no part that starts at an offset." })
})

test("the dossiers of an index are read from its dossiers route and ordered by title and ID", async () => {
  const url = base + "/" + ws + "/wire/dossiers?maxBytes=1048576"
  const dossier = (id: string, title: string) => ({ id, revisionId: "r" + id, title, description: "" })
  const host = surface({
    [url]: json({ dossiers: [dossier("2", "b"), dossier("3", "a")], next: "n" }),
    [url + "&after=n"]: json({ dossiers: [dossier("1", "b"), dossier("0", "B")], next: null }),
  })

  const result = await host.answer("index_dossier_list", { workspaceId: ws, shortKey: "wire", storage: "connected" })

  assert.deepEqual(result?.structuredContent, { dossiers: [dossier("0", "B"), dossier("3", "a"), dossier("1", "b"), dossier("2", "b")] })
})

const dossierBody = {
  dossier: { id: dos, revisionId: rev, title: "Contract dossier", description: "" },
  executiveSummary: "One source",
  mainPage: { id: "p", revisionId: "pr", title: "Overview", markdown: "Body", statements: [] },
  subpages: [],
  sources: [],
}

test("a dossier is read from its dossier route and answers with the host's body", async () => {
  const url = base + "/" + ws + "/wire/dossiers/" + dos
  const host = surface({ [url]: json(dossierBody) })

  const result = await host.answer("index_dossier_read", { workspaceId: ws, shortKey: "wire", dossierId: dos, storage: "connected" })

  assert.deepEqual(host.sent.map(({ url }) => url), [url])
  assert.deepEqual(result, { content: [], structuredContent: dossierBody })
})

test("a revision of a dossier is read with the revision query", async () => {
  const url = base + "/" + ws + "/wire/dossiers/" + dos + "?revision=" + rev
  const host = surface({ [url]: json(dossierBody) })

  await host.answer("index_dossier_read", { workspaceId: ws, shortKey: "wire", dossierId: dos, revisionId: rev, storage: "connected" })

  assert.deepEqual(host.sent.map(({ url }) => url), [url])
})

test("a dossier page is read from the page route of its revision", async () => {
  const url = base + "/" + ws + "/wire/dossiers/" + dos + "/revisions/" + rev + "/pages/" + pg
  const page = { id: pg, revisionId: "pr", title: "Details", markdown: "Subpage body", statements: [] }
  const host = surface({ [url]: json(page) })

  const result = await host.answer("index_dossier_page_read",
    { workspaceId: ws, shortKey: "wire", dossierId: dos, revisionId: rev, pageId: pg, storage: "connected" })

  assert.deepEqual(host.sent.map(({ url }) => url), [url])
  assert.deepEqual(result?.structuredContent, page)
})

test("a dossier source is read whole from the source route of its revision", async () => {
  const url = base + "/" + ws + "/wire/dossiers/" + dos + "/revisions/" + rev + "/sources/" + src
  const host = surface({ [url]: markdown("# Passage\r\nAn exact passage.\r\n") })

  const result = await host.answer("index_dossier_source_read",
    { workspaceId: ws, shortKey: "wire", dossierId: dos, revisionId: rev, documentId: src, storage: "connected" })

  assert.deepEqual(host.sent.map(({ url }) => url), [url])
  assert.deepEqual(result?.structuredContent, { markdown: "# Passage\r\nAn exact passage.\r\n" })
})

test("a dossier source from a later offset fails without a request", async () => {
  const host = surface()

  const failure = await rejection(clientOf(host.reads).call("index_dossier_source_read",
    { workspaceId: ws, shortKey: "wire", dossierId: dos, revisionId: rev, documentId: src, offset: 3, storage: "connected" }, passThrough))

  assert.deepEqual(host.sent, [])
  assert.equal(failure.member, "offset")
})

const activity = { revisions: [{ revisionId: "r", sequence: 1, createdAtUtc: null, changes: [] }], nextBeforeSequence: null }

test("the activity of a dossier is read from its activity route", async () => {
  const url = base + "/" + ws + "/wire/dossiers/" + dos + "/activity"
  const host = surface({ [url]: json(activity) })

  const result = await host.answer("index_dossier_activity", { workspaceId: ws, shortKey: "wire", dossierId: dos, beforeSequence: null, storage: "connected" })

  assert.deepEqual(host.sent.map(({ url }) => url), [url])
  assert.deepEqual(result?.structuredContent, activity)
})

test("older activity of a dossier is read with the before query", async () => {
  const url = base + "/" + ws + "/wire/dossiers/" + dos + "/activity?before=7"
  const host = surface({ [url]: json(activity) })

  await host.answer("index_dossier_activity", { workspaceId: ws, shortKey: "wire", dossierId: dos, beforeSequence: 7, storage: "connected" })

  assert.deepEqual(host.sent.map(({ url }) => url), [url])
})

test("a read of the local storage is left to the launch answers and the host", () => {
  const host = surface()

  assert.equal(host.answer("index_catalog", { storage: "local" }), undefined)
})

test("a read that names no storage is left to the launch answers and the host", () => {
  const host = surface()

  assert.equal(host.answer("index_catalog", {}), undefined)
})

test("a write to the connected storage is left to the host", () => {
  const host = surface()

  assert.equal(host.answer("index_create", { workspaceId: ws, shortKey: "x", title: "X", description: "", storage: "connected" }), undefined)
})

test("another tool is left to the host", () => {
  const host = surface()

  assert.equal(host.answer("workspace_catalog", { storage: "connected" }), undefined)
})

for (const status of [400, 403, 404, 409, 429, 500, 503]) {
  test(`a ${status} answer of the host fails the read with the host's code, member and message`, async () => {
    const host = surface({ [catalogUrl]: json({ code: "MOD10" + (status % 10), failure: "NotFound", message: "The index was not found.",
      writeOutcome: null, member: "shortKey" }, status) })

    const result = await host.answer("index_catalog", { storage: "connected" })

    assert.deepEqual(result, { isError: true, content: [{ type: "text", text: "The index was not found." }],
      _meta: { "epic/failure": { code: "MOD10" + (status % 10), failure: "NotFound", member: "shortKey", message: "The index was not found." } } })
  })
}

test("a failure of the host reaches the page as a rejected tool call with its code and member", async () => {
  const host = surface({ [catalogUrl]: json({ code: "MOD106", failure: "Forbidden", message: "Not yours.", writeOutcome: null, member: "workspaceId" }, 403) })

  assert.deepEqual(await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough)),
    { kind: "rejected", message: "Not yours.", code: "MOD106", member: "workspaceId" })
})

test("the host's message is cut to one line of at most 300 characters without control characters", async () => {
  const message = "First line\r\nsecond\u0007 line\u001b[31m " + "x".repeat(400)
  const host = surface({ [catalogUrl]: json({ code: "MOD100", failure: "Validation", message, writeOutcome: null }, 400) })

  const failure = await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))

  assert.ok(failure.message.length <= 300, String(failure.message.length))
  assert.ok(failure.message.startsWith("First line second line [31m xxx"), failure.message)
  assert.ok([...failure.message].every(character => character.charCodeAt(0) > 0x1f && (character.charCodeAt(0) < 0x7f || character.charCodeAt(0) > 0x9f)))
})

test("a 400 answer without a code is refused as an invalid response", async () => {
  const host = surface({ [catalogUrl]: json({ message: "No code." }, 400) })

  assert.equal((await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))).kind, "invalid-response")
})

test("an answer with a status the view surface does not give is refused as an invalid response", async () => {
  const host = surface({ [catalogUrl]: json({ code: "X", failure: "X", message: "Teapot." }, 418) })

  assert.equal((await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))).kind, "invalid-response")
})

test("a 401 answer fails the read with the end of the access", async () => {
  const host = surface({ [catalogUrl]: new Response(null, { status: 401 }) })

  assert.deepEqual(await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough)),
    { kind: "rejected", message: endedMessage, code: hostViewEndedCode, member: undefined })
})

test("after a 401 answer no read sends a request", async () => {
  const host = surface({ [catalogUrl]: () => new Response(null, { status: 401 }) })
  const client = clientOf(host.reads)
  await rejection(client.call("index_catalog", { storage: "connected" }, passThrough))

  assert.equal((await rejection(client.call("index_catalog", { storage: "connected" }, passThrough))).code, hostViewEndedCode)
  assert.equal(host.sent.length, 1)
  assert.equal(host.reads.ended(), true)
})

test("a read until five minutes after the ticket's expiry is still sent, as the host decides when the ticket ends", async () => {
  const host = surface({ [catalogUrl]: json(emptyCatalog) }, { now: () => Date.parse(view.expiresAt) + 5 * 60_000 - 1 })

  await host.answer("index_catalog", { storage: "connected" })

  assert.equal(host.sent.length, 1)
  assert.equal(host.reads.ended(), false)
})

test("a read five minutes after the ticket's expiry fails with the end of the access and sends no request", async () => {
  const host = surface({ [catalogUrl]: json(emptyCatalog) }, { now: () => Date.parse(view.expiresAt) + 5 * 60_000 })

  assert.deepEqual(await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough)),
    { kind: "rejected", message: endedMessage, code: hostViewEndedCode, member: undefined })
  assert.deepEqual(host.sent, [])
})

test("the reads have not ended before the ticket's expiry", () => {
  assert.equal(surface().reads.ended(), false)
})

test("a request that does not reach the host fails as a transport failure", async () => {
  const host = surface({ [catalogUrl]: () => { throw new TypeError("Failed to fetch " + ticket) } })

  assert.deepEqual(await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough)),
    { kind: "transport", message: "Epic could not reach the host.", code: undefined, member: undefined })
})

test("a JSON answer that declares more than 8 MiB is refused before it is read", async () => {
  let read = false
  const body = new ReadableStream({ pull(controller) { read = true; controller.close() } }, { highWaterMark: 0 })
  const host = surface({ [catalogUrl]: new Response(body, { status: 200, headers: { "Content-Length": String(8 * 1024 * 1024 + 1) } }) })

  assert.equal((await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))).kind, "invalid-response")
  assert.equal(read, false)
})

test("a JSON answer longer than 8 MiB is refused when it declares no length", async () => {
  const host = surface({ [catalogUrl]: new Response(new Uint8Array(8 * 1024 * 1024 + 1).fill(32), { status: 200 }) })

  assert.equal((await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))).kind, "invalid-response")
})

test("a text answer of more than 32 MiB is refused", async () => {
  const url = base + "/" + ws + "/wire/documents/" + doc
  const host = surface({ [url]: new Response(new Uint8Array(32 * 1024 * 1024 + 1).fill(97), { status: 200 }) })

  assert.equal((await rejection(clientOf(host.reads).call("index_document_read",
    { workspaceId: ws, shortKey: "wire", documentId: doc, storage: "connected" }, passThrough))).kind, "invalid-response")
})

test("a text answer of exactly 32 MiB is read", async () => {
  const url = base + "/" + ws + "/wire/documents/" + doc
  const host = surface({ [url]: new Response(new Uint8Array(32 * 1024 * 1024).fill(97), { status: 200 }) })

  const result = await host.answer("index_document_read", { workspaceId: ws, shortKey: "wire", documentId: doc, storage: "connected" })

  assert.equal((structured(result).markdown as string).length, 32 * 1024 * 1024)
})

test("an answer that contains the ticket is refused as an invalid response", async () => {
  const url = base + "/" + ws + "/wire/documents/" + doc
  const host = surface({ [url]: markdown("Your ticket is " + ticket) })

  assert.equal((await rejection(clientOf(host.reads).call("index_document_read",
    { workspaceId: ws, shortKey: "wire", documentId: doc, storage: "connected" }, passThrough))).kind, "invalid-response")
})

test("a failure answer that contains the ticket is refused as an invalid response", async () => {
  const host = surface({ [catalogUrl]: json({ code: "MOD100", failure: "Validation", message: "Bad ticket " + ticket }, 400) })

  assert.equal((await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))).kind, "invalid-response")
})

test("an answer that is not UTF-8 is refused as an invalid response", async () => {
  const url = base + "/" + ws + "/wire/documents/" + doc
  const host = surface({ [url]: new Response(new Uint8Array([0xff, 0xfe, 0x41]), { status: 200 }) })

  assert.equal((await rejection(clientOf(host.reads).call("index_document_read",
    { workspaceId: ws, shortKey: "wire", documentId: doc, storage: "connected" }, passThrough))).kind, "invalid-response")
})

/** A host that answers only when the request is ended, as a host that does not answer at all. */
const silent = (_url: string, init: RequestInit) => new Promise<Response>((_resolve, reject) =>
  init.signal?.addEventListener("abort", () => reject(init.signal?.reason), { once: true }))

test("a read that its caller ends ends with the caller's abort", async () => {
  const reads = createHostReads(view, { now: () => before, fetch: silent })
  const bridge = { async callServerTool(): Promise<ToolResult> { assert.fail("The bridge was asked.") } }
  provideToolStandIn(bridge, reads)
  const controller = new AbortController()
  const pending = createToolClient(bridge).call("index_catalog", { storage: "connected" }, passThrough, { signal: controller.signal })
  controller.abort()

  await assert.rejects(pending, { name: "AbortError" })
})

test("a read that outlasts its time limit fails as a transport failure", async () => {
  const reads = createHostReads(view, { now: () => before, fetch: silent })
  const bridge = { async callServerTool(): Promise<ToolResult> { assert.fail("The bridge was asked.") } }
  provideToolStandIn(bridge, reads)

  assert.deepEqual(await rejection(createToolClient(bridge).call("index_catalog", { storage: "connected" }, passThrough, { timeout: 5 })),
    { kind: "transport", message: "Epic could not reach the host.", code: undefined, member: undefined })
})

test("a request with a missing path part fails without a request", async () => {
  const host = surface()

  const failure = await rejection(clientOf(host.reads).call("index_sources", { workspaceId: ws, storage: "connected" }, passThrough))

  assert.deepEqual(host.sent, [])
  assert.deepEqual({ kind: failure.kind, member: failure.member }, { kind: "rejected", member: "shortKey" })
})

// Every part of a path is checked before a request is made, so no request leaves the view surface with the ticket.
const pathCases: { tool: string; member: string; args: Record<string, unknown> }[] = [
  { tool: "index_sources", member: "workspaceId", args: { workspaceId: ws, shortKey: "wire" } },
  { tool: "index_sources", member: "shortKey", args: { workspaceId: ws, shortKey: "wire" } },
  { tool: "index_document_read", member: "documentId", args: { workspaceId: ws, shortKey: "wire", documentId: doc } },
  { tool: "index_dossier_read", member: "dossierId", args: { workspaceId: ws, shortKey: "wire", dossierId: dos } },
  { tool: "index_dossier_read", member: "revisionId", args: { workspaceId: ws, shortKey: "wire", dossierId: dos, revisionId: rev } },
  { tool: "index_dossier_page_read", member: "pageId", args: { workspaceId: ws, shortKey: "wire", dossierId: dos, revisionId: rev, pageId: pg } },
  { tool: "index_dossier_source_read", member: "documentId", args: { workspaceId: ws, shortKey: "wire", dossierId: dos, revisionId: rev, documentId: src } },
]
const badParts = ["..", ".", "%2e%2e", "a/b", "a?b", "a#b", "a\\b", ""]

for (const { tool, member, args } of pathCases) {
  for (const value of badParts) {
    test(`${tool} with ${member} ${JSON.stringify(value)} fails without a request`, async () => {
      const host = surface()

      const failure = await rejection(clientOf(host.reads).call(tool, { ...args, [member]: value, storage: "connected" }, passThrough))

      assert.deepEqual({ sent: host.sent, kind: failure.kind, code: failure.code, member: failure.member },
        { sent: [], kind: "rejected", code: "EPICVIEW400", member })
    })
  }
}

test("a short key with uppercase letters fails without a request", async () => {
  const host = surface()

  const failure = await rejection(clientOf(host.reads).call("index_sources", { workspaceId: ws, shortKey: "WIRE", storage: "connected" }, passThrough))

  assert.deepEqual({ sent: host.sent, code: failure.code, member: failure.member }, { sent: [], code: "EPICVIEW400", member: "shortKey" })
})

test("a short key longer than 20 characters fails without a request", async () => {
  const host = surface()

  const failure = await rejection(clientOf(host.reads).call("index_sources", { workspaceId: ws, shortKey: "a".repeat(21), storage: "connected" }, passThrough))

  assert.deepEqual({ sent: host.sent, member: failure.member }, { sent: [], member: "shortKey" })
})

// A document has a short ID of its own form, which is no GUID. See DocumentId on the server.
for (const documentId of ["20000000-0000-0000-0000-000000000001", "ab12cd3", "ab12cd345", "AB12CD34", "ab12cdil"]) {
  test(`a document ID ${documentId}, which no document has, fails without a request`, async () => {
    const host = surface()

    const failure = await rejection(clientOf(host.reads).call("index_document_read",
      { workspaceId: ws, shortKey: "wire", documentId, storage: "connected" }, passThrough))

    assert.deepEqual({ sent: host.sent, code: failure.code, member: failure.member }, { sent: [], code: "EPICVIEW400", member: "documentId" })
  })
}

test("a GUID in uppercase is sent as given", async () => {
  const upper = ws.toUpperCase().replace(/0/g, "A")
  const url = base + "/" + upper + "/wire/sources?maxBytes=1048576"
  const host = surface({ [url]: json({ folders: [], documents: [], next: null }) })

  await host.answer("index_sources", { workspaceId: upper, shortKey: "wire", storage: "connected" })

  assert.deepEqual(host.sent.map(({ url }) => url), [url])
})

test("a failure whose code is one of the widget's own is refused as an invalid response", async () => {
  const host = surface({ [catalogUrl]: json({ code: "EPICVIEW401", failure: "Unauthorized", message: "Ended.", writeOutcome: null }, 403) })

  assert.equal((await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))).kind, "invalid-response")
})

test("a dossier read about another dossier is refused as an invalid response", async () => {
  const host = surface({ [base + "/" + ws + "/wire/dossiers/" + dos]: json({ ...dossierBody, dossier: { ...dossierBody.dossier, id: doc } }) })

  assert.equal((await rejection(clientOf(host.reads).call("index_dossier_read",
    { workspaceId: ws, shortKey: "wire", dossierId: dos, storage: "connected" }, passThrough))).kind, "invalid-response")
})

test("a dossier read drops a window the host sends in its main page", async () => {
  const host = surface({ [base + "/" + ws + "/wire/dossiers/" + dos]: json({ ...dossierBody, mainPage: { ...dossierBody.mainPage, window: { nextOffset: 4 } } }) })

  const result = await host.answer("index_dossier_read", { workspaceId: ws, shortKey: "wire", dossierId: dos, storage: "connected" })

  assert.deepEqual(result?.structuredContent, dossierBody)
})

const pageUrl = base + "/" + ws + "/wire/dossiers/" + dos + "/revisions/" + rev + "/pages/" + pg
const pageArgs = { workspaceId: ws, shortKey: "wire", dossierId: dos, revisionId: rev, pageId: pg, storage: "connected" }
const pageBody = { id: pg, revisionId: "pr", title: "Details", markdown: "Subpage body", statements: [] }

test("a page read about another page is refused as an invalid response", async () => {
  const host = surface({ [pageUrl]: json({ ...pageBody, id: doc }) })

  assert.equal((await rejection(clientOf(host.reads).call("index_dossier_page_read", pageArgs, passThrough))).kind, "invalid-response")
})

test("a page read drops a window the host sends", async () => {
  const host = surface({ [pageUrl]: json({ ...pageBody, window: { nextOffset: 4 } }) })

  assert.deepEqual((await host.answer("index_dossier_page_read", pageArgs))?.structuredContent, pageBody)
})

test("sources with a document in a folder that they do not list are refused as an invalid response", async () => {
  const host = surface({ [base + "/" + ws + "/wire/sources?maxBytes=1048576"]: json({
    folders: [{ id: "f1", workspaceId: ws, indexKey: "wire", name: "One" }],
    documents: [{ id: doc, folderId: "f2", title: "Elsewhere", description: "", size: 1, originalFileName: "elsewhere.md" }],
    next: null,
  }) })

  assert.equal((await rejection(clientOf(host.reads).call("index_sources", { workspaceId: ws, shortKey: "wire", storage: "connected" }, passThrough))).kind,
    "invalid-response")
})

test("a list whose pages together hold more than 16 MiB is refused as an invalid response", async () => {
  // Each page is under the cap of one answer, and three of them are over the cap of a list.
  const page = (next: string | null) => () => json({ workspaces: [], indexes: [], padding: "x".repeat(6 * 1024 * 1024), next })
  const host = surface({ [catalogUrl]: page("c1"), [catalogUrl + "&after=c1"]: page("c2"), [catalogUrl + "&after=c2"]: page(null) })

  assert.equal((await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))).kind, "invalid-response")
  assert.equal(host.sent.length, 3)
})

test("a list whose pages together hold less than 16 MiB is read", async () => {
  const page = (next: string | null) => () => json({ workspaces: [], indexes: [], padding: "x".repeat(5 * 1024 * 1024), next })
  const host = surface({ [catalogUrl]: page("c1"), [catalogUrl + "&after=c1"]: page("c2"), [catalogUrl + "&after=c2"]: page(null) })

  assert.deepEqual((await host.answer("index_catalog", { storage: "connected" }))?.structuredContent, { workspaces: [], indexes: [] })
})

test("an answer over the cap that arrives in several chunks without a length is refused as soon as it passes the cap", async () => {
  let pulled = 0
  const chunk = new Uint8Array(1024 * 1024).fill(32)
  // The host would send 20 MiB. The read stops once it has more than 8 MiB.
  const body = new ReadableStream<Uint8Array>({
    pull(controller) {
      pulled++
      if (pulled > 20) controller.close()
      else controller.enqueue(chunk)
    },
  }, { highWaterMark: 0 })
  const host = surface({ [catalogUrl]: new Response(body, { status: 200 }) })

  assert.equal((await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))).kind, "invalid-response")
  assert.ok(pulled <= 10, String(pulled))
})
// The host's own refusals, as it sends them, without the failure body of the Index API.
const empty = (status: number, headers: Record<string, string> = {}) => () =>
  new Response(null, { status, headers: { "Content-Length": "0", ...headers } })

test("a 403 answer without a body fails the read with the end of the access", async () => {
  const host = surface({ [catalogUrl]: empty(403) })

  assert.deepEqual(await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough)),
    { kind: "rejected", message: endedMessage, code: hostViewEndedCode, member: undefined })
})

test("after a 403 answer without a body no read sends a request", async () => {
  const host = surface({ [catalogUrl]: empty(403) })
  const client = clientOf(host.reads)
  await rejection(client.call("index_catalog", { storage: "connected" }, passThrough))

  assert.equal((await rejection(client.call("index_catalog", { storage: "connected" }, passThrough))).code, hostViewEndedCode)
  assert.equal(host.sent.length, 1)
})

test("a 429 answer without a body fails the read as throttled", async () => {
  const host = surface({ [catalogUrl]: empty(429, { "Retry-After": "30" }) })

  assert.deepEqual(await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough)),
    { kind: "rejected", message: "The host is handling too many requests from you. Try again in a minute.", code: "EPICVIEW429", member: undefined })
})

test("a 429 answer without a body does not end the access", async () => {
  const host = surface({ [catalogUrl]: empty(429, { "Retry-After": "30" }) })
  await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))

  assert.equal(host.reads.ended(), false)
})

test("a 500 answer of the host itself fails the read with its message and trace", async () => {
  const host = surface({ [catalogUrl]: json({ message: "An error occurred.\r\nPlease retry.", traceId: "00-abc123-def456-01", writeOutcome: null }, 500) })

  assert.deepEqual(await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough)),
    { kind: "rejected", message: "An error occurred. Please retry. Trace: 00-abc123-def456-01.", code: "EPICVIEW500", member: undefined })
})

test("a 500 answer of the host itself leaves out a trace that is not a plain identifier", async () => {
  const host = surface({ [catalogUrl]: json({ message: "An error occurred.", traceId: "<script>", writeOutcome: null }, 500) })

  assert.equal((await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))).message, "An error occurred.")
})

test("a 500 answer of the host itself without a message says that the host failed", async () => {
  const host = surface({ [catalogUrl]: json({ traceId: "abc", writeOutcome: null }, 500) })

  assert.equal((await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))).message,
    "The host failed while reading. Trace: abc.")
})

// A server failure without a body that Epic can read says no more than that the host was not reached, so the page
// keeps what it read before.
const unreadable: [string, () => Response][] = [
  ["a 500 answer without a body", empty(500)],
  ["a 500 answer with an HTML page", () => new Response("<html>Internal error</html>", { status: 500, headers: { "Content-Type": "text/html" } })],
  ["a 503 answer without a body", empty(503)],
  ["a 503 answer with an HTML page", () => new Response("<html>Service unavailable</html>", { status: 503, headers: { "Content-Type": "text/html" } })],
  ["a 599 answer without a body", empty(599)],
]
for (const [label, answer] of unreadable) {
  test(`${label} fails as a transport failure`, async () => {
    const host = surface({ [catalogUrl]: answer })

    assert.deepEqual(await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough)),
      { kind: "transport", message: "Epic could not reach the host.", code: undefined, member: undefined })
  })
}

test("a 503 answer with the failure body of the Index API keeps the host's code and message", async () => {
  const host = surface({ [catalogUrl]: json({ code: "MOD109", failure: "Unavailable", message: "Starting.", writeOutcome: null }, 503) })

  assert.deepEqual(await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough)),
    { kind: "rejected", message: "Starting.", code: "MOD109", member: undefined })
})

// JSON can write the ticket with escapes that the raw text does not show.
const escapedTicket = [...ticket].map(character => "\\u" + character.charCodeAt(0).toString(16).padStart(4, "0")).join("")

test("a JSON answer that holds the ticket written with escapes is refused as an invalid response", async () => {
  const text = '{"workspaces":[{"id":"w","name":"' + escapedTicket + '"}],"indexes":[],"next":null}'
  const host = surface({ [catalogUrl]: new Response(text, { status: 200, headers: { "Content-Type": "application/json" } }) })

  assert.equal((await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))).kind, "invalid-response")
})

test("a JSON answer that holds the ticket written with escapes in a member name is refused as an invalid response", async () => {
  const text = '{"workspaces":[],"indexes":[],"next":null,"' + escapedTicket + '":1}'
  const host = surface({ [catalogUrl]: new Response(text, { status: 200, headers: { "Content-Type": "application/json" } }) })

  assert.equal((await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))).kind, "invalid-response")
})

test("a failure answer that holds the ticket written with escapes is refused as an invalid response", async () => {
  const text = '{"code":"MOD100","failure":"Validation","message":"Bad ' + escapedTicket + '","writeOutcome":null}'
  const host = surface({ [catalogUrl]: new Response(text, { status: 400, headers: { "Content-Type": "application/json" } }) })

  assert.equal((await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))).kind, "invalid-response")
})

test("the reads say once that the access ended when the host first refuses the ticket", async () => {
  const host = surface({ [catalogUrl]: () => new Response(null, { status: 401 }) })
  let heard = 0
  host.reads.onEnded(() => { heard++ })
  const client = clientOf(host.reads)
  await rejection(client.call("index_catalog", { storage: "connected" }, passThrough))
  await rejection(client.call("index_catalog", { storage: "connected" }, passThrough))

  assert.equal(heard, 1)
})

test("the reads say that the access ended when the person is no longer admitted", async () => {
  const host = surface({ [catalogUrl]: empty(403) })
  let heard = 0
  host.reads.onEnded(() => { heard++ })
  await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))

  assert.equal(heard, 1)
})

test("the reads say that the access ended when a read is asked for after the ticket's time", async () => {
  const host = surface({}, { now: () => Date.parse(view.expiresAt) + 5 * 60_000 })
  let heard = 0
  host.reads.onEnded(() => { heard++ })
  await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))

  assert.deepEqual({ heard, sent: host.sent }, { heard: 1, sent: [] })
})

test("the reads do not say that the access ended to a listener that stopped listening", async () => {
  const host = surface({ [catalogUrl]: () => new Response(null, { status: 401 }) })
  let heard = 0
  const stop = host.reads.onEnded(() => { heard++ })
  stop()
  await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))

  assert.equal(heard, 0)
})

test("a failure of a host that is throttled does not say that the access ended", async () => {
  const host = surface({ [catalogUrl]: empty(429) })
  let heard = 0
  host.reads.onEnded(() => { heard++ })
  await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))

  assert.equal(heard, 0)
})

test("a 403 answer with the failure body of the Index API keeps the host's code and message", async () => {
  const host = surface({ [catalogUrl]: json({ code: "MOD106", failure: "Forbidden", message: "Not yours.", writeOutcome: null }, 403) })

  assert.deepEqual(await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough)),
    { kind: "rejected", message: "Not yours.", code: "MOD106", member: undefined })
  assert.equal(host.reads.ended(), false)
})
// A code that the cleaning of the host's words would turn into one of the widget's own is refused too.
for (const code of [" EPICVIEW401", "\u0000EPICVIEW401", " EPICVIEW429"]) {
  test(`a failure with the code ${JSON.stringify(code)} is refused as an invalid response`, async () => {
    const host = surface({ [catalogUrl]: json({ code, failure: "Forbidden", message: "Spoofed.", writeOutcome: null }, 403) })

    assert.equal((await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))).kind, "invalid-response")
  })
}

test("a failure with a reserved code in lowercase is refused as an invalid response", async () => {
  const host = surface({ [catalogUrl]: json({ code: "epicview500", failure: "Unexpected", message: "Spoofed.", writeOutcome: null }, 500) })

  assert.equal((await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough))).kind, "invalid-response")
})

for (const status of [502, 504]) {
  test(`a ${status} answer of a gateway in front of the host fails as a transport failure`, async () => {
    const host = surface({ [catalogUrl]: () => new Response("<html>Bad gateway</html>", { status, headers: { "Content-Type": "text/html" } }) })

    assert.deepEqual(await rejection(clientOf(host.reads).call("index_catalog", { storage: "connected" }, passThrough)),
      { kind: "transport", message: "Epic could not reach the host.", code: undefined, member: undefined })
  })
}

const otherValues: [string, unknown][] = [
  ["a number", 10000000], ["an array", [ws]], ["an object", { id: ws }],
  ["a braced GUID", "{" + ws + "}"], ["a GUID with a trailing newline", ws + "\n"],
]
for (const [label, value] of otherValues) {
  test(`index_sources with ${label} as workspaceId fails without a request`, async () => {
    const host = surface()

    const failure = await rejection(clientOf(host.reads).call("index_sources", { workspaceId: value, shortKey: "wire", storage: "connected" }, passThrough))

    assert.deepEqual({ sent: host.sent, code: failure.code, member: failure.member }, { sent: [], code: "EPICVIEW400", member: "workspaceId" })
  })
}

test("index_dossier_read with a GUID with a trailing newline as dossierId fails without a request", async () => {
  const host = surface()

  const failure = await rejection(clientOf(host.reads).call("index_dossier_read",
    { workspaceId: ws, shortKey: "wire", dossierId: dos + "\n", storage: "connected" }, passThrough))

  assert.deepEqual({ sent: host.sent, member: failure.member }, { sent: [], member: "dossierId" })
})

test("index_sources with a number as shortKey fails without a request", async () => {
  const host = surface()

  const failure = await rejection(clientOf(host.reads).call("index_sources", { workspaceId: ws, shortKey: 7, storage: "connected" }, passThrough))

  assert.deepEqual({ sent: host.sent, member: failure.member }, { sent: [], member: "shortKey" })
})