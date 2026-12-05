import { PayloadMismatch, flag, list, nullable, number, oneOf, optional, shape, text, type Parser } from "@epic/web-ui/payload"
import {
  dossierChangeKinds, type DossierActivityPage, type DossierChange, type DossierDraft, type DossierEntry, type DossierLink,
  type DossierPage, type DossierRead, type DossierRevision, type DossierSource, type DossierStatement, type PageDraft,
  type PageLinkDraft, type SourceReference,
} from "./dossier-model.ts"
import type { IndexCatalog, IndexDocument, IndexFolder, IndexSources, KnowledgeIndex, Workspace } from "./index-navigation.ts"
import type { UploadReceipt, UploadResult } from "./upload-attempt.ts"

// Parsers for the Index tool results. Each one mirrors a type of the Index app, which mirrors the C# record
// the tool returns: a member the server can leave empty is written as null, never left out.

/** Where one part of a long text lies in the whole text. The server sends long text in parts of at most 50000 characters. */
export type TextWindow = { offset: number; length: number; totalLength: number; nextOffset: number | null; truncation: string | null }
type Windowed = { window: TextWindow }
type Markdown = { dataNotice: string; markdown: string } & Windowed
type SummaryReservation = { requestId: string; suggestTitle: boolean }
type SummaryStatus = { completed: boolean; title: string; description: string }

/** What each Index operation returns. */
export type IndexResults = {
  catalog: IndexCatalog
  sources: IndexSources
  read: Markdown
  dossiers: { dossiers: DossierEntry[] }
  dossier: Omit<DossierRead, "mainPage"> & { dataNotice: string; mainPage: DossierPage & Windowed }
  dossierActivity: DossierActivityPage
  dossierPage: DossierPage & Windowed & { dataNotice: string }
  dossierSource: Markdown
  dossierEdit: DossierDraft
  dossierSave: DossierEntry
  dossierUpload: DossierEntry
  create: KnowledgeIndex
  createFolder: IndexFolder
  upload: UploadResult
  requestSummary: SummaryReservation
  summaryStatus: SummaryStatus
}

const textWindow = shape<TextWindow>({
  offset: number, length: number, totalLength: number, nextOffset: nullable(number), truncation: nullable(text),
})
const markdown = shape<Markdown>({ dataNotice: text, markdown: text, window: textWindow })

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
const page = shape<DossierPage & Windowed>({
  id: text, revisionId: text, title: text, markdown: text, window: textWindow, statements: list(statement),
})
const dossierPage = shape<IndexResults["dossierPage"]>({
  dataNotice: text, id: text, revisionId: text, title: text, markdown: text, window: textWindow, statements: list(statement),
})
const dossier = shape<IndexResults["dossier"]>({
  dataNotice: text,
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
const dossierDraft = shape<DossierDraft>({
  dossierId: text,
  revisionId: text,
  expectedRevisionId: nullable(text),
  title: text,
  description: text,
  executiveSummary: text,
  mainPage: pageDraft,
  // The server leaves parentPageId out of a top-level page and never writes it as null.
  subpages: list(shape<PageLinkDraft>({ page: pageDraft, whenToRead: text, parentPageId: optional(text) })),
  sourceIds: list(text),
  statements: list(statement),
})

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
export const indexParsers: { [K in keyof IndexResults]: Parser<IndexResults[K]> } = {
  catalog,
  sources,
  read: markdown,
  dossiers: shape<IndexResults["dossiers"]>({ dossiers: list(dossierEntry) }),
  dossier,
  dossierActivity,
  dossierPage,
  dossierSource: markdown,
  dossierEdit: dossierDraft,
  dossierSave: dossierEntry,
  dossierUpload: dossierEntry,
  create: knowledgeIndex,
  createFolder: folder,
  upload,
  requestSummary: shape<SummaryReservation>({ requestId: text, suggestTitle: flag }),
  summaryStatus: shape<SummaryStatus>({ completed: flag, title: text, description: text }),
}
