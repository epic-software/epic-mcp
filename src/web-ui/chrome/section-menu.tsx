import { useId } from "react"
import type { PageSection } from "../contracts/epic-module.ts"
import { buttonVariants } from "../components/button.tsx"
import { cn } from "../utils.ts"

export function SectionMenu({ section }: { section: PageSection }) {
  const heading = useId()
  return <nav aria-labelledby={heading} className="flex min-w-0 flex-col gap-1 p-3">
    <h2 id={heading} className="mb-1 px-2 text-xs font-medium uppercase tracking-wide text-muted-foreground">{section.label}</h2>
    {section.items.map(item => <a key={item.href} href={item.href} aria-current={item.active ? "page" : undefined}
      className={cn(buttonVariants({ variant: "ghost", size: "sm" }),
        "justify-start hover:bg-sidebar-accent hover:text-sidebar-accent-foreground focus-visible:ring-sidebar-ring aria-[current=page]:bg-sidebar-accent aria-[current=page]:text-sidebar-accent-foreground")}>{item.label}</a>)}
  </nav>
}
