import { createContext, useCallback, useContext, useLayoutEffect, useRef, useState, type ReactNode } from "react"
import { ConnectedIndex } from "./connected-index"
import { indexHome, indexHref, indexPages } from "./routes"
import type { IndexRoute } from "./index-navigation"
import type { EpicFeature, PageContext, WorkspaceIdentity } from "@epic/web-ui/contracts"
import { href, navigateHash } from "@epic/web-ui/router"
import { RegisterViewPicker } from "../../lib/view-picker"

const home = href(indexHome, {})
type IndexScope = {
  workspace?: WorkspaceIdentity
  chosen: boolean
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
  const [lastWorkspace, setLastWorkspace] = useState<string>()
  const { active, workspace: shared, workspaces: sharedCatalog, selectWorkspace, leavePage } = context
  const requested = override ?? shared?.id ?? context.requestedWorkspaceId
  const candidate = requested ? catalog.find(item => item.id === requested)
    : sharedCatalog === undefined || catalog.length === 1 ? catalog[0] : undefined
  // Catalog discovery can adopt a shared workspace while Index is hidden with an upload to recover.
  if (!hasDraft && lastWorkspace !== candidate?.id) setLastWorkspace(candidate?.id)
  const held = hasDraft && lastWorkspace ? catalog.find(item => item.id === lastWorkspace) : undefined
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

  const chosen = (requested !== undefined && requested === workspace?.id) || catalog.length === 1
  return <IndexWorkspace.Provider value={{ workspace, chosen,
    unavailable: context.workspaceUnavailable || (requested !== undefined && !workspace),
    setCatalog, setHasDraft, openCreatedOwner: openLocally }}>{children}</IndexWorkspace.Provider>
}

function IndexPage({ context, route, hash }: { context: PageContext; route: IndexRoute; hash: string }) {
  const scope = useContext(IndexWorkspace)
  if (!scope) throw new Error("Index requires a workspace scope.")
  return <ConnectedIndex app={context.services.bridge} workspaceId={scope.workspace?.id}
    chosen={scope.chosen} unavailable={scope.unavailable} onWorkspaces={scope.setCatalog} onDraftChange={scope.setHasDraft}
    onCreatedWorkspace={scope.openCreatedOwner} route={route} hash={hash}
    onRoute={route => navigateHash(indexHref(route))} />
}

const render = (route: IndexRoute, context: PageContext, hash: string) => <IndexPage context={context} route={route} hash={hash} />
export const indexFeature: EpicFeature = {
  view: "index", title: "Index", home, Scope: IndexWorkspaceScope,
  pages: indexPages(render),
}
