import type { ComponentType, ReactNode } from "react"
import { match, type Route, type RouteParams, type ViewId } from "../router/route.ts"
import type { LinkBridge, MessageBridge, ToolBridge } from "../tools/tool-client.ts"
import type { ResourceReader } from "../diagram-renderer.ts"
import type { Scope } from "../scope.ts"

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

export type WorkspaceSelectionSource = "thread" | "project" | "explicit" | "recent"

export type WorkspaceEntry = ({ mode: "workspace" } | { mode: "setup"; firstWorkspace: boolean; draftId: string }) & {
  workspace?: WorkspaceIdentity
  workspaces: WorkspaceIdentity[]
  reviewsAvailable: boolean
  canLinkWorkspaces: boolean
  context?: WorkspaceContext
  selectionSource?: WorkspaceSelectionSource | null
}

/** The key of the Workspace setup draft in the launch scope. The feature holds the draft under it, and the shell discards it when setup is left. */
export const workspaceSetupDraft = (draftId: string) => `workspace.setup:${draftId}`


export type EpicBridge = ToolBridge & LinkBridge & MessageBridge & ResourceReader

export interface PageContext {
  workspace?: WorkspaceIdentity
  workspaceSelectionSource?: WorkspaceSelectionSource
  workspaceEntry?: WorkspaceEntry
  workspaces?: readonly WorkspaceIdentity[]
  workspacePending: boolean
  workspaceError?: string
  catalogError?: string
  hasLaunchCatalog: boolean
  requestedWorkspaceId?: string
  retryWorkspace?: () => void
  workspaceUnavailable: boolean
  active: boolean
  section?: PageSection
  checkoutActions: readonly CheckoutAction[]
  checkoutDetails?: (repositoryId: string, worktreeId: string) => string
  /** When browser history has already moved, the guard needs the page that still owns the draft. */
  leavePage: (apply: () => void, from?: string) => void
  /** Opens the page that was open before Settings. It asks first about an unsaved edit. */
  leaveSettings: () => void
  services: { bridge: EpicBridge; indexSummariesAvailable: boolean }
  /**
   * Where a feature keeps what must outlive its components. `launch` holds what belongs to no workspace and lives until
   * the host launches Epic again. `workspace` holds what belongs to the selected workspace and ends when another one is committed.
   */
  scopes: { launch: Scope; workspace: Scope }
  addWorkspace: (workspace: WorkspaceIdentity) => void
  /**
   * Registers a workspace on this PC under the ID of one that exists elsewhere, without repositories, and adds it to
   * the workspaces of this launch. A connected installation joins a workspace of its host this way. It selects
   * nothing. Absent when the installation has no Workspace view, whose tool does the registering.
   */
  joinWorkspace?: (id: string, name: string) => Promise<WorkspaceIdentity>
  discoverWorkspaces: (workspaces: WorkspaceIdentity[]) => void
  setWorkspaceDestination?: (hash: string, destination: string) => void
  selectWorkspace: (workspace: WorkspaceIdentity) => Promise<void>
  /** Keeps the workspace selection until the work settles, for example a launch whose result will be opened. */
  holdWorkspaceSelection: <T>(work: Promise<T>) => Promise<T>
  openWithoutLinking: (workspace?: WorkspaceIdentity) => void
}

export interface PageSection {
  label: string
  items: readonly { label: string; href: string; active: boolean }[]
}

export interface CheckoutAction {
  label: string
  icon?: ReactNode
  href(checkout: { repositoryId: string; branch: string | null }): string | undefined
}

export interface EpicPage {
  nav?: { label: string; href: string; order: number }
  section?: { id: string; entry?: { label: string; href: string; order: number } }
  needsWorkspace?: boolean
  missingWorkspace?: (context: PageContext) => ReactNode
  workspaceDestination?: string
  resolve(hash: string): ResolvedPage | undefined
}

export interface ResolvedPage {
  location: unknown
  render(context: PageContext): ReactNode
}

/**
 * A host capability a feature needs. The shell maps each one to its availability. `connected` holds in an
 * installation that is connected to a host, where Index has the indexes on the host next to the ones on this PC.
 */
export type FeatureRequirement = "reviews" | "connected"

export interface EpicFeature {
  view: ViewId
  title?: string
  home?: string
  requires?: FeatureRequirement
  usesWorkspaceEntry?: boolean
  checkoutActions?: readonly CheckoutAction[]
  checkoutDetails?: PageContext["checkoutDetails"]
  showsNavigation?: (context: PageContext) => boolean
  /** Provides state to every page of the feature's view, so it survives navigation between those pages. */
  Scope?: ComponentType<{ context: PageContext; hash: string; location: unknown; children: ReactNode }>
  pages: readonly EpicPage[]
}

/** An entry in the top navigation for a page that another feature of the same view serves. It resolves no address itself. */
export function navigationEntry(nav: NonNullable<EpicPage["nav"]>): EpicPage {
  return { nav, resolve: () => undefined }
}

export function page<P extends Route>(route: P, options: Omit<EpicPage, "resolve">,
  render: (params: RouteParams<P>, context: PageContext, hash: string) => ReactNode): EpicPage
export function page<P extends Route, Location>(route: P, options: Omit<EpicPage, "resolve">,
  render: (params: Location, context: PageContext, hash: string) => ReactNode,
  location: (params: RouteParams<P>) => Location): EpicPage
export function page<P extends Route, Location = RouteParams<P>>(route: P, options: Omit<EpicPage, "resolve">,
  render: (params: Location, context: PageContext, hash: string) => ReactNode,
  location?: (params: RouteParams<P>) => Location): EpicPage {
  return {
    ...options,
    resolve(hash) {
      const params = match(route, hash)
      if (!params) return
      const resolved = location ? location(params) : params as Location
      return { location: resolved, render: context => render(resolved, context, hash) }
    },
  }
}
