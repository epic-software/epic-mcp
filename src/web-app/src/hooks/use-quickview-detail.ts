import { useEffect, useRef, useState } from "react"
import type { ReviewRowViewModel } from "@/viewmodels/findings"

type ReadDetail = (kind: "Finding" | "Flag", id: string, signal?: AbortSignal) => Promise<void>
type DetailSelection = Pick<ReviewRowViewModel, "kind" | "id">
interface ActiveRead extends DetailSelection {
  revisionId: string | undefined
  reader: ReadDetail
  controller: AbortController
}

export function useQuickviewDetail(selection: DetailSelection | null, row: ReviewRowViewModel | undefined, readDetail: ReadDetail) {
  const [error, setError] = useState("")
  const active = useRef<ActiveRead | null>(null)
  const kind = selection?.kind
  const id = selection?.id
  const revisionId = row?.content.id
  const needsFlagEvidence = row?.kind === "Flag" && row.content.evidenceLoaded === false

  useEffect(() => {
    const previous = active.current
    if (!kind || !id) {
      previous?.controller.abort()
      active.current = null
      return
    }
    const sameSelection = previous?.kind === kind && previous.id === id && previous.reader === readDetail
    const missingRevision = needsFlagEvidence && previous?.revisionId !== revisionId
    if (sameSelection && !missingRevision) return

    previous?.controller.abort()
    const controller = new AbortController()
    active.current = { kind, id, revisionId, reader: readDetail, controller }
    setError("")
    void readDetail(kind, id, controller.signal).catch(failure => {
      if (!controller.signal.aborted) setError(failure instanceof Error ? failure.message : "Could not load evidence.")
    })
  }, [kind, id, revisionId, needsFlagEvidence, readDetail])

  useEffect(() => () => {
    active.current?.controller.abort()
    active.current = null
  }, [])

  return { error, setError }
}
