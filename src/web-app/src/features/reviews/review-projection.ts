import type { Immutable } from "./review-state.ts"
import type { EvidenceRevision, FindingDetail, FindingSummary, FlagDetail, FlagSummary, RevisionSummary, ReviewScope } from "./review-contracts.ts"
import type { ConcernContentRevisionViewModel, ReviewWorkspaceViewModel } from "./findings.ts"

export function projectRevision(repositoryId: string, revision: Immutable<RevisionSummary | EvidenceRevision>): ConcernContentRevisionViewModel {
  const evidence = "evidence" in revision ? revision.evidence : null
  const presentation = "presentation" in revision ? revision.presentation : null
  const reporter = evidence ? evidence.reporter : "reporter" in revision ? revision.reporter : null
  return {
    id: revision.id, repositoryId, title: revision.title, shortDescription: revision.description,
    severity: { label: revision.severity, tone: revision.severity.toLowerCase() as "critical" | "high" | "medium" | "low" },
    evidenceLoaded: evidence !== null,
    location: "location" in revision ? revision.location : undefined,
    reporter: reporter ? { name: reporter.displayName, role: "" } : null,
    claimAssessment: evidence?.claimAssessment ?? null,
    claimRationale: presentation?.claimRationale ?? evidence?.claimAssessment ?? null,
    likelihood: presentation?.likelihood ?? null,
    primaryCodeExcerptId: presentation?.primaryCodeExcerptId,
    codeExcerpts: evidence?.codeExcerpts?.map(excerpt => {
      const lines = excerpt.text.split(/\r\n|\n|\r/)
      return {
        id: excerpt.id, repositoryKey: excerpt.repositoryKey, commit: excerpt.commit,
        path: excerpt.path, language: "", firstLine: excerpt.startLine, sourceLines: excerpt.sourceLines, lines,
        highlightedLines: excerpt.startLine === null ? [] : lines.map((_, index) => excerpt.startLine! + index)
          .filter(line => excerpt.highlightedRanges.some(range => line >= range.startLine && line <= range.endLine)),
        highlightedLineLabel: excerpt.highlightedRanges.map(range => range.startLine === range.endLine ? String(range.startLine) : String(range.startLine) + "-" + String(range.endLine)).join(", "),
      }
    }) ?? null,
    chainOfEvents: evidence?.chainOfEvents ?? null,
    reproductionReport: evidence?.reproduction ?? null,
    citations: evidence?.citations?.map(citation => ({
      title: citation.reference, reference: citation.reference, description: citation.description ?? "",
      captures: citation.captures,
      url: /^https?:\/\//i.test(citation.reference) ? citation.reference : null,
    })) ?? null,
  }
}

export function projectReviews(findings: Immutable<readonly FindingSummary[]>, flags: Immutable<readonly FlagSummary[]>, findingDetails: Immutable<readonly FindingDetail[]> = [], flagDetails: Immutable<readonly FlagDetail[]> = []): ReviewWorkspaceViewModel {
  const detailsById = new Map(findingDetails.map(detail => [detail.summary.id, detail]))
  const findingMap = new Map(findings.map(finding => [finding.id, finding]))
  const flagMap = new Map(flags.map(flag => [flag.id, flag]))
  findingDetails.forEach(detail => { findingMap.set(detail.summary.id, detail.summary) })
  flagDetails.forEach(detail => { flagMap.set(detail.summary.id, detail.summary) })
  const revisions = new Map<string, ConcernContentRevisionViewModel>()
  const put = (repositoryId: string, revision: Immutable<RevisionSummary | EvidenceRevision>) => {
    const key = repositoryId + "\0" + revision.id
    const content = projectRevision(repositoryId, revision)
    revisions.set(key, { ...content, location: content.location ?? revisions.get(key)?.location })
  }
  for (const finding of findingMap.values()) {
    put(finding.scope.repositoryId, finding.revision)
  }
  for (const flag of flagMap.values()) put(flag.scope.repositoryId, flag.revision)
  for (const detail of findingDetails) {
    put(detail.summary.scope.repositoryId, detail.initialRevision)
    put(detail.summary.scope.repositoryId, detail.currentRevision)
  }
  for (const detail of flagDetails) put(detail.summary.scope.repositoryId, detail.revision)
  function owner(scope: Immutable<ReviewScope>) {
    return {
      repositoryId: scope.repositoryId, repositoryName: scope.repositoryName ?? scope.repositoryId,
      branch: scope.pullRequest?.branch ?? null, commit: null,
      hasPullRequest: scope.pullRequest !== null,
      pullRequestObservedAt: scope.pullRequest?.observedAtUtc ?? null,
      pullRequestNumber: scope.pullRequest?.number ?? null, pullRequestUrl: scope.pullRequest?.url ?? null,
    }
  }
  return {
    findings: [...findingMap.values()].map(finding => ({
      detailLoaded: detailsById.has(finding.id),
      hasLinkedGitHubRepository: detailsById.get(finding.id)?.hasLinkedGitHubRepository === true,
      hasPostedComment: finding.hasPostedComment,
      publicationHistoryUnavailable: detailsById.get(finding.id)?.publicationHistoryUnavailable,
      id: finding.id, displayId: finding.displayId, owner: owner(finding.scope),
      raisedBy: finding.raisedBy,
      origin: finding.sourceFlagId ? { kind: "AcceptedFlag", flagId: finding.sourceFlagId } : { kind: "Direct" },
      initialContentRevisionId: finding.initialRevisionId, currentContentRevisionId: finding.revision.id,
      createdAt: finding.createdAt, updatedAt: finding.updatedAt,
    })),
    flags: [...flagMap.values()].map(flag => ({
      id: flag.id, displayId: flag.displayId, owner: owner(flag.scope), source: flag.source, state: flag.status,
      raisedBy: flag.raisedBy, raisedAt: flag.raisedBy.raisedAt, decision: flag.decision,
      contentRevisionId: flag.revision.id, findingId: flag.decision?.findingId ?? null,
    })),
    contentRevisions: [...revisions.values()], remarks: [], archivedFindingIds: [],
    commentPublications: findingDetails.flatMap(detail => detail.comments ?? []),
    issuePublications: findingDetails.flatMap(detail => detail.issues ?? []),
  }
}
