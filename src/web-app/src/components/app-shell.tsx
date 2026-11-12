import { Fragment } from "react"

import { AppHeader } from "@/components/app-header"
import { AppSidebar } from "@/components/app-sidebar"
import {
  Breadcrumb,
  BreadcrumbItem,
  BreadcrumbLink,
  BreadcrumbList,
  BreadcrumbPage,
  BreadcrumbSeparator,
} from "@epic/web-ui/components/breadcrumb"
import { Separator } from "@/components/ui/separator"
import { SidebarInset, SidebarProvider, SidebarTrigger } from "@/components/ui/sidebar"
import type { AppShellProps } from "@/viewmodels/app-shell"

export function AppShell({ viewModel, page, children, displayControl, workspaceControl }: AppShellProps) {
  const activeSection = viewModel.primaryNavigation.find((item) => item.id === page.id)?.id ?? (viewModel.primaryNavigation.some(item => item.id === "domain") ? "domain" : viewModel.brand.home)
  const showDomainSidebar = activeSection === "domain"
  const hasIndexTrail = page.breadcrumbs.some((crumb) => crumb.onSelect)

  return (
    <SidebarProvider className="pt-(--app-header-height)">
      <a
        href="#page-content"
        onClick={(event) => {
          event.preventDefault()
          document.getElementById("page-content")?.focus()
        }}
        className="sr-only focus:not-sr-only focus:fixed focus:top-2 focus:left-2 focus:z-50 focus:rounded-md focus:bg-background focus:px-4 focus:py-2 focus:ring-2 focus:ring-ring"
      >
        Skip to content
      </a>
      <AppHeader viewModel={viewModel} activePage={page.id === "settings" ? "settings" : activeSection} workspaceControl={workspaceControl} />
      {showDomainSidebar && <AppSidebar viewModel={viewModel} activePage={page.id} />}
      <SidebarInset className="min-w-0" aria-label={page.title}>
        <header className="sticky top-(--app-header-height) z-20 flex h-14 shrink-0 items-center gap-3 border-b bg-background px-4 sm:px-6">
          {showDomainSidebar && <><SidebarTrigger className="-ml-1" /><Separator orientation="vertical" className="h-4!" /></>}
          <Breadcrumb className={hasIndexTrail ? "min-w-0 flex-1 overflow-x-auto" : "min-w-0 flex-1"}>
            <BreadcrumbList className={hasIndexTrail ? "w-max flex-nowrap text-sm font-medium" : "flex-nowrap text-sm font-medium"}>
              {page.breadcrumbs.map((crumb, index) => {
                const isLast = index === page.breadcrumbs.length - 1
                const showSeparator = hasIndexTrail || page.breadcrumbs[index - 1]?.showOnMobile

                return (
                  <Fragment key={`${index}-${crumb.title}`}>
                    {index > 0 && <BreadcrumbSeparator className={showSeparator ? "shrink-0" : "hidden sm:block"} />}
                    <BreadcrumbItem className={isLast ? "min-w-0" : hasIndexTrail || crumb.showOnMobile ? "shrink-0" : "hidden shrink-0 sm:inline-flex"}>
                      {isLast ? (
                        <BreadcrumbPage className="truncate">{crumb.title}</BreadcrumbPage>
                      ) : crumb.onSelect ? (
                        <BreadcrumbLink asChild className="cursor-pointer underline-offset-4 hover:underline focus-visible:underline">
                          <button type="button" onClick={crumb.onSelect}>{crumb.title}</button>
                        </BreadcrumbLink>
                      ) : crumb.href ? (
                        <BreadcrumbLink href={crumb.href}>{crumb.title}</BreadcrumbLink>
                      ) : (
                        <span>{crumb.title}</span>
                      )}
                    </BreadcrumbItem>
                  </Fragment>
                )
              })}
            </BreadcrumbList>
          </Breadcrumb>
          {displayControl}
        </header>
        <div id="page-content" tabIndex={-1} className="flex flex-1 flex-col outline-none">
          {children}
        </div>
      </SidebarInset>
    </SidebarProvider>
  )
}
