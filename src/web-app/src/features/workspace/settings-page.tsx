import type { WorkspaceIdentity } from "../../contracts/epic-module.ts"
import type { Scope } from "@epic/web-ui/scope"
import { useToolRead } from "@epic/web-features/tool-read"
import { useState } from "react"
import { ArrowLeft } from "lucide-react"
import { Button } from "@epic/web-ui/components/button"
import type { BrowseFolders } from "./folder-picker"
import { draftedSettingsPage } from "./settings-draft"
import { InstallationSettingsForm, WorkspaceSettingsForm } from "./settings-page-form"
import type { WorkspaceSettingsGateway } from "./workspace-contracts"

export function SettingsPage({ scopes, workspace, withoutWorkspace, href, gateway, browseFolders, onBack }: {
  /**
   * The scope of a page decides where its draft lives. A page of the installation belongs to no workspace: the launch scope holds its draft.
   * A page of a workspace belongs to the selected one: the workspace scope holds its draft, and a workspace change ends it.
   */
  scopes: { launch: Scope; workspace: Scope }
  /** The selected workspace. A page of the workspace scope reads and saves its values. */
  workspace?: Pick<WorkspaceIdentity, "id" | "name">
  /** What a page of the workspace scope says while no workspace is selected. */
  withoutWorkspace: string
  href: string
  gateway: Pick<WorkspaceSettingsGateway, "listSettingsPages" | "getSettingsPage" | "saveSettingsPage">
  browseFolders: BrowseFolders
  /** Returns to the page that Settings was opened from. */
  onBack: () => void
}) {
  // A return to Settings opens on the page that holds a draft.
  const [requested, setSelected] = useState(() => draftedSettingsPage(scopes, workspace?.id) ?? "")
  const [saving, setSaving] = useState(false)
  const { data: pages, error, reload } = useToolRead(["settings_pages_list"], signal => gateway.listSettingsPages(signal))
  const selected = pages?.some(page => page.id === requested) ? requested : pages?.[0]?.id ?? ""
  const page = pages?.find(value => value.id === selected)
  const form = { href, gateway, browseFolders, onSavingChange: setSaving }
  return <section className="mx-auto w-full max-w-4xl space-y-6 px-4 py-8 sm:px-6">
    <header>
      <Button variant="ghost" size="sm" className="mb-4 -ml-2" onClick={onBack}><ArrowLeft aria-hidden="true" /> Back</Button>
      <h1 className="text-2xl leading-[1.1] font-semibold tracking-[-0.045em]">Settings</h1><p className="mt-2 text-sm text-muted-foreground">Preferences for your enabled modules and connectors.</p>
    </header>
    {error ? <div className="space-y-3"><p role="alert" className="text-sm text-destructive">{error.message}</p><Button variant="outline" onClick={reload}>Try again</Button></div>
      : !pages ? <p role="status" className="text-sm text-muted-foreground">Loading settings pages...</p>
      : pages.length === 0 ? <p className="text-sm text-muted-foreground">No settings pages are available for the selected modules.</p>
      : <><label className="grid max-w-sm gap-2 text-sm font-medium">Settings page
        <select aria-label="Settings page" className="h-10 rounded-lg border border-input bg-background focus-visible:outline-2 focus-visible:outline-ring px-3" value={selected} disabled={saving} onChange={event => setSelected(event.target.value)}>
          {pages.map(value => <option key={value.id} value={value.id}>{value.title}</option>)}
        </select></label>
        {page && (page.scope !== "workspace" ? <InstallationSettingsForm key={page.id} page={page} scope={scopes.launch} {...form} />
          // The form belongs to one workspace, so another workspace gets a form of its own.
          : workspace ? <WorkspaceSettingsForm key={workspace.id + ":" + page.id} page={page} workspace={workspace} scope={scopes.workspace} {...form} />
          : <p role="status" className="text-sm text-muted-foreground">{withoutWorkspace}</p>)}</>}
  </section>
}
