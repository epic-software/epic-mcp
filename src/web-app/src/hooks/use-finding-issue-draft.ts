import { useEffect, useMemo, useRef, useSyncExternalStore } from "react"
import { createFindingIssueDraft, type FindingIssueDraft } from "@/lib/finding-issue-draft"
import type { FindingIssueReceipt, FindingIssueTarget, OpenFindingIssue } from "@/lib/review-contracts"
import type { ConcernContentRevisionViewModel, ReviewRowViewModel } from "@/viewmodels/findings"

export interface FindingIssueHandlers {
  readIssueTarget: (findingId: string) => Promise<FindingIssueTarget>
  openIssue: (command: OpenFindingIssue) => Promise<FindingIssueReceipt>
}

/**
 * Binds the "open issue" state machine to one Finding revision. The view gets state and actions and holds no
 * rules of its own. A new Finding or revision starts a new draft.
 */
export function useFindingIssueDraft(row: ReviewRowViewModel, content: ConcernContentRevisionViewModel, handlers: FindingIssueHandlers): FindingIssueDraft {
  // The draft outlives a render, the handlers may not: it always calls the newest ones.
  const latest = useRef(handlers)
  useEffect(() => { latest.current = handlers })
  const controller = useMemo(() => createFindingIssueDraft({
    findingId: row.id,
    content,
    readTarget: findingId => latest.current.readIssueTarget(findingId),
    openIssue: command => latest.current.openIssue(command),
  // One draft per Finding revision: the same revision with a new object identity keeps its draft.
  }), [row.id, content.id])
  useEffect(() => { controller.setPublications(row.issuePublications ?? []) }, [controller, row.issuePublications])
  const state = useSyncExternalStore(controller.subscribe, controller.getSnapshot)
  return useMemo(() => ({ ...state, ...controller.actions }), [state, controller])
}
