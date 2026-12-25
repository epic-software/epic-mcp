import { GatewayError } from "../errors.ts"
import { createMemory, type GatewayMemory } from "../memory.ts"
import type { DossierDraft, DossierEntry, DossierPage, DossierRead, DossierRevision, DossierScope, DossierSource, DossierStatement,
  PageDraft } from "./dossier-model.ts"
import { emptyIndexFixtures, indexFixtures, indexTextFixtures, lastActivityFixture } from "./fixtures.ts"
import type { IndexGateway, UploadSourceRequest } from "./gateway.ts"
import type { IndexDocument, IndexScope, IndexSources } from "./navigation.ts"
import { indexParsers, textPart, type IndexOperation } from "./payloads.ts"
import type { UploadReceipt, UploadRequest } from "./upload-attempt.ts"

export type IndexMemory = IndexGateway & GatewayMemory<IndexOperation>

export interface IndexMemoryOptions {
  /** Keeps the operation ID of a new index or folder, and answers an identical repeat with the first receipt. */
  idempotentWrites?: boolean
  /** The largest file that it takes. 10 MiB by default. */
  maximumUploadBytes?: number
  /** Whether it makes indexes and folders. Yes by default. */
  creates?: boolean
  /** Whether it takes documents. Yes by default. */
  uploads?: boolean
  /** Whether dossiers can be edited. Yes by default. */
  dossierEditing?: boolean
  /** Whether a summary can be asked for. Yes by default. */
  summaries?: boolean
}

/** A saved revision of a dossier. */
interface SavedRevision {
  read: DossierRead
  pages: DossierPage[]
  draft: DossierDraft
}

const activityPageSize = 2

function refuse(message: string): never {
  throw new GatewayError("write-rejected", message, { writeOutcome: "Rejected" })
}

function found<T>(value: T | undefined, message: string): T {
  if (value === undefined) throw new GatewayError("rejected", message)
  return value
}

/**
 * An Index that lives in memory, for component tests. It starts with the records of the fixtures and applies edits to them. Of the
 * seeded dossier only the newest revision can be read. A saved dossier keeps its older revisions.
 */
export function createIndexMemory({ idempotentWrites = false, maximumUploadBytes = 10 * 1024 * 1024, creates = true, uploads = true,
  dossierEditing = true, summaries = true }: IndexMemoryOptions = {}): IndexMemory {
  const seed = structuredClone(indexFixtures)
  const catalog = indexParsers.catalog(seed.catalog, "")
  const read = indexParsers.dossier(seed.dossier, "")
  const page = indexParsers.dossierPage(seed.dossierPage, "")
  const index = found(catalog.indexes.find(({ shortKey }) => shortKey === "wire"), "The fixture has no index.")
  const key = ({ workspaceId, shortKey }: IndexScope) => workspaceId + "/" + shortKey
  const sources = new Map(catalog.indexes.map(item => [key(item), indexParsers.sources(structuredClone(emptyIndexFixtures.sources), "")]))
  sources.set(key(index), indexParsers.sources(seed.sources, ""))
  const texts = new Map(sources.get(key(index))!.documents.map(({ id }) =>
    [id, textPart(id === read.sources[0].id ? seed.document : structuredClone(indexTextFixtures.whole), "").markdown]))
  const dossiers = new Map(catalog.indexes.map(item => [key(item), new Map<string, SavedRevision[]>()]))
  const history = new Map<string, DossierRevision[]>()
  const receipts = new Map<string, { body: string; receipt: UploadReceipt }>()
  const requested = new Map<string, IndexDocument>()
  const { memory, run, once } = createMemory<IndexOperation>()

  const [link] = read.subpages
  dossiers.get(key(index))!.set(read.dossier.id, [{ read: { ...read, mainPage: whole(read.mainPage) }, pages: [whole(read.mainPage), whole(page)], draft: {
    dossierId: read.dossier.id, revisionId: read.dossier.revisionId, expectedRevisionId: read.dossier.revisionId, title: read.dossier.title,
    description: read.dossier.description, executiveSummary: read.executiveSummary, mainPage: editable(read.mainPage),
    subpages: [{ page: editable(page), whenToRead: "whenToRead" in link ? String(link.whenToRead) : "", parentPageId: link.parentPageId }],
    sourceIds: read.sources.map(({ id }) => id), statements: read.mainPage.statements,
  } }])
  history.set(read.dossier.id, [...indexParsers.dossierActivity(seed.dossierActivity, "").revisions,
    ...indexParsers.dossierActivity(structuredClone(lastActivityFixture), "").revisions])

  const sourcesOf = (scope: IndexScope): IndexSources => found(sources.get(key(scope)), "The index is unavailable.")
  const dossiersOf = (scope: IndexScope) => found(dossiers.get(key(scope)), "The index is unavailable.")
  const revisionsOf = (scope: DossierScope) => found(dossiersOf(scope).get(scope.dossierId), "The dossier is unavailable.")
  function revisionOf(scope: DossierScope & { revisionId?: string }) {
    const [newest, ...older] = revisionsOf(scope)
    if (scope.revisionId === undefined) return newest
    return found([newest, ...older].find(({ draft }) => draft.revisionId === scope.revisionId), "This revision of the dossier is unavailable.")
  }

  function write<T>(operation: IndexOperation, request: { operationId: string }, signal: AbortSignal | undefined, save: () => T) {
    return run(operation, request, signal, () => idempotentWrites ? once(request.operationId, request, save) : save())
  }

  function addFolder(scope: IndexScope, name: string) {
    const { folders } = sourcesOf(scope)
    if (folders.some(folder => folder.name === name)) refuse("A folder with this name already exists.")
    const folder = { id: crypto.randomUUID(), workspaceId: scope.workspaceId, indexKey: scope.shortKey, name }
    folders.push(folder)
    folders.sort((left, right) => left.name < right.name ? -1 : 1)
    return folder
  }

  function addDocument(scope: IndexScope, folderId: string, { fileName, contentBase64, title }: Pick<UploadRequest, "fileName" | "contentBase64" | "title">,
    description: string) {
    const { folders, documents } = sourcesOf(scope)
    const bytes = Uint8Array.from(atob(contentBase64), character => character.charCodeAt(0))
    if (!fileName.toLowerCase().endsWith(".md")) refuse("Choose a Markdown file ending in .md.")
    if (bytes.length > maximumUploadBytes) refuse("The file is larger than " + maximumUploadBytes + " bytes.")
    if (!folders.some(folder => folder.id === folderId)) refuse("The folder is unavailable.")
    if (documents.some(document => document.folderId === folderId && document.originalFileName === fileName))
      throw new GatewayError("write-rejected", "A document with that filename already exists in this folder.", { writeOutcome: "NotCommitted" })
    const id = "mem" + String(texts.size).padStart(5, "0")
    documents.push({ id, folderId, title: title ?? fileName.slice(0, -3), description, originalFileName: fileName })
    texts.set(id, new TextDecoder().decode(bytes))
    return { id, size: bytes.length }
  }

  /** Stores a revision in front of the older ones and answers with its entry. */
  function addRevision(scope: IndexScope, draft: DossierDraft, attached: DossierSource[], changes: DossierRevision["changes"]): DossierEntry {
    const entry = { id: draft.dossierId, revisionId: draft.revisionId, title: draft.title, description: draft.description }
    const pages = [draft.mainPage, ...draft.subpages.map(({ page }) => page)].map(page => rendered(page, draft.statements))
    const subpages = draft.subpages.map(({ parentPageId }, position) => {
      const { id, revisionId, title, markdown } = pages[position + 1]
      return { pageId: id, revisionId, title, parentPageId: parentPageId ?? null, hasContent: markdown.trim() !== "" }
    })
    const saved: SavedRevision = { draft, pages, read: { dossier: entry, executiveSummary: draft.executiveSummary, mainPage: pages[0], subpages, sources: attached } }
    dossiersOf(scope).set(entry.id, [saved, ...dossiersOf(scope).get(entry.id) ?? []])
    const past = history.get(entry.id) ?? []
    history.set(entry.id, [{ revisionId: entry.revisionId, sequence: (past.at(0)?.sequence ?? 0) + 1, createdAtUtc: new Date().toISOString(), changes }, ...past])
    return entry
  }

  function save(scope: IndexScope, draft: DossierDraft) {
    const previous = dossiersOf(scope).get(draft.dossierId)?.at(0)
    if ((previous?.draft.revisionId ?? null) !== draft.expectedRevisionId) refuse("The dossier changed. Reload it before editing.")
    const { documents } = sourcesOf(scope)
    const attached = draft.sourceIds.map(id => previous?.read.sources.find(source => source.id === id)
      ?? sourceOf(documents.find(document => document.id === id) ?? refuse("A source of the dossier is unavailable.")))
    return addRevision(scope, structuredClone(draft), attached, [{ kind: previous ? "revisionSaved" : "dossierCreated", subject: null }])
  }

  /** This memory calculates no digest. */
  function sourceOf({ id, originalFileName }: Pick<IndexDocument, "id" | "originalFileName">): DossierSource {
    return { id, originalFileName, size: new TextEncoder().encode(texts.get(id)).length, digest: "0".repeat(64) }
  }

  function uploadSource(request: UploadSourceRequest) {
    const { draft, read } = revisionOf(request)
    const executiveSummary = request.executiveSummary ?? draft.executiveSummary
    if (!executiveSummary.trim()) refuse("The dossier needs an executive summary.")
    const { folders } = sourcesOf(request)
    const folderId = request.folderId ?? (folders.find(({ name }) => name === "Dossier sources") ?? addFolder(request, "Dossier sources")).id
    const { id } = addDocument(request, folderId, request, "")
    return addRevision(request, { ...structuredClone(draft), revisionId: request.uploadRevisionId, expectedRevisionId: draft.revisionId, executiveSummary,
      sourceIds: [...draft.sourceIds, id] }, [...read.sources, sourceOf({ id, originalFileName: request.fileName })], [{ kind: "sourceAdded", subject: request.fileName }])
  }

  return {
    ...memory,
    idempotentWrites,
    maximumUploadBytes: uploads ? maximumUploadBytes : undefined,
    catalog: ({ signal } = {}) => run("catalog", undefined, signal, () => catalog),
    sources: (request, { signal } = {}) => run("sources", request, signal, () => sourcesOf(request)),
    document: (request, { signal } = {}) => run("document", request, signal, () => {
      found(sourcesOf(request).documents.find(({ id }) => id === request.documentId), "The document is unavailable.")
      return { markdown: texts.get(request.documentId)! }
    }),
    dossiers: (request, { signal } = {}) => run("dossiers", request, signal, () => ({ dossiers: [...dossiersOf(request).values()].map(([{ read }]) => read.dossier) })),
    dossier: (request, { signal } = {}) => run("dossier", request, signal, () => revisionOf(request).read),
    dossierPage: (request, { signal } = {}) => run("dossierPage", request, signal, () =>
      found(revisionOf(request).pages.find(({ id }) => id === request.pageId), "The dossier page is unavailable.")),
    dossierSource: (request, { signal } = {}) => run("dossierSource", request, signal, () => {
      found(revisionOf(request).read.sources.find(({ id }) => id === request.documentId), "The dossier source is unavailable.")
      return { markdown: texts.get(request.documentId)! }
    }),
    dossierActivity: (request, { signal } = {}) => run("dossierActivity", request, signal, () => {
      revisionsOf(request)
      const rest = history.get(request.dossierId)!.filter(({ sequence }) => request.beforeSequence == null || sequence < request.beforeSequence)
      const revisions = rest.slice(0, activityPageSize)
      return { revisions, nextBeforeSequence: rest.length > revisions.length ? revisions.at(-1)!.sequence : null }
    }),
    createIndex: creates ? (request, { signal } = {}) => write("createIndex", request, signal, () => {
      const { workspaceId, shortKey, title, description } = request
      if (!catalog.workspaces.some(({ id }) => id === workspaceId)) refuse("The workspace is unavailable.")
      if (sources.has(key(request))) refuse("An index with this short key already exists.")
      const created = { workspaceId, shortKey, title, description }
      catalog.indexes.push(created)
      sources.set(key(created), { folders: [], documents: [] })
      dossiers.set(key(created), new Map())
      return created
    }) : undefined,
    createFolder: creates ? (request, { signal } = {}) => write("createFolder", request, signal, () => addFolder(request, request.name)) : undefined,
    upload: uploads ? (request, { signal } = {}) => run("upload", request, signal, () => {
      const body = JSON.stringify(request)
      const known = receipts.get(request.uploadId)
      if (known && known.body !== body) refuse("This upload ID belongs to another file.")
      if (known) return { receipt: known.receipt, created: false }
      const { id, size } = addDocument(request, request.folderId, request, request.description)
      const receipt = { uploadId: request.uploadId, destination: { workspaceId: request.workspaceId, shortKey: request.shortKey }, documentId: id,
        folderId: request.folderId, originalFileName: request.fileName, size }
      receipts.set(request.uploadId, { body, receipt })
      return { receipt, created: true }
    }) : undefined,
    // The ID of the new revision names the edit, so an identical repeat has its receipt without an operation ID.
    dossierEditing: dossierEditing ? {
      draft: (request, { signal } = {}) => run("dossierDraft", request, signal, () => {
        const { draft } = revisionOf(request)
        return { ...draft, expectedRevisionId: draft.revisionId }
      }),
      save: (request, { signal } = {}) => run("saveDossier", request, signal, () => once(request.draft.revisionId, request, () => save(request, request.draft))),
      uploadSource: (request, { signal } = {}) => run("uploadSource", request, signal, () =>
        once(request.uploadRevisionId, request, () => uploadSource(request))),
    } : undefined,
    summaries: summaries ? {
      request: (request, { signal } = {}) => run("requestSummary", request, signal, () => {
        const requestId = crypto.randomUUID()
        requested.set(requestId, found(sourcesOf(request).documents.find(({ id }) => id === request.documentId), "The document is unavailable."))
        return { requestId, delivery: "accepted" as const }
      }),
      // The summary is there at the first look.
      status: (request, { signal } = {}) => run("summaryStatus", request, signal, () => {
        const document = found(requested.get(request.requestId), "The summary request is unavailable.")
        document.description = "A summary of " + document.title + "."
        return { completed: true, title: document.title, description: document.description }
      }),
    } : undefined,
  }
}

/** A page as it is read, with the text of its statements in place. */
function rendered({ id, title, markdown, embeds }: PageDraft, statements: readonly DossierStatement[]): DossierPage {
  const placed = embeds.map(({ statementRevisionId, offset }) => ({ offset, statement: found(statements.find(({ revisionId }) =>
    revisionId === statementRevisionId), "The dossier lacks a statement that a page embeds.") }))
  const parts = placed.map(({ offset, statement }, index) => markdown.slice(placed[index - 1]?.offset ?? 0, offset) + statement.markdown)
  return { id, revisionId: crypto.randomUUID(), title, markdown: parts.join("") + markdown.slice(placed.at(-1)?.offset ?? 0),
    statements: [...new Set(placed.map(({ statement }) => statement))] }
}

/** The page that a person edits: the statements stand at their places and not in the text. */
function editable({ id, title, markdown, statements }: DossierPage): PageDraft {
  let authored = markdown
  const embeds = statements.map(statement => {
    const offset = authored.indexOf(statement.markdown)
    authored = authored.slice(0, offset) + authored.slice(offset + statement.markdown.length)
    return { statementRevisionId: statement.revisionId, offset }
  })
  return { id, title, markdown: authored, embeds }
}

/** A page as a gateway answers it. */
function whole({ window: _, ...page }: DossierPage): DossierPage {
  return page
}
