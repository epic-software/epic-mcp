import { createContext, useCallback, useContext, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from "react"
import { createMermaidRenderer } from "@epic/web-ui/diagram-renderer"
import { createIndexGateway } from "./gateway"
import { IndexDiagramRenderer, IndexLinkOpener } from "./index-markdown"
import { IndexApp } from "./index-app"
import { connectedIndexPages, indexHome, indexHref, indexPages, indexStorage } from "./routes"
import { indexWorkspace, type IndexLocation, type IndexStorage, type KnowledgeIndex } from "./index-navigation"
import type { EpicFeature, PageContext, WorkspaceIdentity } from "@epic/web-ui/contracts"
import { hashHistoryPosition, href, navigateHash, revisitHash } from "@epic/web-ui/router"
import { RegisterViewPicker } from "../../lib/view-picker"
import { forgetOpened, LocalCopyServicesProvider, openedWorkspace } from "./local-copy/local-copy-services"

const home = href(indexHome, {})
type IndexScope = {
  /** The storage the pages show. It is the one the address names, except while a draft holds the pages of the other storage. */
  storage?: IndexStorage
  requestedWorkspaceId?: string
  heldWorkspaceId?: string
  /** Where discovery starts when the catalog of the storage has this workspace. */
  preferredWorkspaceId?: string
  discoverWorkspace: boolean
  preferredOwner?: string
  fixedOwner: boolean
  unavailable: boolean
  setCatalog: (workspaces: WorkspaceIdentity[]) => void
  setHasDraft: (hasDraft: boolean) => void
  openCreatedOwner: (id: string) => void
  /** Opens the page of an index of this storage, and shows the workspace of that index without selecting it on this PC. */
  openIndex: (index: Pick<KnowledgeIndex, "workspaceId" | "shortKey">) => void
}
const IndexWorkspace = createContext<IndexScope | undefined>(undefined)

/** True in a connected installation. The feature that provides it is enabled only there. */
const ConnectedInstallation = createContext(false)

function ConnectedIndexScope({ context, children }: { context: PageContext; children: ReactNode }) {
  return <ConnectedInstallation.Provider value><LocalCopyServicesProvider context={context}>{children}</LocalCopyServicesProvider></ConnectedInstallation.Provider>
}

/**
 * Each storage has its own workspaces, selection and drafts, so the scope starts again when the pages show another storage.
 * The address names the storage to show, and a page link to the other storage asks before it discards a draft. Back and
 * Forward bring such an address without a link. The scope then keeps the storage it shows and asks the same question
 * through the page guard: without a draft the pages follow the address at once. While the person decides, the browser
 * revisits the draft's original entry. If the person discards, it revisits the requested entry, leaving Back and
 * Forward available in their original order.
 */
function IndexWorkspaceScope({ context, hash, children }: { context: PageContext; hash: string; children: ReactNode }) {
  const named = indexStorage(hash)
  const [shown, setShown] = useState(() => ({ storage: named, hash, position: hashHistoryPosition() }))
  const position = context.active ? hashHistoryPosition() : shown.position
  if (named === shown.storage && (hash !== shown.hash || position !== shown.position)) {
    setShown({ storage: named, hash, position })
  }
  const returning = useRef<{ restored: boolean; resume?: () => void }>(undefined)
  const leavePage = useRef(context.leavePage)
  useLayoutEffect(() => { leavePage.current = context.leavePage })
  useLayoutEffect(() => {
    if (!context.active) return
    if (named === shown.storage) {
      const traversal = returning.current
      if (traversal) {
        returning.current = undefined
        traversal.restored = true
        traversal.resume?.()
      }
      return
    }

    let released = false
    let traversal: typeof returning.current
    leavePage.current(() => {
      released = true
      if (!traversal) setShown({ storage: named, hash, position })
      else if (traversal.restored) revisitHash(hash, position)
      // The person can confirm before the browser finishes restoring the draft's entry.
      else traversal.resume = () => revisitHash(hash, position)
    }, shown.hash)
    if (!released) {
      traversal = { restored: false }
      returning.current = traversal
      revisitHash(shown.hash, shown.position)
    }
  }, [context.active, named, hash, position, shown.storage, shown.hash, shown.position])
  return <IndexStorageScope key={shown.storage ?? "own"} context={context} storage={shown.storage} opened={shown.hash}>{children}</IndexStorageScope>
}

function IndexStorageScope({ context, storage, opened, children }: {
  context: PageContext
  storage?: IndexStorage
  /** The address that the pages of the storage open with. */
  opened: string
  children: ReactNode
}) {
  const register = useContext(RegisterViewPicker)
  // The own storage of a connected installation is the host, which has workspaces of its own and no launch catalog.
  const hosted = useContext(ConnectedInstallation) && !storage
  const [catalog, setCatalog] = useState<WorkspaceIdentity[]>([])
  const [override, setOverride] = useState(() => openedWorkspace(context, opened))
  const [hasDraft, setHasDraft] = useState(false)
  const [lastSelection, setLastSelection] = useState<{ workspaceId: string; requestedId?: string; discoverWorkspace: boolean }>()
  const { active, workspace: shared, workspaces: sharedCatalog, selectWorkspace, leavePage } = context
  const selectedOnThisPc = shared?.id ?? context.requestedWorkspaceId
  // The selection on this PC is followed on the host only when the host has that workspace too. Only the catalog of the
  // host can tell, and this scope gets that catalog one effect after the page that loads it. So the selection is no
  // request there but the workspace that discovery prefers: the page resolves it against the catalog it has loaded,
  // and nothing it is given changes when the catalog arrives here.
  const requested = override ?? (hosted ? undefined : selectedOnThisPc)
  const preferred = hosted ? selectedOnThisPc : undefined
  const discoverWorkspace = hosted || !context.hasLaunchCatalog
  const candidate = indexWorkspace(catalog, requested, discoverWorkspace, preferred)
  // Holding a draft pins the resolved workspace and retains the request that opened its route.
  if (!hasDraft && (lastSelection?.workspaceId !== candidate?.id || (candidate &&
    (lastSelection?.requestedId !== requested || lastSelection?.discoverWorkspace !== discoverWorkspace)))) {
    setLastSelection(candidate && { workspaceId: candidate.id, requestedId: requested, discoverWorkspace })
  }
  const held = hasDraft && lastSelection ? catalog.find(item => item.id === lastSelection.workspaceId) : undefined
  const workspace = held ?? candidate

  const current = useRef({ context, leavePage, selectWorkspace, shared, sharedCatalog })
  useLayoutEffect(() => { current.current = { context, leavePage, selectWorkspace, shared, sharedCatalog } })

  const openLocally = useCallback((id?: string) => {
    current.current.leavePage(() => {
      forgetOpened(current.current.context)
      setOverride(id)
      navigateHash(indexHref({ view: "home" }, storage), true)
    })
  }, [storage])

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

  // The shown workspace is the selected one when it was asked for by name or by the selection that the host follows.
  const asked = override ?? selectedOnThisPc
  const selected = asked !== undefined && asked === workspace?.id
  const restored = !override && context.workspaceSelectionSource === "recent"
  const fixedOwner = Boolean(workspace) && (catalog.length === 1 || (selected && !restored))
  const preferredOwner = fixedOwner || (selected && restored) ? workspace?.id : undefined
  return <IndexWorkspace.Provider value={{
    storage, requestedWorkspaceId: held ? lastSelection?.requestedId : requested, heldWorkspaceId: held?.id,
    preferredWorkspaceId: preferred,
    discoverWorkspace: held ? lastSelection?.discoverWorkspace ?? discoverWorkspace : discoverWorkspace, preferredOwner, fixedOwner,
    // A launch that named a workspace this PC does not have says nothing about the workspaces of the host.
    unavailable: (!hosted && context.workspaceUnavailable) || (requested !== undefined && !workspace),
    setCatalog, setHasDraft, openCreatedOwner: id => {
      if (id === workspace?.id) { if (id !== shared?.id) setOverride(id) }
      else openLocally(id)
    },
    openIndex: ({ workspaceId, shortKey }) => leavePage(() => {
      setOverride(workspaceId === shared?.id ? undefined : workspaceId)
      navigateHash(indexHref({ view: "index", workspaceId, shortKey }, storage))
    }) }}>{children}</IndexWorkspace.Provider>
}

function IndexPage({ context, route, hash }: { context: PageContext; route: IndexLocation; hash: string }) {
  const scope = useContext(IndexWorkspace)
  const app = context.services.bridge
  const storage = scope?.storage
  // While the scope holds a draft against an address of the other storage, the page stays the last one of its own storage.
  const own = indexStorage(hash) === storage
  const [last, setLast] = useState({ route, hash })
  if (own && hash !== last.hash) setLast({ route, hash })
  const page = own ? { route, hash } : last
  const connected = useContext(ConnectedInstallation)
  const summariesAvailable = context.services.indexSummariesAvailable
  const gateway = useMemo(() => createIndexGateway(app, storage, { connected, summariesAvailable }), [app, storage, connected, summariesAvailable])
  const renderDiagram = useMemo(() => createMermaidRenderer(app), [app])
  if (!scope) throw new Error("Index requires a workspace scope.")
  return <IndexDiagramRenderer.Provider value={renderDiagram}>
    <IndexLinkOpener.Provider value={gateway.openExternalLink}>
      <IndexApp gateway={gateway} requestedWorkspaceId={scope.requestedWorkspaceId} heldWorkspaceId={scope.heldWorkspaceId}
        discoverWorkspace={scope.discoverWorkspace} preferredWorkspaceId={scope.preferredWorkspaceId}
        preferredOwner={scope.preferredOwner} fixedOwner={scope.fixedOwner}
        workspaceUnavailable={scope.unavailable} onWorkspaces={scope.setCatalog} onDraftChange={scope.setHasDraft}
        onCreatedWorkspace={scope.openCreatedOwner} onOpenIndex={scope.openIndex} route={page.route} hash={page.hash}
        onRoute={location => navigateHash(indexHref(location, storage))} />
    </IndexLinkOpener.Provider>
  </IndexDiagramRenderer.Provider>
}

const render = (route: IndexLocation, context: PageContext, hash: string) => <IndexPage context={context} route={route} hash={hash} />
export const indexFeature: EpicFeature = {
  view: "index", title: "Index", home, Scope: IndexWorkspaceScope,
  pages: indexPages(render),
}

/** What a connected installation adds to Index: the indexes on the host and the indexes on this PC each get an entry in the top navigation. */
export const connectedIndexFeature: EpicFeature = {
  view: "index", requires: "connectedIndex", Scope: ConnectedIndexScope,
  pages: connectedIndexPages(render),
}
