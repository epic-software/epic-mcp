import { createContext, useCallback, useContext, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from "react"
import { createMermaidRenderer } from "@epic/web-ui/diagram-renderer"
import { createIndexGateway } from "./gateway"
import { IndexDiagramRenderer, IndexLinkOpener } from "./index-markdown"
import { IndexApp } from "./index-app"
import { indexHome, indexHref, indexPages } from "./routes"
import { indexWorkspace, type IndexLocation } from "./index-navigation"
import type { EpicFeature, PageContext, WorkspaceIdentity } from "@epic/web-ui/contracts"
import { href, navigateHash } from "@epic/web-ui/router"
import { RegisterViewPicker } from "../../lib/view-picker"

const home = href(indexHome, {})
type IndexScope = {
  requestedWorkspaceId?: string
  heldWorkspaceId?: string
  discoverWorkspace: boolean
  preferredOwner?: string
  fixedOwner: boolean
  unavailable: boolean
  setCatalog: (workspaces: WorkspaceIdentity[]) => void
  setHasDraft: (hasDraft: boolean) => void
  openCreatedOwner: (id: string) => void
}
const IndexWorkspace = createContext<IndexScope | undefined>(undefined)

function IndexWorkspaceScope({ context, children }: { context: PageContext; children: ReactNode }) {
  const register = useContext(RegisterViewPicker)
  const [catalog, setCatalog] = useState<WorkspaceIdentity[]>([])
  const [override, setOverride] = useState<string>()
  const [hasDraft, setHasDraft] = useState(false)
  const [lastSelection, setLastSelection] = useState<{ workspaceId: string; requestedId?: string; discoverWorkspace: boolean }>()
  const { active, workspace: shared, workspaces: sharedCatalog, selectWorkspace, leavePage } = context
  const requested = override ?? shared?.id ?? context.requestedWorkspaceId
  const discoverWorkspace = !context.hasLaunchCatalog
  const candidate = indexWorkspace(catalog, requested, discoverWorkspace)
  // Holding a draft pins the resolved workspace and retains the request that opened its route.
  if (!hasDraft && (lastSelection?.workspaceId !== candidate?.id || (candidate &&
    (lastSelection?.requestedId !== requested || lastSelection?.discoverWorkspace !== discoverWorkspace)))) {
    setLastSelection(candidate && { workspaceId: candidate.id, requestedId: requested, discoverWorkspace })
  }
  const held = hasDraft && lastSelection ? catalog.find(item => item.id === lastSelection.workspaceId) : undefined
  const workspace = held ?? candidate

  const current = useRef({ leavePage, selectWorkspace, shared, sharedCatalog })
  useLayoutEffect(() => { current.current = { leavePage, selectWorkspace, shared, sharedCatalog } })

  const openLocally = useCallback((id?: string) => {
    current.current.leavePage(() => {
      setOverride(id)
      navigateHash(home, true)
    })
  }, [])

  useLayoutEffect(() => {
    if (!active || !register) return
    register({
      usesSharedWorkspace: Boolean(shared && shared.id === workspace?.id),
      navigation: catalog.length ? { current: workspace, workspaces: catalog, onSelect(id) {
        if (id === workspace?.id) return
        const { selectWorkspace, shared, sharedCatalog } = current.current
        const registered = sharedCatalog?.find(item => item.id === id)
        if (id === shared?.id) openLocally()
        else if (registered) void selectWorkspace(registered)
        else openLocally(id)
      } } : undefined,
    })
    return () => register(undefined)
  }, [active, catalog, openLocally, register, shared, workspace])

  const selected = requested !== undefined && requested === workspace?.id
  const restored = !override && context.workspaceSelectionSource === "recent"
  const fixedOwner = Boolean(workspace) && (catalog.length === 1 || (selected && !restored))
  const preferredOwner = fixedOwner || (selected && restored) ? workspace?.id : undefined
  return <IndexWorkspace.Provider value={{
    requestedWorkspaceId: held ? lastSelection?.requestedId : requested, heldWorkspaceId: held?.id,
    discoverWorkspace: held ? lastSelection?.discoverWorkspace ?? discoverWorkspace : discoverWorkspace, preferredOwner, fixedOwner,
    unavailable: context.workspaceUnavailable || (requested !== undefined && !workspace),
    setCatalog, setHasDraft, openCreatedOwner: id => {
      if (id === workspace?.id) { if (id !== shared?.id) setOverride(id) }
      else openLocally(id)
    } }}>{children}</IndexWorkspace.Provider>
}

function IndexPage({ context, route, hash }: { context: PageContext; route: IndexLocation; hash: string }) {
  const scope = useContext(IndexWorkspace)
  const app = context.services.bridge
  const gateway = useMemo(() => createIndexGateway(app), [app])
  const renderDiagram = useMemo(() => createMermaidRenderer(app), [app])
  if (!scope) throw new Error("Index requires a workspace scope.")
  return <IndexDiagramRenderer.Provider value={renderDiagram}>
    <IndexLinkOpener.Provider value={gateway.openExternalLink}>
      <IndexApp gateway={gateway} requestedWorkspaceId={scope.requestedWorkspaceId} heldWorkspaceId={scope.heldWorkspaceId}
        discoverWorkspace={scope.discoverWorkspace}
        preferredOwner={scope.preferredOwner} fixedOwner={scope.fixedOwner}
        workspaceUnavailable={scope.unavailable} onWorkspaces={scope.setCatalog} onDraftChange={scope.setHasDraft}
        onCreatedWorkspace={scope.openCreatedOwner} route={route} hash={hash}
        onRoute={location => navigateHash(indexHref(location))} />
    </IndexLinkOpener.Provider>
  </IndexDiagramRenderer.Provider>
}

const render = (route: IndexLocation, context: PageContext, hash: string) => <IndexPage context={context} route={route} hash={hash} />
export const indexFeature: EpicFeature = {
  view: "index", title: "Index", home, Scope: IndexWorkspaceScope,
  pages: indexPages(render),
}
