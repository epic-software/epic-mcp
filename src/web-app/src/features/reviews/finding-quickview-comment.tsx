import { useId, useLayoutEffect, useRef, useState, useTransition, type Dispatch, type SetStateAction } from "react"
import { Check, ChevronDown, ChevronLeft, ChevronRight, ExternalLink, ListPlus, Pencil, Send } from "lucide-react"
import { Markdown } from "@epic/web-ui/components/markdown"

import { ExternalLinkFallback } from "@epic/web-ui/components/external-link-fallback"
import { ChainDetails, CitationDetails, ReproductionDetails } from "./review-evidence"
import { CodeExcerpt } from "./review-primitives"
import { Button } from "@epic/web-ui/components/button"
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@epic/web-ui/components/collapsible"
import { DropdownMenu, DropdownMenuCheckboxItem, DropdownMenuContent, DropdownMenuTrigger } from "@epic/web-ui/components/dropdown-menu"
import { Input } from "@epic/web-ui/components/input"
import { Label } from "@epic/web-ui/components/label"
import { Textarea } from "@epic/web-ui/components/textarea"
import { useExternalLink } from "@epic/web-ui/components/use-external-link"
import { excerptLineLabel, findingCommentBody, findingCommentPlacement, findingSourceUrl, type CommentIncludes } from "./finding-comment"
import { resolveCommentAttempt, type CommentAttempt } from "./comment-attempt"
import type { FindingCommentReceipt, PostFindingComment } from "./review-contracts"
import { ReviewWriteRejected } from "./review-gateway"
import { primaryCodeExcerpt } from "./finding-navigation"
import type { ConcernContentRevisionViewModel, ReviewRowViewModel } from "./findings"

type CommentWrite = (command: PostFindingComment) => Promise<FindingCommentReceipt>
type CommentRead = (signal?: AbortSignal) => Promise<FindingCommentReceipt[] | undefined>
const defaultIncludes: CommentIncludes = { reproduction: false, code: true, documentation: false }

type CommentAttemptProps = { attempt?: CommentAttempt; setAttempt: Dispatch<SetStateAction<CommentAttempt | undefined>> }
type CommentRequest = { operationKey: string; kind: "post" | "check"; controller: AbortController }

export function FindingQuickviewComment({ row, initialContent, openLink, onPostComment, onCheckComment, onDirtyChange, attempt, setAttempt }: CommentAttemptProps & {
  row: ReviewRowViewModel
  initialContent?: ConcernContentRevisionViewModel
  openLink: (url: string) => Promise<void>
  onPostComment: CommentWrite
  onCheckComment: CommentRead
  onDirtyChange?: (dirty: boolean) => void
}) {
  const revisionId = attempt?.command.revisionId
  const [showInitial, setShowInitial] = useState(revisionId !== undefined && revisionId === initialContent?.id)
  const hasPreviousVersion = initialContent !== undefined && initialContent.id !== row.content.id
  const isInitial = showInitial && hasPreviousVersion
  const content = isInitial ? initialContent : row.content
  const retiredRevision = revisionId !== undefined && revisionId !== row.content.id && revisionId !== initialContent?.id
  const versionLabel = isInitial ? "Initial version" : "Current version"
  if (!row.owner.hasPullRequest) return <section aria-label="Finding evidence" className="space-y-5">
    <nav aria-label="Evidence versions" className="flex items-center gap-2">
      <Button type="button" variant="outline" size="icon-sm" aria-label="Previous evidence version"
        disabled={isInitial || !hasPreviousVersion} onClick={() => setShowInitial(true)}><ChevronLeft aria-hidden="true" /></Button>
      <span role="status" className="text-xs text-muted-foreground">{versionLabel}</span>
      <Button type="button" variant="outline" size="icon-sm" aria-label="Next evidence version"
        disabled={!isInitial} onClick={() => setShowInitial(false)}><ChevronRight aria-hidden="true" /></Button>
    </nav>
    {content.codeExcerpts?.map((excerpt, index) => <CodeExcerpt key={index} excerpt={excerpt} />)}
    <section className="space-y-3 border-t pt-4">
      <h4 className="text-sm font-semibold">Sources</h4>
      <CitationDetails content={content} openLink={openLink} />
    </section>
  </section>
  return <FindingCommentVersion key={content.id} row={row} content={content} retiredRevision={retiredRevision} openLink={openLink}
    onPostComment={onPostComment} onCheckComment={onCheckComment} onDirtyChange={onDirtyChange} attempt={attempt} setAttempt={setAttempt}
    versionLabel={versionLabel}
    previousDisabled={isInitial || !hasPreviousVersion}
    nextDisabled={!isInitial}
    onPrevious={() => setShowInitial(true)} onNext={() => setShowInitial(false)} />
}

function FindingCommentVersion({ row, content, retiredRevision, openLink, onPostComment, onCheckComment, onDirtyChange, attempt, setAttempt, versionLabel, previousDisabled, nextDisabled, onPrevious, onNext }: CommentAttemptProps & {
  row: ReviewRowViewModel
  content: ConcernContentRevisionViewModel
  retiredRevision: boolean
  openLink: (url: string) => Promise<void>
  onPostComment: CommentWrite
  onCheckComment: CommentRead
  onDirtyChange?: (dirty: boolean) => void
  versionLabel: string
  previousDisabled: boolean
  nextDisabled: boolean
  onPrevious: () => void
  onNext: () => void
}) {
  const linesId = useId()
  const headingId = useId()
  const postingId = useId()
  const [advanced, setAdvanced] = useState(false)
  const sourceLink = useExternalLink(openLink)
  const pullRequestLink = useExternalLink(openLink)
  const [editing, setEditing] = useState(false)
  const [pending, setPending] = useState<CommentRequest>()
  const pendingRef = useRef<CommentRequest | undefined>(undefined)
  const [checkingHistory, checkHistory] = useTransition()
  const [historyReadFailed, setHistoryReadFailed] = useState(false)
  const { settlement, receipt: attemptReceipt, unconfirmed: localUncertain } = resolveCommentAttempt(attempt, row.commentPublications)
  const excerpt = primaryCodeExcerpt(content)
  const currentRemark = content.id === row.content.id ? row.remark : null
  const defaultLines = excerpt ? currentRemark?.lineLabel || excerptLineLabel(excerpt) : ""
  const defaultText = currentRemark?.body || content.claimRationale || content.shortDescription
  const savedDraft = attempt && attemptReceipt?.status !== "Posted"
    && (attempt.command.revisionId === content.id || retiredRevision) ? attempt.draft : undefined
  const restoredOperation = useRef(savedDraft ? attempt?.command.operationKey : undefined)
  const [lines, setLines] = useState(savedDraft ? retiredRevision ? "" : savedDraft.lines : defaultLines)
  const [commentText, setCommentText] = useState(savedDraft?.text ?? defaultText)
  const [include, setInclude] = useState<CommentIncludes>(savedDraft?.include ?? defaultIncludes)
  const sourceUrl = findingSourceUrl(row.owner, excerpt)
  const { placement, error: lineError } = findingCommentPlacement(excerpt, lines)
  const body = findingCommentBody(content, commentText, include)
  const retainedUncertain = row.commentPublications?.find(comment => comment.revisionId === content.id
    && comment.status === "Uncertain" && comment.operationKey !== attempt?.command.operationKey)
  const canResend = Boolean(localUncertain && attempt?.canResend)
  const backendUncertain = attemptReceipt?.status === "Uncertain" ? attemptReceipt : retainedUncertain
  const uncertain = backendUncertain ?? localUncertain
  const pullRequestUrl = row.owner.pullRequestUrl
  const request = pending?.operationKey === settlement?.operationKey ? undefined : pending
  const locked = Boolean(request || uncertain)
  const matchesDraft = (comment: PostFindingComment) => comment.revisionId === content.id && comment.body === body
    && JSON.stringify(comment.placement) === JSON.stringify(placement)
  const matchingPost = row.commentPublications?.find(comment => comment.status === "Posted" && matchesDraft(comment))
  const matchesAttempt = attempt && matchesDraft(attempt.command)
  const outcome = matchesAttempt || retiredRevision && attemptReceipt?.status === "Rejected" ? attemptReceipt : undefined
  const posted = !uncertain && (outcome ?? matchingPost)?.status === "Posted"
  const recoveredPost = attemptReceipt?.status === "Posted" && !matchesAttempt
  const failureMessage = !posted && (outcome || uncertain)
    ? (settlement ? undefined : attempt?.error) ?? outcome?.message : undefined
  const canEditRecovered = canResend && attempt?.resendRefused && !request && !backendUncertain
  const needsHistory = row.publicationHistoryUnavailable?.comments && !posted && !uncertain
  const canPost = !request && !posted && !backendUncertain
    && (Boolean(localUncertain) || (!needsHistory && !lineError && Boolean(commentText.trim()) && body.length <= 65000))

  const dirty = !posted && (commentText !== (savedDraft?.text ?? defaultText)
    || lines !== (savedDraft ? retiredRevision ? "" : savedDraft.lines : defaultLines)
    || (Object.keys(defaultIncludes) as (keyof CommentIncludes)[]).some(key => include[key] !== (savedDraft?.include ?? defaultIncludes)[key]))
  useLayoutEffect(() => { onDirtyChange?.(dirty); return () => onDirtyChange?.(false) }, [dirty, onDirtyChange])

  useLayoutEffect(() => {
    // When history settles an attempt restored on reopening, keep the receipt beside a fresh draft.
    if (attemptReceipt?.status !== "Posted" || attemptReceipt.operationKey !== restoredOperation.current) return
    restoredOperation.current = undefined
    setLines(defaultLines)
    setCommentText(defaultText)
    setInclude(defaultIncludes)
  }, [attemptReceipt, defaultLines, defaultText])

  useLayoutEffect(() => {
    if (!settlement) return
    setAttempt(current => current?.command.operationKey === settlement.operationKey
      && (current.error !== undefined || current.receipt !== settlement)
      ? { ...current, receipt: settlement, error: undefined } : current)
    const active = pendingRef.current
    if (active?.operationKey === settlement.operationKey) {
      pendingRef.current = undefined
      setPending(undefined)
      active.controller.abort()
    }
  }, [settlement, setAttempt])

  useLayoutEffect(() => () => {
    const active = pendingRef.current
    pendingRef.current = undefined
    active?.controller.abort()
  }, [])

  async function postComment() {
    if (!canPost || pendingRef.current) return
    const command = localUncertain ?? { findingId: row.id, revisionId: content.id, operationKey: crypto.randomUUID(), body, placement }
    const active: CommentRequest = {
      operationKey: command.operationKey, kind: localUncertain && !canResend ? "check" : "post", controller: new AbortController(),
    }
    pendingRef.current = active
    setPending(active)
    setAttempt(localUncertain && attempt
      ? { ...attempt, canResend: false, error: undefined, resendRefused: active.kind === "check" && attempt.resendRefused }
      : { command, draft: { text: commentText, lines, include } })
    const settle = (update: Partial<CommentAttempt>) => setAttempt(current =>
      current?.command.operationKey === command.operationKey && !current.receipt
        ? { ...current, ...update } : current)
    try {
      if (active.kind === "check") {
        const history = await onCheckComment(active.controller.signal)
        if (pendingRef.current !== active) return
        const receipt = history?.find(item => item.operationKey === command.operationKey)
        if (receipt) settle({ receipt })
        else if (history) settle({ canResend: true })
        else settle({ error: "Comment history is unavailable. Publication remains unconfirmed." })
      } else {
        settle({ receipt: await onPostComment(command) })
      }
    } catch (error) {
      if (active.kind === "check") {
        if (pendingRef.current !== active) return
        const reason = error instanceof Error ? error.message : "The status lookup failed."
        settle({ error: `Could not check posting status. ${reason}` })
      } else if (error instanceof ReviewWriteRejected) {
        if (localUncertain) {
          // A refusal of the resend leaves the original request unconfirmed until history is checked again.
          settle({ resendRefused: true, canResend: false, error: `Resend refused. ${error.message} The original post is still unconfirmed.` })
        } else {
          settle({ receipt: { ...command, status: "Rejected", comment: null, message: error.message, postedAt: null } })
        }
      } else {
        settle({ error: "Could not confirm publication. Check posting status before sending another comment." })
      }
    } finally {
      if (pendingRef.current === active) {
        pendingRef.current = undefined
        setPending(undefined)
      }
    }
  }
  const options = [
    { key: "reproduction", label: "Reproduction steps", available: Boolean(content.reproductionReport?.plan.trim()) },
    { key: "code", label: "Related source code", available: Boolean(content.codeExcerpts?.length) },
    { key: "documentation", label: "Documentation references", available: Boolean(content.citations?.length) },
  ] as const

  return <section aria-labelledby={headingId} className="min-w-0 space-y-5">
    {excerpt && <CodeExcerpt excerpt={excerpt} />}
    <Collapsible open={advanced} onOpenChange={setAdvanced} className="space-y-5">
      <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-3">
        <h3 id={headingId} className="mr-auto text-sm font-semibold">Suggested comment:</h3>
        <Button type="button" variant="ghost" size="icon-sm" disabled={locked} aria-label={editing ? "Preview comment" : "Edit comment"}
          onClick={() => setEditing(value => !value)}>{editing ? <Check aria-hidden="true" /> : <Pencil aria-hidden="true" />}</Button>
        <nav aria-label="Comment versions" className="flex items-center gap-2">
          <Button type="button" variant="outline" size="icon-sm" aria-label="Previous comment version" disabled={previousDisabled || locked} onClick={onPrevious}>
            <ChevronLeft aria-hidden="true" />
          </Button>
          <span role="status" className="text-xs whitespace-nowrap text-muted-foreground">{versionLabel}</span>
          <Button type="button" variant="outline" size="icon-sm" aria-label="Next comment version" disabled={nextDisabled || locked} onClick={onNext}>
            <ChevronRight aria-hidden="true" />
          </Button>
        </nav>
        <CollapsibleTrigger asChild>
          <Button type="button" variant="ghost" size="sm" className="group text-muted-foreground">
            Advanced details
            <ChevronDown aria-hidden="true" className="transition-transform group-data-[state=open]:rotate-180" />
          </Button>
        </CollapsibleTrigger>
      </div>
      <CollapsibleContent className="space-y-5 rounded-lg border bg-muted/20 p-4">
        <section className="space-y-3"><h4 className="text-sm font-semibold">Chain of events</h4><ChainDetails content={content} /></section>
        <section className="space-y-3 border-t pt-4"><h4 className="text-sm font-semibold">Reproduction and verification</h4><ReproductionDetails content={content} /></section>
        <section className="space-y-3 border-t pt-4"><h4 className="text-sm font-semibold">Sources</h4><CitationDetails content={content} openLink={openLink} /></section>
      </CollapsibleContent>
      <div aria-label="Suggested comment preview" className="min-w-0 space-y-2 rounded-xl border bg-card p-4 text-sm leading-7 sm:p-5">
        {editing && !locked ? <Textarea aria-label="Comment text" value={commentText} onChange={event => setCommentText(event.target.value)}
          maxLength={65000} className="min-h-40 text-sm leading-7" />
          : <Markdown markdown={uncertain?.body ?? body} emptyMessage="No suggested comment supplied." openLink={openLink} />}
      </div>
    </Collapsible>
    <div className="flex flex-wrap items-center justify-between gap-3">
      <div className="flex items-center gap-2">
        <Label htmlFor={linesId} className="text-xs font-semibold">Lines:</Label>
        <Input id={linesId} value={uncertain ? uncertain.placement ? `${uncertain.placement.startLine}-${uncertain.placement.endLine}` : "" : lines}
          disabled={locked} onChange={event => setLines(event.target.value)} placeholder="General comment" title="Leave blank for a general PR comment."
          aria-invalid={Boolean(lineError)} aria-describedby={lineError ? `${linesId}-error` : undefined} className="h-10 w-32 font-mono text-xs" />
      </div>
      <div className="ml-auto flex flex-wrap items-center gap-2">
        <DropdownMenu>
          <DropdownMenuTrigger asChild>
            <Button type="button" variant="outline" disabled={locked} className="h-10">
              <ListPlus aria-hidden="true" />
              Include
              <ChevronDown aria-hidden="true" />
            </Button>
          </DropdownMenuTrigger>
          <DropdownMenuContent align="end" side="top" sideOffset={8} className="w-64 p-2">
            {options.map(option => <DropdownMenuCheckboxItem key={option.key}
              className="py-2.5 [&>span]:rounded-[3px] [&>span]:border [&>span]:border-muted-foreground [&>span]:bg-muted data-[state=checked]:[&>span]:bg-foreground data-[state=checked]:[&>span]:text-background"
              checked={include[option.key] && option.available} disabled={!option.available}
              onSelect={event => event.preventDefault()}
              onCheckedChange={checked => setInclude(current => ({ ...current, [option.key]: checked }))}>
              {option.label}
            </DropdownMenuCheckboxItem>)}
          </DropdownMenuContent>
        </DropdownMenu>
        <Button type="button" disabled={!canPost}
          onClick={() => void postComment()} aria-describedby={postingId}
          className="h-10 border border-emerald-600 bg-emerald-700 px-4 font-semibold text-white hover:bg-emerald-800 disabled:opacity-60">
          <Send aria-hidden="true" className="size-4" />
          {request ? request.kind === "post" ? "Posting..." : "Checking posting status..." : backendUncertain ? "Posting unconfirmed" : canResend ? "Resend comment" : uncertain ? "Check posting status" : posted ? "Posted to PR" : "Post to PR"}
        </Button>
      </div>
    </div>
    {lineError && <p id={`${linesId}-error`} role="alert" className="text-xs text-destructive">{lineError}</p>}
    {recoveredPost && !posted && <p role="status" className="text-xs text-muted-foreground">
      The previous comment was posted to the PR.
    </p>}
    <p id={postingId} role={posted ? "status" : undefined} className="text-xs text-muted-foreground">
      {posted ? "Comment posted to PR. This receipt records publication. Open the pull request for current thread status." : backendUncertain
        ? "Posting may have completed. Check the pull request for this exact comment. Epic cannot confirm this attempt automatically and will not send it again."
        : canResend ? "No receipt was found. You can resend this exact comment."
        : uncertain ? "Publication is unconfirmed. Check for the saved receipt before sending another comment."
        : needsHistory ? historyReadFailed ? "Could not reload comment history. Try again." : "Comment history is unavailable. Check it before posting."
        : "Leave Lines blank to post a general PR comment."}
    </p>
    {canEditRecovered && <Button type="button" variant="outline" onClick={() => {
      setAttempt(current => current?.command.operationKey === attempt?.command.operationKey ? undefined : current)
      setEditing(true)
    }}>Edit recovered draft</Button>}
    {needsHistory && <Button type="button" variant="outline" disabled={checkingHistory} onClick={() => {
      setHistoryReadFailed(false)
      checkHistory(async () => {
        try { await onCheckComment() } catch { setHistoryReadFailed(true) }
      })
    }}>{checkingHistory ? "Checking comment history..." : "Retry comment history"}</Button>}
    {backendUncertain && pullRequestUrl && <div className="space-y-2">
      <Button type="button" variant="outline" onClick={() => pullRequestLink.open(pullRequestUrl)}><ExternalLink aria-hidden="true" />Open pull request</Button>
      {pullRequestLink.blockedUrl !== null && <ExternalLinkFallback url={pullRequestUrl} />}
    </div>}
    {failureMessage && <p role="alert" className="text-xs text-destructive">{failureMessage}</p>}
    {body.length > 65000 && <p role="alert" className="text-xs text-destructive">A PR comment must contain at most 65000 characters.</p>}
    {excerpt && <div className="min-w-0 space-y-2">
      {sourceUrl ? <Button type="button" variant="link" className="h-auto max-w-full justify-start p-0 text-left text-xs whitespace-normal text-foreground underline underline-offset-4"
        onClick={() => sourceLink.open(sourceUrl)}>
        <ExternalLink aria-hidden="true" className="size-4 shrink-0" />
        <span className="min-w-0 wrap-anywhere">{excerpt.path}{excerpt.firstLine !== null && `:${excerpt.firstLine} to ${excerpt.firstLine + excerpt.lines.length - 1}`}</span>
      </Button> : <p className="wrap-anywhere text-xs text-muted-foreground">{excerpt.path}{excerpt.firstLine !== null && `:${excerpt.firstLine} to ${excerpt.firstLine + excerpt.lines.length - 1}`}</p>}
      {sourceLink.blockedUrl !== null && sourceUrl && <ExternalLinkFallback url={sourceUrl} />}
    </div>}
  </section>
}
