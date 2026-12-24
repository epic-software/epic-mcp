import { useCallback, useLayoutEffect, useReducer, useRef, useState } from "react"
import type { WorkspaceSelectionSource } from "@epic/web-ui/model-context"
import type { WorkspaceContext, WorkspaceContextSelection, WorkspaceIdentity } from "../contracts/epic-module.ts"
import { errorMessage } from "@epic/web-features/errors"

type Source = WorkspaceSelectionSource | null | undefined
type Scope = "thread" | "project"
type LinkIntent = { kind: "open"; workspace: WorkspaceIdentity; scope: Scope }
  | { kind: "set-default"; workspace: WorkspaceIdentity; scope: "project" }
  | { kind: "link-current"; workspace: WorkspaceIdentity; scope: "thread" }
type RemoteIntent = LinkIntent | { kind: "use-default"; scope: "thread" }
type SwitchIntent = RemoteIntent | { kind: "open-locally"; workspace?: WorkspaceIdentity }

type Transition =
  | { phase: "idle"; message?: string }
  | { phase: "guarding"; intent: SwitchIntent; labels: readonly string[] }
  | { phase: "linking"; intent: RemoteIntent }
  | { phase: "confirming"; intent: LinkIntent; discardDrafts: boolean; message?: string }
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
  | { type: "opened-entry"; workspace: WorkspaceIdentity; source?: Source }
  | { type: "linked-current"; workspaceId: string; source: "thread" }

export function selectionReducer(state: SelectionState, event: SelectionEvent): SelectionState {
  switch (event.type) {
    case "committed": return { workspace: event.workspace, source: event.source, opened: true, transition: { phase: "idle" } }
    case "transition": return { ...state, transition: event.transition }
    case "linked-current": return state.workspace?.id === event.workspaceId
      ? { ...state, source: event.source, transition: { phase: "idle", message: "Workspace linked to this chat." } } : state
    case "opened-entry": return state.opened || state.workspace || state.transition.phase !== "idle" ? state
      : { ...state, workspace: event.workspace, source: state.source ?? event.source }
  }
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
  onCommit: (changed: boolean, workspace: WorkspaceIdentity | undefined, discardDrafts: boolean) => void
}) {
  const [state, dispatch] = useReducer(selectionReducer, initial)
  const [holds, setHolds] = useState(0)
  const pending = useRef(false)
  const held = useRef(0)
  const mounted = useRef(false)
  useLayoutEffect(() => {
    mounted.current = true
    return () => { mounted.current = false }
  }, [])
  // A caller may keep an older render's functions across an await, so transitions read the latest values.
  const current = useRef({ onCommit, workspaces, context, state })
  useLayoutEffect(() => { current.current = { onCommit, workspaces, context, state } }, [onCommit, workspaces, context, state])
  const idle = useCallback((message?: string) => dispatch({ type: "transition", transition: { phase: "idle", message } }), [])
  const adoptEntry = useCallback((workspace: WorkspaceIdentity, source?: Source) => {
    dispatch({ type: "opened-entry", workspace, source })
  }, [])
  function commit(workspace: WorkspaceIdentity | undefined, source: Source, discardDrafts: boolean) {
    if (!mounted.current) return
    current.current.onCommit(current.current.state.workspace?.id !== workspace?.id, workspace, discardDrafts)
    dispatch({ type: "committed", workspace, source })
  }

  async function run(intent: SwitchIntent, { discardDrafts = false, confirmed = false, automatic = false } = {}) {
    if (pending.current) return
    const { context } = current.current
    if (intent.kind === "open-locally") {
      commit(intent.workspace, "explicit", discardDrafts)
      return
    }
    if (!context) {
      if (intent.kind === "open") commit(intent.workspace, "explicit", discardDrafts)
      return
    }
    pending.current = true
    dispatch({ type: "transition", transition: { phase: "linking", intent } })
    try {
      if (intent.kind === "use-default") {
        const receipt = await gateway.unlinkWorkspaceContext(context, intent.scope)
        commit(current.current.workspaces?.find(workspace => workspace.id === receipt.workspaceId), receipt.source, discardDrafts)
        return
      }
      const receipt = await gateway.linkWorkspaceContext(intent.workspace.id, context, intent.scope, undefined, confirmed)
      if (receipt.requiresConfirmation && !confirmed) {
        dispatch({ type: "transition", transition: { phase: "confirming", intent, discardDrafts } })
        return
      }
      if (receipt.requiresConfirmation || (intent.kind !== "set-default" && receipt.workspaceId !== intent.workspace.id))
        throw new Error("Epic confirmed a different workspace. The current workspace is still open.")
      if (intent.kind === "link-current" && receipt.source !== "thread")
        throw new Error("Epic did not confirm the chat link.")
      if (intent.kind === "open") commit(intent.workspace, receipt.source, discardDrafts)
      else if (intent.kind === "link-current") dispatch({ type: "linked-current", workspaceId: intent.workspace.id, source: "thread" })
      else idle("Project default updated.")
    } catch (failure) {
      // The launch already opened a workspace, so an automatic link refusal needs no user action.
      if (automatic) {
        idle()
        return
      }
      const message = errorMessage(failure, "Could not link the workspace.")
      dispatch({ type: "transition", transition: confirmed && intent.kind !== "use-default"
        ? { phase: "confirming", intent, discardDrafts, message } : { phase: "failed", message } })
    } finally { pending.current = false }
  }

  async function begin(intent: SwitchIntent) {
    const { state } = current.current
    if (pending.current || held.current || (state.transition.phase !== "idle" && state.transition.phase !== "failed")) return
    // Leaving Workspace setup changes what the Workspace view shows, even for the workspace already selected.
    const changesWorkspace = intent.kind === "use-default"
      || (intent.kind === "open" && (!state.opened || intent.workspace.id !== state.workspace?.id))
      || (intent.kind === "open-locally" && (!state.opened || intent.workspace?.id !== state.workspace?.id))
    const labels = changesWorkspace ? guards() : []
    if (labels.length) dispatch({ type: "transition", transition: { phase: "guarding", intent, labels } })
    else await run(intent)
  }

  /** Refuses workspace changes until `work` settles, so a workspace launch cannot finish after a newer choice. */
  async function hold<T>(work: Promise<T>) {
    held.current++
    setHolds(count => count + 1)
    try { return await work } finally {
      held.current--
      setHolds(count => count - 1)
    }
  }

  return {
    ...state,
    adoptEntry,
    holding: holds > 0,
    hold,
    cancel: () => { if (!pending.current) idle() },
    select: (workspace: WorkspaceIdentity) => {
      const { context } = current.current
      return begin(context ? { kind: "open", workspace, scope: context.threadId ? "thread" : "project" }
        : { kind: "open-locally", workspace })
    },
    /** Links the context to the workspace a launch selected without a link. Nothing changes on screen, so no draft is at stake. */
    linkLaunchSelection: (workspace: WorkspaceIdentity) => {
      const { state, context } = current.current
      if (!context || pending.current || held.current || state.source || state.opened || state.transition.phase !== "idle" || state.workspace?.id !== workspace.id) return false
      void run({ kind: "open", workspace, scope: context.threadId ? "thread" : "project" }, { automatic: true })
      return true
    },
    linkCurrent: () => {
      const { state, context } = current.current
      if (state.workspace && state.source === "recent" && context?.threadId)
        void begin({ kind: "link-current", workspace: state.workspace, scope: "thread" })
    },
    setDefault: (workspace: WorkspaceIdentity) => begin({ kind: "set-default", workspace, scope: "project" }),
    restoreDefault: () => begin({ kind: "use-default", scope: "thread" }),
    discard: () => { if (state.transition.phase === "guarding") void run(state.transition.intent, { discardDrafts: true }) },
    confirm: () => {
      if (state.transition.phase === "confirming") void run(state.transition.intent, { discardDrafts: state.transition.discardDrafts, confirmed: true })
    },
    openWithoutLinking: (workspace?: WorkspaceIdentity) => { void begin({ kind: "open-locally", workspace }) },
    openConfirmedWithoutLinking: () => {
      if (!pending.current && state.transition.phase === "confirming" && state.transition.intent.kind === "open")
        commit(state.transition.intent.workspace, "explicit", state.transition.discardDrafts)
    },
  }
}
