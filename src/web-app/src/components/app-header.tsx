import type { ReactNode } from "react"
import { Settings2 } from "lucide-react"
import { EpicWordmark } from "@epic/web-ui/components/epic-wordmark"
import { ThemeSwitch } from "@epic/web-ui/components/theme-switch"
import { cn } from "@/lib/utils"
import type { ShellViewModel } from "@/viewmodels/app-shell"

export function AppHeader({ viewModel, activePage, workspaceControl }: { viewModel: ShellViewModel; activePage: string; workspaceControl?: ReactNode }) {
  return (
    <header className="fixed inset-x-0 top-0 z-30 grid h-(--app-header-height) grid-cols-[auto_minmax(0,1fr)] grid-rows-2 border-b border-top-navigation-accent bg-top-navigation text-top-navigation-foreground sm:grid-cols-[auto_minmax(0,1fr)_auto] sm:grid-rows-1">
      <div className="col-start-1 row-start-1 flex items-center px-4 sm:px-6 lg:w-64">
        <a href="#domain" aria-label="EPIC home" className="rounded-sm outline-none focus-visible:ring-2 focus-visible:ring-current focus-visible:ring-offset-4 focus-visible:ring-offset-top-navigation">
          <EpicWordmark />
        </a>
      </div>
      <nav aria-label="EPIC pages" className="col-span-2 row-start-2 flex min-w-0 items-center overflow-x-auto px-2 sm:col-span-1 sm:col-start-2 sm:row-start-1 sm:px-4">
        <ul className="flex w-max shrink-0 items-center gap-1">
          {viewModel.primaryNavigation.map((item) => (
            <li key={item.id}>
              <a
                href={`#${item.id}`}
                aria-current={activePage === item.id ? "page" : undefined}
                className={cn(
                  "inline-flex h-9 items-center rounded-md px-2 text-[10px] font-semibold tracking-[0.1em] whitespace-nowrap outline-none transition-colors hover:bg-top-navigation-accent hover:text-top-navigation-foreground focus-visible:ring-2 focus-visible:ring-current sm:px-4 sm:text-xs",
                  activePage === item.id ? "bg-top-navigation-accent" : "text-top-navigation-foreground/75",
                )}
              >
                {item.title}
              </a>
            </li>
          ))}
        </ul>
      </nav>
      <div className="col-start-2 row-start-1 flex min-w-0 items-center justify-end gap-1.5 px-2 sm:col-start-3 sm:gap-2 sm:px-4">
        {workspaceControl}
        <a href="#settings" aria-label="Settings" aria-current={activePage === "settings" ? "page" : undefined}
          className="inline-flex size-8 shrink-0 items-center justify-center rounded-md outline-none hover:bg-top-navigation-accent focus-visible:ring-2 focus-visible:ring-current">
          <Settings2 className="size-4" aria-hidden="true" />
        </a>
        <ThemeSwitch />
      </div>
    </header>
  )
}
