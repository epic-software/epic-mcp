import { resolveReviewLocation } from "./review-route-fixture.ts"
import assert from "node:assert/strict"
import { test } from "node:test"

import { reviewFindings } from "./review-fixtures.ts"
import {
  chainEvidence,
  collectionHref,
  filterReviewRows,
  findingDetail,
  findingHref,
  flagHref,
  groupReviewRows,
  primaryCodeExcerpt,
  reviewRepositoryName,
  reviewRows,
} from "../src/features/reviews/finding-navigation.ts"
import type {
  ReviewFilters,
  ReviewWorkspaceViewModel,
} from "../src/features/reviews/findings.ts"

const filters: ReviewFilters = {
  query: "",
  pullRequestNumber: "",
  severity: "",
  repositoryId: "",
  publication: "",
}

test("review routes preserve collection and encoded record identity and reject malformed destinations", () => {
  assert.deepEqual(resolveReviewLocation("#/workspace/review"), {
    page: "review",
    collection: "findings",
    record: null,
  })
  assert.equal(resolveReviewLocation("#/workspace/review/findings"), undefined)
  assert.deepEqual(resolveReviewLocation("#/workspace/review/flags"), {
    page: "review",
    collection: "flags",
    record: null,
  })
  assert.deepEqual(resolveReviewLocation("#/workspace/review/archive"), {
    page: "review",
    collection: "archive",
    record: null,
  })
  const id = "Finding / A#1"
  assert.deepEqual(resolveReviewLocation(findingHref(id)), { page: "review", collection: "findings", record: { kind: "Finding", id } })
  assert.deepEqual(resolveReviewLocation(findingHref(id, true)), { page: "review", collection: "archive", record: { kind: "Finding", id } })
  assert.deepEqual(resolveReviewLocation(flagHref(id)), { page: "review", collection: "flags", record: { kind: "Flag", id } })
  assert.equal(collectionHref("findings"), "#/workspace/review")
  assert.equal(collectionHref("archive"), "#/workspace/review/archive")
  for (const route of [
    `${collectionHref("findings")}/other`,
    `${collectionHref("findings")}/findings/`,
    `${collectionHref("findings")}/findings/%20%09`,
    `${collectionHref("findings")}/findings/%E0%A4%A`,
    `${findingHref("a")}/b`,
    `${collectionHref("flags")}/`,
    `${collectionHref("flags")}/%20%09`,
    `${collectionHref("flags")}/%E0%A4%A`,
    `${flagHref("a")}/b`,
  ])
    assert.equal(resolveReviewLocation(route), undefined, route)
})

test("review collections retain Flag status and separate archived Findings without changing origin or publication", () => {
  assert.deepEqual(
    reviewRows(reviewFindings, "findings").map((row) => row.id),
    ["FND-001", "FND-002", "FND-003", "FND-004", "FND-005"],
  )
  assert.deepEqual(
    reviewRows(reviewFindings, "flags").map((row) => row.id),
    ["FLG-006", "FLG-007"],
  )
  assert.deepEqual(
    reviewRows(reviewFindings, "archive").map((row) => row.id),
    ["FND-008"],
  )
  const model: ReviewWorkspaceViewModel = {
    ...reviewFindings,
    flags: [
      ...reviewFindings.flags,
      {
        ...reviewFindings.flags[0],
        id: "closed-flag",
        state: "Accepted",
        findingId: "FND-001",
      },
    ],
  }
  assert.deepEqual(reviewRows(model, "flags").map(row => row.originLabel), ["Raised", "Raised"])
  assert.deepEqual(reviewRows(model, "archive").map(row => row.id), ["closed-flag", "FND-008"])
  assert.equal(findingDetail(model, "FND-005")!.finding.origin.kind, "Direct")
  assert.deepEqual(findingDetail(model, "FND-001")!.finding.origin, {
    kind: "AcceptedFlag",
    flagId: "FLG-001",
  })
  assert.equal(
    findingDetail(model, "FND-001")!.remark!.publicationStatus,
    "Not posted",
  )
})

test("Finding detail resolves repository-scoped current and initial revisions without rewriting accepted evidence", () => {
  const original = findingDetail(reviewFindings, "FND-001")!
  const nextContent = {
    ...original.content,
    id: "new-revision",
    title: "Revised concern",
  }
  const model: ReviewWorkspaceViewModel = {
    ...reviewFindings,
    findings: reviewFindings.findings.map((finding) =>
      finding.id === "FND-001"
        ? { ...finding, currentContentRevisionId: nextContent.id }
        : finding,
    ),
    contentRevisions: [
      {
        ...nextContent,
        repositoryId: "another-repository",
        title: "Foreign content",
      },
      ...reviewFindings.contentRevisions,
      nextContent,
    ],
  }
  const detail = findingDetail(model, "FND-001")!
  assert.equal(detail.content.title, "Revised concern")
  assert.equal(detail.initialContent.id, original.content.id)
  assert.equal(detail.initialContent.title, original.content.title)
  assert.equal(findingDetail(model, "missing"), null)
  assert.equal(findingDetail({
    ...model,
    contentRevisions: model.contentRevisions.filter(content => content.repositoryId !== original.finding.owner.repositoryId),
  }, "FND-001"), null)
  assert.match(original.content.reproductionReport!.plan, /Expect one payment operation/)
  assert.deepEqual(original.content.reproductionReport!.runs, [])
  assert.equal(
    findingDetail(model, "FND-002")!.content.reproductionReport,
    null,
  )
})

test("review search and combined filters cover identity content location attribution and browser category drafts", () => {
  const rows = reviewRows(reviewFindings, "findings")
  const ids = (query: string) =>
    filterReviewRows(rows, { ...filters, query }).map((row) => row.id)
  assert.deepEqual(ids("  fnd-001  "), ["FND-001"])
  assert.deepEqual(ids("PAYMENTRETRYPOLICY.CS"), ["FND-003"])
  assert.deepEqual(ids("alex morgan"), ["FND-002"])
  assert.deepEqual(ids("Concurrency"), ["FND-001"])
  assert.equal(ids("PR #248").length, rows.length)
  assert.equal(ids("feature/order-processing").length, rows.length)
  assert.equal(ids(" ").length, rows.length)
  assert.deepEqual(ids("no match"), [])
  assert.deepEqual(
    filterReviewRows(rows, {
      ...filters,
      severity: "High",
      repositoryId: "sample-commerce",
      publication: "Posted",
    }).map((row) => row.id),
    ["FND-002"],
  )
  assert.equal(
    filterReviewRows(rows, { ...filters, repositoryId: "foreign" }).length,
    0,
  )
  assert.deepEqual(filterReviewRows(rows, { ...filters, branch: "feature/order-processing" }), rows)
  assert.deepEqual(filterReviewRows(rows, { ...filters, branch: "feature/order" }), [])
  const edited = rows.map((row) =>
    row.id === "FND-001"
      ? {
          ...row,
          remark: { ...row.remark!, categoryDraft: "Atomic operations" },
        }
      : row,
  )
  assert.equal(
    filterReviewRows(edited, { ...filters, query: "atomic operations" })[0].id,
    "FND-001",
  )
})

test("review grouping orders severity and preserves rows through repository and ungrouped views", () => {
  const rows = reviewRows(reviewFindings, "findings")
  const groups = groupReviewRows([...rows].reverse(), "severity")
  assert.deepEqual(
    groups.map((group) => group.label),
    ["Critical", "High", "Medium", "Low"],
  )
  assert.deepEqual(
    groups[1].rows.map((row) => row.id),
    ["FND-003", "FND-002"],
  )
  assert.equal(groupReviewRows(rows, "repository")[0].rows.length, rows.length)
  assert.equal(groupReviewRows(rows, "none")[0].rows.length, rows.length)
  assert.deepEqual(groupReviewRows([], "severity"), [])
})

test("the PR number filter matches exact numbers and combines with repository scope", () => {
  const source = reviewRows(reviewFindings, "findings")[0]
  const row = (id: string, repositoryId: string, pullRequestNumber: number | null) => ({
    ...source, id, owner: { ...source.owner, repositoryId, pullRequestNumber },
  })
  const rows = [row("match", "pricing", 7600), row("other-repo", "other", 7600),
    row("prefix", "pricing", 76001), row("no-pr", "pricing", null)]
  assert.deepEqual(filterReviewRows(rows, {
    ...filters, pullRequestNumber: "#7600", repositoryId: "pricing",
  }).map((finding) => finding.id), ["match"])
})

test("the review breadcrumb names one repository and falls back for mixed results", () => {
  const row = reviewRows(reviewFindings, "findings")[0]
  const other = { ...row, owner: { ...row.owner, repositoryId: "other", repositoryName: "other-repo" } }
  assert.equal(reviewRepositoryName([row], filters), row.owner.repositoryName)
  assert.equal(reviewRepositoryName([row, other], filters), "All repositories")
  assert.equal(reviewRepositoryName([row, other], { ...filters, repositoryId: "other" }), "other-repo")
})

test("the designated code excerpt wins over the first excerpt", () => {
  const content = findingDetail(reviewFindings, "FND-001")!.content
  const first = content.codeExcerpts![0]
  const primary = { ...first, id: "primary", highlightedLineLabel: "12-14" }
  const detail = { ...content, codeExcerpts: [first, primary], primaryCodeExcerptId: "primary" }
  assert.equal(primaryCodeExcerpt(detail), primary)
  assert.equal(primaryCodeExcerpt({ ...detail, primaryCodeExcerptId: "unavailable" }), first)
  assert.equal(primaryCodeExcerpt({ ...detail, codeExcerpts: [] }), undefined)
})

test("chain evidence displays authored links inline and keeps unassigned excerpts separate", () => {
  const content = findingDetail(reviewFindings, "FND-001")!.content
  const linked = content.codeExcerpts![0]
  const unlinked = { ...linked, id: "unlinked" }
  const anonymous = { ...linked, id: null }
  const excerpts = [unlinked, linked, anonymous]
  const chain = chainEvidence({
    ...content,
    codeExcerpts: excerpts,
    chainOfEvents: [
      { description: "First linked step", codeExcerptId: linked.id },
      { description: "Second linked step", codeExcerptId: linked.id },
      { description: "Unlinked step", codeExcerptId: null },
      { description: "Missing excerpt", codeExcerptId: "missing" },
    ],
  })
  assert.deepEqual(chain.steps.map(step => step.excerpt), [linked, linked, undefined, undefined])
  assert.deepEqual(chain.unlinkedExcerpts, [unlinked, anonymous])
  assert.deepEqual(chainEvidence({ ...content, codeExcerpts: excerpts, chainOfEvents: null }), {
    steps: [],
    unlinkedExcerpts: excerpts,
  })
  assert.deepEqual(chainEvidence({ ...content, codeExcerpts: null }).unlinkedExcerpts, [])
})

test("publication filters retain server acknowledgements without requiring a draft remark", () => {
  const model: ReviewWorkspaceViewModel = { ...reviewFindings, remarks: [], findings: reviewFindings.findings.map(finding =>
    ({ ...finding, hasPostedComment: finding.id === "FND-001" })) }
  const rows = reviewRows(model, "findings")
  assert.deepEqual(filterReviewRows(rows, { ...filters, publication: "Posted" }).map(row => row.id), ["FND-001"])
  assert.equal(filterReviewRows(rows, { ...filters, publication: "Not posted" }).length, 4)
})
