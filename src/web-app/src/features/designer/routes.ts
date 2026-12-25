import type { ReactNode } from "react"
import { href, route } from "@epic/web-ui/router"
import { navigationEntry, page, type EpicPage, type PageContext } from "../../contracts/epic-module.ts"

export const designerHome = route("designer", "")
export const designerContext = route("designer", ":contextId")
export const designerScenario = route("designer", ":contextId/:scenarioId")
export const connectedDesignerHome = route("designer", "connected")
export const connectedDesignerContext = route("designer", "connected/:contextId")
export const connectedDesignerScenario = route("designer", "connected/:contextId/:scenarioId")

/**
 * The storage a Designer page names in its address. A page that names none shows the models on this PC, which are the
 * ones that the saves of the view and of the tools change. A page under `connected` shows the models on the host.
 */
export type DesignerStorage = "connected"

/** What a Designer address names besides its storage. It names no workspace: the shell shows it for the one that is open. */
export type DesignerPlace = { contextId?: string; scenarioId?: string }

const localHome = href(designerHome, {})
const connectedHome = href(connectedDesignerHome, {})

/** The address of a Designer page in one storage. */
export function designerHref({ contextId, scenarioId }: DesignerPlace, storage?: DesignerStorage) {
  const connected = storage === "connected"
  if (!contextId) return connected ? connectedHome : localHome
  if (!scenarioId) return href(connected ? connectedDesignerContext : designerContext, { contextId })
  return href(connected ? connectedDesignerScenario : designerScenario, { contextId, scenarioId })
}

type Render = (place: DesignerPlace, context: PageContext) => ReactNode

/** The pages of the models on this PC. */
export function designerPages(render: Render, options: Pick<EpicPage, "missingWorkspace"> = {}) {
  return [page(designerHome, options, render), page(designerContext, options, render), page(designerScenario, options, render)]
}

/**
 * What a connected installation adds to Designer: an entry in the top navigation for the models on this PC, whose pages
 * are the ones above, and the pages of the models on the host with an entry of their own. These pages resolve before
 * the ones above. No context definition of this server has the ID "connected", so an address that starts with it never
 * names a context definition on this PC.
 */
export function connectedDesignerPages(render: Render): EpicPage[] {
  // Another workspace on this PC is no choice among the workspaces of the host, so the pages go back to their home.
  const options = { workspaceDestination: connectedHome }
  return [
    navigationEntry({ label: "Local models", href: localHome, order: 10 }),
    page(connectedDesignerHome, { ...options, nav: { label: "Connected models", href: connectedHome, order: 20 } }, render),
    page(connectedDesignerContext, options, render),
    page(connectedDesignerScenario, options, render),
  ]
}
