import type { App } from "@modelcontextprotocol/ext-apps"
import type { PersistedFinding, PersistedFlag, WorkspaceGateway, WorkspaceIdentity, WorkspaceReviewRepository } from "./workspace-gateway.ts"

export type WorkspaceEntry = ({ mode: "workspace" } | { mode: "setup"; firstWorkspace: boolean; draftId: string }) & {
  workspace?: WorkspaceIdentity
  workspaces: WorkspaceIdentity[]
  findingsAvailable: boolean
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
  browseFolders: (path?: string, signal?: AbortSignal) => Promise<RepositoryFolderListing>
  launchWorkspace: (draftId: string, name: string, repositories: WorkspaceRepositoryDraft[]) => Promise<WorkspaceIdentity>
}

export function createMcpWorkspaceGateway(app: Pick<App, "callServerTool" | "openLink">, workspaceId?: string): WorkspaceGateway & WorkspaceSetupGateway {
  async function call<T>(operation: string, args: Record<string, unknown>, signal?: AbortSignal): Promise<T> {
    const result = await app.callServerTool({ name: operation, arguments: args }, { signal })
    if (result.isError) {
      const message = result.content.find((block) => block.type === "text")
      throw new Error(message?.text || "Unable to complete the Workspace operation.")
    }
    if (!result.structuredContent) throw new Error("The Epic server returned no Workspace data.")
    return result.structuredContent as T
  }

  function scoped<T>(operation: string, args: Record<string, unknown>, signal?: AbortSignal) {
    if (!workspaceId) return Promise.reject(new Error("Select a workspace first."))
    return call<T>(operation, { workspaceId, ...args }, signal)
  }

  return {
    async openExternalLink(url) {
      const result = await app.openLink({ url })
      if (result.isError) throw new Error("The host could not open this link.")
    },
    browseFolders: (path, signal) => call("workspace_browse_folders", path === undefined ? {} : { path }, signal),
    launchWorkspace: (draftId, name, repositories) => call("workspace_launch", { draftId, name, repositories }),
    async decideFlag(id, accept) { await scoped("workspace_flag_decide", { id, accept }) },
    readFindings: (signal) => scoped<{ findings: PersistedFinding[]; flags: PersistedFlag[] }>("workspace_findings_list", {}, signal),
    readReviewCatalog: async (signal) => (await scoped<{ repositories: WorkspaceReviewRepository[] }>("workspace_review_catalog", {}, signal)).repositories,
    listRepositoryChanges: (repositoryId, comparison, signal) => scoped("repository_changes_list", { repositoryId, comparison }, signal),
    readRepositoryPatch: (repositoryId, { layer, path }, headCommit, baseCommit, signal) =>
      scoped("repository_changes_patch", { repositoryId, layer, path, headCommit, baseCommit }, signal),
    reviewPullRequest: (repositoryId, identity, signal) => scoped("workspace_pull_request_review", { repositoryId, identity }, signal),
    readPullRequestDetail: (repositoryId, identity, signal) => scoped("workspace_pull_request_detail", { repositoryId, identity }, signal),
    readModel: (signal) => call("workspace_model_get", {}, signal),
    readSettings: (signal) => call("workspace_settings_get", {}, signal),
    saveSettings: (input) => call("workspace_settings_save", { ...input }),
    saveBoundedContext: (input, id) => id === undefined ? call("workspace_context_create", { input }) : call("workspace_context_update", { id, input }),
    saveConcept: (contextId, input, id) => id === undefined ? call("workspace_concept_create", { contextId, input }) : call("workspace_concept_update", { contextId, id, input }),
    createMember: (contextId, sourceId, input, role) => call("workspace_member_create", { contextId, sourceId, input, role }),
    saveRelationship: (contextId, sourceId, input) => call("workspace_relationship_save", { contextId, sourceId, input }),
    async removeRelationship(contextId, sourceId, role) { await call("workspace_relationship_delete", { contextId, sourceId, role }) },
    saveField: (contextId, conceptId, input, id) => id === undefined ? call("workspace_field_create", { contextId, conceptId, input }) : call("workspace_field_update", { contextId, conceptId, id, input }),
    async removeField(contextId, conceptId, id) { await call("workspace_field_delete", { contextId, conceptId, id }) },
  }
}
