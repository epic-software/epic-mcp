import { createContext, useContext, useEffect, useId, useLayoutEffect, useRef, useState, type ReactNode } from "react"
import { PanelLeftClose, PanelLeftOpen } from "lucide-react"
import { AppBreadcrumbs, type AppBreadcrumb } from "../components/app-breadcrumbs.tsx"
import { Button } from "../components/button.tsx"
import type { PageSection } from "../contracts/epic-module.ts"
import { SectionMenu } from "./section-menu.tsx"
import { DraftInteractionLocked } from "./leave-guard.tsx"
import { cn } from "../utils.ts"

export const PageHeaderControls = createContext<ReactNode>(null)

/** Keeps a scroll or focus target in the page below the sticky page header. */
export const belowPageHeader = "scroll-mt-[calc(var(--page-header-height)+0.5rem)]"

const PageSidebar = createContext<{ expanded: boolean; toggle: () => void } | undefined>(undefined)

export function PageSidebarProvider({ children }: { children: ReactNode }) {
  const [expanded, setExpanded] = useState(true)
  return <PageSidebar.Provider value={{ expanded, toggle: () => setExpanded(current => !current) }}>{children}</PageSidebar.Provider>
}

export function Page({ title, crumbs = [{ title }], sidebar: customSidebar, section, actions, pageControlsInert, children }: {
  title: string
  crumbs?: AppBreadcrumb[]
  sidebar?: ReactNode
  section?: PageSection
  actions?: ReactNode
  pageControlsInert?: boolean
  children: ReactNode
}) {
  const locked = useContext(DraftInteractionLocked)
  const controls = useContext(PageHeaderControls)
  const sharedSidebar = useContext(PageSidebar)
  const [expanded, setExpanded] = useState(true)
  const header = useRef<HTMLElement>(null)
  const inert = locked || pageControlsInert
  const sidebar = customSidebar ?? (section?.items.some(item => !item.active) ? <SectionMenu section={section} /> : undefined)
  const sidebarId = useId()
  const visible = Boolean(sidebar) && (sharedSidebar?.expanded ?? expanded)
  const toggleSidebar = sharedSidebar?.toggle ?? (() => setExpanded(current => !current))
  const SidebarIcon = visible ? PanelLeftClose : PanelLeftOpen
  const label = visible ? "Collapse sidebar" : "Expand sidebar"
  const sidebarTrigger = sidebar && <Button type="button" variant="ghost" size="icon-sm" className="shrink-0"
    aria-label={label} aria-controls={sidebarId} aria-expanded={visible} inert={inert} onClick={toggleSidebar}>
    <SidebarIcon aria-hidden />
  </Button>
  useEffect(() => { document.title = title + " | Epic" }, [title])
  // The header grows when its rows wrap, so --page-header-height follows its real height.
  useLayoutEffect(() => {
    const node = header.current
    const section = node?.parentElement
    if (!node || !section) return
    const observer = new ResizeObserver(() => section.style.setProperty("--page-header-height", node.offsetHeight + "px"))
    observer.observe(node)
    return () => observer.disconnect()
  }, [])
  // The header stays in view with the page's actions, such as record navigation. Sticky content below offsets by --page-header-height.
  return <section aria-label={title} className="flex min-w-0 flex-1 flex-col [--page-header-height:3rem]">
    <header ref={header} className="sticky top-0 z-20 flex min-h-12 flex-wrap items-center gap-3 border-b bg-background px-4 py-2 empty:hidden sm:px-6">
      <AppBreadcrumbs crumbs={crumbs} sidebarTrigger={sidebarTrigger} inert={inert} />
      {actions && <div inert={inert} className="flex min-w-0 items-center gap-2">{actions}</div>}
      {controls && <div className="ml-auto flex min-w-0 flex-wrap items-center justify-end gap-2 empty:hidden">{controls}</div>}
    </header>
    <div inert={locked} className={cn("min-w-0 flex-1", visible && (customSidebar == null
      ? "grid sm:grid-cols-[10rem_minmax(0,1fr)]"
      : "grid sm:grid-cols-[13rem_minmax(0,1fr)] lg:grid-cols-[18rem_minmax(0,1fr)]"))}>
      {sidebar && <div id={sidebarId} hidden={!visible} className="min-w-0 border-b bg-sidebar text-sidebar-foreground sm:border-e sm:border-b-0">
        {sidebar}
      </div>}
      <div data-epic-page-content className="min-w-0">{children}</div>
    </div>
  </section>
}
