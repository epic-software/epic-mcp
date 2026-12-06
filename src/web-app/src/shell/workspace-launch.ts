import { useCallback, useEffect, useEffectEvent, useMemo, useRef, useState } from "react"
import type { EpicBridge, WorkspaceEntry, WorkspaceIdentity } from "@epic/web-ui/contracts"
import { useToolRead } from "@epic/web-ui/tool-read"
import { workspaceToolClient } from "../lib/workspace-tool-client"
import { launchParsers, type EpicLaunch } from "./launch"
import { createWorkspaceLinkTools } from "./workspace-links"
import { initialWorkspace, useWorkspaceSelection } from "./workspace-selection"

function mergeWorkspaces(catalog: readonly WorkspaceIdentity[] | undefined, discovered: readonly WorkspaceIdentity[]) {
  if (!discovered.length) return catalog
  const byId = new Map(catalog?.map(workspace => [workspace.id, workspace]))
  for (const workspace of discovered) {
    const previous = byId.get(workspace.id)
    byId.set(workspace.id, { ...workspace, repositories: workspace.repositories ?? previous?.repositories })
  }
  return [...byId.values()]
}

export function useWorkspaceLaunch({ launch, bridge, visited, visible, onCommit, guards }: {
  launch: EpicLaunch; bridge: EpicBridge; visited: boolean; visible: boolean
  guards: () => readonly string[]
  onCommit: (changed: boolean, discardDrafts: boolean, leavingSetup: boolean) => void
}) {
  const tools = useMemo(() => workspaceToolClient(bridge, launchParsers), [bridge])
  const gateway = useMemo(() => createWorkspaceLinkTools(bridge), [bridge])
  const [hydrateId, setHydrateId] = useState<string>()
  const [discovered, setDiscovered] = useState<WorkspaceIdentity[]>([])
  const launchError = hydrateId === undefined ? launch.workspaceError : undefined
  const context = launch.workspaceEntry?.context ?? launch.workspaceContext
  const requestedId = hydrateId ?? (launch.selectionSource === "explicit" ? launch.workspaceId : undefined)
  const needsRead = visited && !launchError && (!launch.workspaceEntry || hydrateId !== undefined)
  const read = useToolRead(needsRead ? ["workspace_open", context, requestedId] : null, signal => tools.call("workspace_open", {
    ...(context && { context }), ...(requestedId && { workspaceId: requestedId }),
  }, signal))
  const entry = read.data ?? launch.workspaceEntry
  const catalog = entry?.workspaces ?? launch.workspaces
  const workspaces = useMemo(() => mergeWorkspaces(catalog, discovered), [catalog, discovered])
  const linkContext = entry?.context ?? context
  const selection = useWorkspaceSelection({
    initial: { workspace: launch.workspaceEntry?.workspace ?? launch.workspaces?.find(item => item.id === launch.workspaceId),
      source: launch.workspaceEntry?.selectionSource ?? launch.selectionSource, opened: false, transition: { phase: "idle" } },
    context: launch.canLinkWorkspaces ? linkContext : undefined, workspaces, gateway, guards,
    onCommit(changed, workspace, discardDrafts) {
      const leavingSetup = !selection.opened && entry?.mode === "setup"
      if (workspace && (launchError || workspace.repositories === undefined || hydrateId !== undefined)) setHydrateId(workspace.id)
      else if (!workspace && hydrateId !== undefined) setHydrateId(undefined)
      onCommit(changed, discardDrafts, leavingSetup)
    },
  })
  const { adoptEntry } = selection
  useEffect(() => {
    if (entry?.mode === "workspace" && entry.workspace) adoptEntry(entry.workspace, entry.selectionSource ?? undefined)
  }, [adoptEntry, entry])

  const attempts = useRef(new Set<string>())
  const tryLaunchLink = useEffectEvent((workspace: WorkspaceIdentity, key: string) => {
    if (!attempts.current.has(key) && selection.linkLaunchSelection(workspace)) attempts.current.add(key)
  })
  const selectedId = selection.workspace?.id
  useEffect(() => {
    const workspace = entry?.mode === "workspace" && !entry.selectionSource ? entry.workspace : undefined
    if (!visible || !linkContext || !workspace || workspace.id !== selectedId) return
    const key = JSON.stringify([workspace.id, linkContext.authority, linkContext.projectId, linkContext.threadId])
    tryLaunchLink(workspace, key)
  }, [entry, linkContext, visible, selectedId])

  const requestedWorkspaceId = selection.opened ? undefined : launch.workspaceId
  const addWorkspace = useCallback((workspace: WorkspaceIdentity) => {
    setDiscovered(current => [...(mergeWorkspaces(current, [workspace]) ?? [])])
  }, [])
  const discoverWorkspaces = useCallback((choices: WorkspaceIdentity[]) => {
    setDiscovered(current => [...(mergeWorkspaces(current, choices) ?? [])])
    const workspace = initialWorkspace(choices, requestedWorkspaceId)
    if (workspace) adoptEntry(workspace)
  }, [adoptEntry, requestedWorkspaceId])
  // A full entry wins over a summary published by another view.
  const selected = selection.workspace
  const workspace = entry?.workspaces.find(item => item.id === selected?.id && item.repositories !== undefined)
    ?? workspaces?.find(item => item.id === selected?.id) ?? selected
  const available = workspace && !workspaces?.some(item => item.id === workspace.id) ? [...(workspaces ?? []), workspace] : workspaces
  const workspaceError = launchError ?? read.error?.message
  const workspaceEntry: WorkspaceEntry | undefined = entry?.mode === "setup"
    ? { ...entry, mode: selection.opened ? "workspace" : "setup", workspace, workspaces: [...(available ?? [])] } : entry
  return {
    selection, linkContext, workspace, workspaceEntry, workspaces: available, workspaceError, requestedWorkspaceId,
    catalogError: workspace ? undefined : launch.catalogError, hasLaunchCatalog: launch.workspaces !== undefined,
    workspacePending: visible && needsRead && !read.data && !workspaceError && (!entry || hydrateId !== undefined),
    workspaceUnavailable: launch.selectionSource === "explicit" && !selection.opened && !workspace,
    retryWorkspace: needsRead ? read.reload : undefined, addWorkspace, discoverWorkspaces,
  }
}
