import type { ToolBridge } from "@epic/web-ui/tools"
import type { WorkspaceIdentity } from "@epic/web-ui/contracts"
import type { RepositoryFolderListing, WorkspaceChangesGateway } from "./workspace-contracts.ts"
import { repositoryChangeList, repositoryCommits, repositoryFolderListing, repositoryPatch, workspaceIdentity } from "./workspace-payloads.ts"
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
  repository_changes_patch: repositoryPatch,
}

export function createWorkspaceTools(bridge: ToolBridge, workspaceId?: string): WorkspaceChangesGateway & WorkspaceSetupGateway {
  const { call, scoped } = workspaceToolClient(bridge, workspaceParsers, workspaceId)
  return {
    browseFolders: (path, signal) => call("workspace_browse_folders", path === undefined ? {} : { path }, signal),
    launchWorkspace: (draftId, name, repositories) => call("workspace_launch", { draftId, name, repositories }),
    listRepositoryChanges: (repositoryId, comparison, signal, commit) => scoped("repository_changes_list", { repositoryId, comparison, ...(commit ? { commit } : {}) }, signal),
    listRepositoryCommits: async (repositoryId, query, signal) =>
      (await scoped("repository_commits_list", { repositoryId, ...(query ? { query } : {}) }, signal)).commits,
    async readRepositoryPatch(repositoryId, { layer, path }, { headCommit, baseCommit, comparison, commit }, signal) {
      const args = { repositoryId, layer, path, headCommit, baseCommit, comparison, commit }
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
}
