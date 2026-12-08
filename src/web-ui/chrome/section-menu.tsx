import type { PageSection } from "../contracts/epic-module.ts"
import { buttonVariants } from "../components/button.tsx"
import { cn } from "../utils.ts"

export function SectionMenu({ section }: { section: PageSection }) {
  return <nav aria-label={section.label} className="flex flex-wrap gap-1 p-3 sm:flex-col">
    {section.items.map(item => <a key={item.href} href={item.href} aria-current={item.active ? "page" : undefined}
      className={cn(buttonVariants({ variant: item.active ? "secondary" : "ghost", size: "sm" }), "justify-start")}>{item.label}</a>)}
  </nav>
}
