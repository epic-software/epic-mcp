export type ScenarioScope = { workspaceId: string; domainId: string }

export type ScenarioPlacement = {
  section: string
  group?: string | null
  sectionOrder: number
  position: number
  isGroupOverview?: boolean
}

export type ScenarioNarrative = {
  businessPurpose: string
  startingFacts: { preconditions: string[]; assumptions: string[] }
  interaction: { participant: string; trigger: string; informationUsed: string[]; actions: string[] }
  successfulOutcome: string[]
  alternativeOutcomes: { title: string; outcome: string; unresolved: string | null }[]
  openQuestions: { question: string; blocks: string }[]
  sourceSections: string
  placement?: ScenarioPlacement | null
  processDiagram?: string | null
}

export type Scenario = {
  id: string
  title: string
  narrative: ScenarioNarrative
  processFlowId: string | null
  version: number
}

export type ScenarioSection = {
  title: string
  order: number
  scenarios: Scenario[]
}

/** What a workspace answered when asked for its work-item providers. Undefined while the answer is pending. */
export type WorkItemProviderRead =
  | { data: { connections: { id: string; provider: string; serviceUrl: string }[] }; error?: never }
  | { data?: never; error: string }
  | undefined

/** What a scenario answered when asked for its links. Undefined while the answer is pending or when nothing asked. */
export type WorkItemLinkRead = { data: { references: unknown[] }; error?: never } | { data?: never; error: string } | undefined

/**
 * A scenario shows work items when its workspace has a provider for them, or when it has links from an earlier one.
 * A failed read keeps them visible, so the failure is shown and not mistaken for a workspace without a provider.
 */
export function showsWorkItems(providers: WorkItemProviderRead, links?: WorkItemLinkRead): boolean {
  if (providers === undefined) return false
  if (providers.error !== undefined || providers.data.connections.length > 0) return true
  return links !== undefined && (links.error !== undefined || links.data.references.length > 0)
}

export function scenarioSections(scenarios: Scenario[]): ScenarioSection[] {
  const sections = new Map<string, ScenarioSection>()
  for (const scenario of scenarios) {
    const placement = scenario.narrative.placement
    const title = placement?.section ?? ""
    const order = placement?.sectionOrder ?? 2147483647
    const section = sections.get(title) ?? { title, order, scenarios: [] }
    section.order = Math.min(section.order, order)
    section.scenarios.push(scenario)
    sections.set(title, section)
  }
  for (const section of sections.values()) {
    section.scenarios.sort((a, b) =>
      (a.narrative.placement?.position ?? 0) - (b.narrative.placement?.position ?? 0) || a.title.localeCompare(b.title) || a.id.localeCompare(b.id))
  }
  return [...sections.values()].sort((a, b) => a.order - b.order || a.title.localeCompare(b.title))
}

export function scenarioBlocks(section: ScenarioSection) {
  const blocks: { group: string; scenarios: Scenario[] }[] = []
  const groups = new Map<string, Scenario[]>()
  for (const scenario of section.scenarios) {
    const group = scenario.narrative.placement?.group ?? ""
    const members = group && groups.get(group)
    if (members) {
      members.push(scenario)
    } else {
      const scenarios = [scenario]
      blocks.push({ group, scenarios })
      if (group) groups.set(group, scenarios)
    }
  }
  return blocks
}

export function scenarioMoveOrder(section: ScenarioSection, id: string, anchorId: string, edge: "before" | "after") {
  if (id === anchorId) return

  const blocks = scenarioBlocks(section)
  const from = blocks.findIndex(block => block.scenarios.some(scenario => scenario.id === id))
  const to = blocks.findIndex(block => block.scenarios.some(scenario => scenario.id === anchorId))
  if (from < 0 || to < 0) return

  if (blocks[from].group) {
    if (from !== to) return
    const siblings = blocks[from].scenarios
    if (!move(siblings, siblings.findIndex(scenario => scenario.id === id), siblings.findIndex(scenario => scenario.id === anchorId))) return
  } else if (!move(blocks, from, to)) {
    return
  }
  return blocks.flatMap(block => block.scenarios)

  function move<T>(items: T[], source: number, target: number) {
    const destination = target + Number(edge === "after") - Number(source < target)
    if (source === destination) return false
    const [item] = items.splice(source, 1)
    items.splice(destination, 0, item)
    return true
  }
}
