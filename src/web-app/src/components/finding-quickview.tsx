import { useEffect, useRef, type ReactNode } from "react"
import { AlignLeft, CircleDot, MessageSquare, PanelRight, X } from "lucide-react"

import { FindingQuickviewComment } from "@/components/finding-quickview-comment"
import { FindingQuickviewIssue } from "@/components/finding-quickview-issue"
import { CodeExcerpt, SeverityBadge } from "@/components/review-primitives"
import { Button } from "@/components/ui/button"
import { Sheet, SheetClose, SheetContent, SheetDescription, SheetHeader, SheetTitle } from "@/components/ui/sheet"
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/components/ui/tabs"
import { useFindingIssueDraft } from "@/hooks/use-finding-issue-draft"
import { findingHref, primaryCodeExcerpt } from "@/lib/finding-navigation"
import type { FindingCommentReceipt, FindingIssueReceipt, FindingIssueTarget, OpenFindingIssue, PostFindingComment } from "@/lib/review-contracts"
import { cn } from "@/lib/utils"
import type { ConcernContentRevisionViewModel, ReviewRowViewModel } from "@/viewmodels/findings"

export type FindingQuickviewTab = "overview" | "comment" | "issue"

export interface FindingQuickviewActions {
  openLink: (url: string) => Promise<void>
  onPostComment: (command: PostFindingComment) => Promise<FindingCommentReceipt>
  onReadIssueTarget: (findingId: string) => Promise<FindingIssueTarget>
  onOpenIssue: (command: OpenFindingIssue) => Promise<FindingIssueReceipt>
}

/**
 * Keeps list and detail publication controls on the same Finding revision and draft rules.
 */
export function FindingQuickview({ row, initialContent, tab, onTabChange, onClose, summary, navigation, detailError,
  showFindingLink = true, openLink, onPostComment, onReadIssueTarget, onOpenIssue }: FindingQuickviewActions & {
  row: ReviewRowViewModel
  initialContent?: ConcernContentRevisionViewModel
  tab: FindingQuickviewTab
  onTabChange: (tab: FindingQuickviewTab) => void
  onClose: () => void
  summary?: ReactNode
  navigation?: (locked: boolean) => ReactNode
  detailError?: string
  showFindingLink?: boolean
}) {
  const draft = useFindingIssueDraft(row, row.content, { readIssueTarget: onReadIssueTarget, openIssue: onOpenIssue })
  const visitedIssue = useRef(false)
  const entryRef = useRef(document.activeElement instanceof HTMLElement ? document.activeElement : null)
  const publishing = draft.phase === "opening"
  const evidenceReady = row.content.evidenceLoaded !== false && !detailError
  const excerpt = primaryCodeExcerpt(row.content)
  const hasOverview = summary != null

  useEffect(() => {
    if (tab !== "issue" || visitedIssue.current || !evidenceReady) return
    visitedIssue.current = true
    draft.start()
  }, [tab, evidenceReady, draft.start])

  function closeIssue() {
    draft.close()
    if (["target-failed", "unavailable", "exists", "opened", "uncertain"].includes(draft.phase)) onClose()
  }

  return <Sheet open onOpenChange={open => { if (!open && !publishing) onClose() }}>
    <SheetContent showCloseButton={false} className="w-full gap-0 overflow-hidden sm:w-[min(40rem,calc(100vw-2rem))] sm:max-w-none"
      onCloseAutoFocus={event => {
        if (!entryRef.current?.isConnected || !entryRef.current.checkVisibility()) return
        event.preventDefault()
        entryRef.current.focus()
      }}
      onEscapeKeyDown={event => { if (publishing) event.preventDefault() }}
      onInteractOutside={event => { if (publishing) event.preventDefault() }}>
      <div className="flex shrink-0 items-center gap-3 border-b px-4 py-3 sm:px-6">
        <PanelRight aria-hidden="true" className="size-4 text-muted-foreground" />
        <span className="text-xs text-muted-foreground">Finding quickview</span>
        {showFindingLink && <Button asChild variant="outline" size="sm" disabled={publishing}>
          {publishing ? <span>Open finding</span> : <a href={findingHref(row.id)} onClick={onClose}>Open finding</a>}
        </Button>}
        <SheetClose asChild><Button type="button" variant="ghost" size="icon-sm" disabled={publishing} aria-label="Close quickview" className="ml-auto">
          <X aria-hidden="true" />
        </Button></SheetClose>
      </div>
      <SheetHeader className="shrink-0 gap-3 px-4 pt-5 pb-0 sm:px-6">
        {navigation?.(publishing)}
        <div className="flex flex-wrap items-center gap-3">
          <span className="wrap-anywhere font-mono text-xs">{row.displayId ?? row.id}</span>
          <SeverityBadge severity={row.content.severity} />
        </div>
        <SheetTitle className="wrap-anywhere text-xl leading-snug tracking-tight">{row.content.title}</SheetTitle>
        <SheetDescription className="wrap-anywhere text-xs">
          {row.owner.repositoryName} · {row.owner.pullRequestNumber === null ? "Repository review" : `PR #${row.owner.pullRequestNumber}`}
          {row.content.reporter && <> · {row.content.reporter.name}</>}
        </SheetDescription>
      </SheetHeader>
      <Tabs value={tab} onValueChange={value => onTabChange(value as FindingQuickviewTab)} className="min-h-0 flex-1 gap-0">
        <TabsList aria-label="Finding quickview sections" className="mx-4 mt-4 w-auto shrink-0 justify-start gap-4 rounded-none border-0 border-b bg-transparent p-0 sm:mx-6 sm:gap-6">
          {([
            ["overview", "Overview", AlignLeft],
            ["comment", "PR comment", MessageSquare],
            ["issue", "Issue", CircleDot],
          ] as const).filter(([value]) => value !== "overview" || hasOverview).map(([value, label, Icon]) => <TabsTrigger key={value} value={value} disabled={publishing}
            className="relative rounded-none px-0 pt-2 pb-3 text-xs after:absolute after:inset-x-0 after:bottom-0 after:h-0.5 data-[state=active]:bg-transparent data-[state=active]:text-primary data-[state=active]:shadow-none data-[state=active]:after:bg-primary">
            <Icon aria-hidden="true" />{label}
          </TabsTrigger>)}
        </TabsList>
        {detailError && <p role="alert" className="px-4 pt-5 text-sm text-destructive sm:px-6">{detailError}</p>}
        {!evidenceReady && !detailError && <p role="status" className="px-4 pt-5 text-sm text-muted-foreground sm:px-6">Loading evidence...</p>}
        {hasOverview && <TabsContent value="overview" forceMount hidden={tab !== "overview"}
          className={cn("min-h-0 flex-1 space-y-6 overflow-y-auto p-4 sm:p-6", tab !== "overview" && "hidden")}>
          {summary}
          {evidenceReady && excerpt && <CodeExcerpt excerpt={excerpt} />}
          {evidenceReady && <Button type="button" variant="outline" onClick={() => onTabChange("issue")}><CircleDot aria-hidden="true" />{draft.issue ? `View issue #${draft.issue.number}` : "Open issue"}</Button>}
        </TabsContent>}
        <TabsContent value="comment" forceMount hidden={tab !== "comment"}
          className={cn("min-h-0 flex-1 overflow-y-auto p-4 sm:p-6", tab !== "comment" && "hidden")}>
          {evidenceReady && <FindingQuickviewComment row={row} initialContent={initialContent} openLink={openLink} onPostComment={onPostComment} />}
        </TabsContent>
        <TabsContent value="issue" forceMount hidden={tab !== "issue"}
          className={cn("flex min-h-0 flex-1 flex-col", tab !== "issue" && "hidden")}>
          {evidenceReady && <FindingQuickviewIssue draft={{ ...draft, close: closeIssue }} openLink={openLink} />}
        </TabsContent>
      </Tabs>
    </SheetContent>
  </Sheet>
}
