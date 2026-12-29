"use client"

import { useState, useSyncExternalStore, type ReactNode } from "react"
import { Check, ChevronDown, Menu } from "lucide-react"
import { Collapsible, Popover } from "radix-ui"
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "../components/dropdown-menu.tsx"

interface Destination {
  label: string
  href: string
  current?: boolean
}

interface Section {
  title: string
  places: readonly Destination[]
}

interface NavigationProps {
  brand: ReactNode
  switcher?: ReactNode
  actions: ReactNode
  sections: readonly Section[]
  workspace: string
}

// Unmount the open panel when its trigger leaves the layout. The initial server render needs no window.
const narrow = () => window.matchMedia("(max-width: 700px)")
function subscribe(changed: () => void) {
  const media = narrow()
  media.addEventListener("change", changed)
  return () => media.removeEventListener("change", changed)
}

function Entry({ section: { title, places } }: { section: Section }) {
  const current = places.some(place => place.current)
  if (places.length === 1)
    return <a className="epic-entry" href={places[0].href} data-current={current || undefined}
      aria-current={current ? "page" : undefined}>{title}</a>
  return <DropdownMenu modal={false}>
    <DropdownMenuTrigger className="epic-entry" data-current={current || undefined} aria-current={current || undefined}>
      {title}<ChevronDown aria-hidden/>
    </DropdownMenuTrigger>
    <DropdownMenuContent className="epic-destinations" align="start" alignOffset={-17} sideOffset={0}
      collisionPadding={8} aria-label={title}>
      {places.map(place => <DropdownMenuItem asChild key={place.href}>
        <a href={place.href} aria-current={place.current ? "page" : undefined}>
          {place.label}{place.current && <Check aria-hidden/>}
        </a>
      </DropdownMenuItem>)}
    </DropdownMenuContent>
  </DropdownMenu>
}

function Compact({ sections, workspace }: Pick<NavigationProps, "sections" | "workspace">) {
  const [expanded, setExpanded] = useState<string>()
  return <Popover.Root onOpenChange={() => setExpanded(undefined)}>
    <Popover.Trigger className="epic-fold" aria-label="Open menu"><Menu aria-hidden/></Popover.Trigger>
    <Popover.Portal>
      <Popover.Content className="epic-destinations epic-compact" align="start" sideOffset={8} collisionPadding={8}
        aria-label={workspace} onEscapeKeyDown={event => {
          if (expanded) {
            event.preventDefault()
            setExpanded(undefined)
          }
        }}>
        <nav aria-label="Workspace pages">
          {sections.map(({ title, places }) => places.length === 1
            ? <Popover.Close asChild key={title}>
                <a className="epic-entry" href={places[0].href} aria-current={places[0].current ? "page" : undefined}>{title}</a>
              </Popover.Close>
            : <Collapsible.Root key={title} open={expanded === title} onOpenChange={open => setExpanded(open ? title : undefined)}>
                <Collapsible.Trigger className="epic-entry" aria-current={places.some(place => place.current) || undefined}>
                  {title}<ChevronDown aria-hidden/>
                </Collapsible.Trigger>
                <Collapsible.Content>
                  {places.map(place => <Popover.Close key={place.href} asChild>
                    <a href={place.href} aria-current={place.current ? "page" : undefined}>
                      {place.label}{place.current && <Check aria-hidden/>}
                    </a>
                  </Popover.Close>)}
                </Collapsible.Content>
              </Collapsible.Root>)}
        </nav>
      </Popover.Content>
    </Popover.Portal>
  </Popover.Root>
}

/** Equal outside columns keep the destinations centered as workspace and profile names change. */
export function WorkspaceNavigation({ brand, switcher, actions, sections, workspace }: NavigationProps) {
  const compact = useSyncExternalStore(subscribe, () => narrow().matches, () => false)
  return <nav className="epic-workspace-nav group/bar" aria-label="Main">
    <div className="epic-start">
      {compact && sections.length > 0 && <Compact sections={sections} workspace={workspace}/>}
      {brand}
      {switcher}
    </div>
    {!compact && sections.length > 0 && <div data-menus="">
      {sections.map(section => <Entry key={section.title} section={section}/>)}
    </div>}
    <div className="epic-actions">{actions}</div>
  </nav>
}
