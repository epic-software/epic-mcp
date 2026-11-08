import type { PullRequestIdentity, PullRequestReviewDetails } from "../lib/workspace-gateway.ts"

export function parsePullRequestRoute(pageId: string): { repositoryId: string; identity: PullRequestIdentity } | null {
  const match = /^repositories\/([^/]+)\/pull-requests\/([^/]+)\/([^/]+)\/([^/]+)\/([^/]+)$/.exec(pageId)
  if (!match) return null
  try {
    const parts = match.slice(1).map(decodeURIComponent)
    if (parts.some(part => !part.trim())) return null
    const [repositoryId, provider, organization, nativeRepositoryId, reference] = parts
    return { repositoryId, identity: { repository: { provider, organization, nativeRepositoryId }, reference } }
  } catch { return null }
}

export function pullRequestKey({ repository, reference }: PullRequestIdentity) {
  return [repository.provider, repository.organization, repository.nativeRepositoryId, reference].map(encodeURIComponent).join("/")
}

export function pullRequestHref(repositoryId: string, identity: PullRequestIdentity) {
  return `#repositories/${encodeURIComponent(repositoryId)}/pull-requests/${pullRequestKey(identity)}`
}

export function pullRequestReviewState(detail: PullRequestReviewDetails) {
  const approved = detail.reviewers.filter(reviewer => reviewer.vote >= 5).length
  const required = detail.requiredApprovals ?? 0
  const pending = detail.reviewers.filter(reviewer => reviewer.isRequired && reviewer.vote < 5)
  const checks = detail.policies.filter(policy => policy.isBlocking)
  const passed = checks.filter(policy => policy.status === "Approved").length
  const rejected = detail.reviewers.some(reviewer => reviewer.vote < 0)
  const conflicts = detail.mergeStatus === "Conflicts"
  const remaining = Math.max(0, required - approved)
  const blocked = conflicts || rejected || remaining > 0 || pending.length > 0 || passed < checks.length
  let title = "Review in progress"
  let message = "The provider is evaluating this pull request."
  let tone: "warning" | "success" | "neutral" = "neutral"
  if (detail.summary.status === "Completed" || detail.summary.status === "Abandoned") {
    title = detail.summary.status === "Completed" ? "Pull request completed" : "Pull request abandoned"
    message = "The provider has closed this pull request."
  } else if (detail.summary.isDraft) {
    title = "Draft pull request"
    message = "The author has not marked this pull request ready for review."
  } else if (blocked) {
    tone = "warning"
    title = conflicts ? "Merge conflicts need attention" : rejected ? "Changes requested" : remaining > 0
      ? `${remaining} more ${remaining === 1 ? "approval" : "approvals"} needed` : pending.length > 0 ? "Required review pending" : "Required checks pending"
    message = conflicts ? "Resolve the source and target branch conflicts before merging."
      : pending.length > 0 ? `${pending.map(reviewer => reviewer.displayName).join(", ")} must approve this pull request.`
      : passed < checks.length ? `${passed} of ${checks.length} required checks passed.`
      : rejected ? "A reviewer has requested changes." : "Reviewers have not supplied the required number of approvals."
  } else if (detail.mergeStatus === "Succeeded") {
    tone = "success"
    title = "Review requirements satisfied"
    message = "The observed approvals and required checks are satisfied. Open the pull request for the current merge decision."
  }
  return { approved, required: detail.requiredApprovals, pending, checks, passed, conflicts, title, message, tone }
}

export function lineTotals(changes: PullRequestReviewDetails["changes"]) {
  const total = (key: "addedLines" | "modifiedLines" | "removedLines") =>
    changes.some(change => change[key] === null) ? null : changes.reduce((sum, change) => sum + (change[key] ?? 0), 0)
  return { added: total("addedLines"), modified: total("modifiedLines"), removed: total("removedLines") }
}

export function reviewerVote(vote: number) {
  return vote >= 10 ? "Approved" : vote >= 5 ? "Approved with suggestions" : vote <= -10 ? "Rejected" : vote < 0 ? "Waiting for author" : "Pending"
}
