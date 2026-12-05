import { useEffect, useState } from "react"
import { Button } from "@/components/ui/button"
import { SettingsPageForm } from "@/components/settings-page-form"
import type { SettingsPageDefinition, WorkspaceGateway } from "@/lib/workspace-gateway"

export function SettingsPage({ gateway }: { gateway: Pick<WorkspaceGateway, "listSettingsPages" | "getSettingsPage" | "saveSettingsPage"> }) {
  const [pages, setPages] = useState<SettingsPageDefinition[]>()
  const [selected, setSelected] = useState("")
  const [error, setError] = useState<string>()
  const [attempt, setAttempt] = useState(0)
  const [saving, setSaving] = useState(false)
  // biome-ignore lint/correctness/useExhaustiveDependencies(attempt): Retry rediscovers the settings pages.
  useEffect(() => {
    const controller = new AbortController()
    setError(undefined)
    setPages(undefined)
    setSaving(false)
    gateway.listSettingsPages(controller.signal).then(value => {
      if (controller.signal.aborted) return
      setPages(value)
      setSelected(current => value.some(page => page.id === current) ? current : value[0]?.id ?? "")
    }).catch(failure => { if (!controller.signal.aborted) setError(failure instanceof Error ? failure.message : "Could not discover settings pages.") })
    return () => controller.abort()
  }, [gateway, attempt])
  const page = pages?.find(value => value.id === selected)
  return <section className="mx-auto w-full max-w-4xl space-y-6 px-4 py-8 sm:px-6">
    <header><h1 className="text-2xl font-semibold tracking-tight">Settings</h1><p className="mt-2 text-sm text-muted-foreground">Preferences for your enabled modules and connectors.</p></header>
    {error ? <div className="space-y-3"><p role="alert" className="text-sm text-destructive">{error}</p><Button variant="outline" onClick={() => setAttempt(value => value + 1)}>Try again</Button></div>
      : !pages ? <p role="status" className="text-sm text-muted-foreground">Loading settings pages...</p>
      : pages.length === 0 ? <p className="text-sm text-muted-foreground">No settings pages are available for the selected modules.</p>
      : <><label className="grid max-w-sm gap-2 text-sm font-medium">Settings page
        <select aria-label="Settings page" className="h-10 rounded-md border bg-background px-3" value={selected} disabled={saving} onChange={event => setSelected(event.target.value)}>
          {pages.map(value => <option key={value.id} value={value.id}>{value.title}</option>)}
        </select></label>
        {page && <SettingsPageForm key={page.id} page={page} gateway={gateway} onSavingChange={setSaving} />}</>}
  </section>
}
