import { useToolRead } from "@epic/web-ui/tool-read"
import { useState } from "react"
import { Button } from "@epic/web-ui/components/button"
import { SettingsPageForm } from "./settings-page-form"
import type { WorkspaceSettingsGateway } from "../../lib/workspace-gateway"

export function SettingsPage({ gateway }: { gateway: Pick<WorkspaceSettingsGateway, "listSettingsPages" | "getSettingsPage" | "saveSettingsPage"> }) {
  const [requested, setSelected] = useState("")
  const [saving, setSaving] = useState(false)
  const { data: pages, error, reload } = useToolRead(["settings_pages_list"], signal => gateway.listSettingsPages(signal))
  const selected = pages?.some(page => page.id === requested) ? requested : pages?.[0]?.id ?? ""
  const page = pages?.find(value => value.id === selected)
  return <section className="mx-auto w-full max-w-4xl space-y-6 px-4 py-8 sm:px-6">
    <header><h1 className="text-2xl font-semibold tracking-tight">Settings</h1><p className="mt-2 text-sm text-muted-foreground">Preferences for your enabled modules and connectors.</p></header>
    {error ? <div className="space-y-3"><p role="alert" className="text-sm text-destructive">{error.message}</p><Button variant="outline" onClick={reload}>Try again</Button></div>
      : !pages ? <p role="status" className="text-sm text-muted-foreground">Loading settings pages...</p>
      : pages.length === 0 ? <p className="text-sm text-muted-foreground">No settings pages are available for the selected modules.</p>
      : <><label className="grid max-w-sm gap-2 text-sm font-medium">Settings page
        <select aria-label="Settings page" className="h-10 rounded-md border bg-background px-3" value={selected} disabled={saving} onChange={event => setSelected(event.target.value)}>
          {pages.map(value => <option key={value.id} value={value.id}>{value.title}</option>)}
        </select></label>
        {page && <SettingsPageForm key={page.id} page={page} gateway={gateway} onSavingChange={setSaving} />}</>}
  </section>
}
