import { useAccent } from "../components/accent-scope.tsx"
import { cn } from "../utils.ts"

const current = "aria-[current=page]:bg-white aria-[current=page]:text-slate-950 aria-[current=page]:shadow-xs aria-[current=page]:ring-1 aria-[current=page]:ring-slate-300 aria-[current=page]:ring-inset dark:aria-[current=page]:ring-transparent"
// The organization pages mark the current page in their accent.
const currentInOrganization = "aria-[current=page]:bg-primary/10 aria-[current=page]:font-semibold aria-[current=page]:text-primary"

export interface PageSection {
  label: string
  items: readonly { label: string; href: string; active: boolean }[]
}

export function SectionMenu({ section }: { section: PageSection }) {
  const accent = useAccent()
  return <nav aria-label={section.label} className="flex min-w-0 flex-col gap-1 p-3">
    {section.items.map(item => <a key={item.href} href={item.href} aria-current={item.active ? "page" : undefined}
      className={cn("rounded-lg px-3 py-2.5 text-sm font-medium text-muted-foreground hover:bg-sidebar-accent hover:text-sidebar-accent-foreground focus-visible:outline-2 focus-visible:outline-sidebar-ring", accent === "organization" ? currentInOrganization : current)}>{item.label}</a>)}
  </nav>
}
