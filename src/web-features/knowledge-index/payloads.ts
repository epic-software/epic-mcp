import type { GatewayError } from "../errors.ts"
import { PayloadMismatch, flag, list, nullable, number, oneOf, optional, shape, text, type Parser } from "@epic/web-ui/payload"
import {
  dossierChangeKinds, type DossierActivityPage, type DossierChange, type DossierDraft, type DossierEntry, type DossierLink,
  type DossierPage, type DossierRead, type DossierRevision, type DossierSource, type DossierStatement, type PageDraft,
  type PageLinkDraft, type SourceReference,
} from "./dossier-model.ts"
import type { DossierList, SummaryStatus } from "./gateway.ts"
import type { IndexCatalog, IndexDocument, IndexFolder, IndexSources, KnowledgeIndex, Workspace } from "./navigation.ts"
import type { UploadReceipt, UploadResult } from "./upload-attempt.ts"

// Parsers for the Index answers. Each one mirrors a type of the views, which mirrors the record that the server
// returns: a member the server can leave empty is written as null, never left out.

/** Where a part of a text ends. Null: this part is the last one. */
export interface TextWindow {
  nextOffset: number | null
}

/** One part of a Markdown text as a server sends it. Without a window the text is whole. */
export interface TextPart {
  markdown: string
  window?: TextWindow
}

export interface SummaryReservation {
  requestId: string
  suggestTitle: boolean
}

/** What a server sends for each operation, before an adapter has joined its parts. */
export interface IndexPayloads {
  catalog: IndexCatalog
  sources: IndexSources
  document: TextPart
  dossiers: DossierList
  dossier: DossierRead
  dossierPage: DossierPage
  dossierSource: TextPart
  dossierActivity: DossierActivityPage
  createIndex: KnowledgeIndex
  createFolder: IndexFolder
  upload: UploadResult
  dossierDraft: DossierDraft
  saveDossier: DossierEntry
  uploadSource: DossierEntry
  requestSummary: SummaryReservation
  summaryStatus: SummaryStatus
}
export type IndexOperation = keyof IndexPayloads

const window = optional(shape<TextWindow>({ nextOffset: nullable(number) }))
export const textPart = shape<TextPart>({ markdown: text, window })

const knowledgeIndex = shape<KnowledgeIndex>({ workspaceId: text, shortKey: text, title: text, description: text })
const folder = shape<IndexFolder>({ id: text, workspaceId: text, indexKey: text, name: text })
const catalog = shape<IndexCatalog>({
  workspaces: list(shape<Workspace>({ id: text, name: text, code: text })),
  indexes: list(knowledgeIndex),
})
const sources = shape<IndexSources>({
  folders: list(folder),
  documents: list(shape<IndexDocument>({ id: text, folderId: text, title: text, description: text, originalFileName: text })),
})

const dossierEntry = shape<DossierEntry>({ id: text, revisionId: text, title: text, description: text })
const statement = shape<DossierStatement>({
  id: text,
  revisionId: text,
  markdown: text,
  sources: list(shape<SourceReference>({
    title: text,
    locator: text,
    documentId: nullable(text),
    passageLocation: nullable(text),
    exactPassage: text,
    retrievedAt: text,
    publication: nullable(text),
    publishedOn: nullable(text),
  })),
})
const page = shape<DossierPage>({ id: text, revisionId: text, title: text, markdown: text, statements: list(statement), window })
const dossier = shape<DossierRead>({
  dossier: dossierEntry,
  executiveSummary: text,
  mainPage: page,
  subpages: list(shape<DossierLink>({ pageId: text, revisionId: text, title: text, parentPageId: nullable(text), hasContent: flag })),
  sources: list(shape<DossierSource>({ id: text, originalFileName: text, size: number, digest: text })),
})

const activityTimestamp: Parser<string> = (value, path) => {
  const timestamp = text(value, path)
  if (Number.isNaN(Date.parse(timestamp))) throw new PayloadMismatch(`${path} must be a valid timestamp`)
  return timestamp
}

const dossierActivity = shape<DossierActivityPage>({
  revisions: list(shape<DossierRevision>({
    revisionId: text,
    sequence: number,
    createdAtUtc: nullable(activityTimestamp),
    changes: list(shape<DossierChange>({ kind: oneOf(...dossierChangeKinds), subject: nullable(text) })),
  })),
  nextBeforeSequence: nullable(number),
})

const pageDraft = shape<PageDraft>({
  id: text,
  title: text,
  markdown: text,
  embeds: list(shape<PageDraft["embeds"][number]>({ statementRevisionId: text, offset: number })),
})
const noticedDraft = shape<DossierDraft & { dataNotice?: string }>({
  dataNotice: optional(text),
  dossierId: text,
  revisionId: text,
  expectedRevisionId: nullable(text),
  title: text,
  description: text,
  executiveSummary: text,
  mainPage: pageDraft,
  // A page at the top has no parent: the Epic server leaves parentPageId out, and an editor and another server may write null.
  subpages: list(shape<PageLinkDraft>({ page: pageDraft, whenToRead: text, parentPageId: optional(nullable(text)) })),
  sourceIds: list(text),
  statements: list(statement),
})

/** The server puts a notice for a model in front of the text of a draft. It is no part of the draft, so a save does not send it back. */
const dossierDraft: Parser<DossierDraft> = (value, path) => {
  const { dataNotice: _notice, ...draft } = noticedDraft(value, path)
  return draft
}

const upload = shape<UploadResult>({
  receipt: shape<UploadReceipt>({
    uploadId: text,
    destination: shape<UploadReceipt["destination"]>({ workspaceId: text, shortKey: text }),
    documentId: text,
    folderId: text,
    originalFileName: text,
    size: number,
  }),
  created: flag,
})

/** One parser per Index operation. An operation without a parser does not compile. */
export const indexParsers: { [K in IndexOperation]: Parser<IndexPayloads[K]> } = {
  catalog,
  sources,
  document: textPart,
  dossiers: shape<DossierList>({ dossiers: list(dossierEntry) }),
  dossier,
  dossierPage: page,
  dossierSource: textPart,
  dossierActivity,
  createIndex: knowledgeIndex,
  createFolder: folder,
  upload,
  dossierDraft,
  saveDossier: dossierEntry,
  uploadSource: dossierEntry,
  requestSummary: shape<SummaryReservation>({ requestId: text, suggestTitle: flag }),
  summaryStatus: shape<SummaryStatus>({ completed: flag, title: text, description: text }),
}

/**
 * Reads the parts of a text until the server names no next one, and answers with the first part, its text whole and its
 * window left out. A next offset that is not the end of the text read so far is refused: a text is never shown with a gap.
 */
export async function wholeText<Part extends TextPart>(first: Part, next: (offset: number) => Promise<TextPart>,
  invalid: () => GatewayError): Promise<Omit<Part, "window">> {
  const { window, ...record } = first
  let markdown = first.markdown
  let offset = window?.nextOffset ?? null
  while (offset !== null) {
    if (offset === 0 || offset !== markdown.length) throw invalid()
    const part = await next(offset)
    const after = part.window?.nextOffset ?? null
    markdown += part.markdown
    if (after !== null && after <= offset) throw invalid()
    offset = after
  }
  return { ...record, markdown }
}

/** Refuses a list that its server says is one page of more. */
export function wholeList<List extends object>(list: List, invalid: () => GatewayError): List {
  if ("next" in list && list.next !== null) throw invalid()
  return list
}
