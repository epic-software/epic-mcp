import { useRef, type Dispatch, type SetStateAction } from "react"

import { FindingDetailPage } from "@/components/finding-detail-page"
import { FindingsPage } from "@/components/findings-page"
import { Button } from "@/components/ui/button"
import {
  collectionHref,
  findingDetail,
  parseReviewRoute,
  reviewRows,
} from "@/lib/finding-navigation"
import type {
  ReviewCollection,
  ReviewFilters,
  ReviewWorkspaceViewModel,
} from "@/viewmodels/findings"

export function ReviewPage({
  route,
  model,
  loading,
  loadError,
  filters,
  setFilters,
  onDecideFlag,
}: {
  route: ReturnType<typeof parseReviewRoute>
  model: ReviewWorkspaceViewModel
  loading: boolean
  loadError: boolean
  filters: ReviewFilters
  setFilters: Dispatch<SetStateAction<ReviewFilters>>
  onDecideFlag: (id: string, accept: boolean) => Promise<void>
}) {
  const lastCollection = useRef<ReviewCollection>("findings")
  if (route && !route.findingId) lastCollection.current = route.collection
  const detail = route?.findingId ? findingDetail(model, route.findingId) : null
  const backCollection = (lastCollection.current === "archive" || model.archivedFindingIds.includes(
    route?.findingId ?? "",
  ))
    ? "archive"
    : lastCollection.current
  const collection = route?.findingId
    ? backCollection
    : (route?.collection ?? "findings")
  return (
    <>
      {loadError && <p role="alert" className="px-6 pt-4">Could not load persisted Findings.</p>}
      <div hidden={!route || Boolean(route.findingId)} className="min-w-0">
        <FindingsPage
          model={model}
          collection={collection}
          filters={filters}
          setFilters={setFilters}
          onDecideFlag={onDecideFlag}
        />
      </div>
      {detail ? (
        <FindingDetailPage
          key={detail.finding.id}
          detail={detail}
          findingIds={reviewRows(
            model,
            collection === "archive" ? "archive" : "findings",
          ).filter(row => row.kind === "Finding").map((row) => row.id)}
          backHref={collectionHref(collection)}
        />
      ) : (
        route?.findingId && loading ? <p role="status" className="p-6">Loading Findings...</p> : (!route || route.findingId) && (
          <div className="space-y-4 p-6">
            <h1 className="text-xl font-semibold">
              {route ? "Finding not found" : "Review page not found"}
            </h1>
            <p className="text-sm text-muted-foreground">
              {route
                ? "This Finding is unavailable."
                : "This review destination does not exist."}
            </p>
            <Button asChild variant="outline">
              <a href="#review">Back to findings</a>
            </Button>
          </div>
        )
      )}
    </>
  )
}
