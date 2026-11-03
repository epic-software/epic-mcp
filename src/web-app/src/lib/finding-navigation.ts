import type {
  ConcernContentRevisionViewModel,
  FindingDetailViewModel,
  ReviewCollection,
  ReviewFilters,
  ReviewGrouping,
  ReviewRowViewModel,
  ReviewWorkspaceViewModel,
} from "../viewmodels/findings.ts"

export const findingHref = (id: string) =>
  `#review/findings/${encodeURIComponent(id)}`
export const collectionHref = (collection: ReviewCollection) =>
  collection === "findings" ? "#review" : `#review/${collection}`

export function parseReviewRoute(
  id: string,
): { collection: ReviewCollection; findingId: string | null } | null {
  if (id === "review" || id === "review/findings")
    return { collection: "findings", findingId: null }
  if (id === "review/flags" || id === "review/archive")
    return { collection: id.slice(7) as ReviewCollection, findingId: null }
  const match = /^review\/findings\/([^/]+)$/.exec(id)
  if (!match) return null
  try {
    return { collection: "findings", findingId: decodeURIComponent(match[1]) }
  } catch {
    return null
  }
}

function revision(
  model: ReviewWorkspaceViewModel,
  id: string,
  repositoryKey: string,
): ConcernContentRevisionViewModel {
  const content = model.contentRevisions.find(
    (item) => item.id === id && item.repositoryKey === repositoryKey,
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
  if (!finding) return null
  return {
    finding,
    content: revision(
      model,
      finding.currentContentRevisionId,
      finding.owner.repositoryKey,
    ),
    initialContent: revision(
      model,
      finding.initialContentRevisionId,
      finding.owner.repositoryKey,
    ),
    remark: model.remarks.find((item) => item.findingId === id) ?? null,
  }
}

export function reviewRows(
  model: ReviewWorkspaceViewModel,
  collection: ReviewCollection,
): ReviewRowViewModel[] {
  if (collection === "flags")
    return model.flags
      .filter((flag) => flag.state === "Raised")
      .map((flag) => ({
        id: flag.id,
        kind: "Flag",
        owner: flag.owner,
        content: revision(
          model,
          flag.contentRevisionId,
          flag.owner.repositoryKey,
        ),
        date: flag.raisedAt,
        originLabel: "Raised",
        remark: null,
      }))
  return model.findings
    .filter(
      (finding) =>
        model.archivedFindingIds.includes(finding.id) ===
        (collection === "archive"),
    )
    .map((finding) => ({
      id: finding.id,
      kind: "Finding",
      owner: finding.owner,
      content: revision(
        model,
        finding.currentContentRevisionId,
        finding.owner.repositoryKey,
      ),
      date: finding.createdAt,
      originLabel:
        finding.origin.kind === "Direct" ? "Direct" : "Accepted Flag",
      remark:
        model.remarks.find((item) => item.findingId === finding.id) ?? null,
    }))
}

export function filterReviewRows(
  rows: readonly ReviewRowViewModel[],
  filters: ReviewFilters,
): ReviewRowViewModel[] {
  const query = filters.query.trim().toLocaleLowerCase()
  return rows.filter((row) => {
    if (filters.severity && row.content.severity.label !== filters.severity)
      return false
    if (
      filters.repositoryKey &&
      row.owner.repositoryKey !== filters.repositoryKey
    )
      return false
    if (
      filters.publication &&
      row.remark?.publicationStatus !== filters.publication
    )
      return false
    const text = [
      row.id,
      row.content.title,
      row.content.shortDescription,
      row.owner.repositoryName,
      row.owner.branch,
      row.owner.pullRequestNumber === null
        ? "Repository review"
        : `PR #${row.owner.pullRequestNumber}`,
      row.content.reporter?.name,
      row.content.reporter?.role,
      row.remark?.categoryDraft,
      ...(row.content.codeExcerpts?.map((excerpt) => excerpt.path) ?? []),
      row.remark?.path,
    ]
      .join(" ")
      .toLocaleLowerCase()
    return !query || text.includes(query)
  })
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
          ? row.owner.repositoryKey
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

export function createSampleFinding(
  model: ReviewWorkspaceViewModel,
  input: { title: string; description: string },
  now: string,
): { model: ReviewWorkspaceViewModel; id: string } {
  const title = input.title.trim()
  const description = input.description.trim()
  if (!title || !description)
    throw new Error("Title and description are required.")
  const owner = model.findings[0]?.owner
  if (!owner) throw new Error("No sample repository is available.")
  let number = 1
  while (
    model.findings.some(
      (finding) => finding.id === `FND-${String(number).padStart(3, "0")}`,
    )
  )
    number++
  const id = `FND-${String(number).padStart(3, "0")}`
  const revisionId = `SAMPLE-${id}-1`
  return {
    id,
    model: {
      ...model,
      findings: [
        ...model.findings,
        {
          id,
          owner,
          origin: { kind: "Direct" },
          initialContentRevisionId: revisionId,
          currentContentRevisionId: revisionId,
          createdAt: now,
          updatedAt: now,
        },
      ],
      contentRevisions: [
        ...model.contentRevisions,
        {
          id: revisionId,
          repositoryKey: owner.repositoryKey,
          title,
          shortDescription: description,
          severity: { label: "Unspecified", tone: "neutral" },
          reporter: null,
          claimAssessment: null,
          codeExcerpts: null,
          chainOfEvents: null,
          reproductionReport: null,
          citations: null,
        },
      ],
      remarks: [
        ...model.remarks,
        {
          findingId: id,
          body: "",
          path: null,
          lineLabel: "",
          publicationStatus: "Not posted",
          categoryDraft: "",
        },
      ],
    },
  }
}
