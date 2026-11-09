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
    const result = await app.callServerTool({ name: "workspace_" + operation, arguments: args }, { signal })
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
    browseFolders: (path, signal) => call("browse_folders", path === undefined ? {} : { path }, signal),
    launchWorkspace: (draftId, name, repositories) => call("launch", { draftId, name, repositories }),
    async decideFlag(id, accept) { await scoped("flag_decide", { id, accept }) },
    readFindings: (signal) => scoped<{ findings: PersistedFinding[]; flags: PersistedFlag[] }>("findings_list", {}, signal),
    readReviewCatalog: async (signal) => (await scoped<{ repositories: WorkspaceReviewRepository[] }>("review_catalog", {}, signal)).repositories,
    reviewPullRequest: (repositoryId, identity) => scoped("pull_request_review", { repositoryId, identity }),
    readPullRequestDetail: (repositoryId, identity, signal) => scoped("pull_request_detail", { repositoryId, identity }, signal),
    readModel: (signal) => call("model_get", {}, signal),
    readSettings: (signal) => call("settings_get", {}, signal),
    saveSettings: (input) => call("settings_save", { ...input }),
    saveBoundedContext: (input, id) => id === undefined ? call("context_create", { input }) : call("context_update", { id, input }),
    saveConcept: (contextId, input, id) => id === undefined ? call("concept_create", { contextId, input }) : call("concept_update", { contextId, id, input }),
    createMember: (contextId, sourceId, input, role) => call("member_create", { contextId, sourceId, input, role }),
    saveRelationship: (contextId, sourceId, input) => call("relationship_save", { contextId, sourceId, input }),
    async removeRelationship(contextId, sourceId, role) { await call("relationship_delete", { contextId, sourceId, role }) },
    saveField: (contextId, conceptId, input, id) => id === undefined ? call("field_create", { contextId, conceptId, input }) : call("field_update", { contextId, conceptId, id, input }),
    async removeField(contextId, conceptId, id) { await call("field_delete", { contextId, conceptId, id }) },
  }
}
