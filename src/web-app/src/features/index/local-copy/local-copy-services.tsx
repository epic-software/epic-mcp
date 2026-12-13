import { createContext, useMemo, type ReactNode } from "react"
import type { PageContext } from "@epic/web-ui/contracts"
import { createArrivals, type Arrivals } from "./arrivals"
import { createDestinations, type Destinations } from "./destinations"
import type { LocalCopyTools } from "./local-copy"
import { createLocalCopyTools } from "./local-copy-tools"

/** What the pages of a connected installation need to compare an index in its two places, fetch it and publish it. */
export interface LocalCopyServices {
  tools: LocalCopyTools
  arrivals: Arrivals
  destinations: Destinations
  /** Registers a workspace of the host on this PC under its own ID. Absent when this installation cannot do that. */
  join?: (id: string, name: string) => Promise<unknown>
}

/** Provided in a connected installation only. A standalone one has one place for its indexes, so it has no marks and no actions. */
export const LocalCopyServicesContext = createContext<LocalCopyServices | undefined>(undefined)

// A fetch starts on the pages of the host and ends on those of this PC, so what it brought and where it leads outlive a
// page. They belong to the workspace selected on this PC: when the person selects another one, neither leads anywhere.
type SelectedWorkspace = PageContext["scopes"]["workspace"]
const arrivalsOf = (selected: SelectedWorkspace) => selected.store("index.local-copy.arrival", createArrivals)
const destinationsOf = (selected: SelectedWorkspace) => selected.store("index.local-copy.destinations", createDestinations)

export function LocalCopyServicesProvider({ context, children }: { context: PageContext; children: ReactNode }) {
  const { joinWorkspace: join, scopes: { workspace: selected }, services: { bridge } } = context
  const services = useMemo(() => ({
    tools: createLocalCopyTools(bridge), arrivals: arrivalsOf(selected), destinations: destinationsOf(selected), join,
  }), [bridge, join, selected])
  return <LocalCopyServicesContext.Provider value={services}>{children}</LocalCopyServicesContext.Provider>
}

/**
 * The workspace of an index that the person opened in its other place, when the address is of its page and it is not the
 * workspace selected on this PC. The pages of the storage then start there, so the index is on screen. Nothing is
 * selected or linked for the rest of Epic.
 */
export function openedWorkspace(context: PageContext, hash: string): string | undefined {
  const workspaceId = destinationsOf(context.scopes.workspace).workspaceOf(hash)
  return workspaceId === context.workspace?.id ? undefined : workspaceId
}
