import { useEffect, useId, type ReactNode } from "react"
import { PanelLeftClose, PanelLeftOpen } from "lucide-react"
import { AppBreadcrumbs, type AppBreadcrumb } from "../components/app-breadcrumbs.tsx"
import { Button } from "../components/button.tsx"

export function Page({ title, crumbs = [{ title }], sidebar, sidebarControl, actions, headerInert, children }: {
  title: string
  crumbs?: AppBreadcrumb[]
  sidebar?: ReactNode
  sidebarControl?: { expanded: boolean; onToggle: () => void }
  actions?: ReactNode
  headerInert?: boolean
  children: ReactNode
}) {
  const sidebarId = useId()
  const visible = Boolean(sidebar) && (sidebarControl?.expanded ?? true)
  const SidebarIcon = visible ? PanelLeftClose : PanelLeftOpen
  const label = visible ? "Collapse sidebar" : "Expand sidebar"
  useEffect(() => { document.title = title + " | Epic" }, [title])
  // The header stays in view with the page's actions, such as record navigation. Sticky content below offsets by --page-header-height.
  return <section aria-label={title} className="flex min-w-0 flex-1 flex-col [--page-header-height:3rem]">
    <header inert={headerInert} className="sticky top-0 z-20 flex min-h-(--page-header-height) flex-wrap items-center gap-3 border-b bg-background px-4 py-2 sm:px-6">
      {sidebar && sidebarControl && <Button type="button" variant="ghost" size="icon-sm"
        aria-label={label} aria-controls={sidebarId} aria-expanded={visible} onClick={sidebarControl.onToggle}>
        <SidebarIcon aria-hidden />
      </Button>}
      <AppBreadcrumbs crumbs={crumbs} />
      {actions && <div className="flex min-w-0 items-center gap-2">{actions}</div>}
    </header>
    <div className={visible ? "grid min-w-0 flex-1 sm:grid-cols-[13rem_minmax(0,1fr)] lg:grid-cols-[18rem_minmax(0,1fr)]" : "min-w-0 flex-1"}>
      {sidebar && <div id={sidebarId} hidden={!visible} className="min-w-0 border-b bg-sidebar text-sidebar-foreground sm:border-e sm:border-b-0">
        {sidebar}
      </div>}
      <div data-epic-page-content className="min-w-0">{children}</div>
    </div>
  </section>
}
