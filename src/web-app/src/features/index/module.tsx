import { ConnectedIndex } from "./connected-index"
import { indexDetails, indexHome, indexHref, indexSource, indexSources, matchIndexRoute } from "./routes"
import { page, type EpicFeature, type PageContext } from "@epic/web-ui/contracts"
import { href, navigateHash } from "@epic/web-ui/router"

function render(context: PageContext, hash: string) {
  return <ConnectedIndex app={context.services.bridge} workspaceId={context.indexWorkspace?.id}
    chosen={context.indexWorkspaceChosen} unavailable={context.indexWorkspaceUnavailable}
    onWorkspaces={context.setIndexWorkspaces} onCreatedWorkspace={context.openIndexWorkspace}
    route={matchIndexRoute(hash) ?? {}} onRoute={route => navigateHash(indexHref(route))} />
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
