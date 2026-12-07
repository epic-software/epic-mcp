import { DraftGuard } from "@epic/web-ui/chrome/leave-guard"
import { WorkspaceDialogSelect } from "@epic/web-ui/components/app-breadcrumbs"
import { useEffect, useRef, useState, useSyncExternalStore } from "react"
import { ExternalLinkFallback } from "@epic/web-ui/components/external-link-fallback"
import { useExternalLink } from "@epic/web-ui/components/use-external-link"
import { Button } from "@epic/web-ui/components/button"
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogTitle, DialogTrigger } from "@epic/web-ui/components/dialog"
import { Input } from "@epic/web-ui/components/input"
import { Textarea } from "@epic/web-ui/components/textarea"
import { createFindingIssueDraft } from "./finding-issue-draft"
import { findingIssueBodyError, findingIssueTitleError } from "./finding-issue"
import type { FindingIssueReceipt, FindingIssueTarget, OpenFindingIssue } from "./review-contracts"
import type { FindingDetailViewModel } from "./findings"

export interface FindingIssueActions {
  receipts: readonly FindingIssueReceipt[]
  onReadIssueTarget(id: string): Promise<FindingIssueTarget>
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
  // FindingDetailPage keys the dialog by Finding and revision so a refresh keeps the draft for the same evidence.
  const [draft] = useState(() => {
    const key = "epic:issue-attempt:" + detail.finding.id
    let previous: OpenFindingIssue | null = null
    try { previous = JSON.parse(sessionStorage.getItem(key) ?? "null") } catch { /* Storage is optional in embedded hosts. */ }
    return createFindingIssueDraft({ findingId: detail.finding.id, content: detail.content, previous,
      readTarget: id => latest.current.onReadIssueTarget(id), readAttempts: (id, signal) => latest.current.onReadIssueAttempts(id, signal),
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
  const form = state.phase === "draft" || sending
  // An edited title or body outlives a closed dialog, so the guard follows the text until the issue opens.
  const dirty = sending || (!state.issue && draft.edited())
  const historyUnavailable = detail.finding.publicationHistoryUnavailable?.issues === true
  const existing = receipts.find(item => item.status === "Opened")?.issue ?? state.issue
  const pending = draft.hasAttempt() || receipts.some(item => item.status === "Uncertain")
  const canRetry = draft.canRetry()
  const canVerifyRetry = canRetry && draft.needsRetryVerification(detail.finding.hasLinkedGitHubRepository === true)
  const triggerLabel = existing ? "View issue #" + existing.number
    : pending ? "Check issue attempt"
    : historyUnavailable ? "Check issue history"
    : detail.finding.hasLinkedGitHubRepository ? "Open issue" : "Verify repository link"
  useEffect(() => {
    if (state.phase === "draft") title.current?.focus()
    if (state.phase === "opened") result.current?.focus()
  }, [state.phase])
  return <><DraftGuard label="Reviews issue" dirty={dirty} />
  <Dialog open={state.phase !== "closed"} onOpenChange={open => {
    if (open) { link.clear(); void draft.start(receipts, Boolean(existing || pending || historyUnavailable)) }
    else draft.close()
  }}>
    <DialogTrigger asChild><Button size="sm" variant={triggerLabel === "Verify repository link" ? "outline" : "default"}>{triggerLabel}</Button></DialogTrigger>
    <DialogContent showCloseButton={false} className="max-h-[90dvh] overflow-y-auto">
      <DialogTitle>GitHub issue</DialogTitle>
      <WorkspaceDialogSelect />
      <DialogDescription>{state.target ? state.target.repositoryName : "Issue publication for this Finding"}</DialogDescription>
      {state.target && <p>{state.target.visibility} repository. {audience[state.target.visibility]} can read the issue.</p>}
      {state.phase === "loading" && <p role="status">Loading...</p>}
      {state.phase === "history-checked" && <p role="status">Issue history checked.</p>}
      {state.message && <p role="alert">{state.message}</p>}
      {form && <>
        <label>Issue title<Input ref={title} value={state.title} disabled={sending} onChange={e => draft.edit({ title: e.target.value })} /></label>
        <label>Description<Textarea value={state.body} disabled={sending} onChange={e => draft.edit({ body: e.target.value })} /></label>
        {(findingIssueTitleError(state.title) || findingIssueBodyError(state.body)) && <p role="alert">{findingIssueTitleError(state.title) || findingIssueBodyError(state.body)}</p>}
        {state.target?.visibility === "Public" && <label><input type="checkbox" disabled={sending} checked={state.confirmed}
          onChange={e => draft.edit({ confirmed: e.target.checked })} /> I confirm everyone can read this issue.</label>}
        {historyUnavailable && <p role="status">Issue history is unavailable. Check it before publishing.</p>}
        <Button disabled={historyUnavailable || !draft.canSubmit()} onClick={() => void draft.submit()}>{sending ? "Publishing..." : "Publish issue"}</Button>
      </>}
      {historyUnavailable && (state.phase === "unavailable" || state.phase === "draft") &&
        <Button variant="outline" onClick={() => void draft.start(receipts, true)}>Retry issue history</Button>}
      {state.phase === "uncertain" && <><Button onClick={() => void draft.check()}>Check attempt</Button>
        {canVerifyRetry && <Button variant="outline" onClick={() => void draft.verifyRetryTarget()}>Verify repository link</Button>}
        {canRetry && !canVerifyRetry &&
          <Button variant="outline" onClick={() => void draft.retry()}>Retry same attempt</Button>}
        {repositoryUrl && <Button variant="outline" onClick={() => void link.open(repositoryUrl)}>Open repository</Button>}</>}
      {state.phase === "opened" && state.issue && <><p tabIndex={-1} ref={result} role="status">Issue #{state.issue.number} opened.</p>
        <Button onClick={() => void link.open(state.issue!.webUrl)}>View issue #{state.issue.number}</Button></>}
      {link.blockedUrl && <ExternalLinkFallback url={link.blockedUrl} />}
      <DialogClose asChild><Button disabled={sending} variant="outline">Close</Button></DialogClose>
    </DialogContent>
  </Dialog></>
}
