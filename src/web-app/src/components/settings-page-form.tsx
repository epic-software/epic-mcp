import { useEffect, useEffectEvent, useRef, useState, type FormEvent } from "react"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card"
import { Input } from "@/components/ui/input"
import { Textarea } from "@/components/ui/textarea"
import { editableSettingsValues, settingsValidationError } from "@/lib/settings-values"
import type { SettingsPageDefinition, SettingsValues, WorkspaceGateway } from "@/lib/workspace-gateway"

type Gateway = Pick<WorkspaceGateway, "getSettingsPage" | "saveSettingsPage">
export function SettingsPageForm({ page, gateway, onSavingChange }: { page: SettingsPageDefinition; gateway: Gateway; onSavingChange: (saving: boolean) => void }) {
  const [original, setOriginal] = useState<SettingsValues>()
  const [values, setValues] = useState<SettingsValues>({})
  const [readError, setReadError] = useState<string>()
  const [saveError, setSaveError] = useState<string>()
  const [ready, setReady] = useState(false)
  const [saved, setSaved] = useState(false)
  const [saving, setSaving] = useState(false)
  const [attempt, setAttempt] = useState(0)
  const saveRequest = useRef<AbortController | null>(null)
  const readRequest = useRef<AbortController | null>(null)
  const acceptRead = useEffectEvent((value: SettingsValues) => {
    if (saveRequest.current) return
    const next = { ...value }
    if (original) {
      const baseline = editableSettingsValues(page, original)
      const edited = editableSettingsValues(page, values)
      for (const id of Object.keys(edited)) {
        if (edited[id] !== baseline[id]) next[id] = values[id]
      }
    }
    setOriginal(value)
    setValues(next)
    setReady(true)
  })
  // biome-ignore lint/correctness/useExhaustiveDependencies(attempt): Retry reloads values for the same settings page.
  useEffect(() => {
    setReady(false)
    if (saving) return
    const controller = new AbortController()
    readRequest.current = controller
    setReadError(undefined)
    void gateway.getSettingsPage(page.id, controller.signal).then(value => {
      if (!controller.signal.aborted) acceptRead(value)
    }).catch(failure => { if (!controller.signal.aborted) setReadError(failure instanceof Error ? failure.message : "Could not load settings.") })
    return () => controller.abort()
  }, [gateway, page.id, attempt, saving])
  const validation = settingsValidationError(page, values)
  const changed = original && JSON.stringify(editableSettingsValues(page, values)) !== JSON.stringify(editableSettingsValues(page, original))
  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (saveRequest.current || !ready || readRequest.current?.signal.aborted || !changed || validation) return
    readRequest.current?.abort()
    const controller = new AbortController()
    saveRequest.current = controller
    setSaving(true); onSavingChange(true); setSaveError(undefined); setSaved(false)
    try {
      const result = await gateway.saveSettingsPage(page.id, editableSettingsValues(page, values), controller.signal)
      if (!controller.signal.aborted) { setOriginal(result); setValues(result); setSaved(true) }
    } catch (failure) {
      if (!controller.signal.aborted) setSaveError(failure instanceof Error ? failure.message : "Could not save settings.")
    } finally {
      saveRequest.current = null
      setSaving(false); onSavingChange(false)
    }
  }
  const retry = readError && <div className="space-y-3"><p role="alert">{readError}</p><Button variant="outline" onClick={() => setAttempt(value => value + 1)}>Try again</Button></div>
  if (!original) return retry || <p role="status">Loading settings...</p>
  return <Card><CardHeader><CardTitle>{page.title}</CardTitle></CardHeader><CardContent>
    <form onSubmit={save} className="space-y-6">
      {page.fields.map(field => {
        const id = page.id + "-" + field.id
        const value = values[field.id]
        if (field.readOnly) return <div key={field.id} className="flex items-center justify-between gap-4"><span className="text-sm font-medium">{field.label}</span><Badge variant="outline">{typeof value === "boolean" ? value ? "Configured" : "Not configured" : String(value ?? "")}</Badge></div>
        const update = (value: string | boolean) => { setValues(previous => ({ ...previous, [field.id]: value })); setSaved(false) }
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
      {retry}
      {(saveError || validation) && <p role="alert" className="text-sm text-destructive">{saveError || validation}</p>}
      <div className="flex items-center gap-3"><Button type="submit" disabled={saving || !ready || !changed || !!validation} className="bg-action text-action-foreground hover:bg-action/90">{saving ? "Saving..." : "Save settings"}</Button>{saved && <p role="status" className="text-sm text-muted-foreground">Settings saved.</p>}</div>
    </form>
  </CardContent></Card>
}
