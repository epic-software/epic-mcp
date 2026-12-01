import { Fragment, useId, useRef, useState, type FormEvent } from "react"
import type { App } from "@modelcontextprotocol/ext-apps"
import { ProviderLink } from "@/components/provider-link"
import { externalHttpUrl } from "@epic/web-ui/links"
import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import { Label } from "@/components/ui/label"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select"
import { openProviderLink } from "@/lib/mcp-workspace-gateway"
import { callDesigner, useDesignerData } from "./designer-gateway"
import type { ScenarioScope } from "./scenario-model"

type WorkItem = { displayKey: string; title: string; url: string; organization: string }
export type WorkItemReference = { referenceId: string; item?: WorkItem | null }
type WorkItemLinks = { references: WorkItemReference[] }
type WorkItemProviders = { connections: { id: string; provider: string; serviceUrl: string }[] }

function WorkItemLink({ app, item }: { app: App; item: WorkItem }) {
  const url = externalHttpUrl(item.url)
  if (!url) return item.displayKey
  return <ProviderLink url={url} title={item.title} inline openLink={value => openProviderLink(app, value)}>
    {item.displayKey}
  </ProviderLink>
}

export function ReferencedWorkItems({ app, references }: { app: App; references?: WorkItemReference[] }) {
  const items = (references ?? []).flatMap(reference => reference.item ? [{ id: reference.referenceId, item: reference.item }] : [])
  if (!items.length) return null

  return <div className="wrap-anywhere text-sm text-muted-foreground">
    Referenced work-items:{" "}
    {items.map(({ id, item }, index) => <Fragment key={id}>
      {index > 0 && ", "}
      <WorkItemLink app={app} item={item} />
    </Fragment>)}
  </div>
}

export function useScenarioWorkItems(app: App, scope: ScenarioScope, scenarioId: string, enabled: boolean) {
  const args = { ...scope, scenarioId }
  const [result, setResult] = useDesignerData<WorkItemLinks>(app, "designer_scenario_work_item_list", args, { enabled })
  const [providers] = useDesignerData<WorkItemProviders>(app, "designer_work_item_provider_list", { workspaceId: scope.workspaceId }, { enabled })
  const connections = providers?.data?.connections ?? []
  const [selectedConnection, setSelectedConnection] = useState("")
  const providerConnectionId = selectedConnection || (connections.length === 1 ? connections[0].id : "")
  const [locator, setLocator] = useState("")
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState("")
  const inFlight = useRef(false)

  async function save(change: () => Promise<void>, fallback: string) {
    if (inFlight.current) return
    inFlight.current = true
    setSaving(true)
    setError("")
    try {
      await change()
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : fallback)
    } finally {
      inFlight.current = false
      setSaving(false)
    }
  }

  async function link(event: FormEvent) {
    event.preventDefault()
    if (!result?.data || !providerConnectionId || !locator.trim()) return
    const previous = result.data.references
    await save(async () => {
      const reference = await callDesigner<WorkItemReference>(app, "designer_scenario_work_item_link", { ...args, providerConnectionId, locator })
      setLocator("")
      if (previous.some(row => row.referenceId === reference.referenceId)) {
        setResult(current => ({ data: { references: (current?.data?.references ?? previous)
          .map(row => row.referenceId === reference.referenceId ? reference : row) } }))
        return
      }

      // Only the service can place a new row among references with unavailable metadata.
      try {
        setResult({ data: await callDesigner<WorkItemLinks>(app, "designer_scenario_work_item_list", args) })
      } catch {
        setError("Work item linked. Refresh Designer to reload the list.")
      }
    }, "Could not link the work item.")
  }

  async function unlink(referenceId: string) {
    if (!result?.data) return
    const previous = result.data.references
    await save(async () => {
      await callDesigner(app, "designer_scenario_work_item_unlink", { ...args, referenceId })
      setResult(current => ({ data: { references: (current?.data?.references ?? previous).filter(item => item.referenceId !== referenceId) } }))
    }, "Could not remove the work-item link.")
  }

  return { result, providers, connections, providerConnectionId, setSelectedConnection, locator, setLocator, saving, error, link, unlink }
}

export function ScenarioWorkItems({ app, workItems }: { app: App; workItems: ReturnType<typeof useScenarioWorkItems> }) {
  const { result, providers, connections, providerConnectionId, setSelectedConnection, locator, setLocator, saving, error, link, unlink } = workItems
  const inputId = useId()

  if (!result) return <p role="status" className="text-sm text-muted-foreground">Loading work items…</p>
  if (result.error !== undefined) return <p role="alert" className="text-sm text-destructive">{result.error}</p>

  return <div className="space-y-4">
    {result.data.references.length > 0 ? <ul className="divide-y rounded-lg border bg-card">
      {result.data.references.map(reference => <li key={reference.referenceId} className="flex flex-wrap items-start justify-between gap-2 px-4 py-3 text-sm">
        <div className="min-w-0 flex-1 basis-40 space-y-1">
          {reference.item ? <>
            <WorkItemLink app={app} item={reference.item} />
            <span className="ms-2 wrap-anywhere text-muted-foreground">{reference.item.organization}</span>
            <p className="wrap-anywhere">{reference.item.title}</p>
          </> : <p className="text-muted-foreground">Work item unavailable</p>}
        </div>
        <Button type="button" size="sm" variant="outline" disabled={saving}
          aria-label={reference.item ? `Unlink ${reference.item.displayKey} from ${reference.item.organization}` : "Unlink unavailable work item"}
          onClick={() => void unlink(reference.referenceId)}>Unlink</Button>
      </li>)}
    </ul> : <p className="text-sm text-muted-foreground">No work items linked to this scenario.</p>}
    {providers?.error && <p role="alert" className="text-sm text-destructive">{providers.error}</p>}
    {providers?.data && connections.length === 0 && <p className="text-sm text-muted-foreground">Connect an Azure DevOps organization to this workspace to link work items.</p>}
    {connections.length > 0 && <form onSubmit={link} className="flex flex-wrap items-end gap-3">
      <div className="min-w-0 max-w-full basis-60 space-y-2">
        <Label htmlFor={`${inputId}-provider`}>Provider connection</Label>
        <Select value={providerConnectionId} onValueChange={setSelectedConnection} disabled={saving}>
          <SelectTrigger id={`${inputId}-provider`} className="w-full min-w-0">
            <SelectValue placeholder="Select a connection" />
          </SelectTrigger>
          <SelectContent position="popper">
            {connections.map(connection => <SelectItem key={connection.id} value={connection.id}>
              {connection.serviceUrl}
            </SelectItem>)}
          </SelectContent>
        </Select>
      </div>
      <div className="min-w-0 max-w-full basis-60 space-y-2">
        <Label htmlFor={inputId}>Work-item ID or URL</Label>
        <Input id={inputId} value={locator} onChange={event => setLocator(event.target.value)} readOnly={saving} />
      </div>
      <Button size="sm" type="submit" disabled={saving || !providerConnectionId || !locator.trim()}>Link work item</Button>
    </form>}
    {error && <p role="alert" className="text-sm text-destructive">{error}</p>}
  </div>
}
