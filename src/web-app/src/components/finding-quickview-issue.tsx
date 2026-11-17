import { useEffect, useId, useRef, useState } from "react"
import { Building2, Check, CircleDot, ExternalLink, Eye, GitFork, Globe, LoaderCircle, LockKeyhole, Pencil, RotateCcw, TriangleAlert } from "lucide-react"
import { ExternalLinkFallback } from "@epic/web-ui/components/external-link-fallback"
import { Markdown } from "@epic/web-ui/components/markdown"

import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import { Label } from "@/components/ui/label"
import { Textarea } from "@/components/ui/textarea"
import type { FindingIssueDraft, FindingIssueInclude } from "@/lib/finding-issue-draft"

const audience = {
  Private: "Only people with access to the repository can read the issue.",
  Internal: "Members of the organization can read the issue.",
  Public: "Everyone can read the issue.",
} as const

const visibilityIcons = { Private: LockKeyhole, Internal: Building2, Public: Globe } as const
const includes: readonly { key: FindingIssueInclude; label: string }[] = [
  { key: "code", label: "Related source code" },
  { key: "reproduction", label: "Reproduction steps" },
  { key: "documentation", label: "Documentation references" },
]

/**
 * Renders the draft's decisions so publication rules stay identical in list and detail views.
 */
export function FindingQuickviewIssue({ draft, openLink }: {
  draft: FindingIssueDraft
  openLink: (url: string) => Promise<void>
}) {
  const headingId = useId()
  const titleId = useId()
  const bodyId = useId()
  const confirmId = useId()
  const titleRef = useRef<HTMLInputElement>(null)
  const resultRef = useRef<HTMLDivElement>(null)
  const [preview, setPreview] = useState(false)
  const [blockedLink, setBlockedLink] = useState<string | null>(null)
  const opening = draft.phase === "opening"
  const locked = opening || draft.phase === "stale"
  const form = ["drafting", "rejected", "opening", "stale"].includes(draft.phase)
  const completed = draft.phase === "exists" || draft.phase === "opened"
  const VisibilityIcon = draft.target ? visibilityIcons[draft.target.visibility] : GitFork

  useEffect(() => {
    if (draft.phase === "drafting") titleRef.current?.focus()
    if (draft.phase === "opened") resultRef.current?.focus()
  }, [draft.phase])

  async function open(url: string) {
    setBlockedLink(null)
    try { await openLink(url) } catch { setBlockedLink(url) }
  }

  return <section aria-labelledby={headingId} aria-busy={opening} className="flex min-h-0 flex-1 flex-col">
    <div className="min-h-0 flex-1 space-y-5 overflow-y-auto p-4 sm:p-6">
      <div className="space-y-1">
        <h3 id={headingId} className="text-lg font-semibold tracking-tight">GitHub issue</h3>
        <p className="text-xs leading-5 text-muted-foreground">Review the draft before publishing it to the repository.</p>
      </div>
      {draft.warning && <div role="alert" className="flex items-start gap-2 rounded-lg border border-amber-300/50 bg-amber-50 p-3 text-xs leading-5 text-amber-900 dark:border-amber-800 dark:bg-amber-950/40 dark:text-amber-200">
        <TriangleAlert aria-hidden="true" className="mt-0.5 size-4 shrink-0" /><p>{draft.warning}</p>
      </div>}
      {draft.target && <div className="flex min-w-0 items-center gap-3 rounded-lg bg-muted/50 p-3.5">
        <GitFork aria-hidden="true" className="size-5 shrink-0 text-muted-foreground" />
        <div className="min-w-0 flex-1 space-y-0.5"><p className="text-[11px] text-muted-foreground">Target repository</p><p className="wrap-anywhere text-xs font-semibold">{draft.target.repositoryName}</p></div>
        <Badge variant="secondary" className="shrink-0 gap-1.5 bg-background text-[11px]"><VisibilityIcon aria-hidden="true" className="size-3" />{draft.target.visibility}</Badge>
      </div>}
      {draft.phase === "closed" && <div className="space-y-2 py-4"><h4 className="font-medium">Track this Finding in GitHub</h4><p className="text-sm text-muted-foreground">Start with the Finding title, description and retained evidence.</p></div>}
      {draft.phase === "loading-target" && <div className="space-y-5">
        <p role="status" className="flex items-center gap-2 text-xs text-muted-foreground"><LoaderCircle aria-hidden="true" className="size-4 animate-spin motion-reduce:animate-none" />Reading the repository...</p>
        <div aria-hidden="true" className="space-y-5 motion-safe:animate-pulse"><div className="h-16 rounded-lg bg-muted/50" /><div className="h-10 rounded-md bg-muted/50" /><div className="h-64 rounded-lg bg-muted/50" /></div>
      </div>}
      {draft.message && <div role={draft.phase === "unavailable" ? "status" : "alert"}
        className="flex items-start gap-2 rounded-lg border bg-muted/30 p-3 text-xs leading-5">
        <TriangleAlert aria-hidden="true" className="mt-0.5 size-4 shrink-0" /><p>{draft.message}</p>
      </div>}
      {completed && draft.issue && <div className="space-y-4 py-4">
        <span aria-hidden="true" className="inline-flex rounded-xl bg-emerald-50 p-3 text-emerald-700 dark:bg-emerald-950/50 dark:text-emerald-300"><Check className="size-5" /></span>
        <div ref={resultRef} tabIndex={-1} role="status" className="space-y-2 rounded-sm focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none">
          <p className="text-lg font-semibold">{draft.phase === "opened" ? "Issue opened." : "This Finding has an issue."}</p>
          <p className="text-sm text-muted-foreground">Issue #{draft.issue.number}{draft.target && <> in {draft.target.repositoryName}</>}.</p>
        </div>
        <Button type="button" onClick={() => void open(draft.issue!.webUrl)}>Issue #{draft.issue.number}<ExternalLink aria-hidden="true" /></Button>
      </div>}
      {draft.phase === "uncertain" && <div className="space-y-3">
        <p className="text-sm leading-6 text-muted-foreground">Review the repository for an existing issue before continuing.</p>
        {draft.target && <Button type="button" variant="outline" onClick={() => void open(draft.target!.webUrl)}><ExternalLink aria-hidden="true" />Open repository</Button>}
      </div>}
      {form && draft.target && <div className="space-y-5">
        <div className="space-y-2">
          <div className="flex flex-wrap items-center justify-between gap-2"><Label htmlFor={titleId}>Issue title</Label><p id={`${titleId}-count`} className="text-[11px] text-muted-foreground tabular-nums">{draft.title.length} / {draft.limits.title}</p></div>
          <Input ref={titleRef} id={titleId} value={draft.title} disabled={locked} onChange={event => draft.setTitle(event.target.value)}
            aria-invalid={Boolean(draft.titleError)} aria-describedby={`${titleId}-count${draft.titleError ? ` ${titleId}-error` : ""}`} className="h-10 text-sm" />
          {draft.titleError && <p id={`${titleId}-error`} role="alert" className="text-xs text-destructive">{draft.titleError}</p>}
        </div>
        <div className="space-y-2">
          <div className="flex flex-wrap items-center justify-between gap-2"><Label htmlFor={bodyId}>Description</Label><span className="text-[11px] text-muted-foreground">Markdown supported</span></div>
          <div className="min-w-0 rounded-lg border">
            <div className="flex flex-wrap items-center gap-1 rounded-t-lg border-b bg-muted/30 p-1.5" aria-label="Issue description mode">
              <Button type="button" variant={preview ? "ghost" : "outline"} size="sm" aria-pressed={!preview} disabled={locked} onClick={() => setPreview(false)}><Pencil aria-hidden="true" />Edit</Button>
              <Button type="button" variant={preview ? "outline" : "ghost"} size="sm" aria-pressed={preview} disabled={locked} onClick={() => setPreview(true)}><Eye aria-hidden="true" />Preview</Button>
              <span className="ml-auto hidden pr-2 text-[11px] text-muted-foreground sm:inline">Exact text sent to GitHub</span>
            </div>
            <Textarea id={bodyId} value={draft.body} hidden={preview} disabled={locked} onChange={event => draft.setBody(event.target.value)}
              aria-invalid={Boolean(draft.bodyError)} aria-describedby={`${bodyId}-count${draft.bodyError ? ` ${bodyId}-error` : ""}`}
              className={`min-h-64 resize-y rounded-t-none border-0 bg-transparent p-3 font-mono text-xs leading-6 shadow-none ${preview ? "hidden" : ""}`} />
            {preview && <div aria-label="Issue text preview" inert={locked} className="min-h-64 min-w-0 p-4 text-sm leading-6"><Markdown markdown={draft.body} emptyMessage="No text." openLink={openLink} /></div>}
          </div>
          <div className="flex flex-wrap justify-between gap-2 text-[11px] text-muted-foreground"><span>From the current Finding revision</span><p id={`${bodyId}-count`} className="tabular-nums">{draft.body.length.toLocaleString("en-US")} / {draft.limits.body.toLocaleString("en-US")}</p></div>
          {draft.bodyError && <p id={`${bodyId}-error`} role="alert" className="text-xs text-destructive">{draft.bodyError}</p>}
        </div>
        <fieldset className="min-w-0 space-y-3" disabled={locked}>
          <legend className="mb-3 text-xs font-semibold">Include evidence</legend>
          <div className="flex flex-wrap gap-x-4 gap-y-3">{includes.map(option => <label key={option.key} className="flex items-start gap-2 text-xs leading-5 has-disabled:text-muted-foreground">
            <input type="checkbox" className="mt-0.5 size-4 shrink-0 accent-primary" checked={draft.include[option.key] && draft.includeAvailable[option.key]} disabled={!draft.includeAvailable[option.key]}
              onChange={event => draft.setInclude(option.key, event.target.checked)} />{option.label}
          </label>)}</div>
          {draft.bodyEdited && <div className="space-y-1"><p className="text-xs leading-5 text-muted-foreground">Custom text keeps your edits. Evidence switches no longer rewrite it.</p><Button type="button" variant="ghost" size="sm" disabled={locked} onClick={draft.resetDraft}><RotateCcw aria-hidden="true" />Reset to the suggested text</Button></div>}
        </fieldset>
        {draft.needsAudienceConfirmation ? <div className="rounded-lg border border-amber-300/50 bg-amber-50 p-3.5 dark:border-amber-800 dark:bg-amber-950/40">
          <label htmlFor={confirmId} className="flex items-start gap-2.5 text-xs leading-5 text-amber-900 dark:text-amber-200">
            <input id={confirmId} type="checkbox" className="mt-0.5 size-4 shrink-0 accent-primary" checked={draft.audienceConfirmed} disabled={locked} onChange={event => draft.confirmAudience(event.target.checked)} />
            <span><strong className="mb-1 block font-semibold">This issue will be public</strong>This repository is public. Everyone can read this issue, including the source code and evidence I include.</span>
          </label>
        </div> : <p className="text-xs leading-5 text-muted-foreground">{audience[draft.target.visibility]}</p>}
      </div>}
      {blockedLink && <div className="space-y-2 rounded-lg border p-3"><ExternalLinkFallback url={blockedLink} /></div>}
    </div>
    <div className="flex shrink-0 flex-wrap items-center justify-between gap-3 border-t bg-background px-4 py-3 sm:px-6">
      <p className="flex items-center gap-1.5 text-[11px] text-muted-foreground"><VisibilityIcon aria-hidden="true" className="size-3.5" />{draft.target ? `${draft.target.visibility} repository` : "GitHub issue"}</p>
      <div className="ml-auto flex flex-wrap items-center gap-2">
        {draft.phase !== "closed" && <Button type="button" variant="ghost" size="sm" disabled={opening} onClick={draft.close}>{form || draft.phase === "loading-target" ? "Cancel" : "Close"}</Button>}
        {draft.phase === "closed" && <Button type="button" onClick={draft.start}><CircleDot aria-hidden="true" />Open issue</Button>}
        {draft.phase === "target-failed" && <Button type="button" variant="outline" onClick={draft.reloadTarget}>Try again</Button>}
        {draft.phase === "stale" && <Button type="button" variant="outline" onClick={draft.reloadTarget}>Continue</Button>}
        {form && draft.phase !== "stale" && <Button type="button" disabled={!draft.canSubmit} onClick={draft.submit}>
          {opening ? <LoaderCircle aria-hidden="true" className="animate-spin motion-reduce:animate-none" /> : <CircleDot aria-hidden="true" />}{opening ? "Opening..." : "Open issue"}
        </Button>}
      </div>
    </div>
  </section>
}
