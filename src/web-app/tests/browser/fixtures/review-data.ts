import type { FlagDecisionReceipt, FlagSummary } from "../../../src/features/reviews/review-contracts"
import { localFlagSource } from "../flag-detail-fixtures"

// The review records the Reviews and Flag detail fixtures share.
export const revision = { id: "revision", repositoryKey: "REPO", title: "Concern", description: "Consequence", severity: "High" as const, reporter: null }
export const flag: FlagSummary = { id: "flag", displayId: "FLG-1", source: localFlagSource, scope: { repositoryId: "repository", repositoryName: "Repository", pullRequest: null },
  revision, status: "Raised" as const, raisedBy: { name: "Raiser", raisedAt: "2026-11-12T10:00:00Z", flagDisplayId: "FLG-1" }, decision: null }
export const finding = { id: "finding", displayId: "FND-1", scope: flag.scope, revision, initialRevisionId: revision.id,
  sourceFlagId: null, raisedBy: null, createdAt: "2026-11-12T11:00:00Z", updatedAt: "2026-11-12T11:00:00Z" }
export const receipt: FlagDecisionReceipt = { flagId: flag.id, verdict: "Dismissed", findingId: null, decidedBy: "Reviewer", decidedAt: "2026-11-12T11:00:00Z" }
export const evidence = { ...revision,
  evidence: { reporter: null, claimAssessment: null, codeExcerpts: null, chainOfEvents: null, reproduction: null, citations: null },
  presentation: { primaryCodeExcerptId: null, claimRationale: null, likelihood: null } }
