import { ConnectedIndex } from "./connected-index"
import { indexDetails, indexHome, indexHref, indexSource, indexSources, matchIndexRoute } from "./routes"
import { page, type EpicFeature, type PageContext } from "@epic/web-ui/contracts"
import { href, navigateHash } from "@epic/web-ui/router"

// A launch without a workspace catalog (an index.read-only host, or a default launch whose Workspace read was
// refused) leaves the workspace choice to Index, which lists the workspaces of index_catalog.
function render(context: PageContext, hash: string) {
  return <ConnectedIndex app={context.services.bridge} workspaceId={context.workspace?.id}
    ownWorkspaceChoice={context.workspaces === undefined} route={matchIndexRoute(hash) ?? {}} onRoute={route => navigateHash(indexHref(route))} />
}

export const indexFeature: EpicFeature = {
  id: "index", view: "index", title: "Index", home: href(indexHome, {}),
  pages: [
    page(indexHome, {}, (_, context, hash) => render(context, hash)),
    page(indexDetails, {}, (_, context, hash) => render(context, hash)),
    page(indexSources, {}, (_, context, hash) => render(context, hash)),
    page(indexSource, {}, (_, context, hash) => render(context, hash)),
  ],
}
