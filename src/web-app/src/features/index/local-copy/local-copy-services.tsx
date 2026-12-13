import { createContext, useMemo, type ReactNode } from "react"
import type { PageContext } from "@epic/web-ui/contracts"
import type { IndexStorage } from "../index-navigation"
import { createArrivals, type Arrivals } from "./arrivals"
import type { LocalCopyTools } from "./local-copy"
import { createLocalCopyTools } from "./local-copy-tools"

/** What the pages of a connected installation need to compare an index in its two places, fetch it and publish it. */
export interface LocalCopyServices {
  tools: LocalCopyTools
  arrivals: Arrivals
  /** Registers a workspace of the host on this PC under its own ID. Absent when this installation cannot do that. */
  join?: (id: string, name: string) => Promise<unknown>
}

/** Provided in a connected installation only. A standalone one has one place for its indexes, so it has no marks and no actions. */
export const LocalCopyServicesContext = createContext<LocalCopyServices | undefined>(undefined)

/** A fetch starts on the pages of the host and ends on those of this PC, so its result lives with the launch and not with a page. */
const arrivalsOf = (launch: PageContext["scopes"]["launch"]) => launch.store("index.local-copy.arrival", createArrivals)

export function LocalCopyServicesProvider({ context, children }: { context: PageContext; children: ReactNode }) {
  const { joinWorkspace: join, scopes: { launch }, services: { bridge } } = context
  const services = useMemo(() => ({ tools: createLocalCopyTools(bridge), arrivals: arrivalsOf(launch), join }), [bridge, join, launch])
  return <LocalCopyServicesContext.Provider value={services}>{children}</LocalCopyServicesContext.Provider>
}

/**
 * The workspace of the local copy that was just opened, when it is not the one selected on this PC. The Local indexes
 * page then starts there, so the copy is on screen. Nothing is selected or linked for the rest of Epic.
 */
export function arrivedWorkspace(context: PageContext, storage?: IndexStorage): string | undefined {
  const workspaceId = storage === "local" ? arrivalsOf(context.scopes.launch).getSnapshot()?.index.workspaceId : undefined
  return workspaceId === context.workspace?.id ? undefined : workspaceId
}
