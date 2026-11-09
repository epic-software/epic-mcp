import { Settings2 } from "lucide-react"
import { EpicWordmark } from "@epic/web-ui/components/epic-wordmark"
import { ThemeSwitch } from "@epic/web-ui/components/theme-switch"
import { cn } from "@/lib/utils"
import type { ShellViewModel } from "@/viewmodels/app-shell"

export function AppHeader({ viewModel, activePage }: { viewModel: ShellViewModel; activePage: string }) {
  return (
    <header className="fixed inset-x-0 top-0 z-30 flex h-(--app-header-height) flex-col border-b border-top-navigation-accent bg-top-navigation text-top-navigation-foreground sm:flex-row">
      <div className="flex h-12 shrink-0 items-center px-4 sm:h-14 sm:w-36 sm:px-6 md:w-64">
        <a href="#domain" aria-label="EPIC home" className="rounded-sm outline-none focus-visible:ring-2 focus-visible:ring-current focus-visible:ring-offset-4 focus-visible:ring-offset-top-navigation">
          <EpicWordmark />
        </a>
      </div>
      <nav aria-label="EPIC pages" className="flex h-12 min-w-0 items-center overflow-x-auto px-2 sm:h-14 sm:flex-1 sm:px-4">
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
      <div className="absolute top-2 right-3 flex h-8 items-center gap-3 sm:static sm:h-14 sm:shrink-0 sm:px-5"><a href="#settings" aria-label="Settings" aria-current={activePage === "settings" ? "page" : undefined} className="inline-flex size-8 items-center justify-center rounded-md outline-none hover:bg-top-navigation-accent focus-visible:ring-2 focus-visible:ring-current"><Settings2 className="size-4" aria-hidden="true" /></a><ThemeSwitch /></div>
    </header>
  )
}
