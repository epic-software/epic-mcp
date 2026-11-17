import { useId, useState } from "react"
import { ExternalLinkFallback } from "@epic/web-ui/components/external-link-fallback"
import { Markdown } from "@epic/web-ui/components/markdown"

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

const includes: readonly { key: FindingIssueInclude; label: string }[] = [
  { key: "code", label: "Related source code" },
  { key: "reproduction", label: "Reproduction steps" },
  { key: "documentation", label: "Documentation references" },
]

/**
 * Placeholder view of the "open issue" section: plain markup on the draft, so the flow works end to end.
 * It holds no rules: every decision comes from the draft. The layout replaces this markup and keeps the props.
 */
export function FindingQuickviewIssue({ draft, openLink }: {
  draft: FindingIssueDraft
  openLink: (url: string) => Promise<void>
}) {
  const headingId = useId()
  const titleId = useId()
  const bodyId = useId()
  const confirmId = useId()
  const [preview, setPreview] = useState(false)
  const [blockedLink, setBlockedLink] = useState<string | null>(null)
  const locked = draft.phase === "opening"
  const form = draft.phase === "drafting" || draft.phase === "rejected" || draft.phase === "opening" || draft.phase === "stale"

  async function open(url: string) {
    setBlockedLink(null)
    try { await openLink(url) } catch { setBlockedLink(url) }
  }

  return <section aria-labelledby={headingId} className="space-y-3 border-t pt-4">
    <h3 id={headingId} className="text-sm font-semibold">GitHub issue</h3>
    {draft.warning && <p role="alert" className="text-xs text-destructive">{draft.warning}</p>}

    {draft.phase === "closed" && <Button type="button" variant="outline" onClick={draft.start}>Open issue</Button>}

    {draft.phase === "loading-target" && <>
      <p role="status" className="text-xs text-muted-foreground">Reading the repository...</p>
      <Button type="button" variant="ghost" onClick={draft.close}>Cancel</Button>
    </>}

    {draft.phase === "target-failed" && <>
      <p role="alert" className="text-xs text-destructive">{draft.message}</p>
      <Button type="button" variant="outline" onClick={draft.reloadTarget}>Try again</Button>
      <Button type="button" variant="ghost" onClick={draft.close}>Close</Button>
    </>}

    {draft.phase === "unavailable" && <>
      <p role="status" className="text-xs text-muted-foreground">{draft.message}</p>
      <Button type="button" variant="ghost" onClick={draft.close}>Close</Button>
    </>}

    {(draft.phase === "exists" || draft.phase === "opened") && draft.issue && <>
      <p role="status" className="text-xs text-muted-foreground">{draft.phase === "opened" ? "Issue opened." : "This Finding has an issue."}</p>
      <Button type="button" variant="link" onClick={() => void open(draft.issue!.webUrl)}>Issue #{draft.issue.number}</Button>
      {draft.phase === "opened" && <Button type="button" variant="ghost" onClick={draft.close}>Close</Button>}
    </>}

    {draft.phase === "uncertain" && <>
      <p role="alert" className="text-xs text-destructive">{draft.message}</p>
      {draft.target && <Button type="button" variant="outline" onClick={() => void open(draft.target!.webUrl)}>Open repository</Button>}
      <Button type="button" variant="ghost" onClick={draft.close}>Close</Button>
    </>}

    {form && draft.target && <div className="space-y-3">
      <p className="text-xs">
        Repository: <strong>{draft.target.repositoryName}</strong> ({draft.target.visibility}). {audience[draft.target.visibility]}
      </p>
      {(draft.phase === "rejected" || draft.phase === "stale") && draft.message && <p role="alert" className="text-xs text-destructive">{draft.message}</p>}
      {draft.phase === "stale" && <Button type="button" variant="outline" onClick={draft.reloadTarget}>Continue</Button>}

      <div className="space-y-1">
        <Label htmlFor={titleId}>Title</Label>
        <Input id={titleId} value={draft.title} disabled={locked || draft.phase === "stale"} onChange={event => draft.setTitle(event.target.value)}
          aria-invalid={Boolean(draft.titleError)} aria-describedby={`${titleId}-count`} />
        <p id={`${titleId}-count`} className="text-xs text-muted-foreground">{draft.title.length} of {draft.limits.title}</p>
        {draft.titleError && <p role="alert" className="text-xs text-destructive">{draft.titleError}</p>}
      </div>

      <div className="space-y-1">
        <div className="flex items-center justify-between">
          <Label htmlFor={bodyId}>Text</Label>
          <Button type="button" variant="ghost" size="sm" onClick={() => setPreview(value => !value)}>{preview ? "Edit" : "Preview"}</Button>
        </div>
        {preview
          ? <div aria-label="Issue text preview" className="rounded border p-3 text-sm"><Markdown markdown={draft.body} emptyMessage="No text." openLink={openLink} /></div>
          : <Textarea id={bodyId} value={draft.body} disabled={locked || draft.phase === "stale"} onChange={event => draft.setBody(event.target.value)}
              aria-invalid={Boolean(draft.bodyError)} aria-describedby={`${bodyId}-count`} className="min-h-40" />}
        <p id={`${bodyId}-count`} className="text-xs text-muted-foreground">{draft.body.length} of {draft.limits.body}</p>
        {draft.bodyError && <p role="alert" className="text-xs text-destructive">{draft.bodyError}</p>}
      </div>

      <fieldset className="space-y-1" disabled={locked || draft.phase === "stale"}>
        <legend className="text-xs font-semibold">Include</legend>
        {includes.map(option => <label key={option.key} className="flex items-center gap-2 text-xs">
          <input type="checkbox" checked={draft.include[option.key] && draft.includeAvailable[option.key]} disabled={!draft.includeAvailable[option.key]}
            onChange={event => draft.setInclude(option.key, event.target.checked)} />
          {option.label}
        </label>)}
        {draft.bodyEdited && <Button type="button" variant="ghost" size="sm" onClick={draft.resetDraft}>Reset to the suggested text</Button>}
      </fieldset>

      {draft.needsAudienceConfirmation && <label htmlFor={confirmId} className="flex items-center gap-2 text-xs">
        <input id={confirmId} type="checkbox" checked={draft.audienceConfirmed} disabled={locked} onChange={event => draft.confirmAudience(event.target.checked)} />
        This repository is public. Everyone can read this issue.
      </label>}

      <div className="flex gap-2">
        {draft.phase !== "stale" && <Button type="button" disabled={!draft.canSubmit} onClick={draft.submit}>{locked ? "Opening..." : "Open issue"}</Button>}
        <Button type="button" variant="ghost" disabled={locked} onClick={draft.close}>Cancel</Button>
      </div>
    </div>}

    {blockedLink && <ExternalLinkFallback url={blockedLink} />}
  </section>
}
