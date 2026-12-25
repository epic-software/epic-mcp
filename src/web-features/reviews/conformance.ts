import { equal, operationCases, refusal, settle, type ConformanceAnswer, type ConformanceCase, type ConformanceOptions, type OperationCall,
  type OperationCheck } from "../conformance.ts"
import { firstHistoryFixture, lastFindingsFixture, reviewFixtures } from "./fixtures.ts"
import type { ReviewGateway } from "./gateway.ts"
import { reviewParsers, type ReviewOperation, type ReviewPayloads } from "./payloads.ts"

export type { ConformanceAnswer, ConformanceCase, ConformanceFailure } from "../conformance.ts"

/** What a request asked for, as the fake transport reads it from what the adapter sent. A member that was not sent is null. */
export interface ReviewPlace {
  workspaceId: string | null
  cursor: string | null
  scanId: string | null
  findingId: string | null
  before: number | null
  digest: string | null
}
export type ConformanceCall = OperationCall<ReviewOperation> & { place: ReviewPlace }
export type ConformanceServer = (call: ConformanceCall) => Promise<ConformanceAnswer>

/** Reviews has no write yet, so the options about writes say nothing here. */
export interface ConformanceTarget extends Pick<ConformanceOptions, "hosted" | "wording"> {
  /**
   * The adapter over a fake transport. The transport passes every request to the server, with the signal it was given,
   * turns an envelope into a successful answer and a failure into its own kind of failure, and passes a rejection on.
   */
  connect(server: ConformanceServer): ReviewGateway
  /** Whether the shell reads code of the reviewed commit. Yes by default. */
  excerpt?: boolean
}

const clone = structuredClone
const fixture = <K extends ReviewOperation>(operation: K) =>
  reviewParsers[operation](clone(reviewFixtures[operation]), "") as ReviewPayloads[K]

const record = fixture("finding")
const { workspaceId, scanId, findingId, proofHash: digest } = record.finding
const address = { workspaceId, scanId, findingId }
const other = "10000000-0000-0000-0000-0000000000ff"
/** Characters that an address, a query and a header treat in their own ways. */
const opaque = "a+b/c==&cursor=?#% d:1"
const nowhere: ReviewPlace = { workspaceId: null, cursor: null, scanId: null, findingId: null, before: null, digest: null }

type Request = OperationCheck<ReviewGateway>["request"]
const read = (operation: ReviewOperation, request: Request): OperationCheck<ReviewGateway> =>
  ({ envelope: reviewFixtures[operation], answer: fixture(operation), unusable: [{}, null, "<!doctype html>"], request })

const reads = {
  findings: read("findings", (gateway, options) => gateway.findings({ workspaceId }, options)),
  finding: read("finding", (gateway, options) => gateway.finding(address, options)),
}
const excerptRead = read("excerpt", async (gateway, options) => {
  if (!gateway.excerpt) throw new Error("The gateway lacks an operation. Say so with the option excerpt.")
  return gateway.excerpt({ ...address, digest }, options)
})

/**
 * What every adapter of `ReviewGateway` has to do, whatever its transport is. The cases belong to no test runner:
 * register each one under its name and await `run`, which rejects with the first difference.
 */
export function reviewConformance({ connect, excerpt = true, ...options }: ConformanceTarget): ConformanceCase[] {
  // The shared cases name no place, so their server may ignore it.
  const cases = operationCases<ReviewGateway, ReviewOperation>(connect, { ...reads, ...excerpt && { excerpt: excerptRead } }, options)
  function check(name: string, run: () => Promise<void>) { cases.push({ name, run }) }

  /** Runs one request against one answer, and checks that the adapter sent it once and asked for exactly this. */
  async function exchange(request: Request, answer: ConformanceAnswer, place: Partial<ReviewPlace>) {
    const sent: ReviewPlace[] = []
    const outcome = await settle(request(connect(async call => {
      sent.push(call.place)
      return clone(answer)
    })))
    equal(sent, [{ ...nowhere, ...place }], "what was asked")
    return outcome
  }

  function answered(outcome: PromiseSettledResult<unknown>, value: unknown) {
    if (outcome.status === "rejected") throw outcome.reason
    equal(outcome.value, value, "the answer")
  }

  check("findings asks for the first page without a cursor", async () => {
    for (const cursor of [undefined, null])
      answered(await exchange(gateway => gateway.findings({ workspaceId, cursor }), { envelope: reviewFixtures.findings }, { workspaceId }), fixture("findings"))
  })

  check("findings passes the cursor on unchanged and answers the last page", async () => {
    for (const cursor of [fixture("findings").next, opaque]) {
      const outcome = await exchange(gateway => gateway.findings({ workspaceId, cursor }), { envelope: lastFindingsFixture }, { workspaceId, cursor })
      answered(outcome, reviewParsers.findings(clone(lastFindingsFixture), ""))
    }
  })

  check("findings answers a row that an earlier page had", async () => {
    // The view knows what it shows. An adapter that dropped the row would also have to know which page was the first.
    const gateway = connect(async ({ place }) => ({ envelope: clone(place.cursor === null ? reviewFixtures.findings : lastFindingsFixture) }))
    const { items: [shown], next: cursor } = await gateway.findings({ workspaceId })
    const { items: [repeated] } = await gateway.findings({ workspaceId, cursor })
    equal(repeated, shown, "the repeated row")
  })

  check("findings answers a workspace without findings", async () => {
    const empty = { items: [], next: null }
    answered(await exchange(gateway => gateway.findings({ workspaceId }), { envelope: empty }, { workspaceId }), empty)
  })

  for (const [name, request] of [
    ["a malformed cursor", { workspaceId, cursor: opaque }],
    ["the cursor of another workspace", { workspaceId: other, cursor: fixture("findings").next }],
  ] as const) check("findings reports the refusal of " + name + " and does not start again", async () => {
    const failure = { kind: "rejected", message: "The cursor is not valid here.", code: "MOD103" } as const
    refusal(await exchange(gateway => gateway.findings(request), { failure }, request), { kind: failure.kind, code: failure.code })
  })

  check("finding answers the newest history and passes the place before it on", async () => {
    for (const [before, envelope] of [[undefined, reviewFixtures.finding], [record.before, firstHistoryFixture]] as const) {
      const outcome = await exchange(gateway => gateway.finding({ ...address, before }), { envelope }, { ...address, before: before ?? null })
      answered(outcome, reviewParsers.finding(clone(envelope), ""))
    }
  })

  check("finding refuses the record of another finding", async () => {
    for (const change of [{ findingId: other }, { scanId: other }]) {
      const envelope = { ...record, finding: { ...record.finding, ...change } }
      refusal(await exchange(reads.finding.request, { envelope }, address), { kind: "invalid-response" })
    }
  })

  if (excerpt) check("excerpt asks by the evidence and answers that there is no code", async () => {
    const envelope = { excerpt: null }
    answered(await exchange(excerptRead.request, { envelope }, { ...address, digest }), envelope)
  })
  else check("the gateway leaves out excerpts", async () => {
    if (connect(async () => ({ envelope: null })).excerpt) throw new Error("The gateway has excerpt, but the option excerpt says that its shell does not.")
  })

  return cases
}
