import type { ConcernContentRevisionViewModel } from "../viewmodels/findings.ts"
import type { CommentIncludes } from "./finding-comment.ts"
import {
  findingIssueBody, findingIssueBodyError, findingIssueIncludesAvailable, findingIssueTitle, findingIssueTitleError,
  issueBodyLimit, issueTitleLimit,
} from "./finding-issue.ts"
import type { FindingIssueReceipt, FindingIssueTarget, OpenFindingIssue, RepositoryVisibility } from "./review-contracts.ts"

export type FindingIssuePhase =
  | "closed"          // nothing asked yet
  | "loading-target"  // reading the repository
  | "target-failed"   // the read failed: message, retry
  | "unavailable"     // the repository takes no issues
  | "exists"          // this Finding already has an issue
  | "drafting"        // editable
  | "opening"         // request in flight, everything locked
  | "opened"          // done: issue number and link
  | "rejected"        // refused: message, editable again
  | "stale"           // the visibility changed since it was shown: confirm again
  | "uncertain"       // the issue may exist: never offer a resend

export type FindingIssueInclude = keyof CommentIncludes

export interface FindingIssueDraftState {
  phase: FindingIssuePhase
  target: { repositoryName: string; webUrl: string; visibility: RepositoryVisibility } | null
  title: string
  body: string
  /** True once the text was typed over. The include switches then no longer rewrite it; resetDraft does. */
  bodyEdited: boolean
  include: CommentIncludes
  includeAvailable: CommentIncludes
  titleError: string | null
  bodyError: string | null
  needsAudienceConfirmation: boolean
  audienceConfirmed: boolean
  canSubmit: boolean
  /** The failure or uncertainty text of the current phase. */
  message: string | null
  /** A notice that holds in every phase: an earlier attempt may already have opened an issue. */
  warning: string | null
  issue: { number: number; webUrl: string } | null
  limits: { title: number; body: number }
}

export interface FindingIssueDraftActions {
  start(): void
  reloadTarget(): void
  setTitle(value: string): void
  setBody(value: string): void
  setInclude(key: FindingIssueInclude, value: boolean): void
  resetDraft(): void
  confirmAudience(value: boolean): void
  submit(): void
  close(): void
}

export type FindingIssueDraft = FindingIssueDraftState & FindingIssueDraftActions

export interface FindingIssueDraftSource {
  findingId: string
  content: ConcernContentRevisionViewModel
  readTarget(findingId: string): Promise<FindingIssueTarget>
  openIssue(command: OpenFindingIssue): Promise<FindingIssueReceipt>
  newOperationKey?: () => string
}

const targetFailed = "Could not read the repository. Try again."
const unavailable = "This repository takes no issues. They are switched off or the repository is archived."
const uncertain = "The issue may have been opened. Check the repository before opening another issue."
const earlierUncertain = "An earlier attempt may already have opened an issue. Check the repository before opening another one."
const audience: Record<RepositoryVisibility, string> = {
  Private: "people with access to the repository",
  Internal: "members of the organization",
  Public: "everyone",
}

/**
 * Holds the state of one "open issue" dialog for one Finding revision. It owns every rule: what can be
 * edited, when the issue may be sent, and that an uncertain attempt is never sent again. A view renders the
 * state and calls the actions.
 */
export function createFindingIssueDraft(source: FindingIssueDraftSource) {
  const includeAvailable = findingIssueIncludesAvailable(source.content)
  const startInclude: CommentIncludes = { reproduction: false, code: includeAvailable.code, documentation: false }
  const listeners = new Set<() => void>()
  let publications: readonly FindingIssueReceipt[] = []
  let request = 0
  let rejectedAttempt: OpenFindingIssue | null = null
  let state = derive({
    phase: "closed", target: null, title: findingIssueTitle(source.content), body: findingIssueBody(source.content, startInclude),
    bodyEdited: false, include: startInclude, audienceConfirmed: false, message: null, issue: null,
  })

  type Core = Pick<FindingIssueDraftState, "phase" | "target" | "title" | "body" | "bodyEdited" | "include" | "audienceConfirmed" | "message" | "issue">

  function derive(core: Core): FindingIssueDraftState {
    const titleError = findingIssueTitleError(core.title)
    const bodyError = findingIssueBodyError(core.body)
    const needsAudienceConfirmation = core.target?.visibility === "Public"
    const editable = core.phase === "drafting" || core.phase === "rejected"
    return {
      ...core, includeAvailable, titleError, bodyError, needsAudienceConfirmation,
      canSubmit: editable && core.target !== null && !titleError && !bodyError && (!needsAudienceConfirmation || core.audienceConfirmed),
      warning: core.phase !== "exists" && core.phase !== "opened" && publications.some(issue => issue.status === "Uncertain") ? earlierUncertain : null,
      limits: { title: issueTitleLimit, body: issueBodyLimit },
    }
  }

  function update(next: Partial<Core>) {
    state = derive({ ...state, ...next })
    listeners.forEach(listener => listener())
  }

  function editable() {
    return state.phase === "drafting" || state.phase === "rejected"
  }

  let openedHere: FindingIssueReceipt | null = null

  function showIssue(phase: "opened" | "exists", receipt: FindingIssueReceipt) {
    update({ phase, message: null, issue: receipt.issue ? { number: receipt.issue.number, webUrl: receipt.issue.webUrl } : null })
  }

  async function loadTarget(keepDraft: boolean) {
    if (state.phase === "loading-target" || state.phase === "opening" || state.phase === "exists" || state.phase === "opened") return
    const current = ++request
    update({ phase: "loading-target", message: null, audienceConfirmed: false,
      ...(keepDraft ? {} : { title: findingIssueTitle(source.content), body: findingIssueBody(source.content, startInclude), bodyEdited: false, include: startInclude }) })
    try {
      const target = await source.readTarget(source.findingId)
      if (current !== request) return
      update(target.acceptsIssues
        ? { phase: "drafting", target: { repositoryName: target.repositoryName, webUrl: target.webUrl, visibility: target.visibility } }
        : { phase: "unavailable", target: null, message: unavailable })
    } catch (error) {
      if (current !== request) return
      update({ phase: "target-failed", target: null, message: error instanceof Error && error.message ? error.message : targetFailed })
    }
  }

  async function submit() {
    if (!state.canSubmit || !state.target) return
    const confirmed = state.target
    const sameAsRejected = rejectedAttempt && rejectedAttempt.title === state.title && rejectedAttempt.body === state.body
      && rejectedAttempt.confirmedVisibility === confirmed.visibility
    const command: OpenFindingIssue = {
      findingId: source.findingId, revisionId: source.content.id,
      // A refused attempt with the same content keeps its key, so the server answers a repeat from its record.
      operationKey: sameAsRejected ? rejectedAttempt!.operationKey : (source.newOperationKey ?? (() => crypto.randomUUID()))(),
      title: state.title, body: state.body, confirmedVisibility: confirmed.visibility,
    }
    const current = ++request
    update({ phase: "opening", message: null })
    let receipt: FindingIssueReceipt
    try {
      receipt = await source.openIssue(command)
    } catch (error) {
      if (current !== request) return
      update({ phase: "rejected", message: error instanceof Error && error.message ? error.message : "Could not open the issue." })
      return
    }
    if (current !== request) return
    if (receipt.status === "Opened") {
      openedHere = receipt
      showIssue("opened", receipt)
      return
    }
    if (receipt.status === "Uncertain") {
      rejectedAttempt = null
      update({ phase: "uncertain", message: receipt.message ?? uncertain })
      return
    }
    rejectedAttempt = command
    // A refusal can mean that the repository is no longer as visible as it was shown. Reading it again
    // tells, without guessing from the wording of the refusal.
    try {
      const target = await source.readTarget(source.findingId)
      if (current !== request) return
      if (target.acceptsIssues && target.visibility !== confirmed.visibility) {
        update({ phase: "stale", audienceConfirmed: false,
          target: { repositoryName: target.repositoryName, webUrl: target.webUrl, visibility: target.visibility },
          message: `The repository is now ${target.visibility.toLowerCase()}: ${audience[target.visibility]} can read the issue. Check and confirm again.` })
        return
      }
    } catch {
      if (current !== request) return
    }
    update({ phase: "rejected", message: receipt.message ?? "The issue was refused." })
  }

  const actions: FindingIssueDraftActions = {
    start: () => { void loadTarget(false) },
    reloadTarget: () => { void loadTarget(true) },
    setTitle(value) { if (editable()) update({ title: value }) },
    setBody(value) { if (editable()) update({ body: value, bodyEdited: true }) },
    setInclude(key, value) {
      if (!editable() || !includeAvailable[key]) return
      const include = { ...state.include, [key]: value }
      update(state.bodyEdited ? { include } : { include, body: findingIssueBody(source.content, include) })
    },
    resetDraft() {
      if (editable()) update({ title: findingIssueTitle(source.content), body: findingIssueBody(source.content, state.include), bodyEdited: false })
    },
    confirmAudience(value) { if (editable() || state.phase === "stale") update({ audienceConfirmed: value, ...(state.phase === "stale" ? { phase: "drafting", message: null } : {}) }) },
    submit: () => { void submit() },
    close() {
      if (state.phase === "opening") return
      request++
      const existing = publications.find(issue => issue.status === "Opened") ?? openedHere
      if (existing) {
        showIssue("exists", existing)
        return
      }
      update({ phase: "closed", target: null, audienceConfirmed: false, message: null, issue: null })
    },
  }

  return {
    getSnapshot: () => state,
    subscribe: (listener: () => void) => { listeners.add(listener); return () => { listeners.delete(listener) } },
    actions,
    /** Tells the draft which attempts are retained for this Finding. An opened one ends the dialog. */
    setPublications(next: readonly FindingIssueReceipt[]) {
      publications = next
      const existing = next.find(issue => issue.status === "Opened")
      if (existing && state.phase !== "opening" && state.phase !== "opened") showIssue("exists", existing)
      else update({})
    },
  }
}

export type FindingIssueDraftController = ReturnType<typeof createFindingIssueDraft>
