import { useRef } from "react"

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
  ReviewRemarkViewModel,
  ReviewWorkspaceViewModel,
} from "@/viewmodels/findings"

export function ReviewPage({
  route,
  model,
  onSaveRemark,
  onCreateSample,
  onReset,
}: {
  route: ReturnType<typeof parseReviewRoute>
  model: ReviewWorkspaceViewModel
  onSaveRemark: (
    id: string,
    draft: Partial<
      Pick<ReviewRemarkViewModel, "body" | "lineLabel" | "categoryDraft">
    >,
  ) => void
  onCreateSample: (input: { title: string; description: string }) => string
  onReset: () => void
}) {
  const lastCollection = useRef<ReviewCollection>("findings")
  if (route && !route.findingId) lastCollection.current = route.collection
  const detail = route?.findingId ? findingDetail(model, route.findingId) : null
  const backCollection = model.archivedFindingIds.includes(
    route?.findingId ?? "",
  )
    ? "archive"
    : lastCollection.current === "archive"
      ? "findings"
      : lastCollection.current
  const collection = route?.findingId
    ? backCollection
    : (route?.collection ?? "findings")
  return (
    <>
      <div hidden={!route || Boolean(route.findingId)} className="min-w-0">
        <FindingsPage
          model={model}
          collection={collection}
          onSaveRemark={onSaveRemark}
          onCreateSample={onCreateSample}
          onReset={onReset}
        />
      </div>
      {detail ? (
        <FindingDetailPage
          key={detail.finding.id}
          detail={detail}
          findingIds={reviewRows(
            model,
            collection === "archive" ? "archive" : "findings",
          ).map((row) => row.id)}
          backHref={collectionHref(collection)}
          onSaveRemark={onSaveRemark}
        />
      ) : (
        (!route || route.findingId) && (
          <div className="space-y-4 p-6">
            <h1 className="text-xl font-semibold">
              {route ? "Finding not found" : "Review page not found"}
            </h1>
            <p className="text-sm text-muted-foreground">
              {route
                ? "This Finding is not available in the current sample."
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
