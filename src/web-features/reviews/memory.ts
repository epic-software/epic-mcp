import { GatewayError } from "../errors.ts"
import { createMemory, type GatewayMemory } from "../memory.ts"
import { firstHistoryFixture, lastFindingsFixture, reviewFixtures } from "./fixtures.ts"
import type { FindingAddress, FindingRecord, ReviewGateway } from "./gateway.ts"
import { reviewParsers, type ReviewOperation } from "./payloads.ts"

export type ReviewMemory = ReviewGateway & GatewayMemory<ReviewOperation>

export interface ReviewMemoryOptions {
  /** Whether it reads code. Yes by default. */
  excerpt?: boolean
  /** The most findings of a page, and the most entries of a history. 25 by default. */
  pageSize?: number
}

function refuse(message: string): never {
  throw new GatewayError("rejected", message)
}

/**
 * The findings of one workspace that live in memory, for component tests. They are the records of the fixtures. Only the first
 * finding has a history of more than one entry and an excerpt. A cursor belongs to its workspace, as on a server.
 */
export function createReviewMemory({ excerpt = true, pageSize = 25 }: ReviewMemoryOptions = {}): ReviewMemory {
  const seed = structuredClone(reviewFixtures)
  const newest = reviewParsers.finding(seed.finding, "")
  const first = reviewParsers.finding(structuredClone(firstHistoryFixture), "")
  const code = reviewParsers.excerpt(seed.excerpt, "")
  const { finding: original } = newest
  const key = ({ scanId, findingId }: Pick<FindingAddress, "scanId" | "findingId">) => scanId + "/" + findingId
  const rows = [...new Map([seed.findings, structuredClone(lastFindingsFixture)].flatMap(page => reviewParsers.findings(page, "").items)
    .map(row => [key(row), row])).values()]
  const records = new Map<string, FindingRecord>(rows.map(row => [key(row), {
    finding: { ...original, scanId: row.scanId, findingId: row.findingId, title: row.title, location: row.location },
    publishedAt: row.publishedAt,
    history: [{ ...first.history[0], state: row.state, at: row.updatedAt, author: row.author }],
    before: null,
  }]))
  records.set(key(original), { ...newest, history: [...first.history, ...newest.history], before: null })
  const { memory, run } = createMemory<ReviewOperation>()

  function recordOf(request: FindingAddress) {
    if (request.workspaceId !== original.workspaceId) refuse("The workspace is unavailable.")
    return records.get(key(request)) ?? refuse("The finding is unavailable.")
  }

  return {
    ...memory,
    findings: (request, { signal } = {}) => run("findings", request, signal, () => {
      const { workspaceId, cursor } = request
      const [, owner, place] = /^(.+):(\d+)$/.exec(cursor ?? workspaceId + ":0") ?? refuse("The cursor is malformed.")
      if (owner !== workspaceId) refuse("The cursor belongs to another workspace.")
      const start = Number(place)
      const end = start + pageSize
      const all = workspaceId === original.workspaceId ? rows : []
      return { items: all.slice(start, end), next: end < all.length ? workspaceId + ":" + end : null }
    }),
    finding: (request, { signal } = {}) => run("finding", request, signal, () => {
      const record = recordOf(request)
      const earlier = record.history.filter(({ version }) => request.before == null || version < request.before)
      const history = earlier.slice(-pageSize)
      return { ...record, history, before: earlier.length > history.length ? history[0].version : null }
    }),
    excerpt: excerpt ? (request, { signal } = {}) => run("excerpt", request, signal, () => {
      const { finding } = recordOf(request)
      if (finding.proofHash !== request.digest) refuse("The finding is unavailable.")
      return key(finding) === key(original) ? code : { excerpt: null }
    }) : undefined,
  }
}
