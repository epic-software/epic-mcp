import { buttonVariants } from "../components/button.tsx"
import { cn } from "../utils.ts"

export interface PageSection {
  label: string
  items: readonly { label: string; href: string; active: boolean }[]
}

export function SectionMenu({ section }: { section: PageSection }) {
  return <nav aria-label={section.label} className="flex min-w-0 flex-col gap-1 p-3">
    {section.items.map(item => <a key={item.href} href={item.href} aria-current={item.active ? "page" : undefined}
      className={cn(buttonVariants({ variant: "ghost", size: "sm" }),
        "justify-start hover:bg-sidebar-accent hover:text-sidebar-accent-foreground focus-visible:ring-sidebar-ring aria-[current=page]:bg-sidebar-accent aria-[current=page]:text-sidebar-accent-foreground")}>{item.label}</a>)}
  </nav>
}
