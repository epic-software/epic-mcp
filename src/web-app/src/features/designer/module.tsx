import { useEffect, useMemo, useState } from "react"
import { Designer, type DesignerNavigation } from "@epic/web-features/designer"
import { HostCapabilitiesProvider, type HostCapabilities } from "@epic/web-features/host"
import { createMermaidRenderer } from "@epic/web-ui/diagram-renderer"
import { href, navigate, navigateHash } from "@epic/web-ui/router"
import { page, type EpicFeature, type PageContext } from "../../contracts/epic-module.ts"
import { WorkspaceUnavailable } from "../../lib/workspace-unavailable"
import { Page } from "@epic/web-ui/chrome/page"
import { Button } from "@epic/web-ui/components/button"
import { useToolRead } from "@epic/web-features/tool-read"
import { openExternalLink } from "../../tools/tool-client"
import { mcpDesignerGateway } from "./gateway"
import { designerContext, designerHome, designerScenario } from "./routes"

type DesignerParams = { contextId?: string; scenarioId?: string }

function render(params: DesignerParams, context: PageContext) {
  return <DesignerPage {...params} context={context} />
}

// An address of the widget names no workspace: the shell shows it for the selected one.
const navigation: DesignerNavigation = {
  openDomain: ({ domainId }) => navigate(designerContext, { contextId: domainId }),
  openScenario: ({ domainId, scenarioId }) => navigate(designerScenario, { contextId: domainId, scenarioId }),
  showScenario: ({ domainId, scenarioId }) => navigateHash(href(designerScenario, { contextId: domainId, scenarioId }), true),
}

function DesignerPage({ contextId, scenarioId, context }: DesignerParams & { context: PageContext }) {
  const { bridge } = context.services
  const gateway = useMemo(() => mcpDesignerGateway(bridge), [bridge])
  const host = useMemo<HostCapabilities>(() => ({
    openLink: url => openExternalLink(bridge, url),
    diagrams: appearance => createMermaidRenderer(bridge, appearance),
  }), [bridge])
  return <HostCapabilitiesProvider value={host}>
    <Designer gateway={gateway} location={{ workspaceId: context.workspace!.id, domainId: contextId, scenarioId }} navigation={navigation}
      workspaceScope={context.scopes.workspace} emptyGuidance={<>Run <code>designer_domain_save</code> for this workspace in your MCP client,
        then refresh Designer to create a process.</>} />
  </HostCapabilitiesProvider>
}

function DesignerWorkspaceChoice({ context }: { context: PageContext }) {
  const [requested, setRequested] = useState(false)
  const { workspaceUnavailable, workspaces, discoverWorkspaces, services } = context
  const catalog = useToolRead(requested ? ["designer", "workspaces"] : null,
    signal => mcpDesignerGateway(services.bridge).workspaces({ signal }))
  const discovered = catalog.data?.workspaces
  useEffect(() => { if (discovered) discoverWorkspaces(discovered) }, [discovered, discoverWorkspaces])
  return <Page title="Designer"><div className="space-y-3 p-6">
    {catalog.error && <p role="alert">{catalog.error.message}</p>}
    {!catalog.error && <WorkspaceUnavailable context={{ workspaceUnavailable, workspaces, catalogError: context.catalogError }} />}
    <Button type="button" variant="outline" disabled={catalog.status === "loading"} aria-busy={catalog.status === "loading"} onClick={() => {
      if (requested) catalog.reload()
      else setRequested(true)
    }}>Refresh workspaces</Button>
  </div></Page>
}

const workspaceRequired = { missingWorkspace: (context: PageContext) => <DesignerWorkspaceChoice context={context} /> }

export const designerFeature: EpicFeature = {
  view: "designer", title: "Designer", home: href(designerHome, {}),
  pages: [
    page(designerHome, workspaceRequired, render),
    page(designerContext, workspaceRequired, render),
    page(designerScenario, workspaceRequired, render),
  ],
}
