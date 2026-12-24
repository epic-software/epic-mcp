import { useContext, useLayoutEffect, useMemo, useRef, useState } from "react"
import { RefreshCw } from "lucide-react"
import { Page } from "@epic/web-ui/chrome/page"
import { Button } from "@epic/web-ui/components/button"
import { useModelContext } from "@epic/web-ui/components/model-context"
import { page, type EpicFeature, type PageContext } from "../../contracts/epic-module.ts"
import { href, route } from "@epic/web-ui/router"
import { useToolRead } from "../../tools/tool-read.ts"
import { RegisterViewPicker } from "../../lib/view-picker"
import { backlogGateway, backlogStorage as storage, type View } from "./gateway"
import { Planner } from "./planner"
import { loadBacklogFonts } from "./typography"

const home = route("backlog", "")

export const backlogFeature: EpicFeature = {
  view: "backlog", title: "Backlog", home: href(home, {}), requires: "connected",
  pages: [page(home, { nav: { label: "Milestones", href: href(home, {}), order: 10 } },
    (_, context) => <Backlog context={context} />)],
}

function Backlog({ context }: { context: PageContext }) {
  useLayoutEffect(loadBacklogFonts, [])
  const { active, services: { bridge }, workspace, requestedWorkspaceId } = context
  const gateway = useMemo(() => backlogGateway(bridge), [bridge])
  const catalog = useToolRead(["backlog_catalog", storage], gateway.catalog)
  const workspaces = catalog.data?.data.workspaces
  const [picked, setPicked] = useState<{ id: string; preferred?: string }>()
  const preferred = workspace?.id ?? requestedWorkspaceId
  const current = workspaces?.find(w => w.id === (picked?.preferred === preferred ? picked?.id ?? preferred : preferred))
    ?? ((!picked || picked.preferred !== preferred) ? workspaces?.[0] : undefined)
  const register = useContext(RegisterViewPicker)
  const latest = useRef(context)
  useLayoutEffect(() => { latest.current = context })
  useLayoutEffect(() => {
    if (!active || !register) return
    register({
      usesSharedWorkspace: false,
      navigation: workspaces?.length ? { current, workspaces, onSelect: id => {
        if (id === current?.id) return
        latest.current.leavePage(() => setPicked({ id, preferred }))
      } } : undefined,
    })
    return () => register(undefined)
  }, [register, active, workspaces, current, preferred])

  // Keep the breadcrumb mounted while a different plan loads, without retaining its predecessor's records.
  const [selections, setSelections] = useState<Record<string, { id: string; choices: View["backlogs"] }>>({})
  const selection = current && selections[current.id]
  const backlogId = selection?.id ?? current?.id
  const read = useToolRead(current ? ["backlog_read", storage, current.id, backlogId] : null,
    signal => gateway.read(current!.id, signal, backlogId))
  const choices = read.data?.backlogs ?? selection?.choices ?? []
  const activePlan = choices.find(b => b.id === backlogId)
  function select(id: string) {
    if (!current || id === backlogId) return
    setSelections(previous => ({ ...previous, [current.id]: { id, choices } }))
  }
  const picker = activePlan && { label: "backlog", current: activePlan, options: choices,
    onSelect: (id: string) => context.leavePage(() => select(id)) }
  useModelContext("page", current && activePlan ? { items: [{ kind: "backlog", title: activePlan.name,
    ids: { workspaceId: current.id, backlogId: activePlan.id, storage } }] } : undefined)
  const error = catalog.error ?? read.error
  const loading = catalog.status === "loading" || read.status === "loading"
  const destination = "Connected · " + (catalog.data?.host ?? "Epic host")
  return <Page title="Backlog" crumbs={[{ title: "Backlog", picker }]} actions={<Button variant="ghost" size="icon-sm" aria-label="Refresh backlog"
    disabled={loading} onClick={() => { catalog.reload(); read.reload() }}><RefreshCw aria-hidden className={loading ? "animate-spin" : ""} /></Button>}>
    <div className="backlog-type mx-auto w-full max-w-[1272px] space-y-4 p-4 sm:p-6">
      {error ? <div role="alert" className="space-y-3 rounded-xl border p-6 text-sm">
        <h2 className="font-semibold">Milestones unavailable</h2>
        <p>{error.message}</p><Button variant="outline" onClick={catalog.error ? catalog.reload : read.reload}>Retry</Button>
      </div> : current && read.data ? <Planner key={current.id + "/" + backlogId} data={read.data}
        destination={destination + " · " + current.name} select={select}
        pending={loading} save={(edit, retry) => context.holdWorkspaceSelection(gateway.save(current.id, edit, retry))}
        reload={read.reload} /> : <p role="status" className="rounded-xl border p-8 text-center text-sm text-muted-foreground">
        {!workspaces || current ? "Loading backlog…" : workspaces.length ? "Select an available workspace above."
          : "No shared workspaces are available for this account."}
      </p>}
    </div>
  </Page>
}
