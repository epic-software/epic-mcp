import { cn } from "@/lib/utils"
import type { ShellViewModel } from "@/viewmodels/app-shell"

export function AppHeader({ viewModel, activePage }: { viewModel: ShellViewModel; activePage: string }) {
  return (
    <header className="fixed inset-x-0 top-0 z-30 flex h-(--app-header-height) flex-col border-b border-slate-700 bg-[#101a26] text-slate-100 sm:flex-row">
      <div className="flex h-12 shrink-0 items-center px-4 sm:h-14 sm:w-36 sm:px-6 md:w-64">
        <a href="#domain" aria-label="EPIC home" className="rounded-sm font-brand text-[26px] leading-none outline-none focus-visible:ring-2 focus-visible:ring-sky-300 focus-visible:ring-offset-4 focus-visible:ring-offset-[#101a26]">
          EPIC
        </a>
      </div>
      <nav aria-label="EPIC pages" className="flex h-12 min-w-0 items-center overflow-x-auto px-2 sm:h-14 sm:px-4">
        <ul className="flex w-max shrink-0 items-center gap-1">
          {viewModel.primaryNavigation.map((item) => (
            <li key={item.id}>
              <a
                href={`#${item.id}`}
                aria-current={activePage === item.id ? "page" : undefined}
                className={cn(
                  "inline-flex h-9 items-center rounded-md px-2 text-[10px] font-semibold tracking-[0.1em] whitespace-nowrap outline-none transition-colors hover:bg-slate-700/60 hover:text-white focus-visible:ring-2 focus-visible:ring-sky-300 sm:px-4 sm:text-xs",
                  activePage === item.id ? "bg-slate-700 text-white" : "text-slate-300",
                )}
              >
                {item.title}
              </a>
            </li>
          ))}
        </ul>
      </nav>
    </header>
  )
}
