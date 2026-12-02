import {
  Boxes,
  Circle,
  CircleHelp,
  Globe2,
  LayoutDashboard,
  Layers,
  Flag,
  PanelsTopLeft,
  ShieldCheck,
  Settings2,
  Workflow,
  UserPlus,
  type LucideIcon,
} from "lucide-react"

import {
  Sidebar,
  SidebarContent,
  SidebarFooter,
  SidebarGroup,
  SidebarGroupContent,
  SidebarGroupLabel,
  SidebarHeader,
  SidebarMenu,
  SidebarMenuButton,
  SidebarMenuItem,
  SidebarMenuSub,
  SidebarMenuSubButton,
  SidebarMenuSubItem,
  SidebarRail,
} from "@/components/ui/sidebar"
import { useSidebar } from "@/hooks/use-sidebar"
import type { NavigationGroup, ShellViewModel } from "@/viewmodels/app-shell"

const icons: Record<string, LucideIcon> = {
  contexts: Boxes,
  dashboard: LayoutDashboard,
  process: Workflow,
  authentication: ShieldCheck,
  registration: UserPlus,
  workspaces: PanelsTopLeft,
  findings: Flag,
  integrations: Globe2,
  automations: Workflow,
  help: CircleHelp,
  settings: Settings2,
}

function NavigationSection({ group, activePage }: { group: NavigationGroup; activePage: string }) {
  const { isMobile, setOpenMobile } = useSidebar()

  function closeMobileNavigation() {
    if (isMobile) setOpenMobile(false)
  }

  return (
    <SidebarGroup>
      <SidebarGroupLabel>{group.title}</SidebarGroupLabel>
      <SidebarGroupContent>
        <SidebarMenu>
          {group.items.map((item) => {
            const Icon = icons[item.icon ?? ""] ?? Circle
            const active = activePage === item.id || (item.id.includes("/") && activePage.startsWith(`${item.id}/`))

            return (
              <SidebarMenuItem key={item.id}>
                <SidebarMenuButton
                  asChild
                  isActive={active}
                  tooltip={item.title}
                >
                  <a
                    href={`#${item.id}`}
                    aria-current={active ? "page" : undefined}
                    onClick={closeMobileNavigation}
                  >
                    <Icon aria-hidden="true" />
                    <span>{item.title}</span>
                  </a>
                </SidebarMenuButton>
                {item.items && (
                  <SidebarMenuSub>
                    {item.items.map((child) => (
                      <SidebarMenuSubItem key={child.id}>
                        <SidebarMenuSubButton asChild isActive={activePage === child.id}>
                          <a
                            href={`#${child.id}`}
                            aria-current={activePage === child.id ? "page" : undefined}
                            onClick={closeMobileNavigation}
                          >
                            <span>{child.title}</span>
                          </a>
                        </SidebarMenuSubButton>
                      </SidebarMenuSubItem>
                    ))}
                  </SidebarMenuSub>
                )}
              </SidebarMenuItem>
            )
          })}
        </SidebarMenu>
      </SidebarGroupContent>
    </SidebarGroup>
  )
}

export function AppSidebar({ viewModel, activePage }: { viewModel: ShellViewModel; activePage: string }) {
  const { isMobile, setOpenMobile } = useSidebar()

  return (
    <Sidebar collapsible="icon" aria-label="Main navigation" className="top-(--app-header-height)! h-[calc(100svh-var(--app-header-height))]!">
      <SidebarHeader className="h-14 justify-center px-2">
        <SidebarMenu>
          <SidebarMenuItem>
            <SidebarMenuButton asChild size="lg" tooltip={viewModel.brand.name}>
              <a href={`#${viewModel.brand.home}`} onClick={() => isMobile && setOpenMobile(false)}>
                <div className="flex size-8 shrink-0 items-center justify-center rounded-md bg-sidebar-primary text-sidebar-primary-foreground">
                  <Layers className="size-4" aria-hidden="true" />
                </div>
                <div className="grid gap-0.5 text-left leading-tight group-data-[collapsible=icon]:hidden">
                  <span className="truncate text-sm font-semibold">{viewModel.brand.name}</span>
                  <span className="truncate text-xs text-muted-foreground">{viewModel.brand.description}</span>
                </div>
              </a>
            </SidebarMenuButton>
          </SidebarMenuItem>
        </SidebarMenu>
      </SidebarHeader>
      <SidebarContent className="gap-2 [scrollbar-width:thin]" role="navigation" aria-label="Main">
        {viewModel.groups.map((group) => (
          <NavigationSection key={group.title} group={group} activePage={activePage} />
        ))}
      </SidebarContent>
      <SidebarFooter className="p-0 pb-2" role="navigation" aria-label="Support">
        <NavigationSection group={viewModel.footer} activePage={activePage} />
      </SidebarFooter>
      <SidebarRail />
    </Sidebar>
  )
}
