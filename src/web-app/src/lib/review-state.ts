import type { FindingCommentReceipt, FindingDetail, FindingIssueReceipt, FlagDecisionAttempt, FlagDecisionReceipt, FlagDetail, ReviewSnapshot } from "./review-contracts.ts"

export type ReadStatus = "idle" | "loading" | "ready" | "failed"
export type OverviewFailure = "initial" | "refresh" | "after-decision" | null
export type Immutable<T> = T extends readonly (infer U)[] ? readonly Immutable<U>[]
  : T extends object ? { readonly [K in keyof T]: Immutable<T[K]> } : T

interface ReviewState {
  snapshot: ReviewSnapshot
  findingDetails: Record<string, FindingDetail>
  flagDetails: Record<string, FlagDetail>
  decisions: Record<string, FlagDecisionReceipt>
  decisionAttempts: Record<string, FlagDecisionAttempt>
  comments: Record<string, FindingCommentReceipt>
  issues: Record<string, FindingIssueReceipt>
  overview: { status: ReadStatus; failure: OverviewFailure }
  selectedFinding: { id: string | null; status: ReadStatus }
}

function freeze<T>(value: T): T {
  if (value && typeof value === "object" && !Object.isFrozen(value)) {
    Object.values(value).forEach(freeze)
    Object.freeze(value)
  }
  return value
}

const initial = (): ReviewState => ({
  snapshot: { findings: { items: [], nextCursor: null }, flags: { items: [], nextCursor: null } },
  findingDetails: {}, flagDetails: {}, decisions: {}, decisionAttempts: {}, comments: {}, issues: {},
  overview: { status: "idle", failure: null }, selectedFinding: { id: null, status: "idle" },
})

export function createReviewState() {
  let state = freeze(initial())
  const listeners = new Set<() => void>()
  const update = (next: Partial<ReviewState>) => {
    state = freeze({ ...state, ...next })
    listeners.forEach(listener => listener())
  }
  const flagSummary = (flag: FlagDetail["summary"]) => {
    const receipt = state.decisions[flag.id]
    return receipt ? { ...flag, status: receipt.verdict, decision: receipt } : flag
  }
  const findingSummary = (finding: FindingDetail["summary"]) => {
    const posted = Object.values(state.comments).some(comment => comment.findingId === finding.id && comment.status === "Posted")
    const opened = Object.values(state.issues).some(issue => issue.findingId === finding.id && issue.status === "Opened")
    return posted || opened
      ? { ...finding, ...(posted ? { hasPostedComment: true } : {}), ...(opened ? { hasOpenedIssue: true } : {}) } : finding
  }
  const settled = (flags: FlagDetail["summary"][]) => {
    const decisions = { ...state.decisions }
    const decisionAttempts = { ...state.decisionAttempts }
    for (const flag of flags) if (flag.decision) {
      decisions[flag.id] ??= flag.decision
      delete decisionAttempts[flag.id]
    }
    return { decisions, decisionAttempts }
  }
  const page = (snapshot: ReviewSnapshot): ReviewSnapshot => ({ ...snapshot,
    findings: { ...snapshot.findings, items: snapshot.findings.items.map(findingSummary) },
    flags: { ...snapshot.flags, items: snapshot.flags.items.map(flagSummary) } })
  return {
    getSnapshot: () => state as Immutable<ReviewState>,
    subscribe: (listener: () => void) => { listeners.add(listener); return () => { listeners.delete(listener) } },
    reset: () => update({ ...initial(), decisionAttempts: state.decisionAttempts }),
    overview: (status: ReadStatus, failure: OverviewFailure = null) => update({ overview: { status, failure } }),
    select: (id: string | null, status: ReadStatus) => update({ selectedFinding: { id, status } }),
    replace(snapshot: ReviewSnapshot) {
      const owned = structuredClone(snapshot)
      const findingDetails = Object.fromEntries(Object.entries(state.findingDetails).filter(([id, detail]) => {
        const summary = owned.findings.items.find(item => item.id === id)
        return !summary || summary.revision.id === detail.currentRevision.id
      }))
      update({ ...settled(owned.flags.items), snapshot: page(owned), findingDetails })
    },
    append(snapshot: ReviewSnapshot) {
      const incoming = page(structuredClone(snapshot))
      const append = <T extends { id: string }>(current: T[], next: T[]) =>
        [...new Map([...current, ...next].map(item => [item.id, item])).values()]
      update({ ...settled(incoming.flags.items), snapshot: {
        findings: { items: append(state.snapshot.findings.items, incoming.findings.items), nextCursor: incoming.findings.nextCursor },
        flags: { items: append(state.snapshot.flags.items, incoming.flags.items), nextCursor: incoming.flags.nextCursor },
      } })
    },
    finding(detail: FindingDetail) {
      const owned = structuredClone(detail)
      const known = Object.values(state.comments).filter(comment => comment.findingId === owned.summary.id)
      const comments = [...new Map([...(owned.comments ?? []), ...known].map(comment => [comment.operationKey, comment])).values()]
      const knownIssues = Object.values(state.issues).filter(issue => issue.findingId === owned.summary.id)
      const issues = [...new Map([...(owned.issues ?? []), ...knownIssues].map(issue => [issue.operationKey, issue])).values()]
      update({ findingDetails: { ...state.findingDetails, [owned.summary.id]: { ...owned, summary: findingSummary(owned.summary),
        ...(comments.length ? { comments } : {}), ...(issues.length ? { issues } : {}) } } })
    },
    issueOpened(receipt: FindingIssueReceipt) {
      const owned = structuredClone(receipt)
      const issues = { ...state.issues, [owned.operationKey]: owned }
      const detail = state.findingDetails[owned.findingId]
      const summary = (finding: FindingDetail["summary"]) => finding.id === owned.findingId && owned.status === "Opened" ? { ...finding, hasOpenedIssue: true } : finding
      update({ issues,
        snapshot: { ...state.snapshot, findings: { ...state.snapshot.findings, items: state.snapshot.findings.items.map(summary) } },
        findingDetails: detail ? { ...state.findingDetails, [owned.findingId]: { ...detail, summary: summary(detail.summary),
          issues: [...(detail.issues ?? []).filter(issue => issue.operationKey !== owned.operationKey), owned] } } : state.findingDetails,
      })
    },
    commented(receipt: FindingCommentReceipt) {
      const owned = structuredClone(receipt)
      const comments = { ...state.comments, [owned.operationKey]: owned }
      const detail = state.findingDetails[owned.findingId]
      const summary = (finding: FindingDetail["summary"]) => finding.id === owned.findingId && owned.status === "Posted" ? { ...finding, hasPostedComment: true } : finding
      update({ comments,
        snapshot: { ...state.snapshot, findings: { ...state.snapshot.findings, items: state.snapshot.findings.items.map(summary) } },
        findingDetails: detail ? { ...state.findingDetails, [owned.findingId]: { ...detail, summary: summary(detail.summary),
          comments: [...(detail.comments ?? []).filter(comment => comment.operationKey !== owned.operationKey), owned] } } : state.findingDetails,
      })
    },
    flag(detail: FlagDetail) {
      const owned = structuredClone(detail)
      update({ ...settled([owned.summary]), flagDetails: { ...state.flagDetails, [owned.summary.id]: { ...owned, summary: flagSummary(owned.summary) } } })
    },
    attempting(id: string, attempt: FlagDecisionAttempt) {
      update({ decisionAttempts: { ...state.decisionAttempts, [id]: structuredClone(attempt) } })
    },
    rejected(id: string) {
      const decisionAttempts = { ...state.decisionAttempts }
      delete decisionAttempts[id]
      update({ decisionAttempts })
    },
    decided(receipt: FlagDecisionReceipt) {
      const owned = structuredClone(receipt)
      const decisions = { ...state.decisions, [owned.flagId]: owned }
      const decisionAttempts = { ...state.decisionAttempts }
      delete decisionAttempts[owned.flagId]
      const apply = (flag: FlagDetail["summary"]) => flag.id === owned.flagId
        ? { ...flag, status: owned.verdict, decision: owned } : flag
      update({
        decisions, decisionAttempts,
        snapshot: { ...state.snapshot, flags: { ...state.snapshot.flags, items: state.snapshot.flags.items.map(apply) } },
        flagDetails: Object.fromEntries(Object.entries(state.flagDetails).map(([id, detail]) => [id,
          { ...detail, summary: apply(detail.summary) }])),
      })
    },
  }
}

export type ReviewStateStore = ReturnType<typeof createReviewState>
