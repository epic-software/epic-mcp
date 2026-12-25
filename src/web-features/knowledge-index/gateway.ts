import type { CallOptions } from "../gateway.ts"
import type { DossierActivityPage, DossierDraft, DossierEntry, DossierPage, DossierRead, DossierScope } from "./dossier-model.ts"
import type { IndexCatalog, IndexFolder, IndexScope, IndexSources, KnowledgeIndex } from "./navigation.ts"
import type { UploadRequest, UploadResult } from "./upload-attempt.ts"

/** What a write carries that has no ID of its own. An upload, a saved revision and an added source have one. */
export interface IndexWrite {
  /**
   * Names one edit. The view makes it and sends it again with an identical repeat of an edit whose outcome is unknown.
   * An adapter whose server takes no operation ID leaves it out.
   */
  operationId: string
}

export type DocumentAddress = IndexScope & { documentId: string }
export type DossierRevisionAddress = DossierScope & { revisionId: string }

/** A whole Markdown text. The adapter has joined its windows. */
export interface IndexText {
  markdown: string
}

export interface DossierList {
  dossiers: DossierEntry[]
}

export type DossierActivityRequest = DossierScope & {
  /** Answers with the revisions before this sequence. Null or absent starts at the newest one. */
  beforeSequence?: number | null
}

export type CreateIndexRequest = IndexScope & IndexWrite & { title: string; description: string }
export type CreateFolderRequest = IndexScope & IndexWrite & { name: string }

/** The draft names its dossier, its new revision and the revision it replaces. */
export type SaveDossierRequest = IndexScope & { draft: DossierDraft }

export type UploadSourceRequest = DossierScope & {
  /** The ID of the revision that the upload makes. An identical repeat carries the same one. */
  uploadRevisionId: string
  folderId: string | null
  fileName: string
  contentBase64: string
  title: string | null
  executiveSummary: string | null
}

export type SummaryRequest = DocumentAddress & { suggestTitle: boolean }

export interface SummaryDelivery {
  requestId: string
  delivery: "accepted" | "unknown" | "rejected"
}

export interface SummaryStatus {
  completed: boolean
  title: string
  description: string
}

/** What a server needs to have a dossier edited. */
export interface IndexDossierEditing {
  /** The newest revision as the draft that a save takes. */
  draft(request: DossierScope, options?: CallOptions): Promise<DossierDraft>
  /** Answers with the entry of the saved revision. */
  save(request: SaveDossierRequest, options?: CallOptions): Promise<DossierEntry>
  /** Stores a document and attaches it to the newest revision. Answers with the entry of the new revision. */
  uploadSource(request: UploadSourceRequest, options?: CallOptions): Promise<DossierEntry>
}

/** Summaries that the model of the host application writes. */
export interface IndexSummaries {
  request(request: SummaryRequest, options?: CallOptions): Promise<SummaryDelivery>
  status(request: { requestId: string }, options?: CallOptions): Promise<SummaryStatus>
}

/**
 * The operations of Index, without a word about how they travel. Each shell has an adapter.
 * An adapter parses every answer with the shared parsers, checks that it belongs to the request, and rejects with a
 * `GatewayError`. A list and a text are whole: the adapter follows the pages of its server and answers with everything or
 * fails. Only the activity of a dossier comes in pages, which the view asks for one by one.
 * An optional member that is absent says that the server has no such feature.
 */
export interface IndexGateway {
  /** Whether the server keeps the ID of a write, and so answers an identical repeat from its record. */
  readonly idempotentWrites?: boolean
  /** The largest file that the server takes, in bytes. Absent together with every upload. */
  readonly maximumUploadBytes?: number
  /** The workspaces that the reader sees here, with every index of them. */
  catalog(options?: CallOptions): Promise<IndexCatalog>
  /** Every folder and every document of one index. */
  sources(request: IndexScope, options?: CallOptions): Promise<IndexSources>
  document(request: DocumentAddress, options?: CallOptions): Promise<IndexText>
  dossiers(request: IndexScope, options?: CallOptions): Promise<DossierList>
  /** The newest revision, or the one that is named, with the whole text of its main page. */
  dossier(request: DossierScope & { revisionId?: string }, options?: CallOptions): Promise<DossierRead>
  /** One page of a saved revision of the dossier. `revisionId` is that of the dossier and not that of the page. */
  dossierPage(request: DossierRevisionAddress & { pageId: string }, options?: CallOptions): Promise<DossierPage>
  /** The text of a document that a saved revision attaches. */
  dossierSource(request: DossierRevisionAddress & { documentId: string }, options?: CallOptions): Promise<IndexText>
  /** One page of the history, newest first. `nextBeforeSequence` is null at the end. */
  dossierActivity(request: DossierActivityRequest, options?: CallOptions): Promise<DossierActivityPage>
  createIndex?(request: CreateIndexRequest, options?: CallOptions): Promise<KnowledgeIndex>
  createFolder?(request: CreateFolderRequest, options?: CallOptions): Promise<IndexFolder>
  /** `uploadId` names the edit: an identical repeat answers with the first receipt and `created` false. */
  upload?(request: UploadRequest, options?: CallOptions): Promise<UploadResult>
  /** Absent: a dossier is read and not changed here. */
  readonly dossierEditing?: IndexDossierEditing
  /** Absent: nothing here writes a summary. */
  readonly summaries?: IndexSummaries
}
