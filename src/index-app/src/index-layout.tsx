import { createContext, useContext, type ReactNode } from "react"
import { PanelsTopLeft } from "lucide-react"
import { EpicWordmark } from "@epic/web-ui/components/epic-wordmark"
import { AppBreadcrumbs, type AppBreadcrumb } from "@epic/web-ui/components/app-breadcrumbs"
import type { Workspace } from "./index-navigation"

export type WorkspaceNavigation = {
  current: Workspace
  workspaces: Workspace[]
  onSelect: (workspaceId: string) => void
  disabled?: boolean
}

export const IndexLayoutControls = createContext<ReactNode>(null)

export function IndexLayout({ sidebar, onHome, workspaceNavigation, crumbs, actions, children }: {
  sidebar?: ReactNode
  onHome?: () => void
  workspaceNavigation?: WorkspaceNavigation
  crumbs: AppBreadcrumb[]
  actions?: ReactNode
  children: ReactNode
}) {
  const moduleControl = useContext(IndexLayoutControls)
  const brand = "rounded-sm outline-none focus-visible:ring-2 focus-visible:ring-current focus-visible:ring-offset-4 focus-visible:ring-offset-sidebar"
  const rows = moduleControl
    ? sidebar ? "grid-rows-[minmax(3.5rem,auto)_auto_1fr] sm:grid-rows-[minmax(3.5rem,auto)_1fr]" : "grid-rows-[minmax(3.5rem,auto)_1fr]"
    : sidebar ? "grid-rows-[3.5rem_auto_1fr] sm:grid-rows-[3.5rem_1fr]" : "grid-rows-[3.5rem_1fr]"
  return <div data-epic-module="index" className={`grid min-h-dvh grid-cols-[auto_minmax(0,1fr)] bg-background text-foreground ${rows} ${sidebar ? "sm:grid-cols-[13rem_minmax(0,1fr)] lg:grid-cols-[18rem_minmax(0,1fr)]" : ""}`}>
    <header className="flex items-center border-e border-b bg-sidebar px-4 text-sidebar-foreground sm:px-6">
      {onHome ? <button type="button" aria-label="Epic home" className={brand} onClick={onHome}><EpicWordmark /></button>
        : <EpicWordmark label="EPIC" />}
    </header>
    <header className={`flex min-w-0 items-center gap-x-3 border-b bg-background px-4 sm:px-6 ${moduleControl ? "flex-wrap gap-y-2 py-2 lg:flex-nowrap lg:py-0" : ""}`}>
      <div className={`flex min-w-0 items-center gap-3 ${moduleControl ? "flex-[1_1_100%] lg:flex-1" : "flex-1"}`}>
        <PanelsTopLeft className="size-4 shrink-0" aria-hidden />
        <span className="h-4 w-px shrink-0 bg-border" aria-hidden />
        <AppBreadcrumbs workspaceNavigation={workspaceNavigation} crumbs={crumbs} />
      </div>
      {moduleControl}
      {actions && <div className="flex min-w-0 shrink-0 items-center gap-2">{actions}</div>}
    </header>
    {sidebar && <div className="col-span-2 min-w-0 border-b bg-sidebar text-sidebar-foreground sm:col-span-1 sm:border-e sm:border-b-0">
      {sidebar}
    </div>}
    <main className={sidebar ? "col-span-2 min-w-0 sm:col-span-1" : "col-span-2 min-w-0"}>{children}</main>
  </div>
}
