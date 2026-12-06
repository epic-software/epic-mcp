import type { ViewId } from "@epic/web-ui/router"
import { PayloadMismatch } from "@epic/web-ui/payload"
import { toolResultMessage, type ToolResult } from "@epic/web-ui/tools"
import type { WorkspaceContext, WorkspaceIdentity, WorkspaceEntry } from "@epic/web-ui/contracts"

function workspaceIdentity(value: unknown): WorkspaceIdentity | undefined {
  if (!value || typeof value !== "object") return undefined
  const { id, code, name, repositories } = value as Partial<WorkspaceIdentity>
  if (typeof id === "string" && typeof code === "string" && typeof name === "string") {
    return { id, code, name, repositories: Array.isArray(repositories)
      ? repositories.filter(repository => repository && typeof repository.id === "string" && typeof repository.name === "string")
      : undefined }
  }
}

function workspaceContext(value: unknown): WorkspaceContext | undefined {
  if (!value || typeof value !== "object") return undefined
  const { authority, threadId, projectId } = value as Partial<WorkspaceContext>
  if (typeof authority !== "string" || !authority.trim()) return undefined
  if (threadId != null && (typeof threadId !== "string" || !threadId.trim())) return undefined
  if (projectId != null && (typeof projectId !== "string" || !projectId.trim())) return undefined
  if (!threadId && !projectId) return undefined
  return { authority, threadId, projectId }
}


export interface EpicLaunch {
  enabledModules: ViewId[]
  module: ViewId | null
  workspaceEntry?: WorkspaceEntry
  workspaceError?: string
  workspaceContext?: WorkspaceContext
  workspaceId?: string
  selectionSource?: "explicit" | "project" | "thread"
  catalogError?: string
  workspaces?: WorkspaceIdentity[]
  reviewsAvailable: boolean
  canLinkWorkspaces: boolean
}

function asRecord(value: unknown): Record<string, unknown> | undefined {
  if (value && typeof value === "object") return value as Record<string, unknown>
}

export function readWorkspaceEntry(value: unknown): WorkspaceEntry | undefined {
  const data = asRecord(value)
  const workspaces = Array.isArray(data?.workspaces)
    ? data.workspaces.map(workspaceIdentity).filter((item): item is WorkspaceIdentity => Boolean(item))
    : []
  const initial = workspaceIdentity(data?.workspace)
  const workspace = workspaces.find(item => item.id === initial?.id)
  const reviewsAvailable = data?.reviewsAvailable === true
  const context = workspaceContext(data?.context)
  const selectionSource: WorkspaceEntry["selectionSource"] = data?.selectionSource === "thread" || data?.selectionSource === "project" || data?.selectionSource === "explicit" ? data.selectionSource : null
  const entry = { workspace, workspaces, reviewsAvailable, canLinkWorkspaces: data?.canLinkWorkspaces === true, context, selectionSource }
  if (data?.mode === "setup" && typeof data.firstWorkspace === "boolean" && typeof data.draftId === "string") {
    return { ...entry, mode: "setup", firstWorkspace: data.firstWorkspace, draftId: data.draftId }
  }
  if (data?.mode === "workspace") return { ...entry, mode: "workspace" }
}

function workspaceEntry(value: unknown): WorkspaceEntry {
  const entry = readWorkspaceEntry(value)
  if (!entry) throw new PayloadMismatch("expected a Workspace entry")
  return entry
}

/**
 * The parser of the launch tool the shell calls when a launch carries no Workspace entry. The host shows the app
 * the results of epic_open and create_workspace, which the app reads with readEpicLaunch.
 */
export const launchParsers = { workspace_open: workspaceEntry }

function isViewId(value: unknown): value is ViewId {
  return typeof value === "string" && /^[a-z][a-z0-9-]*$/.test(value)
}

export function readEpicLaunch(value: unknown): EpicLaunch | undefined {
  const data = asRecord(value)
  if (!Array.isArray(data?.enabledModules)) {
    const workspaceEntry = readWorkspaceEntry(data)
    if (workspaceEntry) return { enabledModules: ["workspace"], module: "workspace", workspaceEntry, workspaces: workspaceEntry.workspaces, reviewsAvailable: workspaceEntry.reviewsAvailable, canLinkWorkspaces: workspaceEntry.canLinkWorkspaces }
    return
  }

  const enabledModules = data.enabledModules.filter(isViewId)
  if (typeof data.reviewsAvailable !== "boolean" || typeof data.canLinkWorkspaces !== "boolean") return
  const capabilities = { reviewsAvailable: data.reviewsAvailable, canLinkWorkspaces: data.canLinkWorkspaces }
  if (enabledModules.length === 0) return { enabledModules, module: null, ...capabilities }
  if (!isViewId(data.module) || !enabledModules.includes(data.module)) return
  const workspaceEntry = readWorkspaceEntry(data.workspaceEntry)
  return {
    enabledModules, module: data.module, workspaceEntry,
    workspaces: workspaceEntry?.workspaces ?? (Array.isArray(data.workspaces) ? data.workspaces.map(workspaceIdentity).filter((item): item is WorkspaceIdentity => Boolean(item)) : undefined),
    ...capabilities,
    catalogError: typeof data.catalogError === "string" ? data.catalogError : undefined,
    workspaceError: typeof data.workspaceError === "string" ? data.workspaceError : undefined,
    workspaceContext: workspaceContext(data.workspaceContext),
    workspaceId: typeof data.workspaceId === "string" ? data.workspaceId : undefined,
    selectionSource: data.selectionSource === "project" || data.selectionSource === "thread" || data.selectionSource === "explicit"
      ? data.selectionSource : "workspaceError" in data && typeof data.workspaceId === "string" ? "explicit" : undefined,
  }
}

export function toolError(result: ToolResult) {
  return toolResultMessage(result) || "Epic could not open the requested view."
}
