import { useId, useRef, useState, useTransition } from "react"
import { Check, ChevronDown, ChevronLeft, ChevronRight, ExternalLink, ListPlus, Pencil, Send } from "lucide-react"
import { Markdown } from "@epic/web-ui/components/markdown"

import { ExternalLinkFallback } from "@epic/web-ui/components/external-link-fallback"
import { ChainDetails, CitationDetails, ReproductionDetails } from "@/components/review-evidence"
import { CodeExcerpt } from "@/components/review-primitives"
import { Button } from "@/components/ui/button"
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@/components/ui/collapsible"
import { DropdownMenu, DropdownMenuCheckboxItem, DropdownMenuContent, DropdownMenuTrigger } from "@/components/ui/dropdown-menu"
import { Input } from "@/components/ui/input"
import { Label } from "@/components/ui/label"
import { Textarea } from "@/components/ui/textarea"
import { useExternalLink } from "@/hooks/use-external-link"
import { excerptLineLabel, findingCommentBody, findingCommentPlacement, findingSourceUrl, type CommentIncludes } from "@/lib/finding-comment"
import type { FindingCommentReceipt, PostFindingComment } from "@/lib/review-contracts"
import { primaryCodeExcerpt } from "@/lib/finding-navigation"
import type { ConcernContentRevisionViewModel, ReviewRowViewModel } from "@/viewmodels/findings"

export function FindingQuickviewComment({ row, initialContent, openLink, onPostComment, onReadHistory }: {
  row: ReviewRowViewModel
  initialContent?: ConcernContentRevisionViewModel
  onReadHistory: () => Promise<void>
  openLink: (url: string) => Promise<void>
  onPostComment: (command: PostFindingComment) => Promise<FindingCommentReceipt>
}) {
  const [showInitial, setShowInitial] = useState(false)
  const hasPreviousVersion = initialContent !== undefined && initialContent.id !== row.content.id
  const content = showInitial && hasPreviousVersion ? initialContent : row.content
  return <FindingCommentVersion key={content.id} row={row} content={content} openLink={openLink} onPostComment={onPostComment} onReadHistory={onReadHistory}
    versionLabel={showInitial ? "Initial version" : "Current version"}
    previousDisabled={showInitial || !hasPreviousVersion}
    nextDisabled={!showInitial}
    onPrevious={() => setShowInitial(true)} onNext={() => setShowInitial(false)} />
}

function FindingCommentVersion({ row, content, openLink, onPostComment, onReadHistory, versionLabel, previousDisabled, nextDisabled, onPrevious, onNext }: {
  row: ReviewRowViewModel
  content: ConcernContentRevisionViewModel
  onReadHistory: () => Promise<void>
  openLink: (url: string) => Promise<void>
  onPostComment: (command: PostFindingComment) => Promise<FindingCommentReceipt>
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
  const [posting, setPosting] = useState(false)
  const postingRef = useRef(false)
  const [attempt, setAttempt] = useState<{ command: PostFindingComment; receipt?: FindingCommentReceipt } | null>(null)
  const [postingError, setPostingError] = useState("")
  const [checkingHistory, checkHistory] = useTransition()
  const [historyReadFailed, setHistoryReadFailed] = useState(false)
  const excerpt = primaryCodeExcerpt(content)
  const currentRemark = content.id === row.content.id ? row.remark : null
  const [lines, setLines] = useState(excerpt ? currentRemark?.lineLabel || excerptLineLabel(excerpt) : "")
  const [commentText, setCommentText] = useState(currentRemark?.body || content.claimRationale || content.shortDescription)
  const [include, setInclude] = useState<CommentIncludes>({ reproduction: false, code: true, documentation: false })
  const sourceUrl = findingSourceUrl(row.owner, excerpt)
  const { placement, error: lineError } = findingCommentPlacement(excerpt, lines)
  const body = findingCommentBody(content, commentText, include)
  const localUncertain = attempt && (!attempt.receipt || attempt.receipt.status === "Uncertain") ? attempt.command : null
  const retainedUncertain = row.commentPublications?.find(comment => comment.revisionId === content.id && comment.status === "Uncertain")
  const backendUncertain = attempt?.receipt?.status === "Uncertain" ? attempt.receipt : retainedUncertain
  const uncertain = backendUncertain ?? localUncertain
  const pullRequestUrl = row.owner.pullRequestUrl
  const locked = posting || Boolean(uncertain)
  const matching = row.commentPublications?.find(comment => comment.revisionId === content.id && comment.body === body
    && JSON.stringify(comment.placement) === JSON.stringify(placement))
  const outcome = attempt?.command.body === body && JSON.stringify(attempt.command.placement) === JSON.stringify(placement) ? attempt.receipt : matching
  const posted = outcome?.status === "Posted"
  const hasPullRequest = row.owner.pullRequestNumber !== null
  const needsHistory = row.publicationHistoryUnavailable?.comments && !posted && !uncertain
  const canPost = hasPullRequest && !posting && !posted && !backendUncertain
    && (Boolean(uncertain) || (!needsHistory && !lineError && Boolean(commentText.trim()) && body.length <= 65000))

  async function postComment() {
    if (!canPost || postingRef.current) return
    const command: PostFindingComment = uncertain ? {
      findingId: uncertain.findingId, revisionId: uncertain.revisionId, operationKey: uncertain.operationKey,
      body: uncertain.body, placement: uncertain.placement,
    } : { findingId: row.id, revisionId: content.id, operationKey: attempt?.receipt?.status === "Rejected"
      && attempt.command.body === body && JSON.stringify(attempt.command.placement) === JSON.stringify(placement)
      ? attempt.command.operationKey : crypto.randomUUID(), body, placement }
    postingRef.current = true
    setPosting(true)
    setPostingError("")
    setAttempt({ command })
    try {
      const receipt = await onPostComment(command)
      setAttempt({ command, receipt })
      if (receipt.status !== "Posted") setPostingError(receipt.message ?? "Could not post the comment.")
    } catch {
      setPostingError("Could not confirm publication. Check posting status before sending another comment.")
    } finally {
      postingRef.current = false
      setPosting(false)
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
          {posting ? "Posting..." : backendUncertain ? "Posting unconfirmed" : uncertain ? "Check posting status" : posted ? "Posted to PR" : "Post to PR"}
        </Button>
      </div>
    </div>
    {lineError && <p id={`${linesId}-error`} role="alert" className="text-xs text-destructive">{lineError}</p>}
    <p id={postingId} role={posted ? "status" : undefined} className="text-xs text-muted-foreground">
      {posted ? "Comment posted to PR. This receipt records publication. Open the pull request for current thread status." : !hasPullRequest ? "This Finding has no pull request." : backendUncertain
        ? "Posting may have completed. Check the pull request for this exact comment. Epic cannot confirm this attempt automatically and will not send it again."
        : uncertain ? "Publication is unconfirmed. Check the saved receipt using the same operation."
        : needsHistory ? historyReadFailed ? "Could not reload comment history. Try again." : "Comment history is unavailable. Check it before posting."
        : "Leave Lines blank to post a general PR comment."}
    </p>
    {hasPullRequest && needsHistory && <Button type="button" variant="outline" disabled={checkingHistory} onClick={() => {
      setHistoryReadFailed(false)
      checkHistory(async () => {
        try { await onReadHistory() } catch { setHistoryReadFailed(true) }
      })
    }}>{checkingHistory ? "Checking comment history..." : "Retry comment history"}</Button>}
    {backendUncertain && pullRequestUrl && <div className="space-y-2">
      <Button type="button" variant="outline" onClick={() => pullRequestLink.open(pullRequestUrl)}><ExternalLink aria-hidden="true" />Open pull request</Button>
      {pullRequestLink.blockedUrl !== null && <ExternalLinkFallback url={pullRequestUrl} />}
    </div>}
    {(postingError || outcome?.status === "Rejected" || outcome?.status === "Uncertain") && <p role="alert" className="text-xs text-destructive">{postingError || outcome?.message}</p>}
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
