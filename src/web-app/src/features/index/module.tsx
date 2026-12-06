import { ConnectedIndex } from "./connected-index"
import type { IndexLocation } from "./index-navigation.ts"
import { page, type EpicFeature, type PageContext } from "@epic/web-ui/contracts"
import { href, navigate, route } from "@epic/web-ui/router"
import { Page } from "@epic/web-ui/chrome/page"

const home = route("index", "")
const details = route("index", ":shortKey")
const sources = route("index", ":shortKey/sources")
const source = route("index", ":shortKey/sources/:documentId")

function open(location: IndexLocation, workspaceId?: string) {
  if (location.view === "home" || location.view === "workspace") { navigate(home, {}); return }
  const [ownerId, shortKey] = location.key.split("/")
  if (ownerId !== workspaceId || !shortKey) return
  if (location.view === "index") navigate(details, { shortKey })
  else if (location.documentId) navigate(source, { shortKey, documentId: location.documentId })
  else navigate(sources, { shortKey })
}

function render(context: PageContext, params: { shortKey?: string; sources?: boolean; documentId?: string }) {
  if (context.workspaces === undefined) return <Page title="Index"><p role="status" className="p-6">Workspaces are unavailable.</p></Page>
  return <ConnectedIndex app={context.services.bridge} workspaceId={context.workspace?.id} route={params} onRoute={location => open(location, context.workspace?.id)} />
}

export const indexFeature: EpicFeature = {
  id: "index", view: "index", title: "Index", home: href(home, {}),
  pages: [
    page(home, {}, (_, context) => render(context, {})),
    page(details, { needsWorkspace: true }, (params, context) => render(context, params)),
    page(sources, { needsWorkspace: true }, (params, context) => render(context, { ...params, sources: true })),
    page(source, { needsWorkspace: true }, (params, context) => render(context, { ...params, sources: true })),
  ],
}
