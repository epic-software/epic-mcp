import { useState } from "react"

import { createSampleFinding } from "@/lib/finding-navigation"
import { reviewFindings } from "@/data/review-findings"
import type {
  ReviewRemarkViewModel,
  ReviewWorkspaceViewModel,
} from "@/viewmodels/findings"

export function useReviewFindings() {
  const [model, setModel] = useState<ReviewWorkspaceViewModel>(reviewFindings)
  function updateRemark(
    findingId: string,
    draft: Partial<
      Pick<ReviewRemarkViewModel, "body" | "lineLabel" | "categoryDraft">
    >,
  ) {
    setModel((current) => ({
      ...current,
      remarks: current.remarks.map((remark) =>
        remark.findingId === findingId ? { ...remark, ...draft } : remark,
      ),
    }))
  }
  function createSample(input: { title: string; description: string }) {
    const result = createSampleFinding(model, input, new Date().toISOString())
    setModel(result.model)
    return result.id
  }
  return {
    model,
    updateRemark,
    createSample,
    reset: () => setModel(reviewFindings),
  }
}
