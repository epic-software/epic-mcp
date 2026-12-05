import type { FindingCommentReceipt, FindingDetail, FindingIssueReceipt, FlagDecisionAttempt, FlagDecisionReceipt, FlagDetail, ReviewRecord, ReviewSnapshot } from "./review-contracts.ts"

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
  selectedDetail: { record: ReviewRecord | null; status: ReadStatus }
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
  overview: { status: "idle", failure: null }, selectedDetail: { record: null, status: "idle" },
})

export function createReviewState() {
  let state = freeze(initial())
  let flagObservationVersion = 0
  const flagObservations = new Map<string, { summary: FlagDetail["summary"]; version: number }>()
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
    return posted ? { ...finding, hasPostedComment: true } : finding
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
  const newerFlagSummary = (summary: FlagDetail["summary"], readVersion: number) => {
    const observed = flagObservations.get(summary.id)
    // Revision IDs have no ordering; an older request cannot replace a later observed revision.
    return observed && observed.version > readVersion && observed.summary.revision.id !== summary.revision.id
      ? observed.summary : undefined
  }
  const observeFlag = (summary: FlagDetail["summary"]) => {
    const observed = flagObservations.get(summary.id)
    const version = observed?.summary.revision.id === summary.revision.id ? observed.version : ++flagObservationVersion
    flagObservations.set(summary.id, { summary, version })
  }
  const reconcileFlagSummaries = (flags: FlagDetail["summary"][], readVersion: number) => flags.map(summary => {
    const newer = newerFlagSummary(summary, readVersion)
    if (newer) return newer
    observeFlag(summary)
    return summary
  })
  const retainedFlagDetails = (flags: FlagDetail["summary"][]) => {
    const summaries = new Map(flags.map(flag => [flag.id, flagSummary(flag)]))
    return Object.fromEntries(Object.entries(state.flagDetails).flatMap(([id, detail]) => {
      const summary = summaries.get(id)
      // An overview is paged, and a verdict on the same revision leaves its evidence usable.
      if (summary && summary.revision.id !== detail.revision.id) return []
      const current = summary && (summary.status !== detail.summary.status || summary.decision !== detail.summary.decision)
        ? { ...detail, summary } : detail
      return [[id, current] as const]
    }))
  }
  const page = (snapshot: ReviewSnapshot): ReviewSnapshot => ({ ...snapshot,
    findings: { ...snapshot.findings, items: snapshot.findings.items.map(findingSummary) },
    flags: { ...snapshot.flags, items: snapshot.flags.items.map(flagSummary) } })
  return {
    captureFlagRead: () => flagObservationVersion,
    getSnapshot: () => state as Immutable<ReviewState>,
    subscribe: (listener: () => void) => { listeners.add(listener); return () => { listeners.delete(listener) } },
    reset() {
      flagObservations.clear()
      flagObservationVersion = 0
      update({ ...initial(), decisionAttempts: state.decisionAttempts })
    },
    overview: (status: ReadStatus, failure: OverviewFailure = null) => update({ overview: { status, failure } }),
    select: (record: ReviewRecord | null, status: ReadStatus) => update({ selectedDetail: { record, status } }),
    replace(snapshot: ReviewSnapshot, readVersion: number) {
      const owned = structuredClone(snapshot)
      owned.flags.items = reconcileFlagSummaries(owned.flags.items, readVersion)
      const findingDetails = Object.fromEntries(Object.entries(state.findingDetails).filter(([id, detail]) => {
        const summary = owned.findings.items.find(item => item.id === id)
        return !summary || summary.revision.id === detail.currentRevision.id
      }))
      update({ ...settled(owned.flags.items), snapshot: page(owned), findingDetails, flagDetails: retainedFlagDetails(owned.flags.items) })
    },
    append(snapshot: ReviewSnapshot, readVersion: number) {
      const owned = structuredClone(snapshot)
      owned.flags.items = reconcileFlagSummaries(owned.flags.items, readVersion)
      const incoming = page(owned)
      const append = <T extends { id: string }>(current: T[], next: T[]) =>
        [...new Map([...current, ...next].map(item => [item.id, item])).values()]
      update({ ...settled(incoming.flags.items), flagDetails: retainedFlagDetails(incoming.flags.items), snapshot: {
        findings: { items: append(state.snapshot.findings.items, incoming.findings.items), nextCursor: incoming.findings.nextCursor },
        flags: { items: append(state.snapshot.flags.items, incoming.flags.items), nextCursor: incoming.flags.nextCursor },
      } })
    },
    finding(detail: FindingDetail) {
      const owned = structuredClone(detail)
      const previous = state.findingDetails[owned.summary.id]
      const history = owned.publicationHistoryUnavailable
      const commentHistory = history?.comments ? previous?.comments ?? [] : owned.comments
      const issueHistory = history?.issues ? previous?.issues ?? [] : owned.issues
      const known = Object.values(state.comments).filter(comment => comment.findingId === owned.summary.id)
      const comments = [...new Map([...commentHistory, ...known].map(comment => [comment.operationKey, comment])).values()]
      const issueReceipts = { ...state.issues }
      for (const issue of owned.issues) {
        if (issue.status === "Opened") issueReceipts[issue.operationKey] = issue
      }
      const knownIssues = Object.values(issueReceipts).filter(issue => issue.findingId === owned.summary.id)
      const issues = [...new Map([...knownIssues, ...issueHistory, ...knownIssues.filter(issue => issue.status === "Opened")].map(issue => [issue.operationKey, issue])).values()]
      update({ issues: issueReceipts,
        findingDetails: { ...state.findingDetails, [owned.summary.id]: { ...owned, summary: findingSummary(owned.summary), comments, issues } } })
    },
    issueOpened(receipt: FindingIssueReceipt) {
      const owned = structuredClone(receipt)
      const issues = { ...state.issues, [owned.operationKey]: owned }
      const detail = state.findingDetails[owned.findingId]
      update({ issues,
        findingDetails: detail ? { ...state.findingDetails, [owned.findingId]: { ...detail,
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
    flag(detail: FlagDetail, readVersion: number): boolean {
      const owned = structuredClone(detail)
      if (newerFlagSummary(owned.summary, readVersion)) return false
      observeFlag(owned.summary)
      update({ ...settled([owned.summary]), flagDetails: { ...state.flagDetails, [owned.summary.id]: { ...owned, summary: flagSummary(owned.summary) } } })
      return true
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
