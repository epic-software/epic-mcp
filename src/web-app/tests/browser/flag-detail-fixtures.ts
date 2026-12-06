import type { FlagReviewSource } from "../../src/features/reviews/review-contracts"

export const localFlagSource = {
  branch: "feature/retry",
  commit: "4f8a2c17cfc14e1dad44cf103ebc2edc19c74207",
  commitUrl: null,
} satisfies FlagReviewSource

const hostedCommit = "a123456789012345678901234567890123456789012345678901234567890123"

export const hostedFlagSource = {
  ...localFlagSource,
  commit: hostedCommit,
  commitUrl: `https://github.com/billing/queue/commit/${hostedCommit}`,
} satisfies FlagReviewSource
