import { ConnectedIndex } from "./connected-index"
import { indexDetails, indexHome, indexHref, indexSource, indexSources, matchIndexRoute } from "./routes"
import { page, type EpicFeature, type PageContext } from "@epic/web-ui/contracts"
import { href, navigateHash } from "@epic/web-ui/router"
import { Page } from "@epic/web-ui/chrome/page"

function render(context: PageContext, hash: string) {
  if (context.workspaces === undefined) return <Page title="Index"><p role="status" className="p-6">Workspaces are unavailable.</p></Page>
  return <ConnectedIndex app={context.services.bridge} workspaceId={context.workspace?.id}
    route={matchIndexRoute(hash) ?? {}} onRoute={route => navigateHash(indexHref(route))} />
}

export const indexFeature: EpicFeature = {
  id: "index", view: "index", title: "Index", home: href(indexHome, {}),
  pages: [
    page(indexHome, {}, (_, context, hash) => render(context, hash)),
    page(indexDetails, { needsWorkspace: true }, (_, context, hash) => render(context, hash)),
    page(indexSources, { needsWorkspace: true }, (_, context, hash) => render(context, hash)),
    page(indexSource, { needsWorkspace: true }, (_, context, hash) => render(context, hash)),
  ],
}
