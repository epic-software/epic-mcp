import { reviewPages, type ReviewLocation } from "../src/features/reviews/routes.ts"

const pages = reviewPages(() => null)

export function resolveReviewLocation(hash: string): ReviewLocation | undefined {
  for (const page of pages) {
    const resolved = page.resolve(hash)
    if (resolved) return resolved.location as ReviewLocation
  }
}
