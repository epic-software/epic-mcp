import { PanelsTopLeft } from "lucide-react"

import { AppHeader } from "@/components/app-header"
import { AppSidebar } from "@/components/app-sidebar"
import { AppBreadcrumbs } from "@epic/web-ui/components/app-breadcrumbs"
import { Separator } from "@/components/ui/separator"
import { SidebarInset, SidebarProvider, SidebarTrigger } from "@/components/ui/sidebar"
import type { AppShellProps } from "@/viewmodels/app-shell"

export function AppShell({ viewModel, page, children, displayControl, workspaceNavigation }: AppShellProps) {
  const activeSection = viewModel.primaryNavigation.find((item) => item.id === page.id)?.id ?? (viewModel.primaryNavigation.some(item => item.id === "domain") ? "domain" : viewModel.brand.home)
  const showDomainSidebar = activeSection === "domain"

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
      <AppHeader viewModel={viewModel} activePage={page.id === "settings" ? "settings" : activeSection} />
      {showDomainSidebar && <AppSidebar viewModel={viewModel} activePage={page.id} />}
      <SidebarInset className="min-w-0" aria-label={page.title}>
        <header className="sticky top-(--app-header-height) z-20 flex h-14 shrink-0 items-center gap-3 border-b bg-background px-4 sm:px-6">
          {showDomainSidebar ? <SidebarTrigger className="-ml-1" /> : <PanelsTopLeft className="size-4 shrink-0" aria-hidden />}
          <Separator orientation="vertical" className="h-4!" />
          <AppBreadcrumbs workspaceNavigation={workspaceNavigation} crumbs={page.breadcrumbs} />
          {displayControl && <div className="flex max-w-1/2 min-w-0 shrink-0 items-center gap-2 overflow-x-auto whitespace-nowrap lg:max-w-none">{displayControl}</div>}
        </header>
        <div id="page-content" tabIndex={-1} className="flex flex-1 flex-col outline-none dark:bg-[#050505]">
          {children}
        </div>
      </SidebarInset>
    </SidebarProvider>
  )
}
