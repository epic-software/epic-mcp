import type { CallOptions } from "../gateway.ts"

/** One row of the findings of a workspace. The title and the location are text that a person wrote or approved. */
export interface FindingSummary {
  scanId: string
  findingId: string
  title: string
  location: string
  state: string
  publishedAt: string
  updatedAt: string
  /** The name of the person who published it. Absent or null when the server gives none. */
  author?: string | null
}

export interface FindingsPage {
  /** Newest activity first, at most 25. A later page can repeat a finding whose state changed since the first one. */
  items: FindingSummary[]
  /** Asks for the page after this one. Null: this page is the last one. The text has no meaning for a reader. */
  next: string | null
}

/** The approved original. It never changes, whatever happens to the finding later. */
export interface ReviewFinding {
  workspaceId: string
  scanId: string
  findingId: string
  /** The ID of the account that approved it. A server can keep it to itself. */
  owner?: string | null
  /** The fingerprint of the repository. A reader cannot recognize it, so the view does not show it as a name. */
  repository?: string | null
  /** The name of the repository, when the shell knows it. */
  repositoryName?: string | null
  branch: string
  head: string
  digest: string
  title: string
  impact: string
  location: string
  investigator: string
  verifier: string
  verifiedAt: string
  /** Names the evidence. An excerpt is asked for by it. */
  proofHash: string
}

/** One published state of a finding, with the time and the person that the server recorded. */
export interface FindingReceipt {
  version: number
  flagId: string
  revision: string
  state: string
  head: string
  branch: string
  model: string
  level: string
  checkedAt: string
  checkHash: string
  verdict: string
  at: string
  author?: string | null
}

export interface FindingRecord {
  finding: ReviewFinding
  publishedAt: string
  /** Oldest first, at most 25. Without `before` in the request these are the newest ones. */
  history: FindingReceipt[]
  /** Asks for the entries before these. Null: the first entry is among them. */
  before: number | null
  /** The reader approved this finding. Absent when the shell cannot tell. */
  own?: boolean
}

/** Committed code around the location of a finding, read where the checkout is. */
export interface FindingExcerpt {
  firstLine: number
  /** The line that the finding names. */
  line: number
  lines: string[]
}

export interface FindingsRequest {
  workspaceId: string
  /** The `next` of an earlier page, unchanged. Null or absent asks for the first page. */
  cursor?: string | null
}

export interface FindingAddress {
  workspaceId: string
  scanId: string
  findingId: string
}

export type FindingRequest = FindingAddress & {
  /** The `before` of an earlier answer. Null or absent asks for the newest entries. */
  before?: number | null
}

export type ExcerptRequest = FindingAddress & {
  /** The `proofHash` of the finding that the reader sees. */
  digest: string
}

/**
 * The findings that people approved for a workspace, without a word about how they travel. Each shell has an adapter.
 * An adapter parses every answer with the shared parsers, checks that it belongs to the request, and rejects with a
 * `GatewayError`. Every operation is one read. Nothing here follows the server.
 * A cursor that the server refuses, because it is malformed or belongs to another workspace, is a refusal. The adapter
 * does not start again from the first page by itself.
 * A `GatewayError` with the member `account` says that the reader became another one since the first page. The view then
 * drops what it shows and reads the first page again.
 */
export interface ReviewGateway {
  findings(request: FindingsRequest, options?: CallOptions): Promise<FindingsPage>
  finding(request: FindingRequest, options?: CallOptions): Promise<FindingRecord>
  /** Absent: this shell has no checkout to read code from. A null excerpt says that this finding has no code here. */
  excerpt?(request: ExcerptRequest, options?: CallOptions): Promise<{ excerpt: FindingExcerpt | null }>
}
