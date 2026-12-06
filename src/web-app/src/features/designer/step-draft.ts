import { createContext, useContext, useState } from "react"
import { useDraft, type Draft, type DraftOptions, type Scope } from "@epic/web-ui/scope"
import type { ToolBridge } from "@epic/web-ui/tools"
import { callDesigner } from "./designer-gateway.ts"
import type { FlowResult, ProcessStep } from "./designer-payloads.ts"
import type { ScenarioScope } from "./scenario-model.ts"

/**
 * The open step editor of one flow. It carries what it was opened against: a save sends that structure version,
 * and a new step is placed after those child flows, whatever the page has read since.
 * It also carries its save, so the page that is mounted shows the save and its answer, whichever page sent it.
 */
export type StepDraft = {
  flow: FlowResult["flow"]
  childPositions: number[]
  steps: ProcessStep[]
  /** A save of these steps is on its way. Nothing is edited or sent until it answers. */
  saving?: boolean
  /** Why the last save failed. */
  error?: string
  /** What the save returned. The page that is mounted shows it and ends the draft. */
  saved?: FlowResult
}

/** The workspace scope, where Designer keeps what outlives its pages. */
export const DesignerScope = createContext<Scope | undefined>(undefined)

export const stepDraftKey = (scope: ScenarioScope, flowId: string) => `designer.steps:${scope.domainId}:${flowId}`

/**
 * An open editor is a draft, also before a step changes. Only Cancel, a save or a workspace change ends it.
 * This rule alone says whether the editor is open: the page shows the editor when the draft is dirty.
 * A draft whose save has answered is no unsaved input, so nothing asks about it.
 */
export const stepDraft: DraftOptions<StepDraft | null> = {
  label: "Designer", initial: null, dirty: draft => draft !== null && draft.saved === undefined,
}

/**
 * Sends the steps of an open draft. The save belongs to the draft, not to the editor that sent it:
 * the draft says that the save is on its way, and takes the answer.
 * An answer for a draft that no longer holds this save changes nothing: the workspace changed, or the scope ended.
 */
export async function saveStepDraft(app: ToolBridge, scope: ScenarioScope, held: Draft<StepDraft | null>) {
  const draft = held.get()
  if (!held.dirty() || !draft || draft.saving) return
  const sent: StepDraft = { flow: draft.flow, childPositions: draft.childPositions, steps: draft.steps, saving: true }
  held.set(sent)
  const answer = (result: Pick<StepDraft, "saved" | "error">) => {
    if (held.get() === sent) held.set({ ...sent, saving: false, ...result })
  }
  try {
    answer({ saved: await callDesigner(app, "designer_flow_save", { request: {
      ...scope, id: sent.flow.id, name: sent.flow.name, parentFlowId: sent.flow.parentFlowId, position: sent.flow.position,
      expectedVersion: sent.flow.structureVersion,
      steps: sent.steps.map(({ id, label, description, position }) => ({ id, label, description, position })),
    } }) })
  } catch (failure) {
    answer({ error: failure instanceof Error ? failure.message : "The process steps could not be saved." })
  }
}

function useDesignerScope() {
  const scope = useContext(DesignerScope)
  if (!scope) throw new Error("Designer needs the workspace scope.")
  return scope
}

export function useStepDraft(scope: ScenarioScope, flowId: string) {
  return useDraft(useDesignerScope(), stepDraftKey(scope, flowId), stepDraft)
}

/** Whether a page mounts with an open step editor. Read once: the tabs use it to pick what they show first. */
export function useOpenStepDraft(scope: ScenarioScope, flowId: string | undefined) {
  const workspace = useDesignerScope()
  return useState(() => flowId !== undefined && workspace.drafts.open(stepDraftKey(scope, flowId), stepDraft).dirty())[0]
}
