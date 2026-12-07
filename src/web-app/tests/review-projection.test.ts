import assert from "node:assert/strict"
import { test } from "node:test"
import { projectRevision, projectReviews } from "../src/features/reviews/review-projection.ts"
import { emptyReviewFilters, filterReviewRows, flagDetail, findingDetail, reviewRows } from "../src/features/reviews/finding-navigation.ts"
import type { EvidenceRevision, FindingDetail, FindingSummary, FlagDetail, FlagSummary } from "../src/features/reviews/review-contracts.ts"

const revision: EvidenceRevision = {
  id: "revision", repositoryKey: "authored-key", title: "Concern", description: "Consequence", severity: "High",
  evidence: {
    reporter: { displayName: "Evidence author", initials: "EA", externalSubject: "subject" },
    claimAssessment: "Canonical assessment without metadata",
    codeExcerpts: [{ id: "excerpt", repositoryKey: "source-key", path: "Queue.cs", sourceLines: "L42-L45", startLine: null,
      text: "Queue();\r\nReturn();", commit: "source-commit", highlightedRanges: [{ startLine: 42, endLine: 43 }] }],
    chainOfEvents: [{ description: "Queued", codeExcerptId: "excerpt" }],
    reproduction: { plan: "Run the queue", runs: [{ outcome: "Reproduced", suppliedBy: "Runner", output: "Exact output" }], verification: [{
      id: "observation", revisionRepositoryKey: "authored-key", revisionId: "revision", sourceRepositoryKey: "source-key", sourceCommit: "commit",
      outcome: "Verified", location: null, recordedAt: null, reproductionDate: null, suppliedAuthority: "Verifier", preconditions: "Setup", scope: "Scope",
    }] },
    citations: [{ reference: "https://example.test/source", description: "Source", captures: [{ passage: "Exact passage", suppliedBy: "Source author" }] }],
  },
  presentation: { primaryCodeExcerptId: "excerpt", claimRationale: null, likelihood: null },
}
const summaryRevision = { id: revision.id, repositoryKey: revision.repositoryKey, title: revision.title, description: revision.description, severity: revision.severity, reporter: revision.evidence.reporter }
const scope = { repositoryId: "catalog-id", repositoryName: "Repository", pullRequest: null }
const raisedBy = { name: "Flag raiser", raisedAt: "2026-11-12T10:00:00Z", flagDisplayId: "FLG-1" }
const finding: FindingSummary = { id: "finding", displayId: "FND-1", scope, revision: summaryRevision, initialRevisionId: revision.id,
  sourceFlagId: "flag", raisedBy, createdAt: raisedBy.raisedAt, updatedAt: raisedBy.raisedAt }
const flag: FlagSummary = { id: "flag", displayId: "FLG-1", scope, revision: summaryRevision, status: "Accepted", raisedBy, source: { branch: "feature/retry", commit: "4f8a2c17cfc14e1dad44cf103ebc2edc19c74207", commitUrl: null },
  decision: { flagId: "flag", verdict: "Accepted", findingId: "finding", decidedBy: "Decision reviewer", decidedAt: "2026-11-12T11:00:00Z" } }

test("canonical assessment survives without imported rationale and all retained evidence reaches the view", () => {
  const content = projectRevision("catalog-id", revision)
  assert.equal(content.claimRationale, revision.evidence.claimAssessment)
  assert.equal(content.claimAssessment, revision.evidence.claimAssessment)
  assert.equal(content.reporter?.name, "Evidence author")
  assert.deepEqual(content.reproductionReport, revision.evidence.reproduction)
  assert.deepEqual(content.citations?.[0].captures, revision.evidence.citations![0].captures)
  assert.equal(content.codeExcerpts![0].repositoryKey, "source-key")
  assert.equal(content.codeExcerpts![0].commit, "source-commit")
})
test("unknown source coordinates stay unknown while authored text and numeric highlights survive", () => {
  const unknown = projectRevision("catalog-id", revision).codeExcerpts![0]
  assert.equal(unknown.firstLine, null)
  assert.equal(unknown.sourceLines, "L42-L45")
  assert.deepEqual(unknown.highlightedLines, [])
  const known = projectRevision("catalog-id", { ...revision, evidence: { ...revision.evidence,
    codeExcerpts: [{ ...revision.evidence.codeExcerpts![0], startLine: 42, sourceLines: "42-43" }] } }).codeExcerpts![0]
  assert.equal(known.firstLine, 42)
  assert.deepEqual(known.highlightedLines, [42, 43])
})
test("unknown and explicitly empty evidence inventories retain distinct meanings", () => {
  const unknown = projectRevision("catalog-id", { ...revision, evidence: { ...revision.evidence, codeExcerpts: null,
    citations: null, reproduction: { plan: "Plan", runs: null, verification: null } } })
  const empty = projectRevision("catalog-id", { ...revision, evidence: { ...revision.evidence, codeExcerpts: [],
    citations: [], reproduction: { plan: "Plan", runs: [], verification: [] } } })
  assert.equal(unknown.codeExcerpts, null)
  assert.equal(unknown.citations, null)
  assert.equal(unknown.reproductionReport!.runs, null)
  assert.deepEqual(empty.codeExcerpts, [])
  assert.deepEqual(empty.citations, [])
  assert.deepEqual(empty.reproductionReport!.verification, [])
})
test("a Finding summary shows its retained source location before the detail is read", () => {
  const location = { path: "Queue.cs", sourceLines: "42-45" }
  const model = projectReviews([{ ...finding, revision: { ...finding.revision, location } }], [])
  const rows = reviewRows(model, "findings")
  assert.deepEqual(rows[0].content.location, location)
  assert.equal(rows[0].content.codeExcerpts, null)
  assert.deepEqual(filterReviewRows(rows, { ...emptyReviewFilters, query: "queue.cs" }), rows)
})

test("a retained PR and a linked GitHub repository are independent of PR display data", () => {
  const withPr = { ...finding, scope: { ...scope, pullRequest: { number: null, url: null, branch: null } } }
  const detail: FindingDetail = { summary: finding, initialRevision: revision, currentRevision: revision,
    comments: [], issues: [], hasLinkedGitHubRepository: true }
  const model = projectReviews([{ ...withPr, id: "with-pr" }], [], [detail])

  const ownerWithPr = model.findings.find(item => item.id === "with-pr")!.owner
  assert.equal(ownerWithPr.hasPullRequest, true)
  assert.equal(ownerWithPr.pullRequestNumber, null)
  const withoutPr = findingDetail(model, finding.id)!.finding
  assert.equal(withoutPr.owner.hasPullRequest, false)
  assert.equal(withoutPr.hasLinkedGitHubRepository, true)
})

test("summaries cannot masquerade as loaded details and direct detail navigation can resolve outside the current page", () => {
  assert.equal(findingDetail(projectReviews([finding], []), finding.id), null)
  const detail: FindingDetail = { summary: finding, initialRevision: revision, currentRevision: revision, comments: [], issues: [] }
  const model = projectReviews([], [], [detail])
  assert.equal(findingDetail(model, finding.id)!.content.claimRationale, revision.evidence.claimAssessment)
})
test("catalog identity scopes revisions and reporter raiser and decider remain separate", () => {
  const flagDetail: FlagDetail = { summary: flag, revision }
  const foreign = { ...finding, id: "foreign", scope: { ...scope, repositoryId: "other-catalog-id" } }
  const model = projectReviews([finding, foreign], [flag], [{ summary: finding, initialRevision: revision, currentRevision: revision, comments: [], issues: [] }], [flagDetail])
  assert.equal(model.contentRevisions.length, 2)
  assert.equal(model.findings[0].owner.repositoryId, "catalog-id")
  assert.equal(model.flags[0].raisedBy!.name, "Flag raiser")
  assert.equal(model.flags[0].decision!.decidedBy, "Decision reviewer")
  assert.deepEqual(model.flags[0].source, flag.source)
  const row = reviewRows(model, "archive")[0]
  assert.equal(row.raisedBy!.name, "Flag raiser")
  assert.equal(row.decision!.decidedBy, "Decision reviewer")
  assert.equal(row.content.reporter!.name, "Evidence author")
})

test("a moved Finding cannot overwrite another Finding's genuine shared initial revision in either input order", () => {
  const moved = { ...finding, id: "moved", initialRevisionId: revision.id,
    revision: { ...summaryRevision, id: "next", title: "Changed concern", severity: "Low" as const } }
  for (const findings of [[finding, moved], [moved, finding]]) {
    const model = projectReviews(findings, [])
    const original = model.contentRevisions.find(content => content.id === revision.id)!
    const next = model.contentRevisions.find(content => content.id === "next")!
    assert.equal(original.title, "Concern")
    assert.equal(original.severity.label, "High")
    assert.equal(next.title, "Changed concern")
    assert.equal(next.severity.label, "Low")
    assert.equal(findingDetail(model, "moved"), null)
  }
  const alone = projectReviews([moved], [])
  assert.equal(alone.contentRevisions.some(content => content.id === revision.id), false)
  assert.equal(findingDetail(alone, "moved"), null)
})

for (const [location, evidenceLoaded] of [["from the summary", false], ["outside the current page", true]] as const) {
  test("Flag detail keeps the retained hosted source " + location, () => {
    const expectedSource = {
      branch: "release/verified",
      commit: "a123456789012345678901234567890123456789",
      commitUrl: "https://github.com/billing/queue/commit/a123456789012345678901234567890123456789",
    }
    const hosted = { ...flag, source: { ...expectedSource } }
    const model = evidenceLoaded ? projectReviews([], [], [], [{ summary: hosted, revision }]) : projectReviews([], [hosted])

    const row = flagDetail(model, hosted.id)

    assert.ok(row)
    assert.deepEqual(row.source, expectedSource)
    assert.equal(row.content.evidenceLoaded, evidenceLoaded)
    assert.equal(row.date, raisedBy.raisedAt)
    assert.equal(row.flagState, "Accepted")
  })
}

test("a legacy Flag keeps its PR branch searchable without a recorded source", () => {
  const pullRequest = { branch: "pull-request/topic", number: 42, url: null }
  const legacy = { ...flag, source: null, scope: { ...scope, pullRequest } }
  const archive = reviewRows(projectReviews([], [], [], [{ summary: legacy, revision }]), "archive")

  const matches = filterReviewRows(archive, { ...emptyReviewFilters, query: pullRequest.branch })

  assert.equal(matches.length, 1)
  const [oldRow] = matches
  assert.equal(oldRow.owner.branch, "pull-request/topic")
  assert.equal(oldRow.source, null)
  assert.equal(oldRow.date, raisedBy.raisedAt)
})
