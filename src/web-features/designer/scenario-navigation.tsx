import { Children, Fragment, useId, useState, type DragEvent, type KeyboardEvent, type ReactNode } from "react"
import { ChevronRight, Plus } from "lucide-react"
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@epic/web-ui/components/collapsible"
import { SidebarMenu, SidebarMenuItem, SidebarMenuSub, SidebarMenuSubButton, SidebarMenuSubItem } from "@epic/web-ui/components/sidebar-menu"
import { useWrites } from "../host.tsx"
import { scenarioBlocks, scenarioMoveOrder, type Scenario, type ScenarioSection } from "./scenario-model.ts"

const menuRow = "h-auto min-h-8 w-full translate-x-0 cursor-pointer py-1.5 text-start whitespace-normal"
const dropMarker = "relative before:pointer-events-none before:absolute before:inset-x-0 before:z-10 before:h-0.5 before:rounded-full before:bg-ring before:opacity-0 data-[drop]:before:opacity-100 data-[drop=before]:before:top-0 data-[drop=after]:before:bottom-0"
type DropEdge = "before" | "after"

function ScenarioBranch({ title, containsCurrent, section, children, drop, overview }: {
  title: string
  containsCurrent: boolean
  section?: boolean
  children: ReactNode
  drop?: ReturnType<ReturnType<typeof useScenarioDrop>["target"]>
  overview?: { active: boolean; open: () => void }
}) {
  return <Collapsible asChild defaultOpen>
    <SidebarMenuItem>
      <div className={`${dropMarker} flex min-w-0 items-center`} {...drop}>
        {overview ? <>
          <SidebarMenuSubButton isActive={overview.active} className={`${menuRow} min-w-0 flex-1 wrap-anywhere font-semibold`}>
            <button type="button" aria-current={overview.active ? "page" : undefined} onClick={overview.open}>{title}</button>
          </SidebarMenuSubButton>
          {Children.count(children) > 0 && <CollapsibleTrigger asChild>
            <button type="button" aria-label={`${title} subpages`}
              className="group/branch flex size-8 shrink-0 items-center justify-center rounded-md text-muted-foreground hover:bg-sidebar-accent hover:text-sidebar-accent-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sidebar-ring">
              <ChevronRight size={16} className="motion-safe:transition-transform group-data-[state=open]/branch:rotate-90" aria-hidden />
            </button>
          </CollapsibleTrigger>}
        </> : <CollapsibleTrigger asChild>
          <SidebarMenuSubButton className={`${menuRow} gap-1.5 font-semibold ${section ? "bg-sidebar-foreground/5" : ""}`}>
            <button type="button" className="group/branch data-current:data-[state=closed]:bg-accent data-current:data-[state=closed]:text-signal"
              data-current={containsCurrent || undefined}>
              <ChevronRight className="text-muted-foreground motion-safe:transition-transform group-data-[state=open]/branch:rotate-90" aria-hidden />
              {title}
            </button>
          </SidebarMenuSubButton>
        </CollapsibleTrigger>}
      </div>
      <CollapsibleContent asChild>
        <SidebarMenuSub aria-label={title} className="mx-0 ms-4 mt-1 translate-x-0 gap-0.5 px-0 ps-2">
          {children}
        </SidebarMenuSub>
      </CollapsibleContent>
    </SidebarMenuItem>
  </Collapsible>
}

function useScenarioDrop(disabled: boolean, onOrder: (section: ScenarioSection, order: Scenario[]) => void) {
  const [drag, setDrag] = useState<{ section: string; id: string; group: string }>()
  const [hover, setHover] = useState<{ key: string; edge: DropEdge }>()
  function finish() {
    setDrag(undefined)
    setHover(undefined)
  }

  function move(section: ScenarioSection, id: string, anchorId: string, edge: DropEdge) {
    if (disabled) return
    const order = scenarioMoveOrder(section, id, anchorId, edge)
    if (order) onOrder(section, order)
  }

  function target(section: ScenarioSection, anchorId: string, group: string, key: string) {
    const valid = !disabled && drag?.section === section.title && drag.group === group && drag.id !== anchorId
    return {
      "data-drop": valid && hover?.key === key ? hover.edge : undefined,
      onDragOver(event: DragEvent<HTMLDivElement>) {
        if (!valid) return
        event.preventDefault()
        event.dataTransfer.dropEffect = "move"
        const edge = dropEdge(event)
        if (hover?.key !== key || hover.edge !== edge) setHover({ key, edge })
      },
      onDragLeave(event: DragEvent<HTMLDivElement>) {
        if (event.relatedTarget instanceof Node && event.currentTarget.contains(event.relatedTarget)) return
        setHover(current => current?.key === key ? undefined : current)
      },
      onDrop(event: DragEvent<HTMLDivElement>) {
        if (!valid || !drag) return
        event.preventDefault()
        move(section, drag.id, anchorId, dropEdge(event))
        finish()
      },
    }
  }

  return {
    start(event: DragEvent<HTMLButtonElement>, section: ScenarioSection, scenario: Scenario, group: string) {
      if (disabled) {
        event.preventDefault()
        return
      }

      event.dataTransfer.effectAllowed = "move"
      event.dataTransfer.setData("text/plain", scenario.title)
      setDrag({ section: section.title, id: scenario.id, group })
    },
    finish,
    draggingId: drag?.id,
    move,
    target,
  }
}

function dropEdge(event: DragEvent<HTMLDivElement>): DropEdge {
  const row = event.currentTarget.getBoundingClientRect()
  return event.clientY < row.top + row.height / 2 ? "before" : "after"
}

export function ScenarioNavigation({ sections, selected, onSelect, onCreate, onOrder, editing, savingOrder, savedOrder, orderError }: {
  sections: ScenarioSection[]
  selected?: string
  onSelect: (id: string) => void
  onCreate: (section: ScenarioSection) => void
  onOrder: (section: ScenarioSection, order: Scenario[]) => void
  editing: boolean
  savingOrder: boolean
  savedOrder: boolean
  orderError?: string
}) {
  const instructions = useId()
  const may = useWrites("designer")
  const mayReorder = may("reorderScenarios")
  const disabled = editing || savingOrder || !mayReorder
  const drag = useScenarioDrop(disabled, onOrder)

  function scenarioItem(section: ScenarioSection, scenario: Scenario, group: string, peers: string[]) {
    const current = selected === scenario.id
    const canReorder = !disabled && peers.length > 1
    function moveByKey(event: KeyboardEvent<HTMLButtonElement>) {
      if (!event.altKey || (event.key !== "ArrowUp" && event.key !== "ArrowDown")) return
      event.preventDefault()
      const up = event.key === "ArrowUp"
      const anchor = peers[peers.indexOf(scenario.id) + (up ? -1 : 1)]
      if (anchor !== undefined) drag.move(section, scenario.id, anchor, up ? "before" : "after")
    }

    return <SidebarMenuSubItem key={`scenario-${scenario.id}`} data-scenario={scenario.id}>
      <div className={dropMarker} {...drag.target(section, scenario.id, group, `scenario-${scenario.id}`)}>
        <SidebarMenuSubButton isActive={current}
          className={`${menuRow} wrap-anywhere data-[active=true]:font-semibold data-[dragging=true]:opacity-50 ${canReorder ? "cursor-grab active:cursor-grabbing select-none" : ""}`}>
          <button type="button" aria-current={current ? "page" : undefined}
            aria-describedby={canReorder ? instructions : undefined}
            aria-keyshortcuts={canReorder ? "Alt+ArrowUp Alt+ArrowDown" : undefined}
            draggable={canReorder} data-dragging={drag.draggingId === scenario.id || undefined}
            onClick={() => onSelect(scenario.id)}
            onDragStart={event => drag.start(event, section, scenario, group)} onDragEnd={drag.finish}
            onKeyDown={canReorder ? moveByKey : undefined}>
            {scenario.title}
          </button>
        </SidebarMenuSubButton>
      </div>
    </SidebarMenuSubItem>
  }

  return <nav aria-label="Scenarios" className="space-y-2 border-t px-3 py-4">
    <h2 className="px-2 text-xs font-semibold uppercase tracking-wide text-muted-foreground">Scenario's</h2>
    {mayReorder && <p id={instructions} className="sr-only">Drag the scenario or press Alt with the up or down arrow key to reorder it within its section or group.</p>}
    <p role="status" className={savingOrder ? "px-2 text-xs text-muted-foreground" : "sr-only"}>
      {savingOrder ? "Saving scenario order…" : savedOrder ? "Scenario order saved." : ""}
    </p>
    {orderError && <p role="alert" className="px-2 text-xs text-destructive">{orderError}</p>}
    <SidebarMenu className="gap-2">
      {(sections.length ? sections : [{ title: "", order: 2147483647, scenarios: [] }]).map(section => {
        const blocks = scenarioBlocks(section)
        const topLevelPeers = blocks.map(block => block.scenarios[0].id)
        const items = <>
          {blocks.map(({ group, scenarios }) => {
            if (!group) return scenarioItem(section, scenarios[0], "", topLevelPeers)
            const overview = scenarios.find(item => item.narrative.placement?.isGroupOverview)
            const subpages = scenarios.filter(item => item !== overview)
            const peers = subpages.map(item => item.id)
            return <ScenarioBranch key={`group-${group}`} title={group} containsCurrent={scenarios.some(item => item.id === selected)}
              overview={overview ? { active: overview.id === selected, open: () => onSelect(overview.id) } : undefined}
              drop={drag.target(section, scenarios[0].id, "", `branch-${group}`)}>
              {subpages.map(scenario => scenarioItem(section, scenario, group, peers))}
            </ScenarioBranch>
          })}
          {may("createScenario") && <SidebarMenuSubItem>
            <SidebarMenuSubButton className={`${menuRow} text-muted-foreground`}>
              <button type="button" aria-label={section.title ? `New process in ${section.title}` : "New process"}
                disabled={savingOrder} onClick={() => onCreate(section)}>
                <Plus aria-hidden /> New process
              </button>
            </SidebarMenuSubButton>
          </SidebarMenuSubItem>}
        </>
        return section.title
          ? <ScenarioBranch key={section.title} title={section.title} section
              containsCurrent={section.scenarios.some(item => item.id === selected)}>
              {items}
            </ScenarioBranch>
          : <Fragment key={section.title}>{items}</Fragment>
      })}
    </SidebarMenu>
  </nav>
}
