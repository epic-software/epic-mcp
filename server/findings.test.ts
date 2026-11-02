import assert from "node:assert/strict"
import { test } from "node:test"

import { reviewFindings } from "../src/data/review-findings.ts"
import {
  collectionHref,
  createSampleFinding,
  filterReviewRows,
  findingDetail,
  findingHref,
  groupReviewRows,
  parseReviewRoute,
  reviewRows,
} from "../src/lib/finding-navigation.ts"
import type {
  ReviewFilters,
  ReviewWorkspaceViewModel,
} from "../src/viewmodels/findings.ts"

const filters: ReviewFilters = {
  query: "",
  severity: "",
  repositoryKey: "",
  publication: "",
}

test("review routes preserve collection and encoded Finding identity and reject malformed destinations", () => {
  assert.deepEqual(parseReviewRoute("review"), {
    collection: "findings",
    findingId: null,
  })
  assert.deepEqual(parseReviewRoute("review/findings"), {
    collection: "findings",
    findingId: null,
  })
  assert.deepEqual(parseReviewRoute("review/flags"), {
    collection: "flags",
    findingId: null,
  })
  assert.deepEqual(parseReviewRoute("review/archive"), {
    collection: "archive",
    findingId: null,
  })
  const id = "Finding / A#1"
  assert.equal(parseReviewRoute(findingHref(id).slice(1))?.findingId, id)
  assert.equal(collectionHref("findings"), "#review")
  assert.equal(collectionHref("archive"), "#review/archive")
  for (const route of [
    "review/other",
    "review/findings/",
    "review/findings/%ZZ",
    "review/findings/a/b",
  ])
    assert.equal(parseReviewRoute(route), null)
})

test("review collections separate Raised Flags and archived Findings without changing origin or publication", () => {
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
  assert.equal(reviewRows(model, "flags").length, 2)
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
        repositoryKey: "another-repository",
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
  assert.throws(
    () =>
      findingDetail(
        {
          ...model,
          contentRevisions: model.contentRevisions.filter(
            (content) =>
              content.repositoryKey !== original.finding.owner.repositoryKey,
          ),
        },
        "FND-001",
      ),
    /unavailable in this repository/,
  )
  assert.equal(original.content.reproductionReport!.actualResult, null)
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
  assert.equal(ids("PR #248").length, 5)
  assert.equal(ids("feature/order-processing").length, 5)
  assert.equal(ids(" ").length, 5)
  assert.deepEqual(ids("no match"), [])
  assert.deepEqual(
    filterReviewRows(rows, {
      ...filters,
      severity: "High",
      repositoryKey: "sample-commerce",
      publication: "Posted",
    }).map((row) => row.id),
    ["FND-002"],
  )
  assert.equal(
    filterReviewRows(rows, { ...filters, repositoryKey: "foreign" }).length,
    0,
  )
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
  assert.equal(groupReviewRows(rows, "repository")[0].rows.length, 5)
  assert.equal(groupReviewRows(rows, "none")[0].rows.length, 5)
  assert.deepEqual(groupReviewRows([], "severity"), [])
})

test("sample creation establishes a Direct Finding without inventing Flag evidence reporter or publication", () => {
  const before = JSON.stringify(reviewFindings)
  const first = createSampleFinding(
    reviewFindings,
    { title: "  Sample concern  ", description: "  A supplied concern.  " },
    "2026-11-01T12:00:00Z",
  )
  const second = createSampleFinding(
    first.model,
    { title: "Another concern", description: "Another description." },
    "2026-11-01T12:00:01Z",
  )
  const detail = findingDetail(first.model, first.id)!
  assert.notEqual(first.id, second.id)
  assert.deepEqual(detail.finding.origin, { kind: "Direct" })
  assert.equal(
    detail.finding.initialContentRevisionId,
    detail.finding.currentContentRevisionId,
  )
  assert.equal(detail.content.title, "Sample concern")
  assert.equal(detail.content.reporter, null)
  assert.equal(detail.content.codeExcerpts, null)
  assert.equal(detail.content.reproductionReport, null)
  assert.equal(detail.remark!.publicationStatus, "Not posted")
  assert.equal(first.model.flags, reviewFindings.flags)
  assert.equal(JSON.stringify(reviewFindings), before)
  assert.throws(
    () =>
      createSampleFinding(
        reviewFindings,
        { title: " ", description: "Description" },
        "2026-11-01T12:00:00Z",
      ),
    /required/,
  )
})
