import { DraftGuard } from "@epic/web-ui/chrome/leave-guard"
import { useToolRead } from "@epic/web-ui/tool-read"
import { useEffect, useRef, useState, type FormEvent } from "react"
import { Badge } from "@epic/web-ui/components/badge"
import { Button } from "@epic/web-ui/components/button"
import { Card, CardContent, CardHeader, CardTitle } from "@epic/web-ui/components/card"
import { Input } from "@epic/web-ui/components/input"
import { Textarea } from "@epic/web-ui/components/textarea"
import { editableSettingsValues, settingsValidationError } from "./settings-values"
import type { SettingsPageDefinition, SettingsValues, WorkspaceSettingsGateway } from "../../lib/workspace-gateway"

type Gateway = Pick<WorkspaceSettingsGateway, "getSettingsPage" | "saveSettingsPage">

function settingsChanged(page: SettingsPageDefinition, original: SettingsValues | undefined, values: SettingsValues) {
  return original !== undefined && JSON.stringify(editableSettingsValues(page, values)) !== JSON.stringify(editableSettingsValues(page, original))
}

export function SettingsPageForm({ page, gateway, onSavingChange }: { page: SettingsPageDefinition; gateway: Gateway; onSavingChange: (saving: boolean) => void }) {
  const [{ original, values }, setForm] = useState<{ original?: SettingsValues; values: SettingsValues }>({ values: {} })
  const [error, setError] = useState<string>()
  const [saved, setSaved] = useState(false)
  const [saving, setSaving] = useState(false)
  const saveRequest = useRef<AbortController | null>(null)
  const initial = useToolRead(["settings_page_get", page.id], signal => gateway.getSettingsPage(page.id, signal))
  useEffect(() => {
    const loaded = initial.data
    if (!loaded) return
    setForm(current => ({
      original: loaded,
      values: settingsChanged(page, current.original, current.values) ? current.values : loaded,
    }))
  }, [initial.data, page])
  useEffect(() => {
    setSaving(false)
    return () => {
      saveRequest.current?.abort()
      saveRequest.current = null
      onSavingChange(false)
    }
  }, [onSavingChange])
  const validation = settingsValidationError(page, values)
  const changed = settingsChanged(page, original, values)
  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (saveRequest.current || !changed || validation) return
    const controller = new AbortController()
    saveRequest.current = controller
    setSaving(true); onSavingChange(true); setError(undefined); setSaved(false)
    try {
      const result = await gateway.saveSettingsPage(page.id, editableSettingsValues(page, values), controller.signal)
      if (!controller.signal.aborted) {
        initial.update(result)
        setForm({ original: result, values: result })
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
  if (!original) return initial.error ? <div className="space-y-3"><p role="alert">{initial.error.message}</p><Button variant="outline" onClick={initial.reload}>Try again</Button></div> : <p role="status">Loading settings...</p>
  return <Card><CardHeader><CardTitle>{page.title}</CardTitle></CardHeader><CardContent>
    <DraftGuard label="Settings" dirty={Boolean(changed)} />
    <form onSubmit={save} className="space-y-6">
      {page.fields.map(field => {
        const id = page.id + "-" + field.id
        const value = values[field.id]
        if (field.readOnly) return <div key={field.id} className="flex items-center justify-between gap-4"><span className="text-sm font-medium">{field.label}</span><Badge variant="outline">{typeof value === "boolean" ? value ? "Configured" : "Not configured" : String(value ?? "")}</Badge></div>
        const update = (value: string | boolean) => {
          setForm(previous => ({ ...previous, values: { ...previous.values, [field.id]: value } }))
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
      <div className="flex items-center gap-3"><Button type="submit" disabled={saving || !changed || !!validation} className="bg-action text-action-foreground hover:bg-action/90">{saving ? "Saving..." : "Save settings"}</Button>{saved && <p role="status" className="text-sm text-muted-foreground">Settings saved.</p>}</div>
    </form>
  </CardContent></Card>
}
