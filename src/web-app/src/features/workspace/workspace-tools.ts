import type { ToolBridge } from "@epic/web-ui/tools"
import type { WorkspaceIdentity } from "@epic/web-ui/contracts"
import type { RepositoryFolderListing, RepositoryLinkRequest, WorkspaceChangesGateway, WorktreeStart } from "./workspace-contracts.ts"
import { checkoutOperation, repositoryAdopted, repositoryAdoption, repositoryCandidates, repositoryChangeList, repositoryCommits, repositoryDeleted,
  repositoryFolderListing, repositoryMainActivity, repositoryMainActivityLinks, repositoryPatch, repositorySync, repositoryWorktrees, workspaceIdentity, workspaceRepositories, worktree, worktreeRemoved } from "./workspace-payloads.ts"
import { workspaceToolClient } from "../../lib/workspace-tool-client.ts"

export interface WorkspaceRepositoryDraft {
  path: string
  name: string
  shortKey: string
}

export interface WorkspaceSetupGateway {
  browseFolders: (path?: string, signal?: AbortSignal) => Promise<RepositoryFolderListing>
  launchWorkspace: (draftId: string, name: string, repositories: WorkspaceRepositoryDraft[]) => Promise<WorkspaceIdentity>
}

/** The parser of each Workspace tool the app calls. Every call below takes it from here. */
export const workspaceParsers = {
  workspace_browse_folders: repositoryFolderListing,
  workspace_launch: workspaceIdentity,
  repository_changes_list: repositoryChangeList,
  repository_commits_list: repositoryCommits,
  repository_main_activity: repositoryMainActivity,
  repository_main_activity_links: repositoryMainActivityLinks,
  repository_changes_patch: repositoryPatch,
  workspace_repositories_list: workspaceRepositories,
  repository_worktrees_list: repositoryWorktrees,
  workspace_repositories_sync: repositorySync,
  workspace_repository_candidates_list: repositoryCandidates,
  workspace_repository_link: checkoutOperation,
  repository_clone: checkoutOperation,
  workspace_repository_adoption_preview: repositoryAdoption,
  workspace_repository_adopt: repositoryAdopted,
  repository_worktree_create: worktree,
  repository_worktree_remove: worktreeRemoved,
  workspace_repository_delete: repositoryDeleted,
}

const checkoutWriteTimeout = 6 * 60_000

export function createWorkspaceTools(bridge: ToolBridge, workspaceId?: string, worktreeId?: string) {
  const { call, scoped } = workspaceToolClient(bridge, workspaceParsers, workspaceId)
  const checkout = (repositoryId: string) => worktreeId ? { repositoryId, worktreeId } : { repositoryId }
  const changes: WorkspaceChangesGateway = {
    listRepositoryChanges: (repositoryId, comparison, signal, commit) => scoped("repository_changes_list", { ...checkout(repositoryId), comparison, ...(commit ? { commit } : {}) }, signal),
    listRepositoryCommits: async (repositoryId, query, signal) =>
      (await scoped("repository_commits_list", { ...checkout(repositoryId), ...(query ? { query } : {}) }, signal)).commits,
    async readRepositoryPatch(repositoryId, { layer, path }, { headCommit, baseCommit, comparison, commit }, signal) {
      const args = { ...checkout(repositoryId), layer, path, headCommit, baseCommit, comparison, commit }
      const first = await scoped("repository_changes_patch", args, signal)
      if (first.state !== "text" || !first.window) return first
      let text = first.text
      let next = first.window.nextOffset
      const { patchDigest } = first
      if (next !== null && !patchDigest) throw new Error("Epic returned a patch continuation without a digest.")
      while (next !== null) {
        const part = await scoped("repository_changes_patch", { ...args, offset: next, patchDigest }, signal)
        if (part.state !== "text" || part.patchDigest !== patchDigest || part.window?.offset !== next || part.window.totalLength !== first.window.totalLength
          || (part.window.nextOffset !== null && part.window.nextOffset <= next))
          throw new Error("The file changed while its patch was read. Select the file again.")
        text += part.text
        next = part.window.nextOffset
      }
      return { state: "text", text }
    },
  }
  const setup: WorkspaceSetupGateway = {
    browseFolders: (path, signal) => call("workspace_browse_folders", path === undefined ? {} : { path }, signal),
    launchWorkspace: (draftId, name, repositories) => call("workspace_launch", { draftId, name, repositories }),
  }
  return {
    ...setup, ...changes,
    listRepositories: (signal?: AbortSignal) => scoped("workspace_repositories_list", {}, signal),
    readMainActivity: (repositoryId: string, signal?: AbortSignal) =>
      scoped("repository_main_activity", { repositoryId }, signal),
    readMainActivityLinks: (repositoryId: string, baseRef: string, headCommit: string, signal?: AbortSignal) =>
      scoped("repository_main_activity_links", { repositoryId, baseRef, headCommit }, signal),
    listWorktrees: (repositoryId: string, includeOutside: boolean, signal?: AbortSignal) =>
      scoped("repository_worktrees_list", { repositoryId, includeOutside }, signal),
    syncRepositories: (signal?: AbortSignal) => scoped("workspace_repositories_sync", {}, signal),
    listCandidates: (signal?: AbortSignal) => scoped("workspace_repository_candidates_list", {}, signal),
    linkRepository: (request: RepositoryLinkRequest) => scoped("workspace_repository_link", request),
    cloneRepository: (repositoryId: string) => scoped("repository_clone", { repositoryId }),
    checkAdoption: (repositoryId: string, signal?: AbortSignal) => scoped("workspace_repository_adoption_preview", { repositoryId }, signal),
    adoptRepository: (repositoryId: string) => scoped("workspace_repository_adopt", { repositoryId }),
    createWorktree: (repositoryId: string, start: WorktreeStart) => scoped("repository_worktree_create", { repositoryId, ...start }, undefined, undefined, checkoutWriteTimeout),
    removeWorktree: (repositoryId: string, id: string, confirmation?: string) =>
      scoped("repository_worktree_remove", { repositoryId, worktreeId: id, confirmation }, undefined, undefined, checkoutWriteTimeout),
    forgetWorktree: (repositoryId: string, id: string, confirmation?: string, signal?: AbortSignal) =>
      scoped("repository_worktree_remove", { repositoryId, worktreeId: id, confirmation, forgetMissing: true }, signal, undefined, checkoutWriteTimeout),
    deleteRepository: (repositoryId: string, confirmation?: string) => scoped("workspace_repository_delete", { repositoryId, confirmation }, undefined, undefined, checkoutWriteTimeout),
  }
}
