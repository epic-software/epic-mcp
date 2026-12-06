import { useCallback, useLayoutEffect, useReducer, useRef } from "react"
import type { WorkspaceContext, WorkspaceContextSelection, WorkspaceIdentity } from "@epic/web-ui/contracts"
import { errorMessage } from "@epic/web-ui/tools"

type Source = WorkspaceContextSelection["source"] | "explicit"
type Scope = "thread" | "project"
type LinkIntent = { kind: "open"; workspace: WorkspaceIdentity; scope: Scope }
  | { kind: "set-default"; workspace: WorkspaceIdentity; scope: "project" }
type RemoteIntent = LinkIntent | { kind: "use-default"; scope: "thread" }
type SwitchIntent = RemoteIntent | { kind: "open-locally"; workspace?: WorkspaceIdentity }

type Transition =
  | { phase: "idle"; message?: string }
  | { phase: "guarding"; intent: SwitchIntent; labels: readonly string[] }
  | { phase: "linking"; intent: RemoteIntent }
  | { phase: "confirming"; intent: LinkIntent; message?: string }
  | { phase: "failed"; message: string }

export interface SelectionState {
  workspace?: WorkspaceIdentity
  source?: Source
  opened: boolean
  transition: Transition
}

type SelectionEvent =
  | { type: "transition"; transition: Transition }
  | { type: "committed"; workspace?: WorkspaceIdentity; source: Source }

export function selectionReducer(state: SelectionState, event: SelectionEvent): SelectionState {
  return event.type === "committed"
    ? { workspace: event.workspace, source: event.source, opened: true, transition: { phase: "idle" } }
    : { ...state, transition: event.transition }
}

export function initialWorkspace(workspaces: readonly WorkspaceIdentity[] | undefined, requested?: string) {
  return requested ? workspaces?.find(workspace => workspace.id === requested)
    : workspaces?.length === 1 ? workspaces[0] : undefined
}

type Linking = {
  linkWorkspaceContext: (workspaceId: string, context: WorkspaceContext, scope: Scope, signal?: AbortSignal, confirmed?: boolean) => Promise<WorkspaceContextSelection>
  unlinkWorkspaceContext: (context: WorkspaceContext, scope: Scope) => Promise<WorkspaceContextSelection>
}

export function useWorkspaceSelection({ initial, context, workspaces, gateway, guards, onCommit }: {
  initial: SelectionState
  context?: WorkspaceContext
  workspaces?: readonly WorkspaceIdentity[]
  gateway: Linking
  guards: () => readonly string[]
  onCommit: (changed: boolean) => void
}) {
  const [state, dispatch] = useReducer(selectionReducer, initial)
  const pending = useRef(false)
  const mounted = useRef(false)
  useLayoutEffect(() => {
    mounted.current = true
    return () => { mounted.current = false }
  }, [])
  const current = useRef({ onCommit, workspaces })
  useLayoutEffect(() => { current.current = { onCommit, workspaces } }, [onCommit, workspaces])
  const idle = useCallback((message?: string) => dispatch({ type: "transition", transition: { phase: "idle", message } }), [])
  function commit(workspace: WorkspaceIdentity | undefined, source: Source) {
    if (!mounted.current) return
    current.current.onCommit(state.workspace?.id !== workspace?.id)
    dispatch({ type: "committed", workspace, source })
  }

  async function run(intent: SwitchIntent, confirmed = false) {
    if (pending.current) return
    if (intent.kind === "open-locally") {
      commit(intent.workspace, "explicit")
      return
    }
    if (!context) {
      if (intent.kind === "open") commit(intent.workspace, "explicit")
      return
    }
    pending.current = true
    dispatch({ type: "transition", transition: { phase: "linking", intent } })
    try {
      if (intent.kind === "use-default") {
        const receipt = await gateway.unlinkWorkspaceContext(context, intent.scope)
        commit(current.current.workspaces?.find(workspace => workspace.id === receipt.workspaceId), receipt.source)
        return
      }
      const receipt = await gateway.linkWorkspaceContext(intent.workspace.id, context, intent.scope, undefined, confirmed)
      if (receipt.requiresConfirmation && !confirmed) {
        dispatch({ type: "transition", transition: { phase: "confirming", intent } })
        return
      }
      if (receipt.requiresConfirmation || (intent.kind === "open" && receipt.workspaceId !== intent.workspace.id))
        throw new Error("Epic confirmed a different workspace. The current workspace is still open.")
      if (intent.kind === "open") commit(intent.workspace, receipt.source)
      else idle("Project default updated.")
    } catch (failure) {
      const message = errorMessage(failure, "Could not link the workspace.")
      dispatch({ type: "transition", transition: confirmed && intent.kind !== "use-default"
        ? { phase: "confirming", intent, message } : { phase: "failed", message } })
    } finally { pending.current = false }
  }

  async function begin(intent: SwitchIntent, savedSetup = false) {
    if (pending.current || (state.transition.phase !== "idle" && state.transition.phase !== "failed")) return
    const changesWorkspace = intent.kind === "use-default"
      || (intent.kind === "open" && intent.workspace.id !== state.workspace?.id)
      || (intent.kind === "open-locally" && (!state.opened || intent.workspace?.id !== state.workspace?.id))
    const labels = changesWorkspace ? guards().filter(label => !savedSetup || label !== "Workspace setup") : []
    if (labels.length) dispatch({ type: "transition", transition: { phase: "guarding", intent, labels } })
    else await run(intent)
  }

  return {
    ...state,
    cancel: () => { if (!pending.current) idle() },
    select: (workspace: WorkspaceIdentity) => begin({ kind: "open", workspace, scope: context?.threadId ? "thread" : "project" }),
    openSavedWorkspace: (workspace: WorkspaceIdentity) => begin({ kind: "open", workspace, scope: context?.threadId ? "thread" : "project" }, true),
    setDefault: (workspace: WorkspaceIdentity) => begin({ kind: "set-default", workspace, scope: "project" }),
    restoreDefault: () => begin({ kind: "use-default", scope: "thread" }),
    discard: () => { if (state.transition.phase === "guarding") void run(state.transition.intent) },
    confirm: () => { if (state.transition.phase === "confirming") void run(state.transition.intent, true) },
    openWithoutLinking: (workspace?: WorkspaceIdentity) => { void begin({ kind: "open-locally", workspace }) },
    openConfirmedWithoutLinking: () => {
      if (!pending.current && state.transition.phase === "confirming" && state.transition.intent.kind === "open")
        commit(state.transition.intent.workspace, "explicit")
    },
  }
}
