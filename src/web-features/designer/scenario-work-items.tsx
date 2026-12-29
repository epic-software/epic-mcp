import { Fragment, useId, useRef, useState, type FormEvent } from "react"
import { ProviderLink } from "@epic/web-ui/components/provider-link"
import { externalHttpUrl } from "@epic/web-ui/links"
import { Button } from "@epic/web-ui/components/button"
import { Input } from "@epic/web-ui/components/input"
import { Label } from "@epic/web-ui/components/label"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@epic/web-ui/components/select"
import { errorMessage } from "../errors.ts"
import { useHostCapabilities, useWrites } from "../host.tsx"
import { createWriteAttempt, type WriteAttempt } from "../write.ts"
import { useAbsence } from "./absence.ts"
import { useDesignerData } from "./designer-read.ts"
import type { DesignerGateway } from "./gateway.ts"
import type { WorkItem, WorkItemReference } from "./payloads.ts"
import { showsWorkItems, type ScenarioScope, type WorkItemProviderRead } from "./scenario-model.ts"

function WorkItemLink({ item }: { item: WorkItem }) {
  const { openLink } = useHostCapabilities()
  const url = externalHttpUrl(item.url)
  if (!url) return item.displayKey
  return <ProviderLink url={url} title={item.title} inline openLink={openLink}>
    {item.displayKey}
  </ProviderLink>
}

export function ReferencedWorkItems({ references }: { references?: WorkItemReference[] }) {
  const items = (references ?? []).flatMap(reference => reference.item ? [{ id: reference.referenceId, item: reference.item }] : [])
  if (!items.length) return null

  return <div className="wrap-anywhere text-sm text-muted-foreground">
    Referenced work-items:{" "}
    {items.map(({ id, item }, index) => <Fragment key={id}>
      {index > 0 && ", "}
      <WorkItemLink item={item} />
    </Fragment>)}
  </div>
}

export function useScenarioWorkItems(gateway: DesignerGateway, scope: ScenarioScope, scenarioId: string, providers: WorkItemProviderRead, opened: boolean) {
  const args = { ...scope, scenarioId }
  const absent = useAbsence(gateway).workItems
  const workItems = absent ? undefined : gateway.workItems
  // A workspace without a work-item provider has no work items to show, so nothing is read for it.
  const available = workItems !== undefined && showsWorkItems(providers)
  const [result, setResult] = useDesignerData(["workItems", args], signal => workItems!.list(args, { signal }), { enabled: opened && available })
  const connections = providers?.data?.connections ?? []
  const [selectedConnection, setSelectedConnection] = useState("")
  const providerConnectionId = selectedConnection || (connections.length === 1 ? connections[0].id : "")
  const [locator, setLocator] = useState("")
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState("")
  const inFlight = useRef(false)
  // Each item that is linked or unlinked is an edit of its own.
  const attempts = useRef(new Map<string, WriteAttempt>())

  function attemptFor(edit: string) {
    const attempt = attempts.current.get(edit) ?? createWriteAttempt()
    attempts.current.set(edit, attempt)
    return attempt
  }

  async function save(change: () => Promise<void>, fallback: string) {
    if (inFlight.current) return
    inFlight.current = true
    setSaving(true)
    setError("")
    try {
      await change()
    } catch (failure) {
      setError(errorMessage(failure, fallback))
    } finally {
      inFlight.current = false
      setSaving(false)
    }
  }

  async function link(event: FormEvent) {
    event.preventDefault()
    if (!workItems || !result?.data || !providerConnectionId || !locator.trim()) return
    const previous = result.data.references
    await save(async () => {
      const reference = await attemptFor(JSON.stringify([providerConnectionId, locator]))
        .send({ ...args, providerConnectionId, locator }, request => workItems.link(request))
      setLocator("")
      if (previous.some(row => row.referenceId === reference.referenceId)) {
        setResult(current => ({ data: { references: (current?.data?.references ?? previous)
          .map(row => row.referenceId === reference.referenceId ? reference : row) } }))
        return
      }

      // Only the service can place a new row among references with unavailable metadata.
      try {
        setResult({ data: await workItems.list(args) })
      } catch {
        setError("Work item linked. Refresh Designer to reload the list.")
      }
    }, "Could not link the work item.")
  }

  async function unlink(referenceId: string) {
    if (!workItems || !result?.data) return
    const previous = result.data.references
    await save(async () => {
      await attemptFor(referenceId).send({ ...args, referenceId }, request => workItems.unlink(request))
      setResult(current => ({ data: { references: (current?.data?.references ?? previous).filter(item => item.referenceId !== referenceId) } }))
    }, "Could not remove the work-item link.")
  }

  return { shown: absent !== undefined || available, absent, result, providers, connections, providerConnectionId, setSelectedConnection, locator, setLocator, saving, error, link, unlink }
}

export function ScenarioWorkItems({ workItems }: { workItems: ReturnType<typeof useScenarioWorkItems> }) {
  const may = useWrites("designer")
  const { absent, result, providers, connections, providerConnectionId, setSelectedConnection, locator, setLocator, saving, error, link, unlink } = workItems
  const inputId = useId()

  if (absent) return <p className="text-sm text-muted-foreground">{absent}</p>
  if (!result) return <p role="status" className="text-sm text-muted-foreground">Loading work items…</p>
  if (result.error !== undefined) return <p role="alert" className="text-sm text-destructive">{result.error}</p>

  return <div className="space-y-4">
    {result.data.references.length > 0 ? <ul className="divide-y rounded-lg border bg-card">
      {result.data.references.map(reference => <li key={reference.referenceId} className="flex flex-wrap items-start justify-between gap-2 px-4 py-3 text-sm">
        <div className="min-w-0 flex-1 basis-40 space-y-1">
          {reference.item ? <>
            <WorkItemLink item={reference.item} />
            <span className="ms-2 wrap-anywhere text-muted-foreground">{reference.item.organization}</span>
            <p className="wrap-anywhere">{reference.item.title}</p>
          </> : <p className="text-muted-foreground">Work item unavailable</p>}
        </div>
        {may("unlinkWorkItem") && <Button type="button" size="sm" variant="outline" disabled={saving}
          aria-label={reference.item ? `Unlink ${reference.item.displayKey} from ${reference.item.organization}` : "Unlink unavailable work item"}
          onClick={() => void unlink(reference.referenceId)}>Unlink</Button>}
      </li>)}
    </ul> : <p className="text-sm text-muted-foreground">No work items linked to this scenario.</p>}
    {providers?.error && <p role="alert" className="text-sm text-destructive">{providers.error}</p>}
    {connections.length > 0 && may("linkWorkItem") && <form onSubmit={link} className="flex flex-wrap items-end gap-3">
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
      <Button variant="contrast" size="sm" type="submit" disabled={saving || !providerConnectionId || !locator.trim()}>Link work item</Button>
    </form>}
    {error && <p role="alert" className="text-sm text-destructive">{error}</p>}
  </div>
}
