import type { CommentIncludes } from "./finding-comment"
import type { FindingCommentReceipt, PostFindingComment } from "./review-contracts"

type CommentDraft = { text: string; lines: string; include: CommentIncludes }
export type CommentAttempt = {
  command: PostFindingComment
  draft: CommentDraft
  receipt?: FindingCommentReceipt
  error?: string
  canResend?: boolean
  resendRefused?: boolean
}

export function resolveCommentAttempt(attempt: CommentAttempt | undefined, publications: readonly FindingCommentReceipt[] = []) {
  const recorded = publications.find(receipt => receipt.operationKey === attempt?.command.operationKey)
  const settlement = recorded?.status === "Posted" || recorded?.status === "Rejected" ? recorded : undefined
  const receipt = settlement ?? attempt?.receipt ?? recorded
  return { settlement, receipt, unconfirmed: attempt && !receipt ? attempt.command : null }
}
