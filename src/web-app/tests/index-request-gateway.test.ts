import assert from "node:assert/strict"
import { test } from "node:test"
import { GatewayError } from "@epic/web-features/errors"
import { indexConformance, type ConformanceCall, type ConformanceTarget } from "@epic/web-features/knowledge-index/conformance"
import type { IndexGateway, SaveDossierRequest } from "@epic/web-features/knowledge-index/gateway"
import { createIndexMemory } from "@epic/web-features/knowledge-index/memory"
import type { IndexSources } from "@epic/web-features/knowledge-index/navigation"
import { indexParsers, wholeList, wholeText, type IndexOperation, type IndexPayloads } from "@epic/web-features/knowledge-index/payloads"

/** One request of a shell without an application in between: a read names its place, and a write has a body with its operation ID. */
interface Sent {
  operation: IndexOperation
  body: Record<string, unknown>
  signal?: AbortSignal
}
type Transport = (sent: Sent) => Promise<unknown>

/**
 * What the server repeats of the request, beside the members of the gateway. The parsers pass other members on. The view sends a draft
 * back as it got it, and the server reads that strictly, so nothing of this may stay in it.
 */
const repeated = (operation: IndexOperation) => operation === "createIndex" || operation === "createFolder" ? ["operationId"]
  : ["workspaceId", "shortKey", "operationId"]
const alone = (operation: IndexOperation, answer: unknown) => typeof answer !== "object" || answer === null ? answer
  : Object.fromEntries(Object.entries(answer).filter(([member]) => !repeated(operation).includes(member)))

const sameId = (left: string, right: string) => left.toLowerCase() === right.toLowerCase()

/**
 * The adapter of such a shell, as short as it can be. Its server makes indexes and folders, takes documents and saves dossiers. It
 * writes no summaries and keeps no local copies. The transport answers with JSON or rejects with a `GatewayError`.
 */
function requestIndexGateway(send: Transport, maximumUploadBytes = 188_416): IndexGateway {
  async function call<K extends IndexOperation>(operation: K, body: object, signal?: AbortSignal): Promise<IndexPayloads[K]> {
    signal?.throwIfAborted()
    let answer: unknown
    try {
      answer = await send({ operation, body: JSON.parse(JSON.stringify(body)) as Sent["body"], signal })
    } catch (failure) {
      signal?.throwIfAborted()
      throw failure
    }
    signal?.throwIfAborted()
    try {
      return indexParsers[operation](alone(operation, answer), "") as IndexPayloads[K]
    } catch (cause) {
      throw new GatewayError("invalid-response", "Epic answered in a form that this page does not know.", { cause })
    }
  }
  const differs = () => new GatewayError("invalid-response", "Epic answered about something else than was asked.")
  const check = <T>(answer: T, belongs: boolean) => {
    if (!belongs) throw differs()
    return answer
  }
  function listed({ folders, documents }: IndexSources, scope: { workspaceId: string; shortKey: string }) {
    const ids = new Set(folders.map(({ id }) => id))
    return folders.every(folder => sameId(folder.workspaceId, scope.workspaceId) && folder.indexKey === scope.shortKey)
      && documents.every(({ folderId }) => ids.has(folderId))
  }

  return {
    idempotentWrites: true,
    maximumUploadBytes,
    catalog: async ({ signal } = {}) => wholeList(await call("catalog", {}, signal), differs),
    async sources(scope, { signal } = {}) {
      const answer = wholeList(await call("sources", scope, signal), differs)
      return check(answer, listed(answer, scope))
    },
    document: async (request, { signal } = {}) =>
      wholeText(await call("document", request, signal), offset => call("document", { ...request, offset }, signal), differs),
    dossiers: async (scope, { signal } = {}) => wholeList(await call("dossiers", scope, signal), differs),
    async dossier(request, { signal } = {}) {
      const view = await call("dossier", request, signal)
      check(view, sameId(view.dossier.id, request.dossierId) && (request.revisionId === undefined || sameId(view.dossier.revisionId, request.revisionId)))
      const page = { ...request, revisionId: view.dossier.revisionId, pageId: view.mainPage.id }
      return { ...view, mainPage: await wholeText(view.mainPage, offset => call("dossierPage", { ...page, offset }, signal), differs) }
    },
    async dossierPage(request, { signal } = {}) {
      const page = await call("dossierPage", request, signal)
      return wholeText(check(page, sameId(page.id, request.pageId)), offset => call("dossierPage", { ...request, offset }, signal), differs)
    },
    dossierSource: async (request, { signal } = {}) =>
      wholeText(await call("dossierSource", request, signal), offset => call("dossierSource", { ...request, offset }, signal), differs),
    dossierActivity: (request, { signal } = {}) => call("dossierActivity", request, signal),
    async createIndex(request, { signal } = {}) {
      const saved = await call("createIndex", request, signal)
      return check(saved, sameId(saved.workspaceId, request.workspaceId) && saved.shortKey === request.shortKey)
    },
    async createFolder(request, { signal } = {}) {
      const saved = await call("createFolder", request, signal)
      return check(saved, sameId(saved.workspaceId, request.workspaceId) && saved.indexKey === request.shortKey && saved.name === request.name)
    },
    async upload({ uploadId, ...request }, { signal } = {}) {
      const answer = await call("upload", { operationId: uploadId, ...request }, signal)
      const { receipt } = answer
      return check(answer, sameId(receipt.uploadId, uploadId) && sameId(receipt.folderId, request.folderId)
        && sameId(receipt.destination.workspaceId, request.workspaceId) && receipt.destination.shortKey === request.shortKey
        && receipt.originalFileName === request.fileName && receipt.size === atob(request.contentBase64).length)
    },
    dossierEditing: {
      async draft(request, { signal } = {}) {
        const draft = await call("dossierDraft", request, signal)
        return check(draft, sameId(draft.dossierId, request.dossierId))
      },
      async save(request, { signal } = {}) {
        const saved = await call("saveDossier", { operationId: request.draft.revisionId, ...request }, signal)
        return check(saved, sameId(saved.id, request.draft.dossierId) && sameId(saved.revisionId, request.draft.revisionId))
      },
      async uploadSource({ uploadRevisionId, ...request }, { signal } = {}) {
        const saved = await call("uploadSource", { operationId: uploadRevisionId, ...request }, signal)
        return check(saved, sameId(saved.id, request.dossierId) && sameId(saved.revisionId, uploadRevisionId))
      },
    },
  }
}

/** The answers of such a server name the workspace, the index and the operation beside what the parsers read. */
const answered = (operation: IndexOperation, answer: unknown, body: Sent["body"]) => typeof answer !== "object" || answer === null || !Object.keys(answer).length ? answer
  : { ...Object.fromEntries(repeated(operation).map(member => [member, body[member]])), ...answer }

const hosted: ConformanceTarget = {
  hosted: false, summaries: false,
  connect: server => requestIndexGateway(async ({ operation, body, signal }) => {
    const { offset = 0, revisionId = null, pageId = null, beforeSequence = null } = body as Partial<ConformanceCall["place"]>
    const answer = await server({ operation, signal, place: { offset, revisionId, pageId, beforeSequence } })
    if ("envelope" in answer) return answered(operation, answer.envelope, body)
    const { kind, message, code, writeOutcome } = answer.failure
    throw new GatewayError(kind, message, { code, writeOutcome })
  }),
}
for (const { name, run } of indexConformance(hosted)) test("an adapter over requests with every write and no summaries conforms: " + name, run)

test("the options of a hosted shell with writes ask for every case of the writes that it has", () => {
  const names = indexConformance(hosted).map(({ name }) => name)
  assert.equal(names.length, 130)
  assert.ok(names.includes("the gateway leaves out summaries"))
  for (const operation of ["createIndex", "createFolder", "upload", "saveDossier", "uploadSource"])
    assert.ok(names.includes(operation + " stays unknown when a repeat of an unknown attempt is refused"), operation)
})

/** The Index in memory behind the same requests. */
function served() {
  const memory = createIndexMemory({ idempotentWrites: true, summaries: false, maximumUploadBytes: 188_416 })
  const bodies: Sent["body"][] = []
  const gateway = requestIndexGateway(async ({ operation, body, signal }) => {
    bodies.push(body)
    const { operationId, ...request } = body
    const options = { signal }
    const editing = memory.dossierEditing!
    // Each member reads its own request, and the memory checks nothing else about it.
    const operations: Partial<Record<IndexOperation, () => Promise<unknown>>> = {
      catalog: () => memory.catalog(options),
      sources: () => memory.sources(request as never, options),
      document: () => memory.document(request as never, options),
      dossiers: () => memory.dossiers(request as never, options),
      dossier: () => memory.dossier(request as never, options),
      dossierPage: () => memory.dossierPage(request as never, options),
      dossierSource: () => memory.dossierSource(request as never, options),
      dossierActivity: () => memory.dossierActivity(request as never, options),
      createIndex: () => memory.createIndex!(body as never, options),
      createFolder: () => memory.createFolder!(body as never, options),
      upload: () => memory.upload!({ ...request, uploadId: operationId } as never, options),
      dossierDraft: () => editing.draft(request as never, options),
      saveDossier: () => editing.save(request as never, options),
      uploadSource: () => editing.uploadSource({ ...request, uploadRevisionId: operationId } as never, options),
    }
    return answered(operation, await operations[operation]!(), body)
  })
  return { memory, gateway, bodies }
}

test("the Index in memory serves every write over requests, and a repeat after a lost answer gets the first receipt", async () => {
  const { memory, gateway, bodies } = served()
  const { workspaces: [workspace] } = await gateway.catalog()
  const scope = { workspaceId: workspace.id, shortKey: "new" }
  const lost = new GatewayError("transport", "The connection was lost.")
  /** Loses the answer of a write that was stored, and sends the same edit again. */
  async function sentAgain<T>(operation: IndexOperation, write: () => Promise<T>) {
    memory.failNext(operation, lost, { applied: true })
    await assert.rejects(write(), lost)
    const receipt = await write()
    assert.deepEqual(bodies.at(-1), bodies.at(-2))
    return receipt
  }

  const index = { ...scope, title: "New", description: "" }
  assert.deepEqual(await sentAgain("createIndex", () => gateway.createIndex!({ operationId: "index", ...index })), index)
  const folder = await sentAgain("createFolder", () => gateway.createFolder!({ operationId: "folder", ...scope, name: "Notes" }))
  const contentBase64 = Buffer.from("# Nöte\n").toString("base64")
  const upload = { ...scope, uploadId: "upload", folderId: folder.id, fileName: "note.md", contentBase64, title: null, description: "" }
  const { receipt, created } = await sentAgain("upload", () => gateway.upload!(upload))
  assert.deepEqual([receipt.size, created], [8, false])

  const editing = gateway.dossierEditing!
  const seeded = { ...scope, shortKey: "wire", dossierId: (await gateway.dossiers({ ...scope, shortKey: "wire" })).dossiers[0].id }
  const draft = await editing.draft(seeded)
  assert.deepEqual(Object.keys(draft).sort(), ["description", "dossierId", "executiveSummary", "expectedRevisionId", "mainPage", "revisionId", "sourceIds",
    "statements", "subpages", "title"])
  const save: SaveDossierRequest = { ...scope, shortKey: "wire", draft: { ...draft, revisionId: "second", title: "Pump test 2" } }
  assert.equal((await sentAgain("saveDossier", () => editing.save(save))).title, "Pump test 2")
  const source = { ...seeded, uploadRevisionId: "third", folderId: null, fileName: "log.md", contentBase64, title: null, executiveSummary: null }
  assert.equal((await sentAgain("uploadSource", () => editing.uploadSource(source))).revisionId, "third")

  // Every attempt was stored once.
  assert.deepEqual([(await gateway.sources(scope)).folders.length, (await gateway.sources(scope)).documents.length], [1, 1])
  assert.deepEqual((await gateway.dossierActivity(seeded)).revisions.map(({ sequence }) => sequence), [5, 4])
  assert.deepEqual((await gateway.dossier(seeded)).sources.map(({ originalFileName }) => originalFileName), ["evidence.md", "log.md"])
  assert.equal(gateway.summaries, undefined)
})
