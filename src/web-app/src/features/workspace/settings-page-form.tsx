import { DraftMarker } from "@epic/web-ui/chrome/leave-guard"
import type { WorkspaceIdentity } from "../../contracts/epic-module.ts"
import { useDraft, type Scope } from "@epic/web-ui/scope"
import { useToolRead } from "@epic/web-features/tool-read"
import { useEffect, useLayoutEffect, useRef, useState, type FormEvent } from "react"
import { FolderOpen } from "lucide-react"
import { Badge } from "@epic/web-ui/components/badge"
import { Button } from "@epic/web-ui/components/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@epic/web-ui/components/card"
import { Dialog } from "@epic/web-ui/components/dialog"
import { Input } from "@epic/web-ui/components/input"
import { Textarea } from "@epic/web-ui/components/textarea"
import { FolderPicker, type BrowseFolders } from "./folder-picker"
import { settingsDraft, settingsDraftKey, workspaceSettingsDraftKey } from "./settings-draft"
import { editableSettingsValues, settingsValidationError, settingsValueLength } from "./settings-values"
import type { SettingsPageDefinition, SettingsValues, WorkspaceSettingsGateway } from "./workspace-contracts"

type Gateway = Pick<WorkspaceSettingsGateway, "getSettingsPage" | "saveSettingsPage">
type Owner = Pick<WorkspaceIdentity, "id" | "name">

function folderStatusVariant(value: unknown) {
  switch (value) {
    case "Ready": return "default"
    case "Missing": return "secondary"
    case "Invalid": return "destructive"
    default: return "outline"
  }
}

interface SettingsFormProps {
  page: SettingsPageDefinition
  gateway: Gateway
  /** Lists folders for a field with the folder editor. */
  browseFolders: BrowseFolders
  onSavingChange: (saving: boolean) => void
}

interface DraftSite {
  /** The scope that holds the edited values, so they outlive the form. */
  scope: Scope
  /** The page that shows the form. A page link out of it asks about the draft. */
  href: string
}

/**
 * The form of a page that belongs to this Epic installation.
 * The launch scope holds its draft: Back, another settings page and a workspace change keep it.
 */
export function InstallationSettingsForm({ scope, href, ...form }: SettingsFormProps & DraftSite) {
  const draft = useDraft(scope, settingsDraftKey(form.page.id), settingsDraft(form.page, href))
  return <SettingsForm {...form} draft={draft} />
}

/**
 * The form of a page that belongs to one workspace. It reads and saves the values of that workspace.
 * The workspace scope holds its draft: Back and another settings page keep it, and a workspace change ends it.
 */
export function WorkspaceSettingsForm({ workspace, scope, href, ...form }: SettingsFormProps & DraftSite & { workspace: Owner }) {
  const draft = useDraft(scope, workspaceSettingsDraftKey(workspace.id, form.page.id), settingsDraft(form.page, href))
  return <SettingsForm {...form} workspace={workspace} draft={draft} />
}

function SettingsForm({ page, workspace, draft: [values, setValues, draft], gateway, browseFolders, onSavingChange }: SettingsFormProps & {
  /** The workspace that owns the values. A page of the installation has none. */
  workspace?: Owner
  draft: ReturnType<typeof useDraft<SettingsValues | undefined>>
}) {
  const workspaceId = workspace?.id
  const [error, setError] = useState<string>()
  const [saved, setSaved] = useState(false)
  const [saving, setSaving] = useState(false)
  /** The folder field that the folder picker fills. */
  const [picking, setPicking] = useState<string>()
  const saveRequest = useRef<AbortController | null>(null)
  const initial = useToolRead(["settings_page_get", page.id, workspaceId], signal => gateway.getSettingsPage(page.id, workspaceId, signal))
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
  const canRepair = !changed && page.id === "workspace.folder" && initial.data?.state === "Missing"
  const ready = initial.status === "ready" && initial.data !== undefined
  function update(field: string, value: string | boolean) {
    setValues(current => ({ ...current, [field]: value }))
    setSaved(false)
  }
  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (saveRequest.current || !ready || !values || (!changed && !canRepair) || validation) return
    const controller = new AbortController()
    saveRequest.current = controller
    setSaving(true); onSavingChange(true); setError(undefined); setSaved(false)
    try {
      const result = await gateway.saveSettingsPage(page.id, editableSettingsValues(page, values), workspaceId, controller.signal)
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
  return <Card><CardHeader><CardTitle>{page.title}</CardTitle>
    {workspace && <CardDescription>These settings belong to the workspace {workspace.name}.</CardDescription>}
  </CardHeader><CardContent>
    <DraftMarker label={page.title} dirty={changed} />
    {/* The picker is outside the form: its address bar is a form of its own, and its submit must not save the settings. */}
    <Dialog open={picking !== undefined} onOpenChange={open => { if (!open) setPicking(undefined) }}>
      <form onSubmit={save} className="space-y-6">
        {page.fields.map(field => {
          const id = page.id + "-" + field.id
          const value = values[field.id]
          if (field.readOnly) {
            const variant = page.id === "workspace.folder" && field.id === "state" ? folderStatusVariant(value) : "outline"
            return <div key={field.id} className="flex items-center justify-between gap-4">
              <span className="text-sm font-medium">{field.label}</span>
              <Badge variant={variant}>{typeof value === "boolean" ? value ? "Configured" : "Not configured" : String(value ?? "")}</Badge>
            </div>
          }
          if (field.editor === "toggle") return <div key={field.id} className="flex items-center gap-3">
            <input id={id} type="checkbox" className="size-4 accent-action" checked={value === true} disabled={saving} onChange={event => update(field.id, event.target.checked)} />
            <label className="text-sm font-medium" htmlFor={id}>{field.label}</label>
          </div>
          const length = field.maximumLength != null && <p className="text-xs text-muted-foreground">{settingsValueLength(field, value)} / {field.maximumLength} characters</p>
          if (field.editor === "folder") return <div key={field.id} className="grid gap-2">
            <label className="text-sm font-medium" htmlFor={id}>{field.label}</label>
            <div className="flex min-w-0 gap-2">
              <Input id={id} type="text" className="min-w-0 flex-1" autoComplete="off" spellCheck={false} aria-describedby={id + "-help"}
                value={String(value ?? "")} disabled={saving} onChange={event => update(field.id, event.target.value)} />
              <Button type="button" variant="outline" aria-haspopup="dialog" disabled={saving} onClick={() => setPicking(field.id)}><FolderOpen aria-hidden="true" /> Browse</Button>
            </div>
            <p id={id + "-help"} className="text-xs text-muted-foreground">A folder on the computer that runs Epic. Keep the path short: what Epic stores below it makes it longer.</p>
          </div>
          return <div key={field.id} className="grid gap-2">
            <label className="text-sm font-medium" htmlFor={id}>{field.label}</label>
            {field.editor === "multiline" ? <Textarea id={id} className="min-h-40 resize-y" value={String(value ?? "")} maxLength={field.maximumLength ?? undefined} disabled={saving} onChange={event => update(field.id, event.target.value)} />
              : <Input id={id} type="url" value={String(value ?? "")} disabled={saving} onChange={event => update(field.id, event.target.value)} />}
            {length}
          </div>
        })}
        {(error || validation) && <p role="alert" className="text-sm text-destructive">{error || validation}</p>}
        {!ready && (initial.error
          ? <div className="space-y-3"><p role="alert">{initial.error.message}</p><Button type="button" variant="outline" onClick={initial.reload}>Try again</Button></div>
          : <p role="status" className="text-sm text-muted-foreground">Refreshing settings...</p>)}
        <div className="flex items-center gap-3"><Button type="submit" disabled={saving || !ready || (!changed && !canRepair) || !!validation} className="bg-action text-action-foreground hover:bg-action/90">{saving ? "Saving..." : canRepair ? "Repair workspace folder" : "Save settings"}</Button>{saved && <p role="status" className="text-sm text-muted-foreground">Settings saved.</p>}</div>
      </form>
      {picking !== undefined && <FolderPicker title="Select folder" browseFolders={browseFolders}
        onSelect={path => { update(picking, path); setPicking(undefined) }} />}
    </Dialog>
  </CardContent></Card>
}
