import { createContext, useCallback, useContext, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from "react"
import { createMermaidRenderer } from "@epic/web-ui/diagram-renderer"
import { useModelContextReporter } from "@epic/web-ui/components/model-context"
import { HostCapabilitiesProvider, type HostCapabilities } from "@epic/web-features/host"
import { KnowledgeIndexes } from "@epic/web-features/knowledge-index"
import { indexWorkspace, type IndexLocation, type IndexScope, type Workspace } from "@epic/web-features/knowledge-index/navigation"
import { mcpIndexGateway } from "./gateway"
import { hostLiveReads, hostReadsOf } from "./host-reads"
import { namedStorage, type IndexStorage } from "./index-storage"
import { localCopySlots } from "./local-copy/local-copy-slots"
import { storedPart } from "./model-context"
import { connectedIndexPages, indexHome, indexHref, indexPages, indexStorage } from "./routes"
import { openExternalLink } from "../../tools/tool-client"
import type { EpicFeature, PageContext, WorkspaceIdentity } from "../../contracts/epic-module.ts"
import { href, navigateHash } from "@epic/web-ui/router"
import { useStorageRoute } from "../../lib/use-storage-route"
import { RegisterViewPicker } from "../../lib/view-picker"
import { forgetOpened, LocalCopyServicesProvider, openedWorkspace } from "./local-copy/local-copy-services"

const home = href(indexHome, {})
type WorkspaceScope = {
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
  setCatalog: (workspaces: readonly Workspace[]) => void
  setHasDraft: (hasDraft: boolean) => void
  openCreatedOwner: (id: string) => void
  /** Opens the page of an index of this storage, and shows the workspace of that index without selecting it on this PC. */
  openIndex: (index: IndexScope) => void
}
const IndexWorkspace = createContext<WorkspaceScope | undefined>(undefined)

/** True in a connected installation. The feature that provides it is enabled only there. */
const ConnectedInstallation = createContext(false)

function ConnectedIndexScope({ context, children }: { context: PageContext; children: ReactNode }) {
  return <ConnectedInstallation.Provider value><LocalCopyServicesProvider context={context}>{children}</LocalCopyServicesProvider></ConnectedInstallation.Provider>
}

function IndexWorkspaceScope({ context, hash, children }: { context: PageContext; hash: string; children: ReactNode }) {
  const shown = useStorageRoute(context, hash, indexStorage(hash))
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
  const [catalog, setCatalog] = useState<readonly WorkspaceIdentity[]>([])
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
  const gateway = useMemo(() => mcpIndexGateway(app, storage, { connected, summariesAvailable }), [app, storage, connected, summariesAvailable])
  const named = namedStorage(storage, connected)
  const reporter = useModelContextReporter()
  // Each launch provides its own host reads, and a launch remounts the pages, so the reads of this page stay those of its launch.
  const hostReads = named === "connected" ? hostReadsOf(app) : undefined
  const host = useMemo<HostCapabilities>(() => ({
    reportOpen: reporter && ((slot, part) => reporter.set(slot, storedPart(slot, part, named))),
    openLink: url => openExternalLink(app, url),
    diagrams: appearance => createMermaidRenderer(app, appearance),
    index: { localCopies: named && localCopySlots[named], liveReads: hostReads && hostLiveReads(hostReads) },
  }), [app, hostReads, named, reporter])
  if (!scope) throw new Error("Index requires a workspace scope.")
  const { requestedWorkspaceId, heldWorkspaceId, preferredWorkspaceId, discoverWorkspace, preferredOwner, fixedOwner, unavailable } = scope
  return <HostCapabilitiesProvider value={host}>
    <KnowledgeIndexes gateway={gateway} location={page.route} workspaceScope={context.scopes.workspace}
      workspace={{ requestedWorkspaceId, heldWorkspaceId, preferredWorkspaceId, discoverWorkspace, preferredOwner, fixedOwner, unavailable }}
      navigation={{ open: location => navigateHash(indexHref(location, storage)), openIndex: scope.openIndex, workspaces: scope.setCatalog,
        createdIn: scope.openCreatedOwner, draftChanged: scope.setHasDraft }} />
  </HostCapabilitiesProvider>
}

const render = (route: IndexLocation, context: PageContext, hash: string) => <IndexPage context={context} route={route} hash={hash} />
export const indexFeature: EpicFeature = {
  view: "index", title: "Index", home, Scope: IndexWorkspaceScope,
  pages: indexPages(render),
}

/** What a connected installation adds to Index: the indexes on the host and the indexes on this PC each get an entry in the top navigation. */
export const connectedIndexFeature: EpicFeature = {
  view: "index", requires: "connected", Scope: ConnectedIndexScope,
  pages: connectedIndexPages(render),
}
