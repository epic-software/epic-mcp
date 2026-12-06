import type { ComponentType, ReactNode } from "react"
import { match, type Route, type RouteParams, type ViewId } from "../router/route.ts"
import type { LinkBridge, MessageBridge, ToolBridge } from "../tools/tool-client.ts"
import type { ResourceReader } from "../diagram-renderer.ts"

export interface WorkspaceIdentity {
  id: string
  code: string
  name: string
  repositories?: WorkspaceRepositoryIdentity[]
}

export interface WorkspaceRepositoryIdentity {
  id: string
  name: string
}

export interface WorkspaceContext {
  authority: string
  threadId?: string | null
  projectId?: string | null
}

export interface WorkspaceContextSelection {
  workspaceId: string | null
  source: "thread" | "project" | null
  context: WorkspaceContext | null
  requiresConfirmation?: boolean
  requestedWorkspaceId?: string | null
}

export type WorkspaceEntry = ({ mode: "workspace" } | { mode: "setup"; firstWorkspace: boolean; draftId: string }) & {
  workspace?: WorkspaceIdentity
  workspaces: WorkspaceIdentity[]
  reviewsAvailable: boolean
  canLinkWorkspaces: boolean
  context?: WorkspaceContext
  selectionSource?: "thread" | "project" | "explicit" | null
}


export type EpicBridge = ToolBridge & LinkBridge & MessageBridge & ResourceReader

export interface PageContext {
  workspace?: WorkspaceIdentity
  workspaceEntry?: WorkspaceEntry
  workspaces?: readonly WorkspaceIdentity[]
  workspacePending: boolean
  workspaceError?: string
  retryWorkspace?: () => void
  workspaceUnavailable: boolean
  reviewsAvailable: boolean
  services: { bridge: EpicBridge }
  addWorkspace: (workspace: WorkspaceIdentity) => void
  discoverWorkspaces: (workspaces: WorkspaceIdentity[]) => void
  indexWorkspace?: WorkspaceIdentity
  indexWorkspaceChosen: boolean
  indexWorkspaceUnavailable: boolean
  setIndexWorkspaces: (workspaces: WorkspaceIdentity[]) => void
  openIndexWorkspace: (workspaceId: string) => void
  setWorkspaceDestination?: (hash: string, destination: string) => void
  selectWorkspace: (workspace: WorkspaceIdentity) => Promise<void>
  /** Keeps the workspace selection until the work settles, for example a launch whose result will be opened. */
  holdWorkspaceSelection: <T>(work: Promise<T>) => Promise<T>
  openWithoutLinking: (workspace?: WorkspaceIdentity) => void
}

export interface EpicPage {
  route: Route
  nav?: { label: string; href: string }
  needsWorkspace?: boolean
  workspaceDestination?: (hash: string) => string
  resolve(hash: string): ((context: PageContext) => ReactNode) | undefined
}

/** A host capability a feature needs. The shell maps each one to its availability. */
export type FeatureRequirement = "reviews"

export interface EpicFeature {
  id: string
  view: ViewId
  title?: string
  home?: string
  requires?: FeatureRequirement
  /** Provides state to every page of the feature's view, so it survives navigation between those pages. */
  Scope?: ComponentType<{ context: PageContext; hash: string; children: ReactNode }>
  pages: readonly EpicPage[]
}

export function page<P extends Route>(route: P, options: Omit<EpicPage, "route" | "resolve">,
  render: (params: RouteParams<P>, context: PageContext, hash: string) => ReactNode): EpicPage {
  return {
    route, ...options,
    resolve(hash) {
      const params = match(route, hash)
      return params && (context => render(params, context, hash))
    },
  }
}
