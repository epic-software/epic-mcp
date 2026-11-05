import { useEffect, useMemo, useState } from "react"

import type { PersistedFinding, PersistedFlag, WorkspaceGateway } from "@/lib/workspace-gateway"
import type {
  ReviewWorkspaceViewModel,
} from "@/viewmodels/findings"

export function useReviewFindings(gateway: WorkspaceGateway, enabled: boolean) {
  const [persisted, setPersisted] = useState<{ findings: PersistedFinding[]; flags: PersistedFlag[] }>({ findings: [], flags: [] })
  const [loadError, setLoadError] = useState(false)
  const [loading, setLoading] = useState(false)
  useEffect(() => {
    if (!enabled) return
    const controller = new AbortController()
    setLoading(true)
    setLoadError(false)
    gateway.readFindings(controller.signal).then((findings) => {
      if (controller.signal.aborted) return
      setPersisted(findings)
      setLoading(false)
    }, () => {
      if (controller.signal.aborted) return
      setLoadError(true)
      setLoading(false)
    })
    return () => controller.abort()
  }, [enabled, gateway])

  const reviewModel = useMemo<ReviewWorkspaceViewModel>(() => {
    return {
      flags: persisted.flags.map((flag) => ({
        id: flag.id,
        displayId: flag.displayId,
        owner: {
          repositoryKey: flag.repositoryKey,
          repositoryName: persisted.findings.find(finding => finding.repositoryKey === flag.repositoryKey)?.repositoryName ?? flag.repositoryKey,
          branch: flag.branch,
          commit: flag.revision.codeExcerpts?.[0]?.commit ?? null,
          pullRequestNumber: flag.pullRequestNumber,
          pullRequestUrl: flag.pullRequestUrl,
        },
        state: flag.status,
        contentRevisionId: flag.revision.id,
        raisedAt: flag.raisedAt,
        findingId: flag.findingId,
      })),
      remarks: [],
      archivedFindingIds: [],
      findings: [
        ...persisted.findings.map((finding) => ({
          id: finding.id,
          displayId: finding.displayId,
          raisedBy: finding.raisedBy,
          owner: {
            repositoryKey: finding.repositoryKey,
            repositoryName: finding.repositoryName ?? finding.repositoryKey,
            branch: finding.branch,
            commit: finding.currentRevision.codeExcerpts?.length === 1 ? finding.currentRevision.codeExcerpts[0].commit : null,
            pullRequestNumber: finding.pullRequestNumber,
            pullRequestUrl: finding.pullRequestUrl,
          },
          origin: finding.sourceFlagId
            ? { kind: "AcceptedFlag" as const, flagId: finding.sourceFlagId }
            : { kind: "Direct" as const },
          initialContentRevisionId: finding.initialRevision.id,
          currentContentRevisionId: finding.currentRevision.id,
          createdAt: finding.createdAt,
          updatedAt: finding.updatedAt,
        })),
      ],
      contentRevisions: [
        ...[
          ...persisted.findings.flatMap(finding => [finding.currentRevision, finding.initialRevision]
            .map(revision => ({ repositoryKey: finding.repositoryKey, revision }))),
          ...persisted.flags.map(flag => ({ repositoryKey: flag.repositoryKey, revision: flag.revision })),
        ].map(({ repositoryKey, revision }) => {
          const label = revision.severity
          const severity = label.toLowerCase()
          const tone = severity === "critical" || severity === "high" || severity === "medium" || severity === "low"
            ? severity : "neutral"
          return {
            id: revision.id, repositoryKey, title: revision.title,
            shortDescription: revision.description, severity: { label, tone },
            reporter: revision.reporterName ? { name: revision.reporterName, role: "" } : null,
            claimRationale: revision.claimRationale ?? null,
            likelihood: revision.likelihood ?? null,
            primaryCodeExcerptId: revision.primaryCodeExcerptId,
            codeExcerpts: revision.codeExcerpts?.map((excerpt) => {
              const firstLine = Number(excerpt.lines?.match(/^\d+/)?.[0] ?? 1)
              const lines = excerpt.text.split(/\r\n|\n|\r/)
              const highlightedLines = lines.map((_, index) => firstLine + index)
                .filter(line => excerpt.highlightedRanges?.some(range => line >= range.startLine && line <= range.endLine))
              return { id: excerpt.id, path: excerpt.path, language: "", firstLine,
                sourceLines: excerpt.lines, lines, highlightedLines,
                highlightedLineLabel: excerpt.highlightedRanges?.map(({ startLine, endLine }) =>
                  startLine === endLine ? String(startLine) : `${startLine}-${endLine}`).join(", ") }
            }) ?? null,
            chainOfEvents: revision.chainOfEvents, reproductionReport: null,
            reproductionPlan: revision.reproductionPlan, reproductionRunCount: revision.reproductionRunCount, citations: null,
          } as const
        }),
      ],
    }
  }, [persisted])

  async function decideFlag(id: string, accept: boolean) {
    await gateway.decideFlag(id, accept)
    setPersisted(await gateway.readFindings())
  }

  return { model: reviewModel, loading, loadError, decideFlag }
}
