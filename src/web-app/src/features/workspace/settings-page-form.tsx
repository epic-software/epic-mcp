import { DraftMarker } from "@epic/web-ui/chrome/leave-guard"
import { useDraft, type Scope } from "@epic/web-ui/scope"
import { useToolRead } from "@epic/web-ui/tool-read"
import { useEffect, useLayoutEffect, useRef, useState, type FormEvent } from "react"
import { Badge } from "@epic/web-ui/components/badge"
import { Button } from "@epic/web-ui/components/button"
import { Card, CardContent, CardHeader, CardTitle } from "@epic/web-ui/components/card"
import { Input } from "@epic/web-ui/components/input"
import { Textarea } from "@epic/web-ui/components/textarea"
import { settingsDraft, settingsDraftKey } from "./settings-draft"
import { editableSettingsValues, settingsValidationError } from "./settings-values"
import type { SettingsPageDefinition, WorkspaceSettingsGateway } from "./workspace-contracts"

type Gateway = Pick<WorkspaceSettingsGateway, "getSettingsPage" | "saveSettingsPage">

export function SettingsPageForm({ page, scope, href, gateway, onSavingChange }: {
  page: SettingsPageDefinition
  /** The launch scope. */
  scope: Scope
  /** The page that shows this form. A page link out of it asks about the draft. */
  href: string
  gateway: Gateway
  onSavingChange: (saving: boolean) => void
}) {
  // The scope holds the edited values, so they outlive this form: Back, another settings page and a workspace change keep them.
  const [values, setValues, draft] = useDraft(scope, settingsDraftKey(page.id), settingsDraft(page, href))
  const [error, setError] = useState<string>()
  const [saved, setSaved] = useState(false)
  const [saving, setSaving] = useState(false)
  const saveRequest = useRef<AbortController | null>(null)
  const initial = useToolRead(["settings_page_get", page.id], signal => gateway.getSettingsPage(page.id, signal))
  // The baseline follows what Epic returned, before paint. Edited values stay; untouched values follow.
  useLayoutEffect(() => {
    if (initial.data) draft.rebase(initial.data)
  }, [initial.data, draft])
  useEffect(() => {
    setSaving(false)
    return () => {
      saveRequest.current?.abort()
      saveRequest.current = null
      onSavingChange(false)
    }
  }, [onSavingChange])
  const validation = values && settingsValidationError(page, values)
  const changed = draft.dirty()
  const ready = initial.status === "ready" && initial.data !== undefined
  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (saveRequest.current || !ready || !values || !changed || validation) return
    const controller = new AbortController()
    saveRequest.current = controller
    setSaving(true); onSavingChange(true); setError(undefined); setSaved(false)
    try {
      const result = await gateway.saveSettingsPage(page.id, editableSettingsValues(page, values), controller.signal)
      if (!controller.signal.aborted) {
        initial.update(result)
        // What Epic saved is the new baseline, and the draft is done.
        draft.rebase(result)
        draft.clear()
        setSaved(true)
      }
    } catch (failure) {
      if (!controller.signal.aborted) setError(failure instanceof Error ? failure.message : "Could not save settings.")
    } finally {
      if (saveRequest.current === controller) {
        saveRequest.current = null
        setSaving(false)
        onSavingChange(false)
      }
    }
  }
  // A draft shows at once after a remount. Without one the form waits for the read, so it never offers stale values to edit.
  if (!values || (!initial.data && !changed)) return initial.error ? <div className="space-y-3"><p role="alert">{initial.error.message}</p><Button variant="outline" onClick={initial.reload}>Try again</Button></div> : <p role="status">Loading settings...</p>
  return <Card><CardHeader><CardTitle>{page.title}</CardTitle></CardHeader><CardContent>
    <DraftMarker label={page.title} dirty={changed} />
    <form onSubmit={save} className="space-y-6">
      {page.fields.map(field => {
        const id = page.id + "-" + field.id
        const value = values[field.id]
        if (field.readOnly) return <div key={field.id} className="flex items-center justify-between gap-4"><span className="text-sm font-medium">{field.label}</span><Badge variant="outline">{typeof value === "boolean" ? value ? "Configured" : "Not configured" : String(value ?? "")}</Badge></div>
        const update = (value: string | boolean) => {
          setValues(current => ({ ...current, [field.id]: value }))
          setSaved(false)
        }
        if (field.editor === "toggle") return <div key={field.id} className="flex items-center gap-3">
          <input id={id} type="checkbox" className="size-4 accent-action" checked={value === true} disabled={saving} onChange={event => update(event.target.checked)} />
          <label className="text-sm font-medium" htmlFor={id}>{field.label}</label>
        </div>
        return <div key={field.id} className="grid gap-2">
          <label className="text-sm font-medium" htmlFor={id}>{field.label}</label>
          {field.editor === "multiline" ? <Textarea id={id} className="min-h-40 resize-y" value={String(value ?? "")} maxLength={field.maximumLength ?? undefined} disabled={saving} onChange={event => update(event.target.value)} />
            : <Input id={id} type="url" value={String(value ?? "")} disabled={saving} onChange={event => update(event.target.value)} />}
          {field.maximumLength != null && <p className="text-xs text-muted-foreground">{String(value ?? "").length} / {field.maximumLength} characters</p>}
        </div>
      })}
      {(error || validation) && <p role="alert" className="text-sm text-destructive">{error || validation}</p>}
      {!ready && (initial.error
        ? <div className="space-y-3"><p role="alert">{initial.error.message}</p><Button type="button" variant="outline" onClick={initial.reload}>Try again</Button></div>
        : <p role="status" className="text-sm text-muted-foreground">Refreshing settings...</p>)}
      <div className="flex items-center gap-3"><Button type="submit" disabled={saving || !ready || !changed || !!validation} className="bg-action text-action-foreground hover:bg-action/90">{saving ? "Saving..." : "Save settings"}</Button>{saved && <p role="status" className="text-sm text-muted-foreground">Settings saved.</p>}</div>
    </form>
  </CardContent></Card>
}
