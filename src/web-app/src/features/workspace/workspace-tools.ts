import type { ToolBridge } from "@epic/web-ui/tools"
import type { WorkspaceIdentity } from "@epic/web-ui/contracts"
import type { WorkspaceChangesGateway } from "../../lib/workspace-gateway.ts"
import { repositoryChangeList, repositoryCommits, repositoryFolderListing, repositoryPatch, workspaceIdentity } from "../../lib/workspace-payloads.ts"
import { workspaceToolClient } from "../../lib/workspace-tool-client.ts"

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
  browseFolders: (path?: string, signal?: AbortSignal) => Promise<RepositoryFolderListing>
  launchWorkspace: (draftId: string, name: string, repositories: WorkspaceRepositoryDraft[]) => Promise<WorkspaceIdentity>
}

export function createWorkspaceTools(bridge: ToolBridge, workspaceId?: string): WorkspaceChangesGateway & WorkspaceSetupGateway {
  const { call, scoped } = workspaceToolClient(bridge, workspaceId)
  return {
    browseFolders: (path, signal) => call("workspace_browse_folders", path === undefined ? {} : { path }, repositoryFolderListing, signal),
    launchWorkspace: (draftId, name, repositories) => call("workspace_launch", { draftId, name, repositories }, workspaceIdentity),
    listRepositoryChanges: (repositoryId, comparison, signal, commit) => scoped("repository_changes_list", { repositoryId, comparison, ...(commit ? { commit } : {}) }, repositoryChangeList, signal),
    listRepositoryCommits: (repositoryId, query, signal) => scoped("repository_commits_list", { repositoryId, ...(query ? { query } : {}) }, repositoryCommits, signal),
    readRepositoryPatch: (repositoryId, { layer, path }, { headCommit, baseCommit, comparison, commit }, signal) =>
      scoped("repository_changes_patch", { repositoryId, layer, path, headCommit, baseCommit, comparison, commit }, repositoryPatch, signal),
  }
}
