import { useContext, useLayoutEffect, useMemo, useRef, useState } from "react"
import { Backlog, useBacklogCatalog, type BacklogLocation, type BacklogNavigation, type BacklogRecordLocation } from "@epic/web-features/backlog"
import { HostCapabilitiesProvider, type HostCapabilities } from "@epic/web-features/host"
import { useModelContextReporter } from "@epic/web-ui/components/model-context"
import { href, route } from "@epic/web-ui/router"
import { page, type EpicFeature, type PageContext } from "../../contracts/epic-module.ts"
import { RegisterViewPicker } from "../../lib/view-picker"
import { mcpBacklogGateway } from "./gateway"

const home = route("backlog", "")

export const backlogFeature: EpicFeature = {
  view: "backlog", title: "Backlog", home: href(home, {}), requires: "connected",
  pages: [page(home, { nav: { label: "Milestones", href: href(home, {}), order: 10 } },
    (_, context) => <BacklogPage context={context} />)],
}

function BacklogPage({ context }: { context: PageContext }) {
  const { active, services: { bridge }, workspace, requestedWorkspaceId } = context
  const gateway = useMemo(() => mcpBacklogGateway(bridge), [bridge])
  const catalog = useBacklogCatalog(gateway)
  const workspaces = catalog.data?.workspaces
  const [picked, setPicked] = useState<{ id: string; preferred?: string }>()
  const preferred = workspace?.id ?? requestedWorkspaceId
  const current = workspaces?.find(w => w.id === (picked?.preferred === preferred ? picked?.id ?? preferred : preferred))
    ?? ((!picked || picked.preferred !== preferred) ? workspaces?.[0] : undefined)
  // The widget has no address for a record, so the open one lives here.
  const [opened, setOpened] = useState<BacklogRecordLocation>()
  const register = useContext(RegisterViewPicker)
  const latest = useRef(context)
  useLayoutEffect(() => { latest.current = context })
  useLayoutEffect(() => {
    if (!active || !register) return
    register({
      usesSharedWorkspace: false,
      navigation: workspaces?.length ? { current, workspaces, onSelect: id => {
        if (id === current?.id) return
        latest.current.leavePage(() => {
          setPicked({ id, preferred })
          setOpened(undefined)
        })
      } } : undefined,
    })
    return () => register(undefined)
  }, [register, active, workspaces, current, preferred])

  // The plan a person opened in each workspace, for as long as the page lives.
  const [plans, setPlans] = useState<Record<string, string>>({})
  const backlogId = current && plans[current.id]
  const record = opened?.workspaceId === current?.id && opened?.backlogId === backlogId ? opened?.record : undefined
  const location: BacklogLocation = current ? { workspaceId: current.id, backlogId, record } : {}
  const open = (to: BacklogRecordLocation) => {
    setPlans(previous => ({ ...previous, [to.workspaceId]: to.backlogId }))
    setOpened(to)
  }
  const navigation: BacklogNavigation = {
    openBacklog: to => context.leavePage(() => open(to)),
    openCreatedBacklog: open,
    openRecord: open,
    hold: context.holdWorkspaceSelection,
  }
  const reporter = useModelContextReporter()
  const host = useMemo<HostCapabilities>(() => ({ reportOpen: reporter?.set }), [reporter])
  return <HostCapabilitiesProvider value={host}>
    <Backlog gateway={gateway} catalog={catalog} location={location} navigation={navigation} />
  </HostCapabilitiesProvider>
}
