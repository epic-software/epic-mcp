import type { ReactNode } from "react"
import { CheckIcon, ChevronDown, Settings } from "lucide-react"
import type { ViewId } from "../router/route.ts"
import { followPage } from "./leave-guard.tsx"
import { EpicWordmark } from "../components/epic-wordmark.tsx"
import { ThemeSwitch } from "../components/theme-switch.tsx"
import { Button } from "../components/button.tsx"
import { DropdownMenu, DropdownMenuContent, DropdownMenuRadioGroup, DropdownMenuRadioItem, DropdownMenuTrigger } from "../components/dropdown-menu.tsx"
import { cn } from "../utils.ts"

/**
 * A plain click on a home or page link calls `onNavigate` instead of changing the hash, so the shell can protect drafts first.
 * On Settings, the Settings link is the way back: the shell then opens the page before it.
 * The title names the open module. With two or more modules it opens a menu of them, otherwise it links home.
 */
export function EpicChrome({ home, modules, active, onSelectModule, navigation, settings, onNavigate, children }: {
  home: string
  modules: readonly { id: ViewId; title: string }[]
  active: ViewId
  /** Receives the chosen module, also when it is the open one. */
  onSelectModule: (id: ViewId) => void
  navigation: { href: string; label: string; active: boolean }[]
  settings?: { href: string; active: boolean }
  onNavigate?: (href: string) => void
  children: ReactNode
}) {
  const title = modules.find(module => module.id === active)?.title ?? ""
  return <div className="flex min-h-dvh min-w-0 flex-col bg-background text-foreground">
    <button type="button" onClick={() => document.getElementById("page-content")?.focus()} className="sr-only focus:not-sr-only focus:fixed focus:top-2 focus:left-2 focus:z-50 focus:rounded-md focus:bg-background focus:p-2">
      Skip to content
    </button>
    <header className="grid grid-cols-[auto_minmax(0,1fr)] items-center gap-x-3 gap-y-2 border-b border-top-navigation-accent bg-top-navigation px-4 py-2 text-top-navigation-foreground sm:grid-cols-[auto_minmax(0,1fr)_auto] sm:px-6">
      {modules.length > 1 ? <DropdownMenu>
        <DropdownMenuTrigger aria-label={`Epic ${title}`} className={cn(titleClass, "hover:bg-top-navigation-accent data-[state=open]:bg-top-navigation-accent")}>
          <EpicTitle title={title} />
          <ChevronDown aria-hidden="true" className="ms-[0.25em] size-[0.75em]" />
        </DropdownMenuTrigger>
        <DropdownMenuContent align="start">
          <DropdownMenuRadioGroup value={active}>
            {modules.map(module => <DropdownMenuRadioItem key={module.id} value={module.id} indicator={<CheckIcon className="size-4" />}
              onSelect={() => onSelectModule(module.id)}>{module.title}</DropdownMenuRadioItem>)}
          </DropdownMenuRadioGroup>
        </DropdownMenuContent>
      </DropdownMenu>
        : <a href={home} onClick={followPage(onNavigate, home)} aria-label={`Epic ${title} home`} className={titleClass}><EpicTitle title={title} /></a>}
      {navigation.length > 0 && <nav aria-label="Epic pages" className="col-span-2 row-start-2 min-w-0 overflow-x-auto sm:col-span-1 sm:col-start-2 sm:row-start-1 sm:ms-12">
        <ul className="flex w-max items-center gap-1">
          {navigation.map(({ href, label, active }) => <li key={href}>
            <a href={href} onClick={followPage(onNavigate, href)} aria-current={active ? "page" : undefined}
              className="inline-flex h-9 items-center rounded-md px-3 text-xs font-semibold tracking-wide uppercase hover:bg-top-navigation-accent aria-[current=page]:bg-top-navigation-accent focus-visible:ring-2 focus-visible:ring-current">
              {label}
            </a>
          </li>)}
        </ul>
      </nav>}
      <div className="col-start-2 row-start-1 flex items-center justify-self-end gap-1 sm:col-start-3">
        {settings && <Button asChild variant="ghost" size="icon-sm" className="aria-[current=page]:bg-top-navigation-accent">
          <a href={settings.href} onClick={followPage(onNavigate, settings.href)}
            aria-label="Settings" title={settings.active ? "Leave Settings" : "Settings"} aria-current={settings.active ? "page" : undefined}>
            <Settings aria-hidden="true" />
          </a>
        </Button>}
        <ThemeSwitch />
      </div>
    </header>
    <main id="page-content" tabIndex={-1} className="flex min-w-0 flex-1 flex-col outline-none">{children}</main>
  </div>
}

// One em is the height of the wordmark and the font size of the module name, so both draw the same Silkscreen pixels.
// The title shrinks on narrow screens to leave room for Settings and the theme toggle.
const titleClass = "-ms-2 inline-flex h-9 items-center justify-self-start rounded-md px-2 font-brand text-base leading-none font-normal whitespace-nowrap outline-none [font-synthesis:none] focus-visible:ring-2 focus-visible:ring-current min-[360px]:text-xl sm:text-[26px]"

function EpicTitle({ title }: { title: string }) {
  return <>
    <EpicWordmark className="h-[1em] w-[2.5em]" />
    <span className="ms-[0.5em]">{title}</span>
  </>
}
