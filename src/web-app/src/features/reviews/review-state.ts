import type { ReviewCollection } from "./findings.ts"
import type { FindingCommentReceipt, FindingDetail, FindingIssueReceipt, FindingSummary, FlagDecisionAttempt, FlagDecisionReceipt, FlagDetail, ReviewRecord, ReviewSnapshot } from "./review-contracts.ts"

export type ReadStatus = "idle" | "loading" | "ready" | "failed"
export type OverviewFailure = "initial" | "refresh" | "after-decision" | null
export type Immutable<T> = T extends readonly (infer U)[] ? readonly Immutable<U>[]
  : T extends object ? { readonly [K in keyof T]: Immutable<T[K]> } : T

export type ReviewVisit = { kind: "Finding" | "Flag"; collection: ReviewCollection; ids: readonly string[] }

interface ReviewState {
  visit?: ReviewVisit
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
    Object.values(value).forEach(item => { freeze(item) })
    Object.freeze(value)
  }
  return value
}

const initial = (): ReviewState => ({
  snapshot: { findings: { items: [], nextCursor: null }, flags: { items: [], nextCursor: null } },
  findingDetails: {}, flagDetails: {}, decisions: {}, decisionAttempts: {}, comments: {}, issues: {},
  overview: { status: "idle", failure: null }, selectedDetail: { record: null, status: "idle" },
})

function compareTimestamp(left: string, right: string) {
  const milliseconds = Date.parse(left) - Date.parse(right)
  if (milliseconds !== 0) return milliseconds

  // Date.parse drops fractional precision beyond milliseconds. Offset normalization leaves the fraction unchanged.
  const fraction = (value: string) => (/\.(\d+)(?:Z|[+-]\d{2}:\d{2})$/i.exec(value)?.[1] ?? "").replace(/0+$/, "")
  const current = fraction(left)
  const previous = fraction(right)
  return current < previous ? -1 : current > previous ? 1 : 0
}

export function createReviewState() {
  let state = freeze(initial())
  let observationVersion = 0
  const findings = trackRevisions<FindingSummary>((incoming, observed) => compareTimestamp(incoming.updatedAt, observed.updatedAt))
  const flags = trackRevisions<FlagDetail["summary"]>()
  let commentVersion = 0
  const commentObservations = new Map<string, number>()
  const listeners = new Set<() => void>()

  function trackRevisions<T extends { id: string; revision: { id: string } }>(compareTime?: (incoming: T, observed: T) => number) {
    const observations = new Map<string, { summary: T; version: number }>()
    function newerThanRead(summary: T, readVersion: number) {
      const observed = observations.get(summary.id)
      if (!observed || observed.summary.revision.id === summary.revision.id) return
      if (compareTime) {
        const order = compareTime(summary, observed.summary)
        if (order < 0) return observed.summary
        if (order > 0) return
        // Conflicting revisions with the same instant defer to a read started after the current observation.
      }
      return observed.version > readVersion ? observed.summary : undefined
    }
    function observe(summary: T) {
      const previous = observations.get(summary.id)
      const version = previous?.summary.revision.id === summary.revision.id ? previous.version : ++observationVersion
      observations.set(summary.id, { summary, version })
    }
    return {
      newerThanRead, observe, clear: () => observations.clear(),
      reconcile: (summaries: T[], readVersion: number) => summaries.map(summary => {
        const newer = newerThanRead(summary, readVersion)
        if (newer) return newer
        observe(summary)
        return summary
      }),
    }
  }

  const update = (next: Partial<ReviewState>) => {
    state = freeze({ ...state, ...next })
    for (const listener of listeners) listener()
  }
  const flagSummary = (flag: FlagDetail["summary"]) => {
    const receipt = state.decisions[flag.id]
    return receipt ? { ...flag, status: receipt.verdict, decision: receipt } : flag
  }
  const findingSummary = (finding: FindingDetail["summary"], comments = state.comments) => {
    const posted = Object.values(comments).some(comment => comment.findingId === finding.id && comment.status === "Posted")
    return posted ? { ...finding, hasPostedComment: true } : finding
  }
  const mergeComments = (incoming: FindingCommentReceipt[], readVersion?: number) => {
    const comments = { ...state.comments }
    for (const receipt of incoming) {
      const key = receipt.operationKey
      const current = comments[key]
      if (current?.status === "Posted") continue
      // A late history read may describe the operation before its latest resend.
      if (receipt.status !== "Posted" && readVersion !== undefined
        && (commentObservations.get(key) ?? 0) > readVersion) continue
      comments[key] = receipt
      if (readVersion === undefined || current?.status !== receipt.status)
        commentObservations.set(key, ++commentVersion)
    }
    return comments
  }
  const findingComments = (id: string, comments: ReviewState["comments"]) =>
    Object.values(comments).filter(comment => comment.findingId === id)
  const withCommentSummaries = (comments: ReviewState["comments"]): ReviewSnapshot => ({
    ...state.snapshot, findings: { ...state.snapshot.findings, items: state.snapshot.findings.items.map(item => findingSummary(item, comments)) },
  })
  const settled = (flags: FlagDetail["summary"][]) => {
    const decisions = { ...state.decisions }
    const decisionAttempts = { ...state.decisionAttempts }
    for (const flag of flags) if (flag.decision) {
      decisions[flag.id] ??= flag.decision
      delete decisionAttempts[flag.id]
    }
    return { decisions, decisionAttempts }
  }
  const retainedFindingDetails = (summaries: FindingSummary[]) => {
    const revisions = new Map(summaries.map(summary => [summary.id, summary.revision.id]))
    return Object.fromEntries(Object.entries(state.findingDetails).filter(([id, detail]) => {
      const revision = revisions.get(id)
      return revision === undefined || revision === detail.currentRevision.id
    }))
  }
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
    findings: { ...snapshot.findings, items: snapshot.findings.items.map(item => findingSummary(item)) },
    flags: { ...snapshot.flags, items: snapshot.flags.items.map(flagSummary) } })
  const reconcilePage = (snapshot: ReviewSnapshot, readVersion: number): ReviewSnapshot => {
    const owned = structuredClone(snapshot)
    owned.findings.items = findings.reconcile(owned.findings.items, readVersion)
    owned.flags.items = flags.reconcile(owned.flags.items, readVersion)
    return owned
  }
  return {
    captureRead: () => observationVersion,
    captureCommentRead: () => commentVersion,
    beginVisit: (visit: ReviewVisit) => update({ visit }),
    clearVisit: () => { if (state.visit) update({ visit: undefined }) },
    getSnapshot: () => state as Immutable<ReviewState>,
    subscribe: (listener: () => void) => { listeners.add(listener); return () => { listeners.delete(listener) } },
    reset() {
      findings.clear()
      flags.clear()
      observationVersion = 0
      commentObservations.clear()
      commentVersion = 0
      update({ ...initial(), decisionAttempts: state.decisionAttempts })
    },
    overview: (status: ReadStatus, failure: OverviewFailure = null) => update({ overview: { status, failure } }),
    select: (record: ReviewRecord | null, status: ReadStatus) => update({ selectedDetail: { record, status } }),
    replace(snapshot: ReviewSnapshot, readVersion: number) {
      const owned = reconcilePage(snapshot, readVersion)
      update({ ...settled(owned.flags.items), snapshot: page(owned),
        findingDetails: retainedFindingDetails(owned.findings.items), flagDetails: retainedFlagDetails(owned.flags.items) })
    },
    append(snapshot: ReviewSnapshot, readVersion: number) {
      const incoming = page(reconcilePage(snapshot, readVersion))
      const append = <T extends { id: string }>(current: T[], next: T[]) =>
        [...new Map([...current, ...next].map(item => [item.id, item])).values()]
      update({ ...settled(incoming.flags.items), findingDetails: retainedFindingDetails(incoming.findings.items),
        flagDetails: retainedFlagDetails(incoming.flags.items), snapshot: {
        findings: { items: append(state.snapshot.findings.items, incoming.findings.items), nextCursor: incoming.findings.nextCursor },
        flags: { items: append(state.snapshot.flags.items, incoming.flags.items), nextCursor: incoming.flags.nextCursor },
      } })
    },
    finding(detail: FindingDetail, readVersion: number, commentReadVersion: number): FindingDetail | undefined {
      const owned = structuredClone(detail)
      const superseded = findings.newerThanRead(owned.summary, readVersion)
      const retained = state.findingDetails[owned.summary.id]
      const terminalIssues = owned.issues.filter(issue => issue.status === "Opened" && state.issues[issue.operationKey]?.status !== "Opened")
      const incomingComments = superseded
        ? (owned.comments ?? []).filter(receipt => receipt.status === "Posted" && state.comments[receipt.operationKey]?.status !== "Posted")
        : owned.comments ?? []
      if (superseded && incomingComments.length === 0 && terminalIssues.length === 0) return undefined

      const comments = mergeComments(incomingComments, commentReadVersion)
      const publications = findingComments(owned.summary.id, comments)
      const issueReceipts = { ...state.issues }
      for (const issue of terminalIssues) issueReceipts[issue.operationKey] = issue
      const knownIssues = Object.values(issueReceipts).filter(issue => issue.findingId === owned.summary.id)
      const issueHistory = superseded || owned.publicationHistoryUnavailable?.issues ? retained?.issues ?? [] : owned.issues
      const issues = new Map(issueHistory.map(issue => [issue.operationKey, issue]))
      for (const receipt of knownIssues) {
        if (receipt.status === "Opened" || !issues.has(receipt.operationKey)) issues.set(receipt.operationKey, receipt)
      }
      // Publication receipts belong to the Finding even when the response's evidence has been superseded.
      if (!superseded) findings.observe(owned.summary)
      const current = superseded ? retained : owned
      const reconciled = current && { ...current, summary: findingSummary(current.summary, comments),
        comments: publications, issues: [...issues.values()] }
      update({ comments, issues: issueReceipts, snapshot: withCommentSummaries(comments),
        findingDetails: reconciled ? { ...state.findingDetails, [owned.summary.id]: reconciled } : state.findingDetails })
      if (superseded) return undefined
      const commentHistory = owned.comments?.map(receipt => comments[receipt.operationKey])
      const resolvedHistory = new Map(owned.issues.map(issue => [issue.operationKey, issue]))
      for (const receipt of knownIssues) if (receipt.status === "Opened") resolvedHistory.set(receipt.operationKey, receipt)
      return { ...owned, comments: commentHistory, issues: [...resolvedHistory.values()] }
    },
    issueOpened(receipt: FindingIssueReceipt) {
      const owned = structuredClone(receipt)
      const current = state.issues[owned.operationKey]
      if (current?.status === "Opened") return current
      const issues = { ...state.issues, [owned.operationKey]: owned }
      const detail = state.findingDetails[owned.findingId]
      update({ issues,
        findingDetails: detail ? { ...state.findingDetails, [owned.findingId]: { ...detail,
          issues: [...(detail.issues ?? []).filter(issue => issue.operationKey !== owned.operationKey), owned] } } : state.findingDetails,
      })
      return owned
    },
    commented(receipt: FindingCommentReceipt) {
      const owned = structuredClone(receipt)
      const comments = mergeComments([owned])
      const detail = state.findingDetails[owned.findingId]
      update({ comments, snapshot: withCommentSummaries(comments),
        findingDetails: detail ? { ...state.findingDetails, [owned.findingId]: { ...detail,
          summary: findingSummary(detail.summary, comments), comments: findingComments(owned.findingId, comments) } } : state.findingDetails,
      })
    },
    flag(detail: FlagDetail, readVersion: number): boolean {
      const owned = structuredClone(detail)
      if (flags.newerThanRead(owned.summary, readVersion)) return false
      flags.observe(owned.summary)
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
