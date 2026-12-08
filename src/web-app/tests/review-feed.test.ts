import assert from "node:assert/strict"
import { test } from "node:test"
import { createReviewFeed, ReviewDecisionConflict } from "../src/features/reviews/review-feed.ts"
import { ReviewDecisionRejected } from "../src/features/reviews/review-gateway.ts"
import { projectReviews } from "../src/features/reviews/review-projection.ts"
import { canDecideFlag, findingDetail, reviewPublicationStatus, reviewRows } from "../src/features/reviews/finding-navigation.ts"
import type { FindingCommentReceipt, FindingDetail, FindingIssueReceipt, OpenFindingIssue, PostFindingComment, EvidenceRevision, FindingSummary, FlagDecisionReceipt, FlagSummary, ReviewSnapshot } from "../src/features/reviews/review-contracts.ts"

function deferred<T>() {
  let resolve!: (value: T) => void
  let reject!: (error: Error) => void
  const promise = new Promise<T>((yes, no) => { resolve = yes; reject = no })
  return { promise, resolve, reject }
}
const revision = { id: "revision", repositoryKey: "REPO", title: "Concern", description: "Consequence", severity: "High" as const, reporter: null }
const flag: FlagSummary = { id: "flag", displayId: "FLG-1", source: { branch: "feature/retry", commit: "4f8a2c17cfc14e1dad44cf103ebc2edc19c74207", commitUrl: null },
  scope: { repositoryId: "repository", repositoryName: "Repository", pullRequest: null },
  revision, status: "Raised", raisedBy: { name: "Raiser", raisedAt: "2026-11-12T10:00:00Z", flagDisplayId: "FLG-1" }, decision: null }
const receipt: FlagDecisionReceipt = { flagId: "flag", verdict: "Accepted", findingId: "finding", decidedBy: "Reviewer", decidedAt: "2026-11-12T11:00:00Z" }
const finding: FindingSummary = { id: "finding", displayId: "FND-1", scope: flag.scope, revision,
  initialRevisionId: revision.id, sourceFlagId: flag.id, raisedBy: flag.raisedBy, createdAt: receipt.decidedAt, updatedAt: receipt.decidedAt }
const snapshot = (items: FlagSummary[] = [flag], cursor: number | null = 10): ReviewSnapshot =>
  ({ findings: { items: [], nextCursor: null }, flags: { items, nextCursor: cursor } })
const evidence: EvidenceRevision = { ...revision, evidence: { reporter: null, claimAssessment: null, codeExcerpts: null,
  chainOfEvents: null, reproduction: null, citations: null }, presentation: { primaryCodeExcerptId: null, claimRationale: null, likelihood: null } }
const unused = async (): Promise<never> => { throw new Error("Unexpected detail read") }

const findingOverview = (summary: FindingSummary): ReviewSnapshot => ({
  findings: { items: [summary], nextCursor: 10 }, flags: { items: [], nextCursor: null },
})
const oldFindingDetail = { summary: finding, initialRevision: evidence, currentRevision: evidence, comments: [], issues: [] } satisfies FindingDetail
const nextFindingRevision = { ...revision, id: "next", title: "Updated concern" }
const nextFindingDetail = {
  ...oldFindingDetail, summary: { ...finding, revision: nextFindingRevision, updatedAt: "2026-11-12T12:00:00Z" }, currentRevision: { ...evidence, ...nextFindingRevision },
} satisfies FindingDetail

const projectedFinding = (feed: ReturnType<typeof createReviewFeed>) => {
  const { snapshot, findingDetails } = feed.getSnapshot()
  return reviewRows(projectReviews(snapshot.findings.items, [], Object.values(findingDetails)), "findings")[0].content
}

for (const operation of ["refresh", "loadMore"] as const) test(operation + " prevents a delayed Finding read from restoring superseded evidence", async () => {
  const pending = deferred<FindingDetail>()
  let current = finding
  let reads = 0
  const feed = createReviewFeed({ readReviewOverview: async () => findingOverview(current),
    readFindingDetail: async () => ++reads === 1 ? pending.promise : nextFindingDetail, readFlagDetail: unused,
    decideFlag: unused, postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused })
  try {
    await feed.start()
    const reading = feed.readDetail("Finding", finding.id)
    current = nextFindingDetail.summary
    await feed[operation]()
    assert.equal(projectedFinding(feed).id, "next")
    assert.equal(projectedFinding(feed).evidenceLoaded, false)
    const observed: string[] = []
    const unsubscribe = feed.subscribe(() => observed.push(projectedFinding(feed).id))
    pending.resolve(oldFindingDetail)
    await reading
    unsubscribe()
    assert.deepEqual(observed, ["next"])
    assert.equal(projectedFinding(feed).evidenceLoaded, true)
    assert.equal(reads, 2)
  } finally { feed.dispose() }
})

for (const updatedAt of [nextFindingDetail.summary.updatedAt, finding.updatedAt]) {
  test("a cached detail cannot hide a different Finding overview with updatedAt " + updatedAt, async () => {
    const pending = deferred<ReviewSnapshot>()
    let refresh = false
    const feed = createReviewFeed({ readReviewOverview: async () => refresh ? pending.promise : findingOverview(finding),
      readFindingDetail: async () => oldFindingDetail, readFlagDetail: unused, decideFlag: unused,
      postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused })
    try {
      await feed.start()
      refresh = true
      const refreshing = feed.refresh()
      await feed.readDetail("Finding", finding.id)
      pending.resolve(findingOverview({ ...nextFindingDetail.summary, updatedAt }))
      await refreshing
      assert.equal(projectedFinding(feed).id, nextFindingRevision.id)
      assert.equal(projectedFinding(feed).evidenceLoaded, false)
    } finally { feed.dispose() }
  })
}

test("a failed pending selected Finding cannot hide its superseding revision", async () => {
  const earlier = deferred<FindingDetail>()
  let overview = finding
  let reads = 0
  let originalSignal: AbortSignal | undefined
  const feed = createReviewFeed({ readReviewOverview: async () => findingOverview(overview),
    readFindingDetail: async (_id, signal) => {
      if (++reads !== 1) return nextFindingDetail
      originalSignal = signal
      return earlier.promise
    },
    readFlagDetail: unused, decideFlag: unused, postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused })
  try {
    await feed.start()
    const previous = feed.selectDetail({ kind: "Finding", id: finding.id })
    overview = nextFindingDetail.summary
    await feed.refresh()
    assert.equal(originalSignal?.aborted, true)
    earlier.reject(new Error("Earlier evidence unavailable"))
    await previous
    assert.equal(reads, 2)
    assert.equal(feed.getSnapshot().selectedDetail.status, "ready")
    assert.equal(projectedFinding(feed).id, nextFindingRevision.id)
    assert.equal(projectedFinding(feed).evidenceLoaded, true)
  } finally { feed.dispose() }
})

test("a delayed issue status read cannot roll back newer Finding detail", async () => {
  const pending = deferred<FindingDetail>()
  let reads = 0
  const feed = createReviewFeed({ readReviewOverview: async () => findingOverview(finding),
    readFindingDetail: async () => ++reads === 1 ? pending.promise : nextFindingDetail, readFlagDetail: unused,
    decideFlag: unused, postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused })
  try {
    await feed.start()
    const checking = feed.readIssueAttempts(finding.id)
    await feed.readDetail("Finding", finding.id)
    pending.resolve(oldFindingDetail)
    assert.deepEqual(await checking, [])
    assert.equal(projectedFinding(feed).id, "next")
    assert.equal(reads, 3)
  } finally { feed.dispose() }
})

for (const equalTime of [false, true]) test(`a delayed overview cannot evict newer Finding detail (equal timestamp: ${equalTime})`, async () => {
  const pending = deferred<ReviewSnapshot>()
  const newer = equalTime ? { ...nextFindingDetail, summary: { ...nextFindingDetail.summary, updatedAt: finding.updatedAt } } : nextFindingDetail
  let first = true
  const feed = createReviewFeed({ readReviewOverview: async () => {
    if (!first) return pending.promise
    first = false
    return findingOverview(finding)
  }, readFindingDetail: async () => newer, readFlagDetail: unused,
  decideFlag: unused, postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused })
  try {
    await feed.start()
    const refreshing = feed.refresh()
    await feed.readDetail("Finding", finding.id)
    pending.resolve(findingOverview(finding))
    await refreshing
    assert.equal(feed.getSnapshot().snapshot.findings.items[0].revision.id, "next")
    assert.equal(projectedFinding(feed).evidenceLoaded, true)
  } finally { feed.dispose() }
})

test("an appended summary reloads obsolete evidence for the selected Finding", async () => {
  let current = oldFindingDetail
  const feed = createReviewFeed({ readReviewOverview: async () => findingOverview(current.summary),
    readFindingDetail: async () => current, readFlagDetail: unused, decideFlag: unused, postFindingComment: unused,
    readFindingIssueTarget: unused, openFindingIssue: unused })
  try {
    await feed.start()
    await feed.selectDetail({ kind: "Finding", id: finding.id })
    current = nextFindingDetail
    await feed.loadMore()
    assert.equal(feed.getSnapshot().selectedDetail.status, "ready")
    assert.equal(projectedFinding(feed).id, "next")
    assert.equal(projectedFinding(feed).evidenceLoaded, true)
  } finally { feed.dispose() }
})

test("comment publication shares pending intent and preserves acknowledged status through stale reads", async () => {
  const delivery = deferred<FindingCommentReceipt>()
  const command: PostFindingComment = { findingId: finding.id, revisionId: revision.id, operationKey: "comment-operation", body: "Exact text", placement: null }
  const posted: FindingCommentReceipt = { ...command, status: "Posted", comment: null, message: null, postedAt: "2026-11-14T10:00:00Z" }
  let writes = 0
  const feed = createReviewFeed({
    readReviewOverview: async () => ({ findings: { items: [finding], nextCursor: null }, flags: { items: [], nextCursor: null } }),
    readFindingDetail: async () => ({ summary: finding, initialRevision: evidence, currentRevision: evidence, comments: [], issues: [] }), readFlagDetail: unused,
    decideFlag: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    postFindingComment: async actual => { writes++; assert.deepEqual(actual, command); return delivery.promise },
  })
  await feed.start()
  await feed.readDetail("Finding", finding.id)
  const first = feed.postFindingComment(command)
  const second = feed.postFindingComment(command)
  await assert.rejects(feed.postFindingComment({ ...command, body: "Different text" }), /different text or placement/)
  assert.equal(writes, 1)
  delivery.resolve(posted)
  assert.deepEqual(await first, posted)
  assert.deepEqual(await second, posted)
  await feed.refresh()
  assert.equal(feed.getSnapshot().snapshot.findings.items[0].hasPostedComment, true)
  assert.deepEqual(feed.getSnapshot().findingDetails[finding.id].comments, [posted])
  assert.throws(() => { (feed.getSnapshot().comments[command.operationKey] as FindingCommentReceipt).body = "External mutation" }, TypeError)
  feed.dispose()
  await assert.rejects(feed.postFindingComment(command), error => (error as Error).name === "AbortError")
})

test("a confirmed comment read supersedes uncertainty and survives a late uncertain write reply", async () => {
  const command: PostFindingComment = {
    findingId: finding.id, revisionId: revision.id, operationKey: "comment-operation", body: "Exact text", placement: null,
  }
  const uncertain: FindingCommentReceipt = { ...command, status: "Uncertain", comment: null, message: "Check publication.", postedAt: null }
  const posted: FindingCommentReceipt = { ...uncertain, status: "Posted", message: null, postedAt: "2026-11-14T10:00:00Z" }
  const lateWrite = deferred<FindingCommentReceipt>()
  let detailReceipt = uncertain
  let writes = 0
  const feed = createReviewFeed({
    readReviewOverview: async () => ({ ...snapshot(), findings: { items: [finding], nextCursor: null } }),
    readFindingDetail: async () => ({ summary: finding, initialRevision: evidence, currentRevision: evidence, comments: [detailReceipt], issues: [] }),
    postFindingComment: async () => writes++ === 0 ? uncertain : lateWrite.promise,
    readFlagDetail: unused, decideFlag: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
  })
  await feed.start()
  await feed.postFindingComment(command)
  const pending = feed.postFindingComment(command)
  detailReceipt = posted
  await feed.readDetail("Finding", finding.id)
  assert.deepEqual(feed.getSnapshot().findingDetails[finding.id].comments, [posted])
  lateWrite.resolve(uncertain)
  await pending
  detailReceipt = uncertain
  await feed.readDetail("Finding", finding.id)
  assert.deepEqual(feed.getSnapshot().findingDetails[finding.id].comments, [posted])
  assert.equal(feed.getSnapshot().snapshot.findings.items[0].hasPostedComment, true)
  feed.dispose()
})

for (const freshStatus of ["Rejected", "Uncertain"] as const) {
  test(`a Finding read started before a ${freshStatus} write preserves the newer receipt`, async () => {
    const command: PostFindingComment = {
      findingId: finding.id, revisionId: revision.id, operationKey: "comment-operation", body: "Exact text", placement: null,
    }
    const fresh: FindingCommentReceipt = { ...command, status: freshStatus, comment: null, message: "Newer write.", postedAt: null }
    const stale: FindingCommentReceipt = { ...fresh, status: freshStatus === "Rejected" ? "Uncertain" : "Rejected", message: "Older receipt." }
    const observed = deferred<FindingCommentReceipt>()
    let writes = 0
    const feed = createReviewFeed({
      readReviewOverview: async () => snapshot(),
      readFindingDetail: async () => ({ summary: finding, initialRevision: evidence, currentRevision: evidence, comments: [await observed.promise], issues: [] }),
      postFindingComment: async () => writes++ === 0 ? stale : fresh,
      readFlagDetail: unused, decideFlag: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    })
    await feed.start()
    await feed.postFindingComment(command)
    const pending = feed.readDetail("Finding", finding.id)
    await feed.postFindingComment(command)
    observed.resolve(stale)
    assert.deepEqual(await pending, [fresh])
    assert.deepEqual(feed.getSnapshot().findingDetails[finding.id].comments, [fresh])
    await feed.readDetail("Finding", finding.id)
    assert.deepEqual(feed.getSnapshot().findingDetails[finding.id].comments, [stale])
    feed.dispose()
  })
}

test("opening an issue shares pending intent, reads the target in the session and keeps the opened state through stale reads", async () => {
  const delivery = deferred<FindingIssueReceipt>()
  const command: OpenFindingIssue = { findingId: finding.id, revisionId: revision.id, operationKey: "issue-operation", title: "Exact title", body: "Exact text", confirmedVisibility: "Private", confirmedRepositoryId: "42" }
  const opened: FindingIssueReceipt = { ...command, status: "Opened", message: null, openedAt: "2026-11-16T12:00:00Z",
    issue: { repository: { provider: "github", organization: "https://github.com/acme", nativeRepositoryId: "42" }, number: 55, issueId: "6430608264", webUrl: "https://github.com/acme/repo/issues/55" } }
  let writes = 0
  const feed = createReviewFeed({
    readReviewOverview: async () => ({ findings: { items: [finding], nextCursor: null }, flags: { items: [], nextCursor: null } }),
    readFindingDetail: async () => ({ summary: finding, initialRevision: evidence, currentRevision: evidence, comments: [], issues: [] }), readFlagDetail: unused,
    decideFlag: unused, postFindingComment: unused,
    readFindingIssueTarget: async (findingId, signal) => {
      assert.equal(findingId, finding.id)
      assert.ok(signal)
      return { repositoryName: "Repository", webUrl: "https://github.com/acme/repo", visibility: "Private", acceptsIssues: true, nativeRepositoryId: "42" }
    },
    openFindingIssue: async actual => { writes++; assert.deepEqual(actual, command); return delivery.promise },
  })
  await feed.start()
  await feed.readDetail("Finding", finding.id)
  assert.equal((await feed.readFindingIssueTarget(finding.id)).visibility, "Private")
  const first = feed.openFindingIssue(command)
  const second = feed.openFindingIssue(command)
  await assert.rejects(feed.openFindingIssue({ ...command, title: "Different title" }), /different issue/)
  assert.equal(writes, 1)
  delivery.resolve(opened)
  assert.deepEqual(await first, opened)
  assert.deepEqual(await second, opened)
  await feed.refresh()
  assert.equal(feed.getSnapshot().snapshot.findings.items[0].hasPostedComment, undefined)
  assert.deepEqual(feed.getSnapshot().findingDetails[finding.id].issues, [opened])
  assert.throws(() => { (feed.getSnapshot().issues[command.operationKey] as FindingIssueReceipt).title = "External mutation" }, TypeError)
  feed.dispose()
  await assert.rejects(feed.openFindingIssue(command), error => (error as Error).name === "AbortError")
  await assert.rejects(feed.readFindingIssueTarget(finding.id), error => (error as Error).name === "AbortError")
})

const receivedIssue: FindingIssueReceipt = {
  findingId: finding.id, revisionId: revision.id, operationKey: "linked-issue",
  title: "Linked issue", body: "Issue body", confirmedVisibility: "Private", status: "Opened",
  issue: { repository: { provider: "github", organization: "https://github.com/acme", nativeRepositoryId: "42" },
    number: 55, issueId: "6430608264", webUrl: "https://github.com/acme/repo/issues/55" },
  message: null, openedAt: "2026-11-16T12:00:00Z",
}

test("confirmed receipts in superseded evidence survive unavailable current history", async () => {
  const opened = receivedIssue
  const posted: FindingCommentReceipt = { findingId: finding.id, revisionId: revision.id, operationKey: "linked-comment",
    status: "Posted", body: "Exact comment", placement: null, comment: null, message: null, postedAt: opened.openedAt }
  const pending = deferred<FindingDetail>()
  let detail: FindingDetail = oldFindingDetail
  let reads = 0
  const feed = createReviewFeed({
    readReviewOverview: async () => findingOverview(detail.summary),
    readFindingDetail: async () => ++reads === 1 ? pending.promise : detail,
    readFlagDetail: unused, decideFlag: unused, postFindingComment: unused,
    readFindingIssueTarget: unused, openFindingIssue: unused,
  })
  try {
    await feed.start()
    const reading = feed.readDetail("Finding", finding.id)
    detail = { ...nextFindingDetail, publicationHistoryUnavailable: { comments: true, issues: true } }
    await feed.refresh()
    pending.resolve({ ...oldFindingDetail, comments: [posted], issues: [opened] })
    await reading
    const cached = feed.getSnapshot().findingDetails[finding.id]
    assert.equal(cached.currentRevision.id, nextFindingRevision.id)
    assert.deepEqual(cached.comments, [posted])
    assert.deepEqual(cached.issues, [opened])
  } finally { feed.dispose() }
})

test("stale issue history returns the confirmed receipt to the status reader", async () => {
  const opened = receivedIssue
  let detail: FindingDetail = { ...nextFindingDetail, issues: [opened] }
  const feed = createReviewFeed({
    readReviewOverview: async () => findingOverview(nextFindingDetail.summary),
    readFindingDetail: async () => detail,
    readFlagDetail: unused, decideFlag: unused, postFindingComment: unused,
    readFindingIssueTarget: unused, openFindingIssue: unused,
  })
  try {
    await feed.start()
    await feed.readDetail("Finding", finding.id)
    detail = { ...nextFindingDetail, issues: [{ ...opened, status: "Uncertain", issue: null, openedAt: null }] }

    const attempts = await feed.readIssueAttempts(finding.id)

    assert.deepEqual(attempts, [opened])
  } finally { feed.dispose() }
})

test("shared revision evidence cannot fill another Finding's detail", () => {
  const other = { ...nextFindingDetail, summary: { ...nextFindingDetail.summary, id: "another-finding" } }
  const model = projectReviews([nextFindingDetail.summary], [], [other])
  const row = reviewRows(model, "findings").find(item => item.id === finding.id)
  assert.equal(row?.content.evidenceLoaded, true)
  assert.equal(findingDetail(model, finding.id), null)
  assert.ok(findingDetail(model, other.summary.id))
})

test("an incomplete history keeps evidence and cached receipts while issue recovery stays uncertain", async () => {
  const comment: FindingCommentReceipt = { findingId: finding.id, revisionId: revision.id, operationKey: "retained-comment",
    status: "Uncertain", body: "Exact comment", placement: null, comment: null, message: null, postedAt: null }
  const issue: FindingIssueReceipt = { findingId: finding.id, revisionId: revision.id, operationKey: "retained-issue",
    title: "Existing issue attempt", body: "Exact issue text", confirmedVisibility: "Private", status: "Uncertain",
    issue: null, message: null, openedAt: null }
  const retained: FindingDetail = { summary: finding, initialRevision: evidence, currentRevision: evidence, comments: [comment], issues: [issue] }
  let response = retained
  const feed = createReviewFeed({
    readReviewOverview: async () => snapshot([], null), readFindingDetail: async () => response, readFlagDetail: unused,
    decideFlag: unused, postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
  })
  await feed.start()
  await feed.readDetail("Finding", finding.id)
  response = { ...retained, comments: [], issues: [], publicationHistoryUnavailable: { comments: true, issues: true } }
  await assert.rejects(feed.readIssueAttempts(finding.id), /Issue history is unavailable/)
  const cached = feed.getSnapshot().findingDetails[finding.id]
  assert.deepEqual(cached.comments, [comment])
  assert.deepEqual(cached.issues, [issue])
  const [row] = reviewRows(projectReviews([], [], [cached]), "findings")
  assert.equal(row.content.evidenceLoaded, true)
  assert.equal(reviewPublicationStatus(row), "History unavailable")

  response = { ...retained, comments: [], publicationHistoryUnavailable: { comments: true, issues: false } }
  assert.deepEqual(await feed.readIssueAttempts(finding.id), [issue])
  response = retained
  await feed.readDetail("Finding", finding.id)
  assert.equal(feed.getSnapshot().findingDetails[finding.id].publicationHistoryUnavailable, undefined)
  feed.dispose()
})

async function overviewSettled(feed: ReturnType<typeof createReviewFeed>) {
  if (feed.getSnapshot().overview.status !== "loading") return
  await new Promise<void>(resolve => {
    const unsubscribe = feed.subscribe(() => {
      if (feed.getSnapshot().overview.status !== "loading") { unsubscribe(); resolve() }
    })
  })
}


for (const paginationFirst of [true, false]) test("decision refresh invalidates an older pagination response, completion order " + paginationFirst, async () => {
  const oldPage = deferred<ReviewSnapshot>()
  const refresh = deferred<ReviewSnapshot>()
  const signals: AbortSignal[] = []
  let reads = 0
  const feed = createReviewFeed({ postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: async (_query, signal) => {
      signals.push(signal!)
      return ++reads === 1 ? snapshot() : reads === 2 ? oldPage.promise : refresh.promise
    },
    decideFlag: async () => receipt, readFindingDetail: unused, readFlagDetail: unused,
  })
  await feed.start()
  const loading = feed.loadMore()
  const decision = feed.decideFlag(flag.id, "Accepted", revision.id)
  await Promise.resolve()
  assert.equal(signals[1].aborted, true)
  const obsolete = snapshot([{ ...flag, id: "obsolete" }], 1)
  const updated = { findings: { items: [finding], nextCursor: 8 }, flags: { items: [{ ...flag, status: "Accepted" as const, decision: receipt }], nextCursor: 7 } }
  if (paginationFirst) { oldPage.resolve(obsolete); await loading }
  refresh.resolve(updated)
  await decision
  await overviewSettled(feed)
  if (!paginationFirst) { oldPage.resolve(obsolete); await loading }
  assert.deepEqual(feed.getSnapshot().snapshot, updated)
  assert.equal(feed.getSnapshot().overview.status, "ready")
  feed.dispose()
})

for (const verdict of ["Accepted", "Dismissed"] as const) test("a committed " + verdict + " decision survives a failed overview refresh", async () => {
  const saved = { ...receipt, verdict, findingId: verdict === "Accepted" ? "finding" : null }
  let reads = 0
  let writes = 0
  const feed = createReviewFeed({ postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: async () => { if (++reads === 2) throw new Error("Read unavailable"); return snapshot() },
    decideFlag: async () => { writes++; return saved }, readFindingDetail: unused,
    readFlagDetail: async () => ({ summary: flag, revision: evidence }),
  })
  await feed.start()
  await feed.readDetail("Flag", flag.id)
  await feed.decideFlag(flag.id, verdict, revision.id)
  assert.deepEqual(feed.getSnapshot().snapshot.flags.items[0].decision, saved)
  assert.equal(feed.getSnapshot().snapshot.flags.items[0].status, verdict)
  assert.deepEqual(feed.getSnapshot().flagDetails[flag.id].summary.decision, saved)
  await overviewSettled(feed)
  assert.equal(feed.getSnapshot().overview.failure, "after-decision")
  await assert.rejects(feed.decideFlag(flag.id, verdict === "Accepted" ? "Dismissed" : "Accepted", revision.id), ReviewDecisionConflict)
  assert.equal(writes, 1)
  await feed.refresh()
  assert.equal(reads, 3)
  feed.dispose()
})

test("a failed decision keeps the Flag raised and propagates the write failure", async () => {
  const feed = createReviewFeed({ postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused, readReviewOverview: async () => snapshot(), decideFlag: async () => { throw new Error("Write rejected") },
    readFindingDetail: unused, readFlagDetail: unused })
  await feed.start()
  await assert.rejects(feed.decideFlag(flag.id, "Accepted", revision.id), /Write rejected/)
  assert.equal(feed.getSnapshot().snapshot.flags.items[0].status, "Raised")
  assert.equal(feed.getSnapshot().overview.failure, null)
  feed.dispose()
})

test("restarting the feed ignores late pages and late details from the old session", async () => {
  const old = deferred<ReviewSnapshot>()
  const detail = deferred<{ summary: FlagSummary; revision: EvidenceRevision }>()
  let reads = 0
  const feed = createReviewFeed({ postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: async () => ++reads === 2 ? old.promise : snapshot([], null),
    decideFlag: async () => receipt, readFindingDetail: unused, readFlagDetail: async () => detail.promise,
  })
  await feed.start()
  const reading = feed.readDetail("Flag", flag.id)
  const refreshing = feed.refresh()
  await feed.start()
  old.resolve(snapshot())
  detail.resolve({ summary: flag, revision: evidence })
  await assert.rejects(reading, { name: "AbortError" })
  await refreshing
  assert.deepEqual(feed.getSnapshot().snapshot.flags.items, [])
  assert.deepEqual(feed.getSnapshot().flagDetails, {})
  feed.dispose()
})

test("a detail opened during initial overview loading survives that overview response", async () => {
  const overview = deferred<ReviewSnapshot>()
  const feed = createReviewFeed({ postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused, readReviewOverview: async () => overview.promise,
    decideFlag: async () => receipt, readFindingDetail: unused,
    readFlagDetail: async () => ({ summary: flag, revision: evidence }) })
  const loading = feed.start()
  await feed.readDetail("Flag", flag.id)
  overview.resolve(snapshot())
  await loading
  assert.equal(feed.getSnapshot().flagDetails[flag.id].revision.id, revision.id)
  feed.dispose()
})

test("a navigation detail started during a pending decision survives its automatic refresh", async () => {
  const write = deferred<FlagDecisionReceipt>()
  const detail = deferred<FindingDetail>()
  const outside = { ...finding, id: "outside-page" }
  const feed = createReviewFeed({ postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: async () => snapshot(), decideFlag: async () => write.promise,
    readFindingDetail: async () => detail.promise, readFlagDetail: unused,
  })
  await feed.start()
  const decision = feed.decideFlag(flag.id, "Accepted", revision.id)
  const navigation = feed.selectDetail({ id: outside.id, kind: "Finding" })
  write.resolve(receipt)
  assert.deepEqual(await decision, receipt)
  await overviewSettled(feed)
  detail.resolve({ summary: outside, initialRevision: evidence, currentRevision: evidence, comments: [], issues: [] })
  await navigation
  assert.equal(feed.getSnapshot().findingDetails[outside.id].summary.id, outside.id)
  assert.deepEqual(feed.getSnapshot().selectedDetail, { record: { id: outside.id, kind: "Finding" }, status: "ready" })
  feed.dispose()
})

test("a write receipt is returned without waiting for a slow overview refresh", async () => {
  const overview = deferred<ReviewSnapshot>()
  let reads = 0
  const feed = createReviewFeed({ postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: async () => ++reads === 1 ? snapshot() : overview.promise,
    decideFlag: async () => receipt, readFindingDetail: unused, readFlagDetail: unused,
  })
  await feed.start()
  assert.deepEqual(await feed.decideFlag(flag.id, "Accepted", revision.id), receipt)
  assert.equal(feed.getSnapshot().overview.status, "loading")
  assert.equal(feed.getSnapshot().snapshot.flags.items[0].status, "Accepted")
  overview.resolve(snapshot())
  await overviewSettled(feed)
  assert.equal(feed.getSnapshot().snapshot.flags.items[0].status, "Accepted")
  feed.dispose()
})

test("inactive write and detail operations reject with cancellation without calling the gateway", async () => {
  let calls = 0
  const fail = async (): Promise<never> => { calls++; throw new Error("Unexpected request") }
  const feed = createReviewFeed({ postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused, readReviewOverview: async () => snapshot(), decideFlag: fail,
    readFindingDetail: fail, readFlagDetail: fail })
  for (const started of [false, true]) {
    if (started) { await feed.start(); feed.dispose() }
    await assert.rejects(feed.decideFlag(flag.id, "Accepted", revision.id), { name: "AbortError" })
    await assert.rejects(feed.readDetail("Flag", flag.id), { name: "AbortError" })
  }
  assert.equal(calls, 0)
})

test("read state owns its payloads and external mutation cannot bypass subscriptions", async () => {
  const source = structuredClone(snapshot())
  const feed = createReviewFeed({ postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused, readReviewOverview: async () => source, decideFlag: async () => receipt,
    readFindingDetail: unused, readFlagDetail: unused })
  await feed.start()
  let notifications = 0
  feed.subscribe(() => { notifications++ })
  source.flags.items[0].revision.title = "External source mutation"
  const state = feed.getSnapshot()
  assert.equal(Reflect.set(state.snapshot.flags.items[0].revision, "title", "External state mutation"), false)
  assert.throws(() => Array.prototype.push.call(state.snapshot.flags.items, flag), TypeError)
  assert.equal(feed.getSnapshot().snapshot.flags.items[0].revision.title, "Concern")
  assert.equal(notifications, 0)
  feed.dispose()
})

test("concurrent identical decisions share one write and an opposite pending verdict is rejected", async () => {
  const write = deferred<FlagDecisionReceipt>()
  let writes = 0
  const feed = createReviewFeed({ postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused, readReviewOverview: async () => snapshot(),
    decideFlag: async () => { writes++; return write.promise }, readFindingDetail: unused, readFlagDetail: unused })
  await feed.start()
  const first = feed.decideFlag(flag.id, "Accepted", revision.id)
  const replay = feed.decideFlag(flag.id, "Accepted", revision.id)
  await assert.rejects(feed.decideFlag(flag.id, "Dismissed", revision.id), ReviewDecisionConflict)
  write.resolve(receipt)
  assert.deepEqual(await first, receipt)
  assert.deepEqual(await replay, receipt)
  assert.equal(writes, 1)
  feed.dispose()
})

test("a late Flag detail cannot replace an acknowledged terminal verdict", async () => {
  const detail = deferred<{ summary: FlagSummary; revision: EvidenceRevision }>()
  const feed = createReviewFeed({ postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused, readReviewOverview: async () => snapshot(), decideFlag: async () => receipt,
    readFindingDetail: unused, readFlagDetail: async () => detail.promise })
  await feed.start()
  const reading = feed.readDetail("Flag", flag.id)
  await feed.decideFlag(flag.id, "Accepted", revision.id)
  detail.resolve({ summary: flag, revision: evidence })
  await reading
  assert.equal(feed.getSnapshot().flagDetails[flag.id].summary.status, "Accepted")
  assert.deepEqual(feed.getSnapshot().flagDetails[flag.id].summary.decision, receipt)
  feed.dispose()
})

for (const verdict of ["Accepted", "Dismissed"] as const) test("an uncertain " + verdict + " intent survives refresh and restart until its exact command reconciles", async () => {
  const saved = { ...receipt, verdict, findingId: verdict === "Accepted" ? "finding" : null }
  const commands: { id: string; verdict: string; expectedRevisionId: string }[] = []
  const feed = createReviewFeed({ postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused, readReviewOverview: async () => snapshot(),
    decideFlag: async (id, chosen, expectedRevisionId) => {
      commands.push({ id, verdict: chosen, expectedRevisionId })
      if (commands.length === 1) throw new Error("Response lost")
      return saved
    }, readFindingDetail: unused, readFlagDetail: unused })
  await feed.start()
  await assert.rejects(feed.decideFlag(flag.id, verdict, revision.id), /Response lost/)
  assert.deepEqual(feed.getSnapshot().decisionAttempts[flag.id], { verdict, expectedRevisionId: revision.id })
  await feed.refresh()
  await feed.start()
  await assert.rejects(feed.decideFlag(flag.id, verdict === "Accepted" ? "Dismissed" : "Accepted", revision.id), ReviewDecisionConflict)
  await assert.rejects(feed.decideFlag(flag.id, verdict, "another-revision"), ReviewDecisionConflict)
  assert.equal(commands.length, 1)
  assert.deepEqual(await feed.decideFlag(flag.id, verdict, revision.id), saved)
  assert.deepEqual(commands[0], commands[1])
  assert.equal(feed.getSnapshot().decisionAttempts[flag.id], undefined)
  feed.dispose()
})

test("a definite server rejection releases intent while an unknown commit retains it", async () => {
  let fail: Error = new ReviewDecisionRejected("The Flag evidence changed")
  const feed = createReviewFeed({ postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused, readReviewOverview: async () => snapshot(),
    decideFlag: async () => { throw fail }, readFindingDetail: unused, readFlagDetail: unused })
  await feed.start()
  await assert.rejects(feed.decideFlag(flag.id, "Accepted", revision.id), ReviewDecisionRejected)
  assert.equal(feed.getSnapshot().decisionAttempts[flag.id], undefined)
  fail = new Error("MOD102: The outcome is uncertain")
  await assert.rejects(feed.decideFlag(flag.id, "Dismissed", revision.id), /MOD102/)
  assert.equal(feed.getSnapshot().decisionAttempts[flag.id].verdict, "Dismissed")
  await assert.rejects(feed.decideFlag(flag.id, "Accepted", revision.id), ReviewDecisionConflict)
  feed.dispose()
})

test("a durable terminal read resolves an uncertain attempt without another decision write", async () => {
  let terminal = false
  let writes = 0
  const feed = createReviewFeed({ postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: async () => snapshot(terminal ? [{ ...flag, status: "Accepted", decision: receipt }] : [flag]),
    decideFlag: async () => { writes++; throw new Error("Response lost") }, readFindingDetail: unused, readFlagDetail: unused })
  await feed.start()
  await assert.rejects(feed.decideFlag(flag.id, "Accepted", revision.id))
  terminal = true
  await feed.refresh()
  assert.equal(feed.getSnapshot().decisionAttempts[flag.id], undefined)
  assert.deepEqual(await feed.decideFlag(flag.id, "Accepted", revision.id), receipt)
  await assert.rejects(feed.decideFlag(flag.id, "Dismissed", revision.id), ReviewDecisionConflict)
  assert.equal(writes, 1)
  feed.dispose()
})

test("a terminal detail resolves uncertainty and survives a later stale overview", async () => {
  let writes = 0
  let reads = 0
  const feed = createReviewFeed({ postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused, readReviewOverview: async () => snapshot(),
    decideFlag: async () => { writes++; throw new Error("Response lost") }, readFindingDetail: unused,
    readFlagDetail: async () => ({ summary: ++reads === 1 ? { ...flag, status: "Accepted", decision: receipt } : flag, revision: evidence }) })
  await feed.start()
  await assert.rejects(feed.decideFlag(flag.id, "Accepted", revision.id))
  await feed.readDetail("Flag", flag.id)
  await feed.refresh()
  await feed.readDetail("Flag", flag.id)
  assert.equal(feed.getSnapshot().decisionAttempts[flag.id], undefined)
  assert.equal(feed.getSnapshot().flagDetails[flag.id].summary.status, "Accepted")
  assert.deepEqual(await feed.decideFlag(flag.id, "Accepted", revision.id), receipt)
  await assert.rejects(feed.decideFlag(flag.id, "Dismissed", revision.id), ReviewDecisionConflict)
  await assert.rejects(feed.decideFlag(flag.id, "Accepted", "unreviewed-revision"), ReviewDecisionConflict)
  assert.equal(writes, 1)
  feed.dispose()
})
function projectedFlags(feed: ReturnType<typeof createReviewFeed>) {
  const state = feed.getSnapshot()
  return reviewRows(projectReviews(state.snapshot.findings.items, state.snapshot.flags.items,
    Object.values(state.findingDetails), Object.values(state.flagDetails)), "flags")
}

for (const operation of ["refresh", "loadMore"] as const) test(operation + " invalidates obsolete Flag evidence and reopening loads the current revision", async () => {
  let current = flag
  const feed = createReviewFeed({ postFindingComment: unused, decideFlag: unused, readFindingDetail: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: async () => snapshot([current]),
    readFlagDetail: async () => ({ summary: current, revision: { ...evidence, ...current.revision } }) })
  await feed.start()
  await feed.readDetail("Flag", flag.id)
  assert.equal(canDecideFlag(projectedFlags(feed)[0], true), true)
  current = { ...flag, revision: { ...revision, id: "next", title: "Updated concern" } }
  await feed[operation]()
  assert.equal(feed.getSnapshot().flagDetails[flag.id], undefined)
  const refreshed = projectedFlags(feed)[0]
  assert.equal(refreshed.content.id, "next")
  assert.equal(refreshed.content.title, "Updated concern")
  assert.equal(refreshed.content.evidenceLoaded, false)
  assert.equal(canDecideFlag(refreshed, true), false)
  await feed.readDetail("Flag", flag.id)
  assert.equal(projectedFlags(feed)[0].content.id, "next")
  assert.equal(canDecideFlag(projectedFlags(feed)[0], true), true)
  feed.dispose()
})

for (const operation of ["refresh", "loadMore"] as const) for (const present of [false, true])
  test(operation + " retains cached Flag evidence when its summary is " + (present ? "unchanged" : "outside the page"), async () => {
    let items = [flag]
    const feed = createReviewFeed({ postFindingComment: unused, decideFlag: unused, readFindingDetail: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
      readReviewOverview: async () => snapshot(items), readFlagDetail: async () => ({ summary: flag, revision: evidence }) })
    await feed.start()
    await feed.readDetail("Flag", flag.id)
    const cached = feed.getSnapshot().flagDetails[flag.id]
    items = present ? [flag] : []
    await feed[operation]()
    assert.equal(feed.getSnapshot().flagDetails[flag.id], cached)
    assert.equal(canDecideFlag(projectedFlags(feed)[0], true), true)
    feed.dispose()
  })

for (const operation of ["refresh", "loadMore"] as const) test(operation + " keeps loaded Flag evidence when another session decides its revision", async () => {
  let current = flag
  let detailReads = 0
  const feed = createReviewFeed({ postFindingComment: unused, decideFlag: unused, readFindingDetail: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: async () => snapshot([current]),
    readFlagDetail: async () => {
      if (++detailReads > 1) throw new Error("Flag detail unavailable")
      return { summary: flag, revision: evidence }
    } })
  try {
    await feed.start()
    await feed.selectDetail({ kind: "Flag", id: flag.id })
    const cachedEvidence = feed.getSnapshot().flagDetails[flag.id].revision
    current = { ...flag, status: "Accepted", decision: receipt }
    await feed[operation]()
    const detail = feed.getSnapshot().flagDetails[flag.id]
    assert.equal(detailReads, 1)
    assert.equal(feed.getSnapshot().selectedDetail.status, "ready")
    assert.equal(detail.revision, cachedEvidence)
    assert.equal(detail.summary.status, "Accepted")
    assert.deepEqual(detail.summary.decision, receipt)
  } finally { feed.dispose() }
})

for (const operation of ["refresh", "loadMore"] as const) test(operation + " prevents a late Flag detail from restoring an invalidated revision", async () => {
  let current = flag
  const detail = deferred<{ summary: FlagSummary; revision: EvidenceRevision }>()
  const feed = createReviewFeed({ postFindingComment: unused, decideFlag: unused, readFindingDetail: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: async () => snapshot([current]), readFlagDetail: () => detail.promise })
  await feed.start()
  const reading = feed.readDetail("Flag", flag.id)
  current = { ...flag, revision: { ...revision, id: "next" } }
  await feed[operation]()
  detail.resolve({ summary: flag, revision: evidence })
  await assert.rejects(reading, { name: "AbortError" })
  assert.equal(feed.getSnapshot().flagDetails[flag.id], undefined)
  assert.equal(projectedFlags(feed)[0].content.id, "next")
  assert.equal(projectedFlags(feed)[0].content.evidenceLoaded, false)
  feed.dispose()
})

test("the initial overview also prevents an older pending Flag detail from becoming current", async () => {
  const overview = deferred<ReviewSnapshot>()
  const detail = deferred<{ summary: FlagSummary; revision: EvidenceRevision }>()
  const feed = createReviewFeed({ postFindingComment: unused, decideFlag: unused, readFindingDetail: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: () => overview.promise, readFlagDetail: () => detail.promise })
  const starting = feed.start()
  const reading = feed.readDetail("Flag", flag.id)
  overview.resolve(snapshot([{ ...flag, revision: { ...revision, id: "next" } }]))
  await starting
  detail.resolve({ summary: flag, revision: evidence })
  await assert.rejects(reading, { name: "AbortError" })
  assert.equal(projectedFlags(feed)[0].content.id, "next")
  assert.equal(projectedFlags(feed)[0].content.evidenceLoaded, false)
  feed.dispose()
})

test("a Flag revision change leaves another Flag's pending detail usable", async () => {
  let current = flag
  const other = { ...flag, id: "other" }
  const detail = deferred<{ summary: FlagSummary; revision: EvidenceRevision }>()
  const feed = createReviewFeed({ postFindingComment: unused, decideFlag: unused, readFindingDetail: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: async () => snapshot([current, other]), readFlagDetail: () => detail.promise })
  await feed.start()
  const reading = feed.readDetail("Flag", other.id)
  current = { ...flag, revision: { ...revision, id: "next" } }
  await feed.refresh()
  detail.resolve({ summary: other, revision: evidence })
  await reading
  assert.equal(feed.getSnapshot().flagDetails[other.id].revision.id, revision.id)
  assert.equal(projectedFlags(feed).find(row => row.id === other.id)!.content.evidenceLoaded, true)
  feed.dispose()
})

test("a detail read can advance beyond the overview and older overlapping reads cannot undo it", async () => {
  const old = deferred<{ summary: FlagSummary; revision: EvidenceRevision }>()
  const next = { ...flag, revision: { ...revision, id: "next" } }
  let reads = 0
  const feed = createReviewFeed({ postFindingComment: unused, decideFlag: unused, readFindingDetail: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: async () => snapshot(),
    readFlagDetail: async () => ++reads === 1 ? old.promise : { summary: next, revision: { ...evidence, id: "next" } } })
  await feed.start()
  const reading = feed.readDetail("Flag", flag.id)
  await feed.readDetail("Flag", flag.id)
  assert.equal(projectedFlags(feed)[0].content.id, "next")
  old.resolve({ summary: flag, revision: evidence })
  await assert.rejects(reading, { name: "AbortError" })
  assert.equal(projectedFlags(feed)[0].content.id, "next")
  feed.dispose()
})

test("a pending Flag detail that matches the refreshed revision is still admitted", async () => {
  let current = flag
  const detail = deferred<{ summary: FlagSummary; revision: EvidenceRevision }>()
  const feed = createReviewFeed({ postFindingComment: unused, decideFlag: unused, readFindingDetail: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: async () => snapshot([current]), readFlagDetail: () => detail.promise })
  await feed.start()
  const reading = feed.readDetail("Flag", flag.id)
  current = { ...flag, revision: { ...revision, id: "next" } }
  await feed.refresh()
  detail.resolve({ summary: current, revision: { ...evidence, id: "next" } })
  await reading
  assert.equal(projectedFlags(feed)[0].content.id, "next")
  assert.equal(projectedFlags(feed)[0].content.evidenceLoaded, true)
  feed.dispose()
})

test("invalidating Flag evidence retains the exact uncertain decision intent", async () => {
  let current = flag
  const feed = createReviewFeed({ postFindingComment: unused, readFindingDetail: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: async () => snapshot([current]), readFlagDetail: async () => ({ summary: flag, revision: evidence }),
    decideFlag: async () => { throw new Error("Response lost") } })
  await feed.start()
  await feed.readDetail("Flag", flag.id)
  await assert.rejects(feed.decideFlag(flag.id, "Accepted", revision.id), /Response lost/)
  current = { ...flag, revision: { ...revision, id: "next" } }
  await feed.refresh()
  assert.equal(feed.getSnapshot().flagDetails[flag.id], undefined)
  assert.deepEqual(feed.getSnapshot().decisionAttempts[flag.id], { verdict: "Accepted", expectedRevisionId: revision.id })
  await assert.rejects(feed.decideFlag(flag.id, "Accepted", "next"), ReviewDecisionConflict)
  feed.dispose()
})

for (const operation of ["refresh", "loadMore"] as const) test(operation + " cannot replace newer loaded Flag evidence with an older in-flight overview", async () => {
  const overview = deferred<ReviewSnapshot>()
  let reads = 0
  const next = { ...flag, revision: { ...revision, id: "next", title: "Updated concern" } }
  const feed = createReviewFeed({ postFindingComment: unused, decideFlag: unused, readFindingDetail: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: async () => ++reads === 1 ? snapshot() : overview.promise,
    readFlagDetail: async () => ({ summary: next, revision: { ...evidence, ...next.revision } }) })
  try {
    await feed.start()
    const refreshing = feed[operation]()
    await feed.readDetail("Flag", flag.id)
    assert.equal(projectedFlags(feed)[0].content.id, "next")
    overview.resolve(snapshot())
    await refreshing
    const current = projectedFlags(feed)[0]
    assert.equal(current.content.id, "next")
    assert.equal(current.content.evidenceLoaded, true)
    assert.equal(canDecideFlag(current, true), true)
  } finally { feed.dispose() }
})

test("page omission does not reject a pending Flag detail whose revision is unchanged", async () => {
  const detail = deferred<{ summary: FlagSummary; revision: EvidenceRevision }>()
  const controller = new AbortController()
  let items = [flag]
  const other = { ...flag, id: "other", revision: { ...revision, id: "other-revision" } }
  const feed = createReviewFeed({ postFindingComment: unused, decideFlag: unused, readFindingDetail: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: async () => snapshot(items), readFlagDetail: () => detail.promise })
  try {
    await feed.start()
    const reading = feed.readDetail("Flag", flag.id, controller.signal)
    items = [other]
    await feed.refresh()
    detail.resolve({ summary: flag, revision: evidence })
    await reading
    assert.equal(controller.signal.aborted, false)
    const current = projectedFlags(feed).find(row => row.id === flag.id)!
    assert.equal(current.content.id, revision.id)
    assert.equal(current.content.evidenceLoaded, true)
  } finally { feed.dispose() }
})

test("leaving the overview page does not forget that a pending Flag revision was superseded", async () => {
  const detail = deferred<{ summary: FlagSummary; revision: EvidenceRevision }>()
  let items = [flag]
  const feed = createReviewFeed({ postFindingComment: unused, decideFlag: unused, readFindingDetail: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: async () => snapshot(items), readFlagDetail: () => detail.promise })
  try {
    await feed.start()
    const reading = feed.readDetail("Flag", flag.id)
    items = [{ ...flag, revision: { ...revision, id: "next" } }]
    await feed.refresh()
    items = []
    await feed.refresh()
    detail.resolve({ summary: flag, revision: evidence })
    await assert.rejects(reading, { name: "AbortError" })
    assert.equal(feed.getSnapshot().flagDetails[flag.id], undefined)
  } finally { feed.dispose() }
})

test("a matching detail response does not hide a changed revision in the pending overview", async () => {
  const overview = deferred<ReviewSnapshot>()
  const detail = deferred<{ summary: FlagSummary; revision: EvidenceRevision }>()
  let reads = 0
  const feed = createReviewFeed({ postFindingComment: unused, decideFlag: unused, readFindingDetail: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: async () => ++reads === 1 ? snapshot() : overview.promise, readFlagDetail: () => detail.promise })
  try {
    await feed.start()
    const reading = feed.readDetail("Flag", flag.id)
    const refreshing = feed.refresh()
    detail.resolve({ summary: flag, revision: evidence })
    await reading
    overview.resolve(snapshot([{ ...flag, revision: { ...revision, id: "next" } }]))
    await refreshing
    const current = projectedFlags(feed)[0]
    assert.equal(current.content.id, "next")
    assert.equal(current.content.evidenceLoaded, false)
  } finally { feed.dispose() }
})


for (const overviewSucceeds of [true, false]) test(
  "a direct Flag link reads evidence after the startup overview " + (overviewSucceeds ? "loads" : "fails"), async () => {
    const overview = deferred<ReviewSnapshot>()
    const next = { ...flag, revision: { ...revision, id: "next" } }
    let current = flag
    const reads: string[] = []
    const feed = createReviewFeed({ postFindingComment: unused, decideFlag: unused, readFindingDetail: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
      readReviewOverview: () => overview.promise,
      readFlagDetail: async () => {
        reads.push(current.revision.id)
        return { summary: current, revision: { ...evidence, ...current.revision } }
      } })
    try {
      const startup = feed.start()
      const reading = feed.selectDetail({ kind: "Flag", id: flag.id })
      await Promise.resolve()
      assert.deepEqual(reads, [])
      assert.equal(feed.getSnapshot().selectedDetail.status, "loading")
      current = next
      if (overviewSucceeds) overview.resolve(snapshot([next]))
      else overview.reject(new Error("Overview unavailable"))
      assert.equal(await startup, overviewSucceeds ? "loaded" : "failed")
      await reading
      assert.deepEqual(reads, ["next"])
      assert.equal(feed.getSnapshot().selectedDetail.status, "ready")
      assert.equal(feed.getSnapshot().flagDetails[flag.id].revision.id, "next")
    } finally { feed.dispose() }
  },
)

test("refresh supersedes the revision first read after a bookmarked Flag starts", async () => {
  const overview = deferred<ReviewSnapshot>()
  const started = deferred<void>()
  const oldDetail = deferred<{ summary: FlagSummary; revision: EvidenceRevision }>()
  const newest = { ...flag, revision: { ...revision, id: "newest" } }
  let overviewReads = 0
  let oldSignal: AbortSignal | undefined
  const feed = createReviewFeed({ postFindingComment: unused, decideFlag: unused, readFindingDetail: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: async () => overviewReads++ === 0 ? overview.promise : snapshot([newest]),
    readFlagDetail: async (_id, signal) => {
      if (!oldSignal) {
        oldSignal = signal
        started.resolve()
        return oldDetail.promise
      }
      return { summary: newest, revision: { ...evidence, ...newest.revision } }
    } })
  try {
    const startup = feed.start()
    const reading = feed.selectDetail({ kind: "Flag", id: flag.id })
    overview.resolve(snapshot([flag]))
    await started.promise
    const refresh = feed.refresh()
    await refresh
    assert.ok(oldSignal?.aborted)
    oldDetail.reject(new Error("Earlier evidence unavailable"))
    await Promise.all([startup, reading])
    assert.equal(feed.getSnapshot().selectedDetail.status, "ready")
    assert.equal(feed.getSnapshot().flagDetails[flag.id].revision.id, "newest")
  } finally { feed.dispose() }
})

test("leaving a direct Flag link during startup skips its evidence read", async () => {
  const overview = deferred<ReviewSnapshot>()
  let reads = 0
  const feed = createReviewFeed({ postFindingComment: unused, decideFlag: unused, readFindingDetail: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: () => overview.promise,
    readFlagDetail: async () => {
      reads++
      return { summary: flag, revision: evidence }
    } })
  try {
    const startup = feed.start()
    const reading = feed.selectDetail({ kind: "Flag", id: flag.id })
    await feed.selectDetail(null)
    overview.resolve(snapshot())
    await Promise.all([startup, reading])
    assert.equal(reads, 0)
    assert.deepEqual(feed.getSnapshot().selectedDetail, { record: null, status: "idle" })
  } finally { feed.dispose() }
})

test("refresh reads the open Flag by ID when the overview omits it", async () => {
  const revised = deferred<{ summary: FlagSummary; revision: EvidenceRevision }>()
  const next = { ...flag, revision: { ...revision, id: "next" } }
  let items = [flag]
  let reads = 0
  const feed = createReviewFeed({ postFindingComment: unused, decideFlag: unused, readFindingDetail: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: async () => snapshot(items),
    readFlagDetail: async () => ++reads === 1 ? { summary: flag, revision: evidence } : revised.promise })
  try {
    await feed.start()
    await feed.selectDetail({ kind: "Flag", id: flag.id })
    items = []
    const refresh = feed.refresh()
    await overviewSettled(feed)
    assert.equal(reads, 2)
    assert.equal(feed.getSnapshot().selectedDetail.status, "loading")
    revised.resolve({ summary: next, revision: { ...evidence, ...next.revision } })
    await refresh
    assert.equal(feed.getSnapshot().selectedDetail.status, "ready")
    assert.equal(feed.getSnapshot().flagDetails[flag.id].revision.id, "next")
  } finally { feed.dispose() }
})

test("a rejected decision replay supersedes the pending Flag read", async () => {
  const old = deferred<{ summary: FlagSummary; revision: EvidenceRevision }>()
  const revised = deferred<{ summary: FlagSummary; revision: EvidenceRevision }>()
  const next = { ...flag, revision: { ...revision, id: "next" } }
  const signals: AbortSignal[] = []
  let writes = 0
  const feed = createReviewFeed({ postFindingComment: unused, readFindingDetail: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    readReviewOverview: async () => snapshot(),
    readFlagDetail: async (_id, signal) => {
      signals.push(signal!)
      return signals.length === 1 ? old.promise : revised.promise
    },
    decideFlag: async () => {
      if (++writes === 1) throw new Error("Response lost")
      throw new ReviewDecisionRejected("Stale evidence revision")
    } })
  try {
    await feed.start()
    await assert.rejects(feed.decideFlag(flag.id, "Accepted", revision.id), /Response lost/)
    const record = { kind: "Flag", id: flag.id } as const
    const reading = feed.selectDetail(record)
    await assert.rejects(feed.decideFlag(flag.id, "Accepted", revision.id), ReviewDecisionRejected)
    old.resolve({ summary: flag, revision: evidence })
    await reading
    assert.equal(signals[0].aborted, true)
    assert.equal(signals.length, 2)
    assert.equal(feed.getSnapshot().selectedDetail.status, "loading")
    revised.resolve({ summary: next, revision: { ...evidence, ...next.revision } })
    await feed.selectDetail(record)
    assert.equal(feed.getSnapshot().selectedDetail.status, "ready")
    assert.equal(feed.getSnapshot().flagDetails[flag.id].revision.id, "next")
  } finally { feed.dispose() }
})

for (const timestamp of ["2026-11-12T12:00:00.1234002+01:00", "2026-11-12T12:00:00.123400100+01:00"]) {
  test("Finding revision order retains full precision and reads a conflicting overlap again with " + timestamp, async () => {
    const pending = deferred<FindingDetail>()
    const old = { ...oldFindingDetail, summary: { ...finding, updatedAt: "2026-11-12T11:00:00.1234001Z" } }
    const current = { ...nextFindingDetail, summary: { ...nextFindingDetail.summary, updatedAt: timestamp } }
    let overview = old.summary
    let reads = 0
    const feed = createReviewFeed({
      readReviewOverview: async () => findingOverview(overview), readFindingDetail: async () => ++reads === 1 ? pending.promise : current,
      readFlagDetail: unused, decideFlag: unused, postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    })
    await feed.start()
    const first = feed.readDetail("Finding", finding.id)
    overview = current.summary
    await feed.loadMore()
    pending.resolve(old)
    await first
    assert.equal(reads, 2)
    assert.equal(projectedFinding(feed).id, current.currentRevision.id)
  })
}

test("a newer Finding detail within the same millisecond is accepted without another read", async () => {
  const pending = deferred<FindingDetail>()
  const newerOverview = { ...nextFindingDetail.summary, updatedAt: "2026-11-12T12:00:00.1234002+01:00" }
  const newestRevision = { ...nextFindingRevision, id: "newest", title: "Latest concern" }
  const newest: FindingDetail = {
    ...nextFindingDetail,
    summary: { ...newerOverview, revision: newestRevision, updatedAt: "2026-11-12T11:00:00.1234003Z" },
    currentRevision: { ...evidence, ...newestRevision },
  }
  let overview = finding
  let reads = 0
  const feed = createReviewFeed({
    readReviewOverview: async () => findingOverview(overview), readFindingDetail: async () => ++reads === 1 ? pending.promise : newest,
    readFlagDetail: unused, decideFlag: unused, postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
  })
  try {
    await feed.start()
    const reading = feed.readDetail("Finding", finding.id)
    overview = newerOverview
    await feed.loadMore()
    assert.equal(projectedFinding(feed).id, newerOverview.revision.id)
    pending.resolve(newest)
    await reading
    assert.equal(projectedFinding(feed).id, newestRevision.id)
    assert.equal(projectedFinding(feed).evidenceLoaded, true)
    assert.equal(reads, 1)
  } finally { feed.dispose() }
})

test("a bookmarked Finding uses its pending detail when the first overview agrees", async () => {
  const overview = deferred<ReviewSnapshot>()
  const pending = deferred<FindingDetail>()
  const signals: AbortSignal[] = []
  const feed = createReviewFeed({
    readReviewOverview: async () => overview.promise,
    readFindingDetail: async (_id, signal) => { if (signal) signals.push(signal); return pending.promise },
    readFlagDetail: unused, decideFlag: unused, postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
  })
  const starting = feed.start()
  const reading = feed.selectDetail({ kind: "Finding", id: finding.id })
  overview.resolve(findingOverview(finding))
  await starting
  pending.resolve(oldFindingDetail)
  await reading
  assert.equal(signals.length, 1)
  assert.equal(signals[0].aborted, false)
  assert.equal(feed.getSnapshot().selectedDetail.status, "ready")
})

test("an explicit refresh restarts a bookmarked Finding read after the startup overview fails", async () => {
  const firstOverview = deferred<ReviewSnapshot>()
  const firstDetail = deferred<FindingDetail>()
  const signals: AbortSignal[] = []
  let overviewReads = 0
  const feed = createReviewFeed({
    readReviewOverview: async () => ++overviewReads === 1 ? firstOverview.promise : findingOverview(finding),
    readFindingDetail: async (_id, signal) => {
      if (signal) signals.push(signal)
      return signals.length === 1 ? firstDetail.promise : oldFindingDetail
    },
    readFlagDetail: unused, decideFlag: unused, postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
  })
  const starting = feed.start()
  const reading = feed.selectDetail({ kind: "Finding", id: finding.id })
  try {
    firstOverview.reject(new Error("Overview unavailable"))
    assert.equal(await starting, "failed")
    assert.equal(await feed.refresh(), "loaded")
    assert.equal(signals.length, 2)
    assert.equal(signals[0].aborted, true)
    assert.equal(feed.getSnapshot().selectedDetail.status, "ready")
  } finally {
    firstDetail.resolve(oldFindingDetail)
    await reading
    feed.dispose()
  }
})

for (const claimArrivesFirst of [true, false]) test(`a confirmed issue link outlives an uncertain reply and revision change (claim first: ${claimArrivesFirst})`, async () => {
  const issue: FindingIssueReceipt = {
    findingId: finding.id, revisionId: revision.id, operationKey: "linked", status: "Opened",
    title: "Known issue", body: "Evidence", confirmedVisibility: "Private", message: null, openedAt: finding.updatedAt,
    issue: { repository: { provider: "github", organization: "acme", nativeRepositoryId: "repo" },
      number: 42, issueId: "42", webUrl: "https://github.com/acme/repo/issues/42" },
  }
  const delivery = deferred<FindingIssueReceipt>()
  const claim: FindingIssueReceipt = { ...issue, status: "Uncertain", issue: null, openedAt: null }
  let detail: FindingDetail = { ...oldFindingDetail, issues: [issue] }
  const feed = createReviewFeed({
    readReviewOverview: async () => findingOverview(detail.summary), readFindingDetail: async () => detail,
    readFlagDetail: unused, decideFlag: unused, postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: async () => delivery.promise,
  })
  await feed.start()
  const opening = feed.openFindingIssue({ ...issue, confirmedRepositoryId: "repo" })
  if (claimArrivesFirst) {
    delivery.resolve(claim)
    await opening
  }
  await feed.readDetail("Finding", finding.id)
  if (!claimArrivesFirst) {
    delivery.resolve(claim)
    await opening
  }
  assert.deepEqual(feed.getSnapshot().findingDetails[finding.id].issues, [issue])
  detail = { ...nextFindingDetail, publicationHistoryUnavailable: { comments: false, issues: true } }
  await feed.loadMore()
  assert.equal(feed.getSnapshot().findingDetails[finding.id], undefined)
  await feed.readDetail("Finding", finding.id)
  assert.deepEqual(feed.getSnapshot().findingDetails[finding.id].issues, [issue])
})

for (const cancelFirst of [true, false]) test("a delayed issue history read cannot restore older evidence, cancelled " + cancelFirst, async () => {
  const oldest = deferred<FindingDetail>()
  const latest = deferred<FindingDetail>()
  const oldDetail = { summary: finding, initialRevision: evidence, currentRevision: evidence, comments: [], issues: [] }
  const currentRevision = { ...evidence, id: "new" }
  const newDetail = { ...oldDetail, summary: { ...finding, revision: { ...revision, id: currentRevision.id } }, currentRevision }
  const replies = [oldest, latest]
  const feed = createReviewFeed({
    readReviewOverview: async () => snapshot([], null), readFindingDetail: async () => replies.shift()?.promise ?? newDetail,
    readFlagDetail: unused, decideFlag: unused, postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
  })
  await feed.start()
  const controller = new AbortController()
  const first = feed.readIssueAttempts(finding.id, controller.signal)
  if (cancelFirst) controller.abort()
  const second = feed.readIssueAttempts(finding.id)
  latest.resolve(newDetail)
  await second
  oldest.resolve(oldDetail)
  if (cancelFirst) await assert.rejects(first, { name: "AbortError" })
  else assert.deepEqual(await first, [])
  assert.equal(feed.getSnapshot().findingDetails[finding.id].currentRevision.id, currentRevision.id)
})
