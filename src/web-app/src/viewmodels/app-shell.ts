import type { ReactNode } from "react"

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
  breadcrumbs: { title: string; href?: string; onSelect?: () => void }[]
}

export interface AppShellProps {
  displayControl?: ReactNode
  viewModel: ShellViewModel
  page: PageViewModel
  children?: ReactNode
}
