import type {
  ConcernContentRevisionViewModel,
  FindingDetailViewModel,
  ReviewCollection,
  ReviewFilters,
  ReviewGrouping,
  ReviewRowViewModel,
  ReviewWorkspaceViewModel,
} from "../viewmodels/findings.ts"

import type { ReviewRecord } from "./review-contracts.ts"

export const emptyReviewFilters: ReviewFilters = {
  query: "",
  pullRequestNumber: "",
  severity: "",
  repositoryId: "",
  publication: "",
}

export function reviewRepositoryName(rows: readonly ReviewRowViewModel[], filters: ReviewFilters): string {
  if (filters.repositoryId) {
    return rows.find(row => row.owner.repositoryId === filters.repositoryId)?.owner.repositoryName
      ?? "All repositories"
  }

  const visible = filterReviewRows(rows, filters)
  const owners = visible.length ? visible : rows
  const owner = owners[0]?.owner
  return owner && owners.every(row => row.owner.repositoryId === owner.repositoryId)
    ? owner.repositoryName : "All repositories"
}

export function primaryCodeExcerpt(content: ConcernContentRevisionViewModel) {
  const excerpts = content.codeExcerpts
  return excerpts?.find(excerpt => excerpt.id === content.primaryCodeExcerptId) ?? excerpts?.[0]
}

export function chainEvidence(content: ConcernContentRevisionViewModel) {
  const excerpts = content.codeExcerpts ?? []
  const steps = (content.chainOfEvents ?? []).map(event => ({
    ...event,
    excerpt: event.codeExcerptId == null
      ? undefined
      : excerpts.find(excerpt => excerpt.id === event.codeExcerptId),
  }))
  const linked = new Set(steps.map(step => step.excerpt))
  return { steps, unlinkedExcerpts: excerpts.filter(excerpt => !linked.has(excerpt)) }
}

export const findingHref = (id: string, fromArchive = false) =>
  `#review/${fromArchive ? "archive/" : ""}findings/${encodeURIComponent(id)}`
export const flagHref = (id: string) =>
  `#review/flags/${encodeURIComponent(id)}`
export const collectionHref = (collection: ReviewCollection) =>
  collection === "findings" ? "#review" : `#review/${collection}`

export function parseReviewRoute(
  id: string,
): { collection: ReviewCollection; record: ReviewRecord | null } | null {
  if (id === "review" || id === "review/findings")
    return { collection: "findings", record: null }
  if (id === "review/flags" || id === "review/archive")
    return { collection: id.slice(7) as ReviewCollection, record: null }
  const match = /^review\/(archive\/findings|findings|flags)\/([^/]+)$/.exec(id)
  if (!match) return null
  try {
    const collection = match[1] === "archive/findings" ? "archive" : match[1] as "flags" | "findings"
    return { collection, record: { kind: collection === "flags" ? "Flag" : "Finding", id: decodeURIComponent(match[2]) } }
  } catch {
    return null
  }
}

function groupByFinding<T extends { findingId: string }>(receipts: readonly T[] | undefined) {
  const groups = new Map<string, T[]>()
  for (const receipt of receipts ?? []) {
    const group = groups.get(receipt.findingId)
    if (group) group.push(receipt)
    else groups.set(receipt.findingId, [receipt])
  }
  return groups
}

const reviewIndexes = new WeakMap<ReviewWorkspaceViewModel, ReturnType<typeof indexReview>>()
const revisionKey = (repositoryId: string, id: string) => JSON.stringify([repositoryId, id])

function indexReview(model: ReviewWorkspaceViewModel) {
  const indexed = {
    revisions: new Map(model.contentRevisions.map(content => [revisionKey(content.repositoryId, content.id), content])),
    findings: new Map(model.findings.map(finding => [finding.id, finding])),
    flags: new Map(model.flags.map(flag => [flag.id, flag])),
    comments: groupByFinding(model.commentPublications),
    issues: groupByFinding(model.issuePublications),
    rows: new Map<ReviewCollection, readonly ReviewRowViewModel[]>(),
  }
  reviewIndexes.set(model, indexed)
  return indexed
}

function lookup(model: ReviewWorkspaceViewModel) {
  return reviewIndexes.get(model) ?? indexReview(model)
}

function revision(model: ReviewWorkspaceViewModel, id: string, repositoryId: string) {
  const content = lookup(model).revisions.get(revisionKey(repositoryId, id))
  if (!content) throw new Error(`Content revision ${id} is unavailable in this repository.`)
  return content
}

export function findingDetail(model: ReviewWorkspaceViewModel, id: string): FindingDetailViewModel | null {
  const { findings, revisions } = lookup(model)
  const finding = findings.get(id)
  if (!finding) return null
  const { repositoryId } = finding.owner
  const content = revisions.get(revisionKey(repositoryId, finding.currentContentRevisionId))
  const initialContent = revisions.get(revisionKey(repositoryId, finding.initialContentRevisionId))
  if (!content || !initialContent || content.evidenceLoaded === false || initialContent.evidenceLoaded === false) return null
  return { finding, content, initialContent }
}

function flagRow(model: ReviewWorkspaceViewModel, flag: ReviewWorkspaceViewModel["flags"][number]): ReviewRowViewModel {
  return {
    id: flag.id,
    displayId: flag.displayId,
    kind: "Flag",
    owner: flag.owner,
    source: flag.source,
    content: revision(model, flag.contentRevisionId, flag.owner.repositoryId),
    date: flag.raisedAt,
    raisedBy: flag.raisedBy,
    decision: flag.decision,
    flagState: flag.state,
    originLabel: flag.state,
  }
}

export function flagDetail(model: ReviewWorkspaceViewModel, id: string): ReviewRowViewModel | null {
  const flag = lookup(model).flags.get(id)
  return flag ? flagRow(model, flag) : null
}

function projectFindingRow(model: ReviewWorkspaceViewModel, finding: ReviewWorkspaceViewModel["findings"][number]): ReviewRowViewModel {
  const { comments, issues } = lookup(model)
  return {
    hasPostedComment: finding.hasPostedComment,
    publicationHistoryUnavailable: finding.publicationHistoryUnavailable,
    commentPublications: model.commentPublications ? comments.get(finding.id) ?? [] : undefined,
    ...(model.issuePublications ? { issuePublications: issues.get(finding.id) ?? [] } : {}),
    id: finding.id,
    displayId: finding.displayId,
    raisedBy: finding.raisedBy,
    kind: "Finding",
    owner: finding.owner,
    content: revision(model, finding.currentContentRevisionId, finding.owner.repositoryId),
    date: finding.createdAt,
    originLabel: finding.origin.kind === "Direct" ? "Direct" : "Accepted Flag",
  }
}

export function findingRow(model: ReviewWorkspaceViewModel, id: string): ReviewRowViewModel | undefined {
  const finding = lookup(model).findings.get(id)
  return finding && projectFindingRow(model, finding)
}

export function reviewRows(model: ReviewWorkspaceViewModel, collection: ReviewCollection): readonly ReviewRowViewModel[] {
  const { rows } = lookup(model)
  const cached = rows.get(collection)
  if (cached) return cached
  const projected = collection === "findings"
    ? model.findings.map(finding => projectFindingRow(model, finding))
    : model.flags.filter(flag => (flag.state === "Raised") === (collection === "flags")).map(flag => flagRow(model, flag))
  rows.set(collection, projected)
  return projected
}

export function filterReviewRows(
  rows: readonly ReviewRowViewModel[],
  filters: ReviewFilters,
): ReviewRowViewModel[] {
  const query = filters.query.trim().toLocaleLowerCase()
  const pullRequest = filters.pullRequestNumber.trim().replace(/^#\s*/, "")
  return rows.filter((row) => {
    if (pullRequest && String(row.owner.pullRequestNumber ?? "") !== pullRequest)
      return false
    if (filters.severity && row.content.severity.label !== filters.severity)
      return false
    if (
      filters.repositoryId &&
      row.owner.repositoryId !== filters.repositoryId
    )
      return false
    if (
      filters.publication &&
      reviewPublicationStatus(row) !== filters.publication
    )
      return false
    const text = [
      row.id,
      row.displayId,
      row.content.title,
      row.content.shortDescription,
      row.owner.repositoryName,
      row.owner.branch,
      row.source?.branch,
      row.owner.pullRequestNumber === null
        ? "Repository review"
        : `PR #${row.owner.pullRequestNumber}`,
      row.content.reporter?.name,
      row.content.reporter?.role,
      row.raisedBy?.name,
      ...(row.content.codeExcerpts?.map((excerpt) => excerpt.path) ?? []),
    ]
      .join(" ")
      .toLocaleLowerCase()
    return !query || text.includes(query)
  })
}

export function reviewPublicationStatus(row: ReviewRowViewModel) {
  if (row.hasPostedComment || row.commentPublications?.some(comment => comment.status === "Posted")) return "Posted"
  if (row.publicationHistoryUnavailable?.comments) return "History unavailable"
  return "Not posted"
}

const toneOrder = { critical: 0, high: 1, medium: 2, low: 3, neutral: 4 }

export function groupReviewRows(
  rows: readonly ReviewRowViewModel[],
  grouping: ReviewGrouping,
): {
  key: string
  label: string
  tone: ReviewRowViewModel["content"]["severity"]["tone"]
  rows: ReviewRowViewModel[]
}[] {
  const groups = new Map<string, ReturnType<typeof groupReviewRows>[number]>()
  for (const row of rows) {
    const key =
      grouping === "severity"
        ? row.content.severity.label
        : grouping === "repository"
          ? row.owner.repositoryId
          : "all"
    if (!groups.has(key))
      groups.set(key, {
        key,
        label:
          grouping === "severity"
            ? key
            : grouping === "repository"
              ? row.owner.repositoryName
              : "All records",
        tone: grouping === "severity" ? row.content.severity.tone : "neutral",
        rows: [],
      })
    groups.get(key)!.rows.push(row)
  }
  const result = [...groups.values()]
  return grouping === "severity"
    ? result.sort((a, b) => toneOrder[a.tone] - toneOrder[b.tone])
    : result
}

export function formatReviewTimestamp(value: string): string | null {
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return null
  const parts = new Intl.DateTimeFormat("en-GB", {
    day: "2-digit", month: "2-digit", year: "numeric",
    hour: "2-digit", minute: "2-digit", hourCycle: "h23",
  }).formatToParts(date)
  const part = (type: Intl.DateTimeFormatPartTypes) => parts.find(item => item.type === type)?.value
  return `${part("day")}-${part("month")}-${part("year")} ${part("hour")}:${part("minute")}`
}

export function formatReviewDate(value: string): string {
  const date = new Date(value)
  return Number.isNaN(date.getTime())
    ? "Not supplied"
    : new Intl.DateTimeFormat("en-GB", {
        day: "2-digit",
        month: "short",
        year: "numeric",
        timeZone: "UTC",
      }).format(date)
}

export function canDecideFlag(row: ReviewRowViewModel | undefined, detailReady: boolean): boolean {
  return Boolean(row?.kind === "Flag" && row.flagState === "Raised" && row.content.evidenceLoaded === true && detailReady)
}
