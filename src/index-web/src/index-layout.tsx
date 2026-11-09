import { Fragment, type ReactNode } from "react"
import { PanelsTopLeft } from "lucide-react"
import { EpicWordmark } from "@epic/web-ui/components/epic-wordmark"
import { Breadcrumb, BreadcrumbItem, BreadcrumbLink, BreadcrumbList, BreadcrumbPage, BreadcrumbSeparator } from "@epic/web-ui/components/breadcrumb"

type Crumb = { title: string; onSelect?: () => void; disabled?: boolean }

export function IndexLayout({ sidebar, onHome, crumbs, actions, children }: {
  sidebar?: ReactNode
  onHome?: () => void
  crumbs: Crumb[]
  actions?: ReactNode
  children: ReactNode
}) {
  const brand = "rounded-sm outline-none focus-visible:ring-2 focus-visible:ring-current focus-visible:ring-offset-4 focus-visible:ring-offset-sidebar"
  return <div className={sidebar
    ? "grid min-h-dvh grid-cols-[auto_minmax(0,1fr)] grid-rows-[3.5rem_auto_1fr] bg-background text-foreground sm:grid-cols-[13rem_minmax(0,1fr)] sm:grid-rows-[3.5rem_1fr] lg:grid-cols-[18rem_minmax(0,1fr)]"
    : "grid min-h-dvh grid-cols-[auto_minmax(0,1fr)] grid-rows-[3.5rem_1fr] bg-background text-foreground"}>
    <header className="flex items-center border-e border-b bg-sidebar px-4 text-sidebar-foreground sm:px-6">
      {onHome ? <button type="button" aria-label="Epic home" className={brand} onClick={onHome}><EpicWordmark /></button>
        : <EpicWordmark label="EPIC" />}
    </header>
    <header className="flex min-w-0 items-center gap-3 border-b bg-background px-4 sm:px-6">
      <PanelsTopLeft className="size-4 shrink-0" aria-hidden />
      <span className="h-4 w-px shrink-0 bg-border" aria-hidden />
      <Breadcrumb className="min-w-0 flex-1 overflow-x-auto">
        <BreadcrumbList className="w-max flex-nowrap text-sm font-medium">
          {crumbs.map(({ title, onSelect, disabled }, index) => <Fragment key={index}>
            {index > 0 && <BreadcrumbSeparator className="shrink-0" />}
            <BreadcrumbItem>
              {onSelect ? <BreadcrumbLink asChild className="cursor-pointer underline-offset-4 hover:underline focus-visible:underline">
                <button type="button" disabled={disabled} onClick={onSelect}>{title}</button>
              </BreadcrumbLink> : index === crumbs.length - 1 ? <BreadcrumbPage>{title}</BreadcrumbPage> : <span>{title}</span>}
            </BreadcrumbItem>
          </Fragment>)}
        </BreadcrumbList>
      </Breadcrumb>
      {actions && <div className="flex min-w-0 shrink-0 items-center gap-2">{actions}</div>}
    </header>
    {sidebar && <div className="col-span-2 min-w-0 border-b bg-sidebar text-sidebar-foreground sm:col-span-1 sm:border-e sm:border-b-0">
      {sidebar}
    </div>}
    <main className={sidebar ? "col-span-2 min-w-0 sm:col-span-1" : "col-span-2 min-w-0"}>{children}</main>
  </div>
}
