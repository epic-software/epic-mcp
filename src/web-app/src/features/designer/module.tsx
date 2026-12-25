import { createContext, useContext, useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from "react"
import { Designer, type DesignerNavigation } from "@epic/web-features/designer"
import { HostCapabilitiesProvider, type HostCapabilities } from "@epic/web-features/host"
import { createMermaidRenderer } from "@epic/web-ui/diagram-renderer"
import { navigateHash } from "@epic/web-ui/router"
import { createScope } from "@epic/web-ui/scope"
import type { EpicFeature, PageContext } from "../../contracts/epic-module.ts"
import { RegisterViewPicker } from "../../lib/view-picker"
import { WorkspaceUnavailable } from "../../lib/workspace-unavailable"
import { Page } from "@epic/web-ui/chrome/page"
import { Button } from "@epic/web-ui/components/button"
import { useModelContext } from "@epic/web-ui/components/model-context"
import { useToolRead } from "@epic/web-features/tool-read"
import { openExternalLink } from "../../tools/tool-client"
import { connectedWorkspaces, shownWorkspace, type WorkspacePick } from "./connected-workspaces"
import { connectedDesignerStorage, mcpConnectedDesignerGateway, mcpDesignerGateway } from "./gateway"
import { connectedDesignerPages, designerHref, designerPages, type DesignerPlace, type DesignerStorage } from "./routes"

const home = designerHref({})
const connectedHome = designerHref({}, connectedDesignerStorage)

/**
 * What a connected installation keeps for the pages of the models on the host: the workspace a person picked there.
 * It is absent in an installation without a host. The feature that provides it is enabled only in a connected one.
 */
const ConnectedDesigner = createContext<{ pick?: WorkspacePick; setPick: (pick: WorkspacePick) => void } | undefined>(undefined)

function ConnectedDesignerScope({ children }: { children: ReactNode }) {
  const [pick, setPick] = useState<WorkspacePick>()
  const scope = useMemo(() => ({ pick, setPick }), [pick])
  return <ConnectedDesigner.Provider value={scope}>{children}</ConnectedDesigner.Provider>
}

function render(params: DesignerPlace, context: PageContext) {
  return <DesignerPage {...params} context={context} />
}

function renderConnected(params: DesignerPlace, context: PageContext) {
  return <ConnectedDesignerPage {...params} context={context} />
}

// An address of the widget names no workspace: the shell shows it for the selected one.
function navigationIn(storage?: DesignerStorage): DesignerNavigation {
  return {
    openDomain: ({ domainId }) => navigateHash(designerHref({ contextId: domainId }, storage)),
    openScenario: ({ domainId, scenarioId }) => navigateHash(designerHref({ contextId: domainId, scenarioId }, storage)),
    showScenario: ({ domainId, scenarioId }) => navigateHash(designerHref({ contextId: domainId, scenarioId }, storage), true),
  }
}
const navigation = navigationIn()
const connectedNavigation = navigationIn(connectedDesignerStorage)

function useHostParts(bridge: PageContext["services"]["bridge"]) {
  return useMemo<HostCapabilities>(() => ({
    openLink: url => openExternalLink(bridge, url),
    diagrams: appearance => createMermaidRenderer(bridge, appearance),
  }), [bridge])
}

function DesignerPage({ contextId, scenarioId, context }: DesignerPlace & { context: PageContext }) {
  const { bridge } = context.services
  const gateway = useMemo(() => mcpDesignerGateway(bridge), [bridge])
  const host = useHostParts(bridge)
  const connected = useContext(ConnectedDesigner) !== undefined
  return <HostCapabilitiesProvider value={host}>
    <Designer gateway={gateway} location={{ workspaceId: context.workspace!.id, domainId: contextId, scenarioId }} navigation={navigation}
      workspaceScope={context.scopes.workspace} emptyGuidance={<>Run <code>designer_domain_save</code> for this workspace in your MCP client,
        then refresh Designer to create a process.{connected && <> The models on the host are under{" "}
        <a className="underline" href={connectedHome}>Connected models</a>.</>}</>} />
  </HostCapabilitiesProvider>
}

// A read of the host shows what was recorded there, and asks no provider.
const recorded = "Shown as it was recorded on the host. Nothing here was checked against the provider."
const localModels = <a className="underline" href={home}>Local models</a>

/**
 * The models on the host, to read. The host has workspaces of its own, so the pages have their own picker and leave the
 * selection of this PC alone. A save of the view would write on this PC, so the pages offer none.
 */
function ConnectedDesignerPage({ contextId, scenarioId, context }: DesignerPlace & { context: PageContext }) {
  const { active, workspace, requestedWorkspaceId, workspaces: onThisPc, services: { bridge }, scopes: { launch } } = context
  const scope = useContext(ConnectedDesigner)
  if (!scope) throw new Error("The connected Designer pages require their scope.")
  const { pick, setPick } = scope
  const gateway = useMemo(() => mcpConnectedDesignerGateway(bridge), [bridge])
  const catalog = useToolRead(["designer", connectedDesignerStorage, "workspaces"], signal => gateway.workspaces({ signal }))
  const listed = catalog.data?.workspaces
  // Until the host answered there is nothing to choose from. After it failed, the workspaces of this PC are.
  const unlisted = catalog.status === "failed"
  const choices = useMemo(() => listed || unlisted ? connectedWorkspaces(listed, onThisPc, requestedWorkspaceId) : [],
    [listed, unlisted, onThisPc, requestedWorkspaceId])
  const preferred = workspace?.id ?? requestedWorkspaceId
  const current = shownWorkspace(choices, pick, preferred)

  const register = useContext(RegisterViewPicker)
  const latest = useRef(context)
  useLayoutEffect(() => { latest.current = context })
  useLayoutEffect(() => {
    if (!active || !register) return
    register({
      usesSharedWorkspace: false,
      navigation: choices.length ? { current, workspaces: choices, onSelect: id => {
        if (id === current?.id) return
        // Another workspace has other context definitions, so its pages start at their home.
        latest.current.leavePage(() => {
          setPick({ id, preferred })
          navigateHash(connectedHome, true)
        })
      } } : undefined,
    })
    return () => register(undefined)
  }, [register, active, choices, current, preferred, setPick])

  // The identifiers carry the argument names of the Designer tools, so the model reads the models the person sees.
  useModelContext("page", active ? {
    view: "Connected models",
    items: current ? [{ kind: "models", title: current.name, ids: { workspaceId: current.id, storage: connectedDesignerStorage } }] : [],
  } : undefined)

  const parts = useHostParts(bridge)
  const host = useMemo<HostCapabilities>(() => ({
    ...parts, readOnly: true, origin: { designer: { implementation: recorded, workItems: recorded } },
  }), [parts])
  // The pages save nothing, so this scope holds no draft. It ends with the launch.
  const workspaceScope = launch.store("designer.connected", createScope)

  if (!current) return <Page title="Designer"><div className="space-y-3 p-6">
    {catalog.error ? <p role="alert">{catalog.error.message}</p>
      : listed ? <p role="status">The host has no workspace to show.</p>
      : <p role="status">Loading workspaces…</p>}
    {(catalog.error || listed) && <Button type="button" variant="outline" disabled={catalog.status === "loading"}
      aria-busy={catalog.status === "loading"} onClick={catalog.reload}>Refresh workspaces</Button>}
  </div></Page>

  return <HostCapabilitiesProvider value={host}>
    <Designer key={current.id} gateway={gateway} location={{ workspaceId: current.id, domainId: contextId, scenarioId }}
      navigation={connectedNavigation} workspaceScope={workspaceScope} emptyGuidance={catalog.error
        ? <>{catalog.error.message} Only the workspaces of this PC can be chosen here. {localModels} has the models on this PC.</>
        : <>Choose another workspace, or open {localModels} for the models on this PC.</>} />
  </HostCapabilitiesProvider>
}

function DesignerWorkspaceChoice({ context }: { context: PageContext }) {
  const [requested, setRequested] = useState(false)
  const { workspaceUnavailable, workspaces, discoverWorkspaces, services } = context
  const catalog = useToolRead(requested ? ["designer", "workspaces"] : null,
    signal => mcpDesignerGateway(services.bridge).workspaces({ signal }))
  const discovered = catalog.data?.workspaces
  useEffect(() => { if (discovered) discoverWorkspaces(discovered) }, [discovered, discoverWorkspaces])
  const connected = useContext(ConnectedDesigner) !== undefined
  return <Page title="Designer"><div className="space-y-3 p-6">
    {catalog.error && <p role="alert">{catalog.error.message}</p>}
    {!catalog.error && <WorkspaceUnavailable context={{ workspaceUnavailable, workspaces, catalogError: context.catalogError }} />}
    {/* A workspace that this PC does not know can be one of the host. */}
    {connected && <p>The models on the host are under <a className="underline" href={connectedHome}>Connected models</a>.</p>}
    <Button type="button" variant="outline" disabled={catalog.status === "loading"} aria-busy={catalog.status === "loading"} onClick={() => {
      if (requested) catalog.reload()
      else setRequested(true)
    }}>Refresh workspaces</Button>
  </div></Page>
}

const workspaceRequired = { missingWorkspace: (context: PageContext) => <DesignerWorkspaceChoice context={context} /> }

export const designerFeature: EpicFeature = {
  view: "designer", title: "Designer", home,
  pages: designerPages(render, workspaceRequired),
}

/** What a connected installation adds to Designer: the models on this PC and the models on the host each get an entry in the top navigation. */
export const connectedDesignerFeature: EpicFeature = {
  view: "designer", requires: "connected", Scope: ConnectedDesignerScope,
  pages: connectedDesignerPages(renderConnected),
}
