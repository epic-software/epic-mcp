import { useState } from "react"
import { RefreshCw } from "lucide-react"
import { Page } from "@epic/web-ui/chrome/page"
import { Button } from "@epic/web-ui/components/button"
import { retryHelps } from "../errors.ts"
import { useOpenItems } from "../host.tsx"
import { useToolRead } from "../tool-read.ts"
import type { BacklogGateway } from "./gateway.ts"
import { backlogStorage as storage, type View } from "./payloads.ts"
import { Planner } from "./planner.tsx"
import type { BacklogRecord } from "./rows.ts"
import { saveMutation } from "./save.ts"

/**
 * Where the reader is. It is plain data, so a shell can keep it in memory or in an address. Another location drops an open edit, so
 * a shell whose location also changes without the view, as on Back, asks first with `usePageDrafts` of the shared UI.
 */
export interface BacklogLocation {
  /** The ID under which the gateway of the shell addresses the workspace. Without it no workspace is selected. */
  workspaceId?: string
  /** The open plan. Without it the workspace opens with its own first plan, whose ID only the answer tells. */
  backlogId?: string
  /** The record whose details lie open over the plan. Without it only the plan shows. */
  record?: BacklogRecord
}

/** One plan of one workspace, by name. */
export type BacklogPlanLocation = Required<Pick<BacklogLocation, "workspaceId" | "backlogId">>
/** The same, with or without an open record. */
export type BacklogRecordLocation = BacklogPlanLocation & Pick<BacklogLocation, "record">

/** What the view asks of the shell. The shell answers by passing another location. */
export interface BacklogNavigation {
  /** The person chose another plan. The shell may ask about unsaved input before it goes there. */
  openBacklog(to: BacklogPlanLocation): void
  /** The person created this plan here. Its dialog holds no unsaved input any more. */
  openCreatedBacklog(to: BacklogPlanLocation): void
  /**
   * The person opened a record, followed a link to another one, or closed it: then `to` has no record. The view has already
   * asked about its own unsaved input, so the shell goes there without asking again. Naming the plan here does not read it again.
   */
  openRecord(to: BacklogRecordLocation): void
  /** Keeps the shell at this location until the save settles. */
  hold?<T>(save: Promise<T>): Promise<T>
}

/** The workspaces to choose from. The shell reads them first, because the choice of a workspace is a location. */
export function useBacklogCatalog(gateway: BacklogGateway) {
  return useToolRead(["backlog", "catalog"], signal => gateway.catalog({ signal }))
}

export function Backlog({ gateway, catalog, location, navigation }: {
  gateway: BacklogGateway
  catalog: ReturnType<typeof useBacklogCatalog>
  location: BacklogLocation
  navigation: BacklogNavigation
}) {
  const workspaces = catalog.data?.workspaces
  const current = workspaces?.find(w => w.id === location.workspaceId)

  // A workspace that opened without the name of its plan keeps its answer when openRecord names that plan.
  const [first, setFirst] = useState<BacklogPlanLocation>()
  const named = first && first.workspaceId === current?.id && first.backlogId === location.backlogId ? undefined : location.backlogId
  const read = useToolRead(current ? ["backlog", "read", current.id, named] : null,
    signal => gateway.read({ workspaceId: current!.id, backlogId: location.backlogId }, { signal }))
  // Keep the breadcrumb mounted while a different plan loads, without retaining its predecessor's records.
  const [known, setKnown] = useState<Record<string, View["backlogs"]>>({})
  const backlogId = location.backlogId ?? read.data?.backlogId
  const choices = read.data?.backlogs ?? (current && known[current.id]) ?? []
  const activePlan = choices.find(b => b.id === backlogId)
  function select(id: string, open: (to: BacklogPlanLocation) => void) {
    if (!current || id === backlogId) return
    setKnown(previous => ({ ...previous, [current.id]: choices }))
    open({ workspaceId: current.id, backlogId: id })
  }
  function openRecord(record?: BacklogRecord) {
    if (!current || !backlogId) return
    const plan = { workspaceId: current.id, backlogId }
    if (!location.backlogId) setFirst(plan)
    navigation.openRecord({ ...plan, record })
  }
  const picker = activePlan && { label: "backlog", current: activePlan, options: choices,
    onSelect: (id: string) => select(id, navigation.openBacklog) }
  useOpenItems("page", current && activePlan ? { items: [{ kind: "backlog", title: activePlan.name,
    ids: { workspaceId: current.id, backlogId: activePlan.id, storage } }] } : undefined)
  const error = catalog.error ?? read.error
  const loading = catalog.status === "loading" || read.status === "loading"
  const destination = "Connected · " + (catalog.data?.host ?? "Epic host")
  return <Page title="Backlog" crumbs={[{ title: "Backlog", picker }]} actions={<Button variant="ghost" size="icon-sm" aria-label="Refresh backlog"
    disabled={loading} onClick={() => { catalog.reload(); read.reload() }}><RefreshCw aria-hidden className={loading ? "animate-spin" : ""} /></Button>}>
    <div className="mx-auto w-full max-w-[1272px] space-y-4 p-4 sm:p-6">
      {error ? <div role="alert" className="space-y-3 rounded-xl border p-6 text-sm">
        <h2 className="text-lg font-semibold tracking-tight">Milestones unavailable</h2>
        <p>{error.message}</p>
        {retryHelps(error) && <Button variant="outline" onClick={catalog.error ? catalog.reload : read.reload}>Retry</Button>}
      </div> : current && read.data ? <Planner key={current.id + "/" + backlogId} data={read.data}
        destination={destination + " · " + current.name} select={id => select(id, navigation.openCreatedBacklog)}
        record={location.record} openRecord={openRecord} pending={loading} readsWordingFirst={!gateway.idempotentRequirementSave} save={(edit, retry) => {
          const save = saveMutation(gateway, current.id, edit, retry)
          return navigation.hold?.(save) ?? save
        }}
        reload={read.reload} /> : <p role="status" className="rounded-xl border p-8 text-center text-sm text-muted-foreground">
        {!workspaces || current ? "Loading backlog…" : workspaces.length ? "Select an available workspace above."
          : "No shared workspaces are available for this account."}
      </p>}
    </div>
  </Page>
}
