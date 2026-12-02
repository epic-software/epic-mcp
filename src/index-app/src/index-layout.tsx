import { createContext, useContext, type ReactNode } from "react"
import { AppLayout } from "@epic/web-ui/components/app-layout"
import type { AppBreadcrumb } from "@epic/web-ui/components/app-breadcrumbs"
import type { Workspace } from "./index-navigation"

export type WorkspaceNavigation = {
  current: Workspace
  workspaces: Workspace[]
  onSelect: (workspaceId: string) => void
  disabled?: boolean
}

export const IndexLayoutControls = createContext<ReactNode>(null)

export function IndexLayout(props: {
  sidebar?: ReactNode
  onHome?: () => void
  workspaceNavigation?: WorkspaceNavigation
  crumbs: AppBreadcrumb[]
  actions?: ReactNode
  children: ReactNode
}) {
  const moduleControl = useContext(IndexLayoutControls)
  return <AppLayout module="index" moduleControl={moduleControl} {...props} />
}
