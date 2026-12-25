import { DraftGuard } from "@epic/web-ui/chrome/leave-guard"
import { WorkspaceDialogSelect } from "@epic/web-ui/components/app-breadcrumbs"
import { useEffect, useRef, useState, useSyncExternalStore } from "react"
import { ExternalLinkFallback } from "@epic/web-ui/components/external-link-fallback"
import { useExternalLink } from "@epic/web-ui/components/use-external-link"
import { Button } from "@epic/web-ui/components/button"
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from "@epic/web-ui/components/dialog"
import { Input } from "@epic/web-ui/components/input"
import { Textarea } from "@epic/web-ui/components/textarea"
import { createFindingIssueDraft } from "./finding-issue-draft"
import { findingIssueBodyError, findingIssueTitleError } from "./finding-issue"
import type { FindingIssueConfirmation, FindingIssueReceipt, FindingIssueTarget, OpenFindingIssue } from "./review-contracts"
import type { FindingDetailViewModel } from "./findings"

export interface FindingIssueActions {
  receipts: readonly FindingIssueReceipt[]
  onReadIssueTarget(id: string, confirmation?: FindingIssueConfirmation): Promise<FindingIssueTarget>
  onOpenIssue(command: OpenFindingIssue): Promise<FindingIssueReceipt>
  onReadIssueAttempts(id: string, signal?: AbortSignal): Promise<readonly FindingIssueReceipt[]>
}

const audience = { Private: "People with access to this repository", Internal: "Enterprise members", Public: "Everyone" }

export function FindingIssueDialog(props: FindingIssueActions & { detail: FindingDetailViewModel; openLink(url: string): Promise<void> }) {
  const { detail, receipts } = props
  const latest = useRef(props)
  useEffect(() => { latest.current = props })
  const link = useExternalLink(props.openLink)
  const title = useRef<HTMLInputElement>(null)
  const result = useRef<HTMLParagraphElement>(null)
  const checkAction = useRef<HTMLButtonElement>(null)
  const recoveryAction = useRef<HTMLButtonElement>(null)
  const newDraftAction = useRef<HTMLButtonElement>(null)
  const focusRecoveryAction = useRef<"retry" | "new-draft" | null>(null)
  // FindingDetailPage keys the dialog by Finding and revision so a refresh keeps the draft for the same evidence.
  const [draft] = useState(() => {
    const key = "epic:issue-attempt:" + detail.finding.id
    let previous: OpenFindingIssue | null = null
    try { previous = JSON.parse(sessionStorage.getItem(key) ?? "null") } catch { /* Storage is optional in embedded hosts. */ }
    return createFindingIssueDraft({ findingId: detail.finding.id, content: detail.content, previous,
      readTarget: (id, confirmation) => latest.current.onReadIssueTarget(id, confirmation), readAttempts: (id, signal) => latest.current.onReadIssueAttempts(id, signal),
      publish: command => latest.current.onOpenIssue(command),
      remember(command) {
        try {
          if (command) sessionStorage.setItem(key, JSON.stringify(command))
          else sessionStorage.removeItem(key)
        } catch { /* The mounted draft still owns the exact command. */ }
      },
    })
  })
  useEffect(() => draft.cancelHistoryRead, [draft])
  const state = useSyncExternalStore(draft.subscribe, draft.snapshot)
  const sending = state.phase === "sending"
  const repositoryUrl = state.repositoryUrl ?? state.target?.webUrl
  const form = state.phase === "draft" || (sending && state.target !== null)
  // An edited title or body outlives a closed dialog, so the guard follows the text until the issue opens.
  const dirty = sending || (!state.issue && draft.edited())
  const historyUnavailable = detail.finding.publicationHistoryUnavailable?.issues === true
  const existing = receipts.find(item => item.status === "Opened")?.issue ?? state.issue
  const pending = draft.hasAttempt() || receipts.some(item => item.status === "Uncertain")
  const triggerLabel = existing ? "View issue #" + existing.number
    : pending ? "Check issue attempt"
    : historyUnavailable ? "Check issue history"
    : detail.finding.hasLinkedGitHubRepository ? "Open issue" : "Verify repository link"
  useEffect(() => {
    if (state.phase === "draft" || state.phase === "opened") {
      focusRecoveryAction.current = null
      if (state.phase === "draft") title.current?.focus()
      else result.current?.focus()
    }
  }, [state.phase])
  useEffect(() => {
    if (state.phase !== "uncertain" || !focusRecoveryAction.current) return
    const action = focusRecoveryAction.current === "new-draft" ? newDraftAction.current : recoveryAction.current
    const next = action ?? checkAction.current
    focusRecoveryAction.current = null
    next?.focus()
  }, [state])
  return <><DraftGuard label="Reviews issue" dirty={dirty} />
  <Dialog open={state.phase !== "closed"} onOpenChange={open => {
    if (open) { link.clear(); void draft.start(receipts, Boolean(existing || pending || historyUnavailable)) }
    else { focusRecoveryAction.current = null; draft.close() }
  }}>
    <DialogTrigger asChild><Button size="sm" variant={triggerLabel === "Verify repository link" ? "outline" : "default"}>{triggerLabel}</Button></DialogTrigger>
    <DialogContent showCloseButton={false} className="max-h-[90dvh] overflow-y-auto">
      <DialogHeader>
        <DialogTitle>GitHub issue</DialogTitle>
        <DialogDescription>{state.target ? state.target.repositoryName : "Issue publication for this Finding"}</DialogDescription>
      </DialogHeader>
      <WorkspaceDialogSelect />
      {state.target && <p>{state.target.visibility} repository. {audience[state.target.visibility]} can read the issue.</p>}
      {state.phase === "loading" && <p role="status">Loading...</p>}
      {sending && !form && <p role="status">Retrying issue...</p>}
      {state.phase === "history-checked" && <p role="status">Issue history checked.</p>}
      {state.message && <p role="alert">{state.message}</p>}
      {form && <>
        <label>Issue title<Input ref={title} value={state.title} disabled={sending} onChange={e => draft.edit({ title: e.target.value })} /></label>
        <label>Description<Textarea value={state.body} disabled={sending} onChange={e => draft.edit({ body: e.target.value })} /></label>
        {(findingIssueTitleError(state.title) || findingIssueBodyError(state.body)) && <p role="alert">{findingIssueTitleError(state.title) || findingIssueBodyError(state.body)}</p>}
        {state.target?.visibility === "Public" && <label><input type="checkbox" disabled={sending} checked={state.confirmed}
          onChange={e => draft.edit({ confirmed: e.target.checked })} /> I confirm everyone can read this issue.</label>}
        {historyUnavailable && <p role="status">Issue history is unavailable. Check it before publishing.</p>}
      </>}
      {state.phase === "opened" && state.issue && <p tabIndex={-1} ref={result} role="status">Issue #{state.issue.number} opened.</p>}
      {link.blockedUrl && <ExternalLinkFallback url={link.blockedUrl} />}
      <DialogFooter className="flex-col sm:flex-wrap">
        {form && <Button variant="contrast" disabled={historyUnavailable || !draft.canSubmit()} onClick={() => void draft.submit()}>{sending ? "Publishing..." : "Publish issue"}</Button>}
        {historyUnavailable && (state.phase === "unavailable" || state.phase === "draft") &&
          <Button variant="outline" onClick={() => void draft.start(receipts, true)}>Retry issue history</Button>}
        {state.phase === "uncertain" && <>
          <Button variant="contrast" ref={checkAction} onClick={() => void draft.check()}>Check attempt</Button>
          {draft.canVerifyRetryTarget() && <Button ref={recoveryAction} variant="outline" onClick={() => {
            focusRecoveryAction.current = "retry"
            void draft.verifyRetryTarget()
          }}>Verify repository link</Button>}
          {draft.canRetry() && <Button ref={recoveryAction} variant="outline" onClick={() => {
            focusRecoveryAction.current = "retry"
            void draft.retry()
          }}>Retry same attempt</Button>}
          {draft.canStartNewDraft() && <Button ref={newDraftAction} variant="outline" onClick={() => {
            focusRecoveryAction.current = "new-draft"
            void draft.startNewDraft()
          }}>Start new draft</Button>}
          {repositoryUrl && <Button variant="outline" onClick={() => void link.open(repositoryUrl)}>Open repository</Button>}
        </>}
        {state.phase === "opened" && state.issue &&
          <Button onClick={() => void link.open(state.issue!.webUrl)}>View issue #{state.issue.number}</Button>}
        <DialogClose asChild><Button disabled={sending} variant="outline">Close</Button></DialogClose>
      </DialogFooter>
    </DialogContent>
  </Dialog></>
}
