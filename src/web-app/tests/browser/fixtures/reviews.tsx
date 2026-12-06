import { useState } from "react"
import { useReviewFindings } from "../../../src/features/reviews/use-review-findings"
import type { ReviewGateway } from "../../../src/features/reviews/review-gateway"
import type { FindingDetail, FlagDecisionReceipt, ReviewSnapshot } from "../../../src/features/reviews/review-contracts"
import { evidence, finding, flag, receipt } from "./review-data"

function deferred<T>() {
  let resolve!: (value: T) => void
  const promise = new Promise<T>(yes => { resolve = yes })
  return { promise, resolve }
}

// The decision and the Finding detail stay pending until the test releases them.
function createReviewsFixture() {
  const decision = deferred<FlagDecisionReceipt>()
  const detail = deferred<FindingDetail>()
  const reviews: ReviewGateway = {
    postFindingComment: async () => { throw new Error("Unexpected comment publication") },
    readFindingIssueTarget: async () => { throw new Error("Unexpected issue target read") },
    openFindingIssue: async () => { throw new Error("Unexpected issue") },
    readReviewOverview: async (): Promise<ReviewSnapshot> => ({ findings: { items: [], nextCursor: 1 }, flags: { items: [flag], nextCursor: null } }),
    decideFlag: () => decision.promise,
    readFindingDetail: () => detail.promise,
    readFlagDetail: async () => { throw new Error("Unexpected Flag read") },
  }
  return { reviews, decision, detail }
}

export function Reviews() {
  const [{ reviews, decision, detail }] = useState(createReviewsFixture)
  const [selected, select] = useState<string | null>(null)
  const feed = useReviewFindings(reviews, true, selected ? { kind: "Finding", id: selected } : null)
  return <><button type="button" onClick={() => void feed.decideFlag("flag", "Dismissed", "revision")}>Decide Flag</button>
    <button type="button" onClick={() => select("finding")}>Open Finding</button>
    <button type="button" onClick={() => decision.resolve(receipt)}>Commit decision</button>
    <button type="button" onClick={() => detail.resolve({ summary: finding, initialRevision: evidence, currentRevision: evidence, comments: [], issues: [] })}>Deliver Finding</button>
    <output aria-label="Review loading">{String(feed.overviewLoading || feed.detailStatus === "loading")}</output>
    <output aria-label="Review error">{String(feed.loadError)}</output>
    <output aria-label="Finding title">{feed.model.contentRevisions.find(row => row.id === "revision")?.title ?? ""}</output></>
}
