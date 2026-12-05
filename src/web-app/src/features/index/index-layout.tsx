import { createContext, useContext, type ReactNode } from "react"
import { Page } from "@epic/web-ui/chrome/page"
import { EpicChrome } from "@epic/web-ui/chrome/epic-chrome"
import type { AppBreadcrumb } from "@epic/web-ui/components/app-breadcrumbs"
import type { Workspace } from "./index-navigation"

export type WorkspaceNavigation = {
  current: Workspace
  workspaces: Workspace[]
  onSelect: (workspaceId: string) => void
  disabled?: boolean
}

export const IndexEmbedded = createContext(false)

export function IndexLayout(props: {
  sidebar?: ReactNode
  onHome?: () => void
  workspaceNavigation?: WorkspaceNavigation
  crumbs: AppBreadcrumb[]
  actions?: ReactNode
  children: ReactNode
}) {
  const embedded = useContext(IndexEmbedded)
  const page = <Page title={props.crumbs.at(-1)?.title ?? "Index"} crumbs={props.crumbs} sidebar={props.sidebar} actions={props.actions}>{props.children}</Page>
  return embedded ? page : <EpicChrome home="#/index" navigation={[]} workspace={props.workspaceNavigation}>{page}</EpicChrome>
}
