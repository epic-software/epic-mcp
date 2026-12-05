import { useId, type ReactNode } from "react"
import { PanelLeftClose, PanelLeftOpen, PanelsTopLeft } from "lucide-react"
import { Button } from "./button.tsx"
import { AppBreadcrumbs, type AppBreadcrumb, type WorkspaceBreadcrumbNavigation } from "./app-breadcrumbs.tsx"
import { EpicWordmark } from "./epic-wordmark.tsx"

export function AppLayout({ module, sidebar, sidebarControl, onHome, workspaceNavigation, crumbs, moduleControl, actions, children }: {
  module: string
  sidebar?: ReactNode
  sidebarControl?: { expanded: boolean; onToggle: () => void }
  onHome?: () => void
  workspaceNavigation?: WorkspaceBreadcrumbNavigation
  crumbs: AppBreadcrumb[]
  moduleControl?: ReactNode
  actions?: ReactNode
  children: ReactNode
}) {
  const brand = "rounded-sm outline-none focus-visible:ring-2 focus-visible:ring-current focus-visible:ring-offset-4 focus-visible:ring-offset-sidebar"
  const sidebarId = useId()
  const sidebarVisible = Boolean(sidebar) && (sidebarControl?.expanded ?? true)
  const sidebarLabel = sidebarVisible ? "Collapse sidebar" : "Expand sidebar"
  const SidebarIcon = sidebarVisible ? PanelLeftClose : PanelLeftOpen
  const hasModuleControl = Boolean(moduleControl)
  const rows = hasModuleControl
    ? sidebarVisible ? "grid-rows-[minmax(3.5rem,auto)_auto_1fr] sm:grid-rows-[minmax(3.5rem,auto)_1fr]" : "grid-rows-[minmax(3.5rem,auto)_1fr]"
    : sidebarVisible ? "grid-rows-[3.5rem_auto_1fr] sm:grid-rows-[3.5rem_1fr]" : "grid-rows-[3.5rem_1fr]"
  return <div data-epic-module={module} data-workspace-id={workspaceNavigation?.current?.id}
    className={`grid min-h-dvh grid-cols-[auto_minmax(0,1fr)] bg-background text-foreground ${rows} ${sidebarVisible ? "sm:grid-cols-[13rem_minmax(0,1fr)] lg:grid-cols-[18rem_minmax(0,1fr)]" : ""}`}>
    <header className="flex items-center border-e border-b bg-sidebar px-4 text-sidebar-foreground sm:px-6">
      {onHome ? <button type="button" aria-label="Epic home" className={brand} onClick={onHome}><EpicWordmark /></button>
        : <EpicWordmark label="EPIC" />}
    </header>
    <header className={`flex min-w-0 items-center gap-x-3 border-b bg-background px-4 sm:px-6 ${hasModuleControl ? "flex-wrap gap-y-2 py-2 lg:flex-nowrap lg:py-0" : ""}`}>
      <div className={`flex min-w-0 items-center gap-3 ${hasModuleControl ? "flex-[1_1_100%] lg:flex-1" : "flex-1"}`}>
        {sidebar && sidebarControl
          ? <Button type="button" variant="ghost" size="icon-sm" className="-ms-2"
              aria-label={sidebarLabel} title={sidebarLabel} aria-controls={sidebarId}
              aria-expanded={sidebarVisible} onClick={sidebarControl.onToggle}>
              <SidebarIcon aria-hidden />
            </Button>
          : <PanelsTopLeft className="size-4 shrink-0" aria-hidden />}
        <span className="h-4 w-px shrink-0 bg-border" aria-hidden />
        <AppBreadcrumbs workspaceNavigation={workspaceNavigation} crumbs={crumbs} />
      </div>
      {moduleControl}
      {actions && <div className="flex min-w-0 shrink-0 items-center gap-2">{actions}</div>}
    </header>
    {sidebar && <div id={sidebarId} hidden={!sidebarVisible}
      className="col-span-2 min-w-0 border-b bg-sidebar text-sidebar-foreground sm:col-span-1 sm:border-e sm:border-b-0">
      {sidebar}
    </div>}
    <main className={sidebarVisible ? "col-span-2 min-w-0 sm:col-span-1" : "col-span-2 min-w-0"}>{children}</main>
  </div>
}
