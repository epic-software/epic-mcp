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
import { OriginNote, RecordedNote, useOrigins } from "./recorded.tsx"
import { showsWorkItems, type ScenarioScope, type WorkItemProviderRead } from "./scenario-model.ts"

function WorkItemLink({ item }: { item: WorkItem }) {
  const { openLink } = useHostCapabilities()
  const url = externalHttpUrl(item.url)
  if (!url) return item.displayKey
  return <ProviderLink url={url} title={item.title} inline openLink={openLink}>
    {item.displayKey}
  </ProviderLink>
}

/** `readAtProvider` is false for a server that reaches no provider. Whatever it answers was recorded, also without the word of the record. */
export function ReferencedWorkItems({ references, readAtProvider }: { references?: WorkItemReference[]; readAtProvider: boolean }) {
  if (!references?.length) return null
  const items = references.flatMap(({ referenceId, item, recorded }) => item ? [{ referenceId, item, recorded }] : [])
  const unread = references.length - items.length

  return <div className="wrap-anywhere text-sm text-muted-foreground">
    Referenced work-items:{" "}
    {items.map(({ referenceId, item, recorded }, index) => <Fragment key={referenceId}>
      {index > 0 && ", "}
      <WorkItemLink item={item} />
      {recorded ? <> <RecordedNote inline act="recorded" by={recorded.recordedBy} at={recorded.recordedAtUtc} /></>
        : !readAtProvider && <span className="text-xs"> (as recorded)</span>}
    </Fragment>)}
    {unread > 0 && <>{items.length > 0 && ", "}{unread} {unread === 1 ? "work item" : "work items"} that could not be loaded</>}
  </div>
}

export function useScenarioWorkItems(gateway: DesignerGateway, scope: ScenarioScope, scenarioId: string, providers: WorkItemProviderRead, opened: boolean) {
  const args = { ...scope, scenarioId }
  const absent = useAbsence(gateway).workItems
  const workItems = absent ? undefined : gateway.workItems
  const reachesProviders = workItems?.providers !== undefined
  // The links are read when the tab opens. Without a provider in the workspace they alone decide whether there is a tab, so they are read at once.
  const linksDecide = reachesProviders && providers?.data?.connections.length === 0
  const [result, setResult] = useDesignerData(["workItems", args], signal => workItems!.list(args, { signal }),
    { enabled: workItems !== undefined && (opened || linksDecide) })
  // The tab stays when a person removes the last link in it.
  const [unlinked, setUnlinked] = useState(false)
  const available = workItems !== undefined && (!reachesProviders || unlinked || showsWorkItems(providers, result))
  const connections = providers?.data?.connections ?? []
  const [selectedConnection, setSelectedConnection] = useState("")
  const providerConnectionId = selectedConnection || (connections.length === 1 ? connections[0].id : "")
  const [locator, setLocator] = useState("")
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState("")
  const [note, setNote] = useState<string>()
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
    setNote(undefined)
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
    const send = workItems?.link
    if (!workItems || !send || !result?.data || !providerConnectionId || !locator.trim()) return
    const previous = result.data.references
    await save(async () => {
      const reference = await attemptFor(JSON.stringify([providerConnectionId, locator]))
        .send({ ...args, providerConnectionId, locator }, request => send(request))
      setLocator("")
      setNote(reference.note)
      // The receipt does not say who linked the item, so a row that shows it is read again.
      if (previous.some(row => row.referenceId === reference.referenceId && !row.recorded)) {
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
      setUnlinked(true)
      setResult(current => ({ data: { references: (current?.data?.references ?? previous).filter(item => item.referenceId !== referenceId) } }))
    }, "Could not remove the work-item link.")
  }

  return { shown: absent !== undefined || available, absent, result, providers, reachesProviders, connections, linkable: workItems?.link !== undefined && connections.length > 0,
    providerConnectionId, setSelectedConnection, locator, setLocator, saving, error, note, link, unlink }
}

export function ScenarioWorkItems({ workItems }: { workItems: ReturnType<typeof useScenarioWorkItems> }) {
  const may = useWrites("designer")
  const origin = useOrigins()?.workItems
  const { absent, result, providers, reachesProviders, connections, linkable, providerConnectionId, setSelectedConnection, locator, setLocator, saving, error, note,
    link, unlink } = workItems
  const inputId = useId()

  if (absent) return <p className="text-sm text-muted-foreground">{absent}</p>
  if (!result) return <p role="status" className="text-sm text-muted-foreground">Loading work items…</p>
  if (result.error !== undefined) return <p role="alert" className="text-sm text-destructive">{result.error}</p>

  return <div className="space-y-4">
    {result.data.references.length > 0 && <OriginNote>{origin}</OriginNote>}
    {result.data.references.length > 0 ? <ul className="divide-y rounded-lg border bg-card">
      {result.data.references.map(reference => <li key={reference.referenceId} className="flex flex-wrap items-start justify-between gap-2 px-4 py-3 text-sm">
        <div className="min-w-0 flex-1 basis-40 space-y-1">
          {reference.item ? <>
            <WorkItemLink item={reference.item} />
            <span className="ms-2 wrap-anywhere text-muted-foreground">{reference.item.organization}</span>
            <p className="wrap-anywhere">{reference.item.title}</p>
          </> : <p className="text-muted-foreground">Work item unavailable</p>}
          {reference.recorded ? <RecordedNote act="Shown as recorded" by={reference.recorded.recordedBy} at={reference.recorded.recordedAtUtc} />
            : reference.item && !reachesProviders && <p className="text-xs text-muted-foreground">Shown as recorded</p>}
        </div>
        {may("unlinkWorkItem") && <Button type="button" size="sm" variant="outline" disabled={saving}
          aria-label={reference.item ? `Unlink ${reference.item.displayKey} from ${reference.item.organization}` : "Unlink unavailable work item"}
          onClick={() => void unlink(reference.referenceId)}>Unlink</Button>}
      </li>)}
    </ul> : <p className="text-sm text-muted-foreground">No work items linked to this scenario.</p>}
    {providers?.error && <p role="alert" className="text-sm text-destructive">{providers.error}</p>}
    {linkable && may("linkWorkItem") && <form onSubmit={link} className="flex flex-wrap items-end gap-3">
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
    {note && <p role="status" className="text-sm text-muted-foreground">{note}</p>}
    {error && <p role="alert" className="text-sm text-destructive">{error}</p>}
  </div>
}
