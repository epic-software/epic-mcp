import { list, nullable, number, optional, shape, text, type Parser } from "@epic/web-ui/payload"
import type { FindingExcerpt, FindingReceipt, FindingRecord, FindingsPage, FindingSummary, ReviewFinding } from "./gateway.ts"

/** What a server sends for each operation. */
export interface ReviewPayloads {
  findings: FindingsPage
  finding: FindingRecord
  excerpt: { excerpt: FindingExcerpt | null }
}
export type ReviewOperation = keyof ReviewPayloads

/** The members of a finding that every server sends. A source that also has to name the owner and the repository adds them. */
export const findingMembers = {
  workspaceId: text, scanId: text, findingId: text, branch: text, head: text, digest: text, title: text, impact: text,
  location: text, investigator: text, verifier: text, verifiedAt: text, proofHash: text,
}
const finding = shape<ReviewFinding>({
  ...findingMembers, owner: optional(nullable(text)), repository: optional(nullable(text)), repositoryName: optional(nullable(text)),
})

export const findingReceipt = shape<FindingReceipt>({ version: number, flagId: text, revision: text, state: text, head: text, branch: text, model: text,
  level: text, checkedAt: text, checkHash: text, verdict: text, at: text, author: optional(nullable(text)) })
export const findingSummary = shape<FindingSummary>({ scanId: text, findingId: text, title: text, location: text, state: text, publishedAt: text,
  updatedAt: text, author: optional(nullable(text)) })
export const findingExcerpt = shape<FindingExcerpt>({ firstLine: number, line: number, lines: list(text) })

/** `own` is what an adapter knows about its reader, so no server answer sets it. */
const record = shape<Omit<FindingRecord, "own">>({ finding, publishedAt: text, history: list(findingReceipt), before: nullable(number) })

/** One parser per operation. An operation without a parser does not compile. */
export const reviewParsers: { [K in ReviewOperation]: Parser<ReviewPayloads[K]> } = {
  findings: shape<FindingsPage>({ items: list(findingSummary), next: nullable(text) }),
  finding: record,
  excerpt: shape<ReviewPayloads["excerpt"]>({ excerpt: nullable(findingExcerpt) }),
}
