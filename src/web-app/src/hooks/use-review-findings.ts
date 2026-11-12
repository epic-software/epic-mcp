import { useCallback, useEffect, useMemo, useRef, useState } from "react"
import type { WorkspaceGateway } from "@/lib/workspace-gateway"
import type { FindingDetail, FlagDetail, FlagVerdict, ReviewSnapshot } from "@/lib/review-contracts"
import { projectReviews } from "@/lib/review-projection"

const empty: ReviewSnapshot = { findings: { items: [], nextCursor: null }, flags: { items: [], nextCursor: null } }

export function useReviewFindings(gateway: WorkspaceGateway, enabled: boolean, findingId?: string | null) {
  const session = useRef<AbortController | null>(null)
  const [snapshot, setSnapshot] = useState(empty)
  const [findingDetails, setFindingDetails] = useState<Record<string, FindingDetail>>({})
  const [flagDetails, setFlagDetails] = useState<Record<string, FlagDetail>>({})
  const [loadError, setLoadError] = useState(false)
  const [loading, setLoading] = useState(false)
  const [detailLoading, setDetailLoading] = useState(false)

  useEffect(() => {
    setSnapshot(empty)
    setFindingDetails({})
    setFlagDetails({})
    setLoading(false)
    if (!enabled) return
    const controller = new AbortController()
    session.current = controller
    setLoading(true)
    setLoadError(false)
    gateway.readReviewOverview({}, controller.signal).then(result => {
      if (controller.signal.aborted) return
      setSnapshot(result)
      setLoading(false)
    }, () => {
      if (controller.signal.aborted) return
      setLoadError(true)
      setLoading(false)
    })
    return () => controller.abort()
  }, [enabled, gateway])

  const readDetail = useCallback(async (kind: "Finding" | "Flag", id: string, signal?: AbortSignal) => {
    if (kind === "Finding") {
      const detail = await gateway.readFindingDetail(id, signal)
      if (!signal?.aborted) setFindingDetails(previous => ({ ...previous, [id]: detail }))
    } else {
      const detail = await gateway.readFlagDetail(id, signal)
      if (!signal?.aborted) setFlagDetails(previous => ({ ...previous, [id]: detail }))
    }
  }, [gateway])

  useEffect(() => {
    setDetailLoading(false)
    if (!enabled || !findingId) return
    const controller = new AbortController()
    setDetailLoading(true)
    readDetail("Finding", findingId, controller.signal).catch(() => {
      if (!controller.signal.aborted) setLoadError(true)
    }).finally(() => {
      if (!controller.signal.aborted) setDetailLoading(false)
    })
    return () => controller.abort()
  }, [enabled, findingId, readDetail])

  const model = useMemo(() => projectReviews(snapshot.findings.items, snapshot.flags.items, Object.values(findingDetails), Object.values(flagDetails)), [snapshot, findingDetails, flagDetails])
  const hasMore = snapshot.findings.nextCursor !== null || snapshot.flags.nextCursor !== null

  async function loadMore() {
    if (loading || !hasMore) return
    const signal = session.current?.signal
    if (!signal || signal.aborted) return
    setLoading(true)
    setLoadError(false)
    try {
      const next = await gateway.readReviewOverview({ findingCursor: snapshot.findings.nextCursor ?? 0, flagCursor: snapshot.flags.nextCursor ?? 0 }, signal)
      if (signal.aborted) return
      setSnapshot(previous => ({
        findings: { items: [...new Map([...previous.findings.items, ...next.findings.items].map(item => [item.id, item])).values()], nextCursor: next.findings.nextCursor },
        flags: { items: [...new Map([...previous.flags.items, ...next.flags.items].map(item => [item.id, item])).values()], nextCursor: next.flags.nextCursor },
      }))
    } catch { if (!signal.aborted) setLoadError(true) }
    finally { if (!signal.aborted) setLoading(false) }
  }

  async function decideFlag(id: string, verdict: FlagVerdict) {
    const signal = session.current?.signal
    if (!signal || signal.aborted) return
    await gateway.decideFlag(id, verdict, signal)
    const refreshed = await gateway.readReviewOverview({}, signal)
    if (signal.aborted) return
    setFindingDetails({})
    setFlagDetails({})
    setSnapshot(refreshed)
  }

  return { model, loading: loading || detailLoading, loadError, decideFlag, readDetail, hasMore, loadMore }
}
