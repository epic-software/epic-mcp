import { equal, operationCases, refusal, settle, stopped, type ConformanceAnswer, type ConformanceCase, type ConformanceOptions, type OperationCall,
  type OperationCheck } from "../conformance.ts"
import type { CallOptions } from "../gateway.ts"
import { createWriteAttempt, sendWrite } from "../write.ts"
import { emptyIndexFixtures, indexFixtures, indexTextFixtures, lastActivityFixture } from "./fixtures.ts"
import type { CreateFolderRequest, CreateIndexRequest, IndexDossierEditing, IndexGateway, IndexSummaries, IndexWrite, SaveDossierRequest,
  UploadSourceRequest } from "./gateway.ts"
import { indexParsers, textPart, type IndexOperation, type IndexPayloads } from "./payloads.ts"
import type { UploadRequest } from "./upload-attempt.ts"

export type { ConformanceAnswer, ConformanceCase, ConformanceFailure } from "../conformance.ts"

/** The place that a request asked for, as the fake transport reads it from what the adapter sent. */
export interface IndexPlace {
  /** 0 when the adapter sent none. */
  offset: number
  /** Null when the adapter sent none. */
  revisionId: string | null
  pageId: string | null
  beforeSequence: number | null
}
export type ConformanceCall = OperationCall<IndexOperation> & { place: IndexPlace }
export type ConformanceServer = (call: ConformanceCall) => Promise<ConformanceAnswer>

export interface ConformanceTarget extends ConformanceOptions {
  /**
   * The adapter over a fake transport. The transport passes every request to the server, with the signal it was given,
   * turns an envelope into a successful answer and a failure into its own kind of failure, and passes a rejection on.
   */
  connect(server: ConformanceServer): IndexGateway
  /** Whether the server makes an index and a folder. Yes by default. */
  creates?: boolean
  /** Whether the server takes a document. Yes by default. */
  uploads?: boolean
  /** Whether a dossier can be edited. Yes by default. */
  dossierEditing?: boolean
  /** Whether a summary can be asked for. Yes by default. */
  summaries?: boolean
}

const clone = structuredClone
const fixture = <K extends IndexOperation>(operation: K) =>
  indexParsers[operation](clone(indexFixtures[operation]), "") as IndexPayloads[K]
/** A part as the gateway answers it: whole, so without its window. */
const whole = <Part extends { window?: unknown }>({ window: _, ...part }: Part) => part

const entry = fixture("dossier").dossier
const mainPage = fixture("dossier").mainPage
const page = fixture("dossierPage")
const { workspaceId, indexKey: shortKey } = fixture("sources").folders[0]
const scope = { workspaceId, shortKey }
const dossier = { ...scope, dossierId: entry.id }
const revision = { ...dossier, revisionId: entry.revisionId }
const source = { ...revision, documentId: fixture("dossier").sources[0].id }
const document = { ...scope, documentId: source.documentId }
const pageAddress = { ...revision, pageId: page.id }

const newIndex = fixture("createIndex")
const newFolder = fixture("createFolder")
const { receipt } = fixture("upload")
const draft = fixture("dossierDraft")
const extended = fixture("uploadSource")

const unusable = [{}, null, "<!doctype html>"]
type Check = OperationCheck<IndexGateway>

function read(operation: IndexOperation, request: Check["request"], answer: unknown = fixture(operation)): Check {
  return { envelope: indexFixtures[operation], answer, unusable, request }
}

/** An edit without an ID of its own. The attempt makes the operation ID, by the same rule as in the view. */
function creation<Request extends IndexWrite>(operation: IndexOperation, body: Omit<Request, "operationId">,
  send: (gateway: IndexGateway, request: Request, options?: CallOptions) => Promise<unknown>): Check {
  const named = (operationId: string) => ({ ...clone(body), operationId }) as Request
  return {
    ...read(operation, (gateway, options) => send(gateway, named("conformance"), options)),
    edit(gateway) {
      const attempt = createWriteAttempt()
      return () => attempt.send(clone(body), ({ operationId }) => send(gateway, named(operationId)))
    },
  }
}

/** An edit that has an ID of its own, so a repeat is the same request. */
function identified(operation: IndexOperation, request: Check["request"]): Check {
  return { ...read(operation, request), edit: gateway => repeat => sendWrite(() => request(gateway), repeat) }
}

function present<T>(member: T | undefined, option: string): T {
  if (member === undefined) throw new Error("The gateway lacks an operation. Say so with the option " + option + ".")
  return member
}
const editing = (gateway: IndexGateway): IndexDossierEditing => present(gateway.dossierEditing, "dossierEditing")
const summary = (gateway: IndexGateway): IndexSummaries => present(gateway.summaries, "summaries")

const reads = {
  catalog: read("catalog", (gateway, options) => gateway.catalog(options)),
  sources: read("sources", (gateway, options) => gateway.sources(scope, options)),
  document: read("document", (gateway, options) => gateway.document(document, options), whole(fixture("document"))),
  dossiers: read("dossiers", (gateway, options) => gateway.dossiers(scope, options)),
  dossier: read("dossier", (gateway, options) => gateway.dossier(dossier, options), { ...fixture("dossier"), mainPage: whole(mainPage) }),
  dossierPage: read("dossierPage", (gateway, options) => gateway.dossierPage(pageAddress, options), whole(page)),
  dossierSource: read("dossierSource", (gateway, options) => gateway.dossierSource(source, options), whole(fixture("dossierSource"))),
  dossierActivity: read("dossierActivity", (gateway, options) => gateway.dossierActivity(dossier, options)),
}
const creationChecks = {
  createIndex: creation<CreateIndexRequest>("createIndex", { workspaceId: newIndex.workspaceId, shortKey: newIndex.shortKey, title: newIndex.title,
    description: newIndex.description }, async (gateway, request, options) => present(gateway.createIndex, "creates")(request, options)),
  createFolder: creation<CreateFolderRequest>("createFolder", { workspaceId: newFolder.workspaceId, shortKey: newFolder.indexKey, name: newFolder.name },
    async (gateway, request, options) => present(gateway.createFolder, "creates")(request, options)),
}
const content = btoa("x".repeat(receipt.size))
const uploadRequest: UploadRequest = { ...receipt.destination, uploadId: receipt.uploadId, folderId: receipt.folderId, fileName: receipt.originalFileName,
  contentBase64: content, title: null, description: "" }
const uploadChecks = {
  upload: identified("upload", async (gateway, options) => present(gateway.upload, "uploads")(clone(uploadRequest), options)),
}
const saveRequest: SaveDossierRequest = { ...scope, draft }
const sourceRequest: UploadSourceRequest = { ...scope, dossierId: extended.id, uploadRevisionId: extended.revisionId, folderId: receipt.folderId,
  fileName: receipt.originalFileName, contentBase64: content, title: null, executiveSummary: null }
const editingChecks = {
  dossierDraft: read("dossierDraft", async (gateway, options) => editing(gateway).draft(dossier, options)),
  saveDossier: identified("saveDossier", async (gateway, options) => editing(gateway).save(clone(saveRequest), options)),
  uploadSource: identified("uploadSource", async (gateway, options) => editing(gateway).uploadSource(clone(sourceRequest), options)),
}
const requestId = fixture("requestSummary").requestId
const summaryChecks = {
  // The conversation of the fake transport accepts the message.
  requestSummary: read("requestSummary", async (gateway, options) => summary(gateway).request({ ...document, suggestTitle: false }, options),
    { requestId, delivery: "accepted" }),
  summaryStatus: read("summaryStatus", async (gateway, options) => summary(gateway).status({ requestId }, options)),
}

const text = textPart(indexTextFixtures.whole, "").markdown
const windows = indexTextFixtures.windows.map(window => textPart(window, ""))
/** Where each window starts. */
const starts = [0, ...windows.flatMap(({ window }) => window?.nextOffset ?? [])]

/** The texts that a gateway joins. `envelope` puts a window into the answer that carries it, and `answer` the whole text. */
interface JoinedText {
  request: Check["request"]
  envelope(part: object): unknown
  answer: unknown
}
const texts: Partial<Record<IndexOperation, JoinedText>> = {
  document: { request: reads.document.request, envelope: part => part, answer: { markdown: text } },
  dossierSource: { request: reads.dossierSource.request, envelope: part => part, answer: { markdown: text } },
  dossierPage: { request: reads.dossierPage.request, envelope: part => ({ ...page, ...part }), answer: { ...whole(page), markdown: text } },
}

/**
 * What every adapter of `IndexGateway` has to do, whatever its transport is. The cases belong to no test runner:
 * register each one under its name and await `run`, which rejects with the first difference.
 */
export function indexConformance({ connect, creates = true, uploads = true, dossierEditing = true, summaries = true,
  ...options }: ConformanceTarget): ConformanceCase[] {
  // The shared cases name no place, so their server may ignore it.
  const cases = operationCases<IndexGateway, IndexOperation>(connect, {
    ...reads,
    ...creates && creationChecks,
    ...uploads && uploadChecks,
    ...dossierEditing && editingChecks,
    ...summaries && summaryChecks,
  }, options)
  function check(name: string, run: () => Promise<void>) { cases.push({ name, run }) }

  /** Runs one request against answers in order, and tells what the adapter asked. */
  async function exchange(request: Check["request"], answers: readonly ConformanceAnswer[], callOptions?: CallOptions) {
    const sent: (IndexPlace & { operation: IndexOperation })[] = []
    const outcome = await settle(request(connect(async ({ operation, place }) => {
      sent.push({ ...place, operation })
      const answer = answers[sent.length - 1]
      if (!answer) throw new Error("The adapter sent a request too many.")
      return clone(answer)
    }), callOptions))
    return { outcome, sent }
  }

  function answered(outcome: PromiseSettledResult<unknown>, value: unknown) {
    if (outcome.status === "rejected") throw outcome.reason
    equal(outcome.value, value, "the answer")
  }

  for (const [operation, { request, envelope, answer }] of Object.entries(texts)) {
    check(operation + " joins its windows in order", async () => {
      const { outcome, sent } = await exchange(request, windows.map(window => ({ envelope: envelope(window) })))
      answered(outcome, answer)
      equal(sent.map(({ offset }) => offset), starts, "the places that were asked")
      equal([...new Set(sent.map(call => call.operation))], [operation], "the operation that was asked")
      const [revisionId, pageId] = [operation === "document" ? null : revision.revisionId, operation === "dossierPage" ? page.id : null]
      equal(sent.map(place => [place.revisionId, place.pageId]), starts.map(() => [revisionId, pageId]), "the revision and the page that were asked")
    })
  }

  check("dossier joins its main page from the same revision", async () => {
    const [first, ...rest] = windows
    const { outcome, sent } = await exchange(reads.dossier.request, [
      { envelope: { ...indexFixtures.dossier as object, mainPage: { ...mainPage, ...first } } },
      ...rest.map(part => ({ envelope: { ...page, id: mainPage.id, ...part } })),
    ])
    answered(outcome, { ...fixture("dossier"), mainPage: { ...whole(mainPage), markdown: text } })
    equal(sent.map(({ operation, offset }) => [operation, offset]), [["dossier", 0], ...starts.slice(1).map(offset => ["dossierPage", offset])],
      "the requests that were sent")
    equal(sent.slice(1).map(({ revisionId, pageId }) => [revisionId, pageId]), rest.map(() => [entry.revisionId, mainPage.id]),
      "the revision and the page that were asked")
  })

  check("a text refuses a window that does not go on", async () => {
    const [{ markdown }, second] = windows
    for (const { request, envelope } of Object.values(texts)) {
      for (const nextOffset of [0, markdown.length - 1, markdown.length + 1]) {
        const { outcome, sent } = await exchange(request, [{ envelope: envelope({ markdown, window: { nextOffset } }) }, { envelope: envelope(second) }])
        refusal(outcome, { kind: "invalid-response" })
        equal(sent.length, 1, "the number of requests")
      }
      const { outcome, sent } = await exchange(request, [{ envelope: envelope(windows[0]) },
        { envelope: envelope({ ...second, window: { nextOffset: markdown.length } }) }, { envelope: envelope(windows[2]) }])
      refusal(outcome, { kind: "invalid-response" })
      equal(sent.length, 2, "the number of requests")
    }
  })

  check("a text fails whole when a later window fails", async () => {
    for (const { request, envelope } of Object.values(texts)) {
      const { outcome, sent } = await exchange(request, [{ envelope: envelope(windows[0]) }, { failure: { kind: "transport", message: "The connection was lost." } }])
      refusal(outcome, { kind: "transport" })
      equal(sent.length, 2, "the number of requests")
    }
  })

  check("a text stops between two windows when its caller leaves", async () => {
    for (const { request, envelope } of Object.values(texts)) {
      const caller = new AbortController()
      let sent = 0
      const gateway = connect(async () => {
        sent++
        caller.abort()
        return { envelope: clone(envelope(windows[0])) }
      })
      stopped(await settle(request(gateway, { signal: caller.signal })), caller.signal)
      equal(sent, 1, "the number of requests")
    }
  })

  check("a list refuses a page of more", async () => {
    for (const operation of ["catalog", "sources", "dossiers"] as const) {
      const envelope = (next: string | null) => ({ ...indexFixtures[operation] as object, next })
      const { request, answer } = reads[operation]
      refusal((await exchange(request, [{ envelope: envelope("d.3f8h1wzt") }])).outcome, { kind: "invalid-response" })
      const { outcome } = await exchange(request, [{ envelope: envelope(null) }])
      if (outcome.status === "rejected") throw outcome.reason
      // An adapter may keep the member that says that the list is whole.
      equal({ ...outcome.value as object, next: undefined }, answer, "the answer")
    }
  })

  check("an empty index has empty lists", async () => {
    const empty = { ...scope, shortKey: "empty" }
    answered((await exchange((gateway, options) => gateway.sources(empty, options), [{ envelope: emptyIndexFixtures.sources }])).outcome, emptyIndexFixtures.sources)
    answered((await exchange((gateway, options) => gateway.dossiers(empty, options), [{ envelope: emptyIndexFixtures.dossiers }])).outcome, emptyIndexFixtures.dossiers)
  })

  check("dossierActivity answers one page and passes the place on", async () => {
    const pages = [indexFixtures.dossierActivity, lastActivityFixture]
    for (const [index, beforeSequence] of [null, fixture("dossierActivity").nextBeforeSequence].entries()) {
      const { outcome, sent } = await exchange((gateway, options) => gateway.dossierActivity({ ...dossier, beforeSequence }, options), [{ envelope: pages[index] }])
      answered(outcome, indexParsers.dossierActivity(clone(pages[index]), ""))
      equal(sent.map(place => [place.operation, place.beforeSequence]), [["dossierActivity", beforeSequence]], "the request that was sent")
    }
  })

  /** One request against an answer about another record. */
  function mistaken(name: string, request: Check["request"], envelope: unknown) {
    check(name, async () => { refusal((await exchange(request, [{ envelope }])).outcome, { kind: "invalid-response" }) })
  }
  const other = "10000000-0000-0000-0000-0000000000ff"
  const dossierOf = (change: object) => ({ ...indexFixtures.dossier as object, dossier: { ...entry, ...change } })
  mistaken("dossier refuses another dossier", reads.dossier.request, dossierOf({ id: other }))
  mistaken("dossier refuses another revision", (gateway, options) => gateway.dossier(revision, options), dossierOf({ revisionId: other }))
  mistaken("dossierPage refuses another page", reads.dossierPage.request, { ...page, id: other })
  const { folders, documents } = fixture("sources")
  mistaken("sources refuses a folder of another index", reads.sources.request, { folders: folders.map(folder => ({ ...folder, indexKey: "other" })), documents })
  mistaken("sources refuses a document without its folder", reads.sources.request, { folders: folders.filter(folder => folder.id !== documents[0].folderId), documents })

  for (const [option, served, name, members] of [
    ["creates", creates, "new indexes and folders", ["createIndex", "createFolder"]],
    ["uploads", uploads, "uploads", ["upload", "maximumUploadBytes"]],
    ["dossierEditing", dossierEditing, "dossier editing", ["dossierEditing"]],
    ["summaries", summaries, "summaries", ["summaries"]],
  ] as const) if (!served) check("the gateway leaves out " + name, async () => {
    const gateway = connect(async () => ({ envelope: null }))
    for (const member of members) if (gateway[member] !== undefined)
      throw new Error("The gateway has " + member + ", but the option " + option + " says that its server does not.")
  })

  if (dossierEditing) mistaken("dossierDraft refuses the draft of another dossier", editingChecks.dossierDraft.request,
    { ...indexFixtures.dossierDraft as object, dossierId: other })
  if (options.writes !== false) {
    if (creates) {
      mistaken("createIndex refuses another index", creationChecks.createIndex.request, { ...indexFixtures.createIndex as object, shortKey: "other" })
      mistaken("createFolder refuses a folder of another index", creationChecks.createFolder.request, { ...indexFixtures.createFolder as object, indexKey: "other" })
      mistaken("createFolder refuses a folder of another name", creationChecks.createFolder.request, { ...indexFixtures.createFolder as object, name: "Another folder" })
    }
    if (uploads) mistaken("upload refuses the receipt of another upload", uploadChecks.upload.request,
      { ...indexFixtures.upload as object, receipt: { ...receipt, uploadId: other } })
    if (uploads) mistaken("upload refuses the receipt of another file", uploadChecks.upload.request,
      { ...indexFixtures.upload as object, receipt: { ...receipt, size: receipt.size + 1 } })
    if (dossierEditing) {
      mistaken("saveDossier refuses another revision", editingChecks.saveDossier.request, { ...indexFixtures.saveDossier as object, revisionId: other })
      mistaken("saveDossier refuses another dossier", editingChecks.saveDossier.request, { ...indexFixtures.saveDossier as object, id: other })
      mistaken("uploadSource refuses another dossier", editingChecks.uploadSource.request, { ...indexFixtures.uploadSource as object, id: other })
      mistaken("uploadSource refuses another revision", editingChecks.uploadSource.request, { ...indexFixtures.uploadSource as object, revisionId: other })
    }
  }

  return cases
}
