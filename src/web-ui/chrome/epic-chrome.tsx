import type { MouseEvent, ReactNode } from "react"
import { EpicWordmark } from "../components/epic-wordmark.tsx"
import { AppBreadcrumbs, type WorkspaceBreadcrumbNavigation } from "../components/app-breadcrumbs.tsx"
import { ThemeSwitch } from "../components/theme-switch.tsx"

/** A plain click on a home or page link calls `onNavigate` instead of changing the hash, so the shell can protect drafts first. */
export function EpicChrome({ home, navigation, workspace, controls, onNavigate, children }: {
  home: string
  navigation: { href: string; label: string; active: boolean }[]
  workspace?: WorkspaceBreadcrumbNavigation
  controls?: ReactNode
  onNavigate?: (href: string) => void
  children: ReactNode
}) {
  const follow = (href: string) => (event: MouseEvent<HTMLAnchorElement>) => {
    if (!onNavigate || event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return
    event.preventDefault()
    onNavigate(href)
  }
  return <div className="flex min-h-dvh min-w-0 flex-col bg-background text-foreground">
    <button type="button" onClick={() => document.getElementById("page-content")?.focus()} className="sr-only focus:not-sr-only focus:fixed focus:top-2 focus:left-2 focus:z-50 focus:rounded-md focus:bg-background focus:p-2">
      Skip to content
    </button>
    <header className="flex flex-wrap items-center justify-between gap-3 border-b border-top-navigation-accent bg-top-navigation px-4 py-2 text-top-navigation-foreground sm:px-6">
      <a href={home} onClick={follow(home)} aria-label="Epic home" className="rounded-sm outline-none focus-visible:ring-2 focus-visible:ring-current"><EpicWordmark /></a>
      {navigation.length > 0 && <nav aria-label="Epic pages" className="min-w-0 flex-1 overflow-x-auto">
        <ul className="flex w-max items-center gap-1">
          {navigation.map(({ href, label, active }) => <li key={href}>
            <a href={href} onClick={follow(href)} aria-current={active ? "page" : undefined}
              className="inline-flex h-9 items-center rounded-md px-3 text-xs font-semibold tracking-wide uppercase hover:bg-top-navigation-accent aria-[current=page]:bg-top-navigation-accent focus-visible:ring-2 focus-visible:ring-current">
              {label}
            </a>
          </li>)}
        </ul>
      </nav>}
      <ThemeSwitch />
    </header>
    {(workspace || controls) && <div className="flex min-w-0 flex-wrap items-center justify-end gap-2 border-b bg-background px-4 py-2 sm:px-6">
      {workspace && <AppBreadcrumbs workspaceNavigation={workspace} crumbs={[]} />}
      {controls}
    </div>}
    <main id="page-content" tabIndex={-1} className="flex min-w-0 flex-1 flex-col outline-none">{children}</main>
  </div>
}
