import { href, match } from "@epic/web-ui/router"
import { archiveFindingRoute, archiveRoute, findingRoute, flagRoute, flagsRoute, reviewRoute } from "./routes.ts"
import type {
  ConcernContentRevisionViewModel,
  FindingDetailViewModel,
  ReviewCollection,
  ReviewFilters,
  ReviewGrouping,
  ReviewRowViewModel,
  ReviewWorkspaceViewModel,
} from "./findings.ts"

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

export const findingHref = (id: string, fromArchive = false) => href(fromArchive ? archiveFindingRoute : findingRoute, { id })
export const flagHref = (id: string) => href(flagRoute, { id })
export const collectionHref = (collection: ReviewCollection) => href(
  collection === "findings" ? reviewRoute : collection === "flags" ? flagsRoute : archiveRoute, {},
)

export function parseReviewRoute(hash: string): { collection: ReviewCollection; record: ReviewRecord | null } | null {
  if (match(reviewRoute, hash)) return { collection: "findings", record: null }
  if (match(flagsRoute, hash)) return { collection: "flags", record: null }
  if (match(archiveRoute, hash)) return { collection: "archive", record: null }
  const archivedFinding = match(archiveFindingRoute, hash)
  if (archivedFinding) return { collection: "archive", record: { kind: "Finding", id: archivedFinding.id } }
  const finding = match(findingRoute, hash)
  if (finding) return { collection: "findings", record: { kind: "Finding", id: finding.id } }
  const flag = match(flagRoute, hash)
  return flag ? { collection: "flags", record: { kind: "Flag", id: flag.id } } : null
}

function revision(
  model: ReviewWorkspaceViewModel,
  id: string,
  repositoryId: string,
): ConcernContentRevisionViewModel {
  const content = model.contentRevisions.find(
    (item) => item.id === id && item.repositoryId === repositoryId,
  )
  if (!content)
    throw new Error(`Content revision ${id} is unavailable in this repository.`)
  return content
}

export function findingDetail(
  model: ReviewWorkspaceViewModel,
  id: string,
): FindingDetailViewModel | null {
  const finding = model.findings.find((item) => item.id === id)
  if (!finding || finding.detailLoaded === false) return null
  if ([finding.currentContentRevisionId, finding.initialContentRevisionId].some(id =>
    !model.contentRevisions.some(content => content.repositoryId === finding.owner.repositoryId && content.id === id && content.evidenceLoaded !== false))) return null
  return {
    finding,
    content: revision(
      model,
      finding.currentContentRevisionId,
      finding.owner.repositoryId,
    ),
    initialContent: revision(
      model,
      finding.initialContentRevisionId,
      finding.owner.repositoryId,
    ),
    remark: model.remarks.find((item) => item.findingId === id) ?? null,
  }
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
    remark: null,
  }
}

export function flagDetail(model: ReviewWorkspaceViewModel, id: string): ReviewRowViewModel | null {
  const flag = model.flags.find(item => item.id === id)
  return flag ? flagRow(model, flag) : null
}

export function reviewRows(
  model: ReviewWorkspaceViewModel,
  collection: ReviewCollection,
): ReviewRowViewModel[] {
  const flags: ReviewRowViewModel[] = collection === "findings" ? [] : model.flags
      .filter(flag => (flag.state === "Raised") === (collection === "flags"))
      .map(flag => flagRow(model, flag))
  if (collection === "flags") return flags
  const findings: ReviewRowViewModel[] = model.findings
    .filter(
      (finding) =>
        model.archivedFindingIds.includes(finding.id) ===
        (collection === "archive"),
    )
    .map((finding) => ({
      hasPostedComment: finding.hasPostedComment,
      publicationHistoryUnavailable: finding.publicationHistoryUnavailable,
      commentPublications: model.commentPublications?.filter(comment => comment.findingId === finding.id),
      ...(model.issuePublications ? { issuePublications: model.issuePublications.filter(issue => issue.findingId === finding.id) } : {}),
      id: finding.id,
      displayId: finding.displayId,
      raisedBy: finding.raisedBy,
      kind: "Finding",
      owner: finding.owner,
      content: revision(
        model,
        finding.currentContentRevisionId,
        finding.owner.repositoryId,
      ),
      date: finding.createdAt,
      originLabel:
        finding.origin.kind === "Direct" ? "Direct" : "Accepted Flag",
      remark:
        model.remarks.find((item) => item.findingId === finding.id) ?? null,
    }))
  return [...flags, ...findings]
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
      row.remark?.categoryDraft,
      ...(row.content.codeExcerpts?.map((excerpt) => excerpt.path) ?? []),
      row.remark?.path,
    ]
      .join(" ")
      .toLocaleLowerCase()
    return !query || text.includes(query)
  })
}

export function reviewPublicationStatus(row: ReviewRowViewModel) {
  if (row.hasPostedComment || row.commentPublications?.some(comment => comment.status === "Posted")) return "Posted"
  if (row.publicationHistoryUnavailable?.comments) return "History unavailable"
  return row.remark?.publicationStatus ?? "Not posted"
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

/** The ids of one record kind in the order the filtered and grouped list shows them. Previous and Next follow this order. */
export function listedRecordIds(
  rows: readonly ReviewRowViewModel[],
  filters: ReviewFilters,
  grouping: ReviewGrouping,
  kind: ReviewRecord["kind"],
): string[] {
  return groupReviewRows(filterReviewRows(rows, filters), grouping).flatMap(group => group.rows)
    .filter(row => row.kind === kind).map(row => row.id)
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
