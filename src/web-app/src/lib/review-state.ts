import type { FindingCommentReceipt, FindingDetail, FindingIssueReceipt, FindingSummary, FlagDecisionAttempt, FlagDecisionReceipt, FlagDetail, ReviewRecord, ReviewSnapshot } from "./review-contracts.ts"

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
  const rejectedComments = new Map<string, number>()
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
    listeners.forEach(listener => listener())
  }
  const flagSummary = (flag: FlagDetail["summary"]) => {
    const receipt = state.decisions[flag.id]
    return receipt ? { ...flag, status: receipt.verdict, decision: receipt } : flag
  }
  const findingSummary = (finding: FindingDetail["summary"], comments = state.comments) => {
    const posted = Object.values(comments).some(comment => comment.findingId === finding.id && comment.status === "Posted")
    return posted ? { ...finding, hasPostedComment: true } : finding
  }
  const mergeComments = (incoming: FindingCommentReceipt[], readVersion = commentVersion) => {
    const comments = { ...state.comments }
    for (const receipt of incoming) {
      const current = comments[receipt.operationKey]
      if (current?.status === "Posted") continue
      // An in-flight read may still see the claim. A fresh read can see an explicit retry of that key.
      if (receipt.status === "Uncertain" && current?.status === "Rejected"
        && (rejectedComments.get(receipt.operationKey) ?? 0) > readVersion) continue
      comments[receipt.operationKey] = receipt
      if (receipt.status === "Rejected") {
        if (current?.status !== "Rejected") rejectedComments.set(receipt.operationKey, ++commentVersion)
      } else {
        rejectedComments.delete(receipt.operationKey)
      }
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
    getSnapshot: () => state as Immutable<ReviewState>,
    subscribe: (listener: () => void) => { listeners.add(listener); return () => { listeners.delete(listener) } },
    reset() {
      findings.clear()
      flags.clear()
      observationVersion = 0
      rejectedComments.clear()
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
    finding(detail: FindingDetail, readVersion: number, commentReadVersion: number): boolean {
      const owned = structuredClone(detail)
      if (findings.newerThanRead(owned.summary, readVersion)) return false
      findings.observe(owned.summary)
      const issueHistory = owned.publicationHistoryUnavailable?.issues ? state.findingDetails[owned.summary.id]?.issues ?? [] : owned.issues
      const comments = mergeComments(owned.comments ?? [], commentReadVersion)
      const publications = findingComments(owned.summary.id, comments)
      const issueReceipts = { ...state.issues }
      for (const issue of owned.issues) {
        if (issue.status === "Opened" && issueReceipts[issue.operationKey]?.status !== "Opened") {
          issueReceipts[issue.operationKey] = issue
        }
      }
      const knownIssues = Object.values(issueReceipts).filter(issue => issue.findingId === owned.summary.id)
      const issues = [...new Map([...knownIssues, ...issueHistory, ...knownIssues.filter(issue => issue.status === "Opened")].map(issue => [issue.operationKey, issue])).values()]
      update({ comments, issues: issueReceipts, snapshot: withCommentSummaries(comments),
        findingDetails: { ...state.findingDetails, [owned.summary.id]: { ...owned, summary: findingSummary(owned.summary, comments),
          comments: publications, issues } } })
      return true
    },
    issueOpened(receipt: FindingIssueReceipt) {
      const owned = structuredClone(receipt)
      if (state.issues[owned.operationKey]?.status === "Opened") return
      const issues = { ...state.issues, [owned.operationKey]: owned }
      const detail = state.findingDetails[owned.findingId]
      update({ issues,
        findingDetails: detail ? { ...state.findingDetails, [owned.findingId]: { ...detail,
          issues: [...(detail.issues ?? []).filter(issue => issue.operationKey !== owned.operationKey), owned] } } : state.findingDetails,
      })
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
