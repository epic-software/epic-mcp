import { createContext, useContext, useState } from "react"
import { useDraft, type Draft, type DraftOptions, type Scope } from "@epic/web-ui/scope"
import { errorMessage } from "../errors.ts"
import { createWriteAttempt, type WriteAttempt } from "../write.ts"
import type { DesignerGateway } from "./gateway.ts"
import { stepsProblem } from "./limits.ts"
import type { FlowResult, ProcessStep } from "./payloads.ts"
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
  /** The requests of this edit so far. They belong to the draft, because it outlives the page that sent them. */
  attempt?: WriteAttempt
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
export async function saveStepDraft(gateway: DesignerGateway, scope: ScenarioScope, held: Draft<StepDraft | null>) {
  const draft = held.get()
  if (!held.dirty() || !draft || draft.saving) return
  const problem = stepsProblem(draft.steps)
  if (problem) return void held.set({ ...draft, error: problem })
  const attempt = draft.attempt ?? createWriteAttempt()
  const sent: StepDraft = { flow: draft.flow, childPositions: draft.childPositions, steps: draft.steps, attempt, saving: true }
  held.set(sent)
  const answer = (result: Pick<StepDraft, "saved" | "error">) => {
    if (held.get() === sent) held.set({ ...sent, saving: false, ...result })
  }
  try {
    answer({ saved: await attempt.send({
      ...scope, id: sent.flow.id, name: sent.flow.name, parentFlowId: sent.flow.parentFlowId, position: sent.flow.position,
      expectedVersion: sent.flow.structureVersion,
      steps: sent.steps.map(({ id, label, description, position }) => ({ id, label, description, position })),
    }, request => gateway.saveFlow(request)) })
  } catch (failure) {
    answer({ error: errorMessage(failure, "The process steps could not be saved.") })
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

/** Whether a remount needs to show the retained editor or consume a save response. */
export function useOpenStepDraft(scope: ScenarioScope, flowId: string | undefined) {
  const workspace = useDesignerScope()
  return useState(() => flowId !== undefined && workspace.drafts.open(stepDraftKey(scope, flowId), stepDraft).get() !== null)[0]
}
