import { useRef, useState, type FormEvent } from "react"
import { ArrowDown, ArrowUp, Plus, Trash2 } from "lucide-react"

import { Alert, AlertDescription } from "@epic/web-ui/components/alert"
import { Button } from "@epic/web-ui/components/button"
import { Input } from "@epic/web-ui/components/input"
import { Label } from "@epic/web-ui/components/label"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@epic/web-ui/components/select"
import { Textarea } from "@epic/web-ui/components/textarea"

import { dossierDraftForSave, makeMainPage, newPage, pageParentOptions, removeDossierPage, siblingPosition, type DossierDraft, type DossierEntry, type PageLinkDraft } from "./dossier-model.ts"
import { refused } from "../write.ts"
import { MarkdownTextarea } from "./markdown-textarea.tsx"
import type { IndexDocument } from "./navigation.ts"

type ClaimEmbed = PageLinkDraft["page"]["embeds"][number]
export type DossierReloadResult = "loaded" | "absent" | "unchanged" | { loadSaved: () => Promise<void> }

export function DossierEditor({ initial, focusPageId, documents, sourcesAvailable = true, allowed = true, mayUpload = true, onSave, onSaved, onCancel, onReload }: {
  initial: DossierDraft
  focusPageId?: string
  documents: IndexDocument[]
  sourcesAvailable?: boolean
  /** Whether the person may still save. A right can end while an edit is open. */
  allowed?: boolean
  /** Whether the person can add a document to the index. */
  mayUpload?: boolean
  onSave: (draft: DossierDraft) => Promise<DossierEntry>
  onSaved: (receipt: DossierEntry) => void
  onCancel: () => void
  onReload?: (attempt: DossierDraft) => Promise<DossierReloadResult>
}) {
  const [title, setTitle] = useState(initial.title)
  const [description, setDescription] = useState(initial.description)
  const [executiveSummary, setExecutiveSummary] = useState(initial.executiveSummary)
  const [pages, setPages] = useState<PageLinkDraft[]>([{ page: initial.mainPage }, ...initial.subpages])
  const [sourceIds, setSourceIds] = useState(initial.sourceIds)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState("")
  const [receipt, setReceipt] = useState<DossierEntry>()
  const attempt = useRef<DossierDraft>(null)
  const [unconfirmed, setUnconfirmed] = useState(false)
  const [concurrent, setConcurrent] = useState<Extract<DossierReloadResult, object>>()
  const pinIdentities = useRef({ keys: new WeakMap<ClaimEmbed, number>(), next: 0 })

  function pinKey(embed: ClaimEmbed) {
    const identities = pinIdentities.current
    const key = identities.keys.get(embed)
    if (key !== undefined) return key
    const assigned = identities.next++
    identities.keys.set(embed, assigned)
    return assigned
  }

  function withOffset(embed: ClaimEmbed, offset: number): ClaimEmbed {
    if (embed.offset === offset) return embed
    const updated = { ...embed, offset }
    pinIdentities.current.keys.set(updated, pinKey(embed))
    return updated
  }

  function editPage(position: number, update: (value: PageLinkDraft) => PageLinkDraft) {
    setPages((current) => current.map((value, index) => index === position ? update(value) : value))
  }

  function movePage(position: number, step: -1 | 1) {
    setPages((current) => {
      const destination = siblingPosition(current, position, step)
      if (destination < 0) return current
      const next = [...current]
      next[position] = current[destination]
      next[destination] = current[position]
      return next
    })
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (saving || receipt || !allowed) return
    if (!executiveSummary.trim()) {
      setError("An executive summary is required.")
      return
    }
    attempt.current ??= {
      ...dossierDraftForSave({ ...initial, title, description, executiveSummary }, pages, sourceIds),
      revisionId: crypto.randomUUID(),
    }
    setError("")
    setConcurrent(undefined)
    setSaving(true)
    let saved: DossierEntry
    try {
      saved = await onSave(attempt.current)
    } catch (failure) {
      const reason = failure instanceof Error ? failure.message : "Could not save the dossier."
      if (refused(failure) && !unconfirmed) {
        attempt.current = null
        setError(reason)
      } else {
        setUnconfirmed(true)
        setError("Dossier save could not be confirmed. " + reason)
      }
      return
    } finally {
      setSaving(false)
    }
    setReceipt(saved)
    onSaved(saved)
  }

  async function reload() {
    if (!onReload || !attempt.current || saving) return
    setSaving(true)
    setConcurrent(undefined)
    try {
      const result = await onReload(attempt.current)
      if (result === "absent" || result === "unchanged") {
        attempt.current = null
        setUnconfirmed(false)
        setError(result === "absent" ? "No saved dossier was found. Review the draft and submit it again."
          : "The saved dossier is still at the original revision. Your draft is ready to edit and submit again.")
      } else if (typeof result === "object") {
        setError("")
        setConcurrent(result)
      }
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : "Could not reload the saved dossier.")
    } finally { setSaving(false) }
  }

  async function discardAndReload() {
    if (!concurrent || saving) return
    setSaving(true)
    setError("")
    try {
      await concurrent.loadSaved()
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : "Could not reload the saved dossier.")
    } finally { setSaving(false) }
  }

  if (receipt) return <div role="status" className="space-y-3">
    <p>Dossier saved.</p>
    <Button type="button" onClick={onCancel}>Return to dossiers</Button>
  </div>

  return <form className="space-y-5" onSubmit={submit}>
    <h1 className="text-xl leading-[1.1] font-semibold tracking-[-0.045em]">{focusPageId ? "Create page" : initial.expectedRevisionId ? "Edit dossier" : "Create dossier"}</h1>
    <fieldset disabled={saving || unconfirmed} className="min-w-0 space-y-5">
      <div className="space-y-2">
        <Label htmlFor="dossier-title">Dossier title</Label>
        <Input id="dossier-title" value={title} onChange={(event) => setTitle(event.target.value)} required />
      </div>
      <div className="space-y-2">
        <Label htmlFor="dossier-description">Description (optional)</Label>
        <Textarea id="dossier-description" value={description} onChange={(event) => setDescription(event.target.value)} />
      </div>
      <div className="space-y-2">
        <Label htmlFor="dossier-summary">Executive summary</Label>
        <MarkdownTextarea id="dossier-summary" value={executiveSummary} onValueChange={setExecutiveSummary} required />
      </div>
      {pages.map(({ page, parentPageId }, position) => <section key={page.id} className="min-w-0 space-y-3 rounded-lg border bg-card p-4">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 className="text-lg font-semibold tracking-tight">{position === 0 ? "Main page" : "Subpage " + position}</h2>
          {position > 0 && <div className="flex flex-wrap gap-1">
            <Button type="button" variant="outline" size="sm" onClick={() => setPages((current) => makeMainPage(current, position))}>Make main page</Button>
            <Button type="button" variant="ghost" size="icon-sm" aria-label="Move subpage up" disabled={siblingPosition(pages, position, -1) < 0}
              onClick={() => movePage(position, -1)}><ArrowUp aria-hidden /></Button>
            <Button type="button" variant="ghost" size="icon-sm" aria-label="Move subpage down" disabled={siblingPosition(pages, position, 1) < 0}
              onClick={() => movePage(position, 1)}><ArrowDown aria-hidden /></Button>
            <Button type="button" variant="ghost" size="icon-sm" aria-label="Remove subpage"
              onClick={() => setPages((current) => removeDossierPage(current, position))}><Trash2 aria-hidden /></Button>
          </div>}
        </div>
        <div className="space-y-2">
          <Label htmlFor={page.id + "-title"}>Page title</Label>
          <Input id={page.id + "-title"} autoFocus={page.id === focusPageId} value={page.title} onChange={(event) => {
            const title = event.target.value
            editPage(position, (value) => ({ ...value, page: { ...value.page, title } }))
          }} required />
        </div>
        {position > 0 && <div className="space-y-2">
          <Label htmlFor={page.id + "-parent"}>Parent page</Label>
          <Select value={parentPageId ?? "main"} onValueChange={(parent) =>
            editPage(position, (value) => ({ ...value, parentPageId: parent === "main" ? null : parent }))}>
            <SelectTrigger id={page.id + "-parent"} className="w-full"><SelectValue /></SelectTrigger>
            <SelectContent>
              <SelectItem value="main">Top level under Topics</SelectItem>
              {pageParentOptions(pages, page.id).map(({ page: parent }) =>
                <SelectItem key={parent.id} value={parent.id}>{parent.title || "Untitled page"}</SelectItem>)}
            </SelectContent>
          </Select>
        </div>}
        <div className="space-y-2">
          <Label htmlFor={page.id + "-markdown"}>Markdown</Label>
          <MarkdownTextarea id={page.id + "-markdown"} className="min-h-32 font-mono" value={page.markdown}
            pins={page.embeds.map(embed => ({ key: pinKey(embed), offset: embed.offset }))}
            onValueChange={(markdown, offsets) => editPage(position, value => ({ ...value, page: {
              ...value.page, markdown, embeds: value.page.embeds.map((embed, index) => withOffset(embed, offsets[index])),
            } }))} />
          {page.embeds.length > 0 && <details className="space-y-2 rounded-md border p-3">
            <summary className="cursor-pointer text-sm font-medium">Pinned claims</summary>
            <p className="text-xs text-muted-foreground">Claims follow the Markdown as you edit. You can also adjust their insertion offsets, which start at 0.</p>
            {page.embeds.map((embed, embedIndex) => <div key={pinKey(embed)} className="flex flex-wrap items-end gap-2">
              <p className="min-w-0 flex-1 basis-48 wrap-anywhere text-sm">{initial.statements.find((claim) => claim.revisionId === embed.statementRevisionId)?.markdown}</p>
              <div className="space-y-1">
                <Label htmlFor={page.id + "-offset-" + embedIndex}>Offset</Label>
                <Input id={page.id + "-offset-" + embedIndex} type="number" min={0} max={page.markdown.length} value={embed.offset}
                  className="w-24" onChange={(event) => {
                    const offset = Number(event.target.value)
                    editPage(position, (value) => ({ ...value, page: {
                      ...value.page, embeds: value.page.embeds.map((claim, index) => index === embedIndex ? withOffset(claim, offset) : claim),
                    } }))
                  }} required />
              </div>
              <Button type="button" variant="ghost" size="icon-sm" aria-label="Remove pinned claim" onClick={() =>
                editPage(position, (value) => ({ ...value, page: {
                  ...value.page, embeds: value.page.embeds.filter((_, index) => index !== embedIndex),
                } }))}><Trash2 aria-hidden /></Button>
            </div>)}
          </details>}
        </div>
      </section>)}
      <Button type="button" variant="outline" size="sm"
        onClick={() => setPages((current) => [...current, { page: newPage() }])}><Plus aria-hidden />Add subpage</Button>
      <section className="space-y-2" aria-labelledby="dossier-source-heading">
        <h2 id="dossier-source-heading" className="text-lg font-semibold tracking-tight">Attach sources</h2>
        {sourcesAvailable && documents.length === 0 && <p className="text-sm text-muted-foreground">
          {mayUpload ? "Upload Markdown in Sources to attach it here." : "This index has no documents to attach."}
        </p>}
        {documents.map((document) => <label key={document.id} className="flex items-start gap-2 rounded-md border bg-card px-3 py-2 text-sm font-medium">
          <input type="checkbox" className="mt-0.5 size-4 shrink-0 accent-primary" checked={sourceIds.includes(document.id)}
            onChange={(event) => {
              const checked = event.target.checked
              setSourceIds((current) => checked ? [...current, document.id] : current.filter((id) => id !== document.id))
            }} />
          <span className="min-w-0 wrap-anywhere">{document.originalFileName}</span>
        </label>)}
      </section>
    </fieldset>
    {error && <Alert variant="destructive" role="alert"><AlertDescription>{error}</AlertDescription></Alert>}
    {concurrent && <Alert role="alert">
      <AlertDescription>A different dossier revision is now saved. You can keep this draft or replace it with the saved revision.</AlertDescription>
      <div className="flex flex-wrap gap-2">
        <Button type="button" variant="outline" disabled={saving} onClick={() => setConcurrent(undefined)}>Keep my draft</Button>
        <Button type="button" variant="outline" disabled={saving} onClick={() => void discardAndReload()}>Discard draft and load saved revision</Button>
      </div>
    </Alert>}
    {!allowed && <p role="status" className="text-sm">You can no longer save here. Copy what you need before you close.</p>}
    <div className="flex flex-wrap gap-2">
      <Button variant="contrast" type="submit" disabled={saving || !allowed}>{saving ? "Saving…" : unconfirmed ? "Retry exact save" : "Save dossier"}</Button>
      {unconfirmed && onReload && <Button type="button" variant="outline" disabled={saving} onClick={() => void reload()}>Reload saved dossier</Button>}
      <Button type="button" variant="outline" onClick={onCancel} disabled={saving || unconfirmed}>Cancel</Button>
    </div>
  </form>
}
