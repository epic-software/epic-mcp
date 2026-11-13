import type { ReactNode } from "react"
import type { AppBreadcrumb, WorkspaceBreadcrumbNavigation } from "@epic/web-ui/components/app-breadcrumbs"
import type { WorkspaceIdentity } from "../lib/workspace-gateway.ts"

export interface NavigationItem {
  id: string
  title: string
  icon?: string
  items?: NavigationItem[]
}

export interface NavigationGroup {
  title: string
  items: NavigationItem[]
}

export interface ShellViewModel {
  brand: {
    name: string
    description: string
    home: string
  }
  primaryNavigation: NavigationItem[]
  groups: NavigationGroup[]
  footer: NavigationGroup
}

export interface PageViewModel {
  id: string
  title: string
  breadcrumbs: AppBreadcrumb[]
}

export interface AppShellProps {
  displayControl?: ReactNode
  workspaceNavigation?: WorkspaceBreadcrumbNavigation
  viewModel: ShellViewModel
  page: PageViewModel
  children?: ReactNode
}

export function workspaceShell(shell: ShellViewModel, workspace?: WorkspaceIdentity, domainDrivenDesignAvailable = false): ShellViewModel {
  if (!domainDrivenDesignAvailable) shell = {
    ...shell,
    brand: { ...shell.brand, home: "changes" },
    primaryNavigation: shell.primaryNavigation.filter(item => item.id !== "domain"),
    groups: [],
  }
  if (!workspace) return shell
  return {
    ...shell,
    brand: { ...shell.brand, name: workspace.code, description: workspace.name },
    groups: shell.groups.map(group => group.title === "Workspace" ? { ...group, title: workspace.code } : group),
  }
}
