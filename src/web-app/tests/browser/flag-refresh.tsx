import { resolveReviewLocation } from "../review-route-fixture"
import { useMemo, useState, useSyncExternalStore } from "react"
import { createRoot } from "react-dom/client"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import type { CommentAttempt } from "../../src/features/reviews/comment-attempt"
import { FlagDecision, FlagDecisionMessages, useFlagDecision } from "../../src/features/reviews/flag-decision"
import { ReviewPage } from "../../src/features/reviews/review-page"
import { useReviewFindings } from "../../src/features/reviews/use-review-findings"
import { emptyReviewFilters, flagDetail } from "../../src/features/reviews/finding-navigation"
import type { EvidenceRevision, FlagDetail, FlagSummary, FlagVerdict, ReviewSnapshot } from "../../src/features/reviews/review-contracts"
import type { ReviewGateway } from "../../src/features/reviews/review-gateway"
import { localFlagSource } from "./flag-detail-fixtures"
import "./finding-quickview.css"

type Decision = { id: string; verdict: FlagVerdict; expectedRevisionId: string }
const unused = async (): Promise<never> => { throw new Error("Unexpected operation") }

function createFixture(onRead: (revision: string) => void, onDecision: (command: Decision) => void) {
  const params = new URLSearchParams(location.search)
  const scenario = params.get("case")
  let current: FlagSummary = { id: "flag", displayId: "FLG-1", status: "Raised", decision: null,
    source: localFlagSource,
    scope: { repositoryId: "repository", repositoryName: "Repository", pullRequest: null },
    raisedBy: { name: "Raiser", raisedAt: "2026-11-16T12:00:00Z", flagDisplayId: "FLG-1" },
    revision: { id: "first", repositoryKey: "REPO", title: "Original concern", description: "Consequence", severity: "High", reporter: null } }
  const laterFlags: FlagSummary[] = Array.from({ length: 50 }, (_, index) => ({ ...current,
    id: "other-" + (index + 2), displayId: "FLG-" + (index + 2),
    revision: { ...current.revision, id: "other-revision-" + (index + 2), title: "Other concern " + (index + 2) },
    raisedBy: { ...current.raisedBy, flagDisplayId: "FLG-" + (index + 2) } }))
  let paused = params.has("late") || scenario === "omitted"
  let omitted = false
  let reads = 0
  let rejectReads = false
  let holdOverview = false
  let overview: { snapshot: ReviewSnapshot; resolve: (snapshot: ReviewSnapshot) => void } | undefined
  const pending: { detail: FlagDetail; resolve: (detail: FlagDetail) => void; reject: (error: Error) => void }[] = []
  function revise(pause = true, id = "second", title = "Revised concern") {
    current = { ...current, revision: { ...current.revision, id, title } }
    paused = pause
  }
  const gateway: ReviewGateway = {
    async readReviewOverview() {
      const items = scenario === "omitted" ? omitted ? [...laterFlags].reverse() : [...laterFlags.slice(0, 49).reverse(), current] : [current]
      const snapshot = structuredClone({ findings: { items: [], nextCursor: null }, flags: { items, nextCursor: omitted ? 2 : null } })
      if (holdOverview) { holdOverview = false; return new Promise<ReviewSnapshot>(resolve => { overview = { snapshot, resolve } }) }
      return snapshot
    },
    readFindingDetail: unused, postFindingComment: unused, readFindingIssueTarget: unused, openFindingIssue: unused,
    async readFlagDetail(id) {
      if (id !== current.id) throw new Error("Unexpected Flag detail request")
      if (scenario === "detail-advance" && reads === 0) revise(false)
      onRead(current.revision.id)
      reads++
      if (rejectReads || scenario === "detail-advance" && reads > 1) throw new Error("Unexpected extra evidence read")
      const revision: EvidenceRevision = { ...current.revision,
        evidence: { reporter: null, claimAssessment: "Evidence for " + current.revision.id, codeExcerpts: null,
          chainOfEvents: null, reproduction: null, citations: null },
        presentation: { primaryCodeExcerptId: null, claimRationale: null, likelihood: "Likelihood for " + current.revision.id } }
      const detail = structuredClone({ summary: current, revision })
      // Keep delayed replies alive to exercise invalidation after a refresh.
      return paused ? new Promise<FlagDetail>((resolve, reject) => pending.push({ detail, resolve, reject })) : detail
    },
    async decideFlag(id, verdict, expectedRevisionId) {
      if (id !== current.id) throw new Error("Unexpected Flag decision request")
      if (expectedRevisionId !== current.revision.id) throw new Error("Stale evidence revision")
      onDecision({ id, verdict, expectedRevisionId })
      const receipt = { flagId: id, verdict, findingId: verdict === "Accepted" ? "finding" : null,
        decidedBy: "Reviewer", decidedAt: "2026-11-16T13:00:00Z" }
      current = { ...current, status: verdict, decision: receipt }
      return receipt
    },
  }
  return {
    gateway, revise,
    captureOverview() { holdOverview = true },
    releaseOverview() { if (!overview) throw new Error("No pending overview"); rejectReads = true; overview.resolve(overview.snapshot) },
    omit() { omitted = true; revise() },
    deliver() { const next = pending.shift(); if (!next) throw new Error("No pending evidence"); paused = false; next.resolve(next.detail) },
    fail() { const next = pending.shift(); if (!next) throw new Error("No pending evidence"); paused = false; next.reject(new Error("Evidence unavailable")) },
  }
}

function subscribeToRoute(onChange: () => void) {
  window.addEventListener("hashchange", onChange)
  return () => window.removeEventListener("hashchange", onChange)
}

function FlagRefresh() {
  const [filters, setFilters] = useState(emptyReviewFilters)
  const [grouping, setGrouping] = useState<import("../../src/features/reviews/findings").ReviewGrouping>("severity")
  const [reads, setReads] = useState<string[]>([])
  const [decisions, setDecisions] = useState<Decision[]>([])
  const fixture = useMemo(() => createFixture(id => setReads(current => [...current, id]),
    command => setDecisions(current => [...current, command])), [])
  const hash = useSyncExternalStore(subscribeToRoute, () => window.location.hash)
  const location = resolveReviewLocation(hash || "#/workspace/review/flags")
  const commentState = useState(() => new Map<string, CommentAttempt>())
  const route = location?.page === "review" ? location : { page: "review", collection: "flags", record: null } as const
  const feed = useReviewFindings(fixture.gateway, true, route?.record)
  const flag = route?.record ? flagDetail(feed.model, route.record.id) : null
  const decision = useFlagDecision(flag, feed.detailStatus, flag ? feed.decisionAttempts[flag.id] : undefined, feed.decideFlag)
  return <>
    <button type="button" onClick={() => { fixture.revise(); void feed.refresh() }}>Refresh changed Flag</button>
    <button type="button" onClick={() => { fixture.captureOverview(); void feed.refresh() }}>Capture overview</button>
    <button type="button" onClick={() => fixture.revise(false)}>Revise Flag</button>
    <button type="button" onClick={() => { fixture.revise(false, "first", "Original concern"); void feed.refresh() }}>Restore original Flag</button>
    <button type="button" onClick={fixture.releaseOverview}>Deliver overview</button>
    <button type="button" onClick={fixture.omit}>Move Flag to a later page</button>
    <button type="button" onClick={fixture.deliver}>Deliver evidence</button>
    <button type="button" onClick={fixture.fail}>Fail evidence</button>
    <FlagDecision decision={decision} />
    <ReviewPage route={route} commentState={commentState} collection="flags" feed={feed}
      listView={{ filters, setFilters, grouping, setGrouping }} flag={flag} flagMessages={<FlagDecisionMessages decision={decision} />} openLink={async () => {}} />
    <output aria-label="Flag FLG-51 listed">{String(feed.model.flags.some(item => item.displayId === "FLG-51"))}</output>
    <output aria-label="Evidence reads">{JSON.stringify(reads)}</output>
    <output aria-label="Overview loading">{String(feed.overviewLoading)}</output>
    <output aria-label="Decision requests">{JSON.stringify(decisions)}</output>
  </>
}

createRoot(document.getElementById("root")!).render(<ThemeProvider><FlagRefresh /></ThemeProvider>)
