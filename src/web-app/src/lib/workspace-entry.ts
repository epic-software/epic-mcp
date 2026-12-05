import type { WorkspaceIdentity } from "./workspace-gateway.ts"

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
  context?: WorkspaceContext
  selectionSource?: "thread" | "project" | "explicit" | null
}

export interface RepositoryFolderListing {
  path: string
  parent: string | null
  folders: { name: string; path: string }[]
}

export interface WorkspaceRepositoryDraft {
  path: string
  name: string
  shortKey: string
}

export interface WorkspaceSetupGateway {
  linkWorkspaceContext: (workspaceId: string, context: WorkspaceContext, scope: "thread" | "project", signal?: AbortSignal, confirmed?: boolean) => Promise<WorkspaceContextSelection>
  unlinkWorkspaceContext: (context: WorkspaceContext, scope: "thread" | "project", signal?: AbortSignal) => Promise<WorkspaceContextSelection>
  resolveWorkspaceContext: (context: WorkspaceContext, signal?: AbortSignal) => Promise<WorkspaceContextSelection>
  browseFolders: (path?: string, signal?: AbortSignal) => Promise<RepositoryFolderListing>
  launchWorkspace: (draftId: string, name: string, repositories: WorkspaceRepositoryDraft[]) => Promise<WorkspaceIdentity>
}
