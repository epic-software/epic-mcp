import type { ReactNode } from "react"
import { Settings } from "lucide-react"
import { followPage } from "./leave-guard.tsx"
import { EpicWordmark } from "../components/epic-wordmark.tsx"
import { ThemeSwitch } from "../components/theme-switch.tsx"
import { Button } from "../components/button.tsx"

/**
 * A plain click on a home or page link calls `onNavigate` instead of changing the hash, so the shell can protect drafts first.
 * On Settings, the Settings link is the way back: the shell then opens the page before it.
 */
export function EpicChrome({ home, navigation, appSelector, settings, onNavigate, notice, children }: {
  home: string
  navigation: { href: string; label: string; active: boolean }[]
  appSelector?: ReactNode
  settings?: { href: string; active: boolean }
  onNavigate?: (href: string) => void
  /** A notice about the whole app, shown between the header and every page. */
  notice?: ReactNode
  children: ReactNode
}) {
  return <div data-epic-ui className="flex min-h-dvh min-w-0 flex-col bg-background bg-(image:--page-tint) bg-[length:100%_100dvh] bg-no-repeat text-foreground">
    <button type="button" onClick={() => document.getElementById("page-content")?.focus()} className="sr-only focus:not-sr-only focus:fixed focus:top-2 focus:left-2 focus:z-50 focus:rounded-md focus:bg-background focus:p-2">
      Skip to content
    </button>
    <header className="grid grid-cols-[auto_minmax(0,1fr)] items-center gap-x-3 gap-y-2 border-b border-top-navigation-border bg-top-navigation px-4 py-2 text-top-navigation-foreground sm:grid-cols-[auto_minmax(0,1fr)_auto] sm:px-6">
      <a href={home} onClick={followPage(onNavigate, home)} aria-label="Epic home" className="justify-self-start rounded-sm outline-none focus-visible:ring-2 focus-visible:ring-ring"><EpicWordmark /></a>
      {navigation.length > 0 && <nav aria-label="Epic pages" className="col-span-2 row-start-2 min-w-0 overflow-x-auto sm:col-span-1 sm:col-start-2 sm:row-start-1 sm:ms-12">
        <ul className="flex w-max items-center gap-1">
          {navigation.map(({ href, label, active }) => <li key={href}>
            <a href={href} onClick={followPage(onNavigate, href)} aria-current={active ? "page" : undefined}
              className="inline-flex h-9 items-center rounded-lg px-3 text-[13px] font-semibold tracking-[.06em] text-muted-foreground uppercase outline-none hover:text-foreground focus-visible:ring-2 focus-visible:ring-ring aria-[current=page]:text-foreground dark:aria-[current=page]:text-white">
              {label}
            </a>
          </li>)}
        </ul>
      </nav>}
      <div className="col-start-2 row-start-1 flex items-center justify-self-end gap-1 sm:col-start-3">
        {appSelector}
        {settings && <Button asChild variant="ghost" size="icon-sm" className="aria-[current=page]:bg-top-navigation-accent">
          <a href={settings.href} onClick={followPage(onNavigate, settings.href)}
            aria-label="Settings" title={settings.active ? "Leave Settings" : "Settings"} aria-current={settings.active ? "page" : undefined}>
            <Settings aria-hidden="true" />
          </a>
        </Button>}
        <ThemeSwitch />
      </div>
    </header>
    {notice && <div className="px-4 pt-3 sm:px-6">{notice}</div>}
    <main id="page-content" tabIndex={-1} className="flex min-w-0 flex-1 flex-col outline-none">{children}</main>
  </div>
}
