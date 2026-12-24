import { useMemo, useState } from "react"
import { BookOpen, ChevronRight, FileText, Folder, History, Plus, Search, Upload } from "lucide-react"
import { Button } from "@epic/web-ui/components/button"
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@epic/web-ui/components/collapsible"
import { Input } from "@epic/web-ui/components/input"

import { dossierPagesByParent, filterDossierPages, type DossierLink } from "./dossier-model.ts"

export type DossierSection = "overview" | "uploads" | "activity"

const sections = [
  { id: "overview", title: "Main overview", icon: BookOpen },
  { id: "uploads", title: "Uploads & sources", icon: Upload },
  { id: "activity", title: "Activity log", icon: History },
] as const

const menuTextSize = "text-xs"
const menuRow = `${menuTextSize} h-auto min-w-0 justify-start rounded-md px-2 py-1.5 text-start whitespace-normal hover:bg-sidebar-accent hover:text-sidebar-accent-foreground aria-[current=page]:bg-accent aria-[current=page]:text-signal`

type PageListProps = {
  pages: Map<string | null, DossierLink[]>
  parent?: string | null
  selectedPage?: string
  disabled: boolean
  collapsed: ReadonlySet<string>
  onToggle: (pageId: string, open: boolean) => void
  onSelect: (page: DossierLink) => void
}

function DossierPageList(props: PageListProps) {
  const { pages, parent = null, selectedPage, disabled, collapsed, onToggle, onSelect } = props
  const children = pages.get(parent)
  if (!children?.length) return null

  const pageRow = menuRow + (parent ? " min-h-7 leading-4 font-normal" : " min-h-8")
  return <ul aria-label={parent === null ? "Topics" : undefined}
    className={parent ? "ms-3.5 min-w-0 space-y-0.5 border-s border-sidebar-border ps-2.5 py-0.5" : "space-y-0.5"}>
    {children.map((link) => {
      const active = selectedPage === link.pageId
      if (!pages.has(link.pageId)) return <li key={link.pageId}>
        <Button type="button" variant="ghost" className={pageRow + " w-full"}
          aria-current={active ? "page" : undefined} disabled={disabled} onClick={() => onSelect(link)}>
          {parent === null && <FileText aria-hidden />}
          <span className="min-w-0 wrap-anywhere">{link.title}</span>
        </Button>
      </li>

      const open = !collapsed.has(link.pageId)
      return <Collapsible key={link.pageId} asChild open={open}
        onOpenChange={(open) => onToggle(link.pageId, open)} disabled={disabled}>
        <li>
          <div className="flex min-w-0 items-center gap-1">
            <Button type="button" variant="ghost" className={pageRow + " flex-1"}
              aria-current={active ? "page" : undefined} disabled={disabled} onClick={() => onSelect(link)}>
              <Folder aria-hidden />
              <span className="min-w-0 wrap-anywhere">{link.title}</span>
            </Button>
            <CollapsibleTrigger asChild>
              <Button type="button" variant="ghost" size="icon-sm" className="group shrink-0"
                aria-label={`${open ? "Collapse" : "Expand"} ${link.title}`}>
                <ChevronRight className="size-4 shrink-0 text-muted-foreground motion-safe:transition-transform group-data-[state=open]:rotate-90" aria-hidden />
              </Button>
            </CollapsibleTrigger>
          </div>
          <CollapsibleContent>
            <DossierPageList {...props} parent={link.pageId} />
          </CollapsibleContent>
        </li>
      </Collapsible>
    })}
  </ul>
}

export function DossierNavigation({ pages, uploads, selectedSection, selectedPage, disabled, onSection, onPage, onNewPage }: {
  pages: DossierLink[]
  /** Whether the section of the sources also takes files. */
  uploads: boolean
  selectedSection?: DossierSection
  selectedPage?: string
  disabled: boolean
  onSection: (section: DossierSection) => void
  onPage: (page: DossierLink) => void
  /** Absent: nobody adds a page here. */
  onNewPage?: () => void
}) {
  const [query, setQuery] = useState("")
  const [collapsed, setCollapsed] = useState(() => new Set<string>())
  const [collapsedSearch, setCollapsedSearch] = useState(() => new Set<string>())
  const term = query.trim().toLowerCase()
  const pageGroups = useMemo(() => filterDossierPages(dossierPagesByParent(pages), term), [pages, term])
  const visibleSections = sections.map(section => section.id === "uploads" && !uploads ? { ...section, title: "Sources", icon: FileText } : section)
    .filter(({ title }) => title.toLowerCase().includes(term))

  function togglePage(pageId: string, open: boolean) {
    const update = term ? setCollapsedSearch : setCollapsed
    update((previous) => {
      const next = new Set(previous)
      if (open) next.delete(pageId)
      else next.add(pageId)
      return next
    })
  }

  return <aside aria-label="Dossier navigation" className="min-w-0 p-3">
    <div className="relative mb-4">
      <Search className="pointer-events-none absolute inset-s-2.5 top-1/2 size-4 -translate-y-1/2 text-muted-foreground" aria-hidden />
      <Input type="search" aria-label="Search navigation" placeholder="Search navigation…"
        className="h-8 bg-sidebar ps-8 text-sm shadow-none" value={query} onChange={(event) => {
          setQuery(event.target.value)
          setCollapsedSearch(new Set())
        }} />
    </div>
    <nav aria-label="Dossier topics and sources" className="space-y-4">
      {visibleSections.length > 0 && <div className="space-y-1">
        <h2 className="px-2 text-xs font-medium uppercase tracking-wide text-muted-foreground">Dossier</h2>
        <ul className="space-y-0.5">{visibleSections.map(({ id, title, icon: Icon }) => <li key={id}>
          <Button type="button" variant="ghost" className={menuRow + " min-h-8 w-full"}
            aria-current={selectedSection === id ? "page" : undefined} disabled={disabled} onClick={() => onSection(id)}>
            <Icon aria-hidden /> {title}
          </Button>
        </li>)}</ul>
      </div>}
      {(!term || pageGroups.has(null)) && <div className="space-y-1">
        <h2 className="px-2 text-xs font-medium uppercase tracking-wide text-muted-foreground">Topics</h2>
        <DossierPageList pages={pageGroups} selectedPage={selectedPage} disabled={disabled}
          collapsed={term ? collapsedSearch : collapsed} onToggle={togglePage} onSelect={onPage} />
        {!term && onNewPage && <Button type="button" variant="outline" size="sm" className={`${menuTextSize} w-full justify-start px-2`}
          disabled={disabled} onClick={onNewPage}><Plus aria-hidden /> Create page</Button>}
      </div>}
      {term && visibleSections.length === 0 && !pageGroups.has(null) &&
        <p role="status" className="px-2 text-sm text-muted-foreground">No matching navigation items.</p>}
    </nav>
  </aside>
}
