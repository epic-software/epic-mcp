import { useRef, useState, useSyncExternalStore } from "react"
import { createRoot } from "react-dom/client"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import { ReviewPage } from "@/components/review-page"
import { emptyReviewFilters, findingDetail, parseReviewRoute } from "@/lib/finding-navigation"
import type { FindingCommentReceipt, FindingIssueReceipt, FindingIssueTarget, OpenFindingIssue, PostFindingComment, FlagDecisionAttempt, FlagDecisionReceipt, FlagVerdict, RepositoryVisibility } from "@/lib/review-contracts"
import type { ReviewWorkspaceViewModel } from "@/viewmodels/findings"
import { reviewFindings } from "../review-fixtures"
import "./finding-quickview.css"

const params = new URLSearchParams(location.search)
const initial = { ...reviewFindings.contentRevisions[0], codeExcerpts: reviewFindings.contentRevisions[0].codeExcerpts!.map(excerpt => ({ ...excerpt, commit: "4f8a2c1" })),
  citations: reviewFindings.contentRevisions[0].citations?.map(citation => ({ ...citation, url: params.get("citationUrl") })) ?? null }
const current = { ...initial, id: "current-revision" }
const model: ReviewWorkspaceViewModel = {
  ...reviewFindings,
  findings: reviewFindings.findings.map(finding => ({
    ...finding,
    owner: { ...finding.owner, pullRequestNumber: params.has("noPR") ? null : 248, pullRequestUrl: params.has("noPR") ? null
      : params.get("provider") === "ado" ? "https://dev.azure.com/example/project/_git/commerce-api/pullrequest/248" : "https://github.com/example/commerce-api/pull/248" },
    currentContentRevisionId: finding.id === "FND-001" ? current.id : finding.currentContentRevisionId,
  })),
  contentRevisions: [
    { ...initial, claimRationale: "Initial assessment before the comment was revised." },
    ...reviewFindings.contentRevisions.slice(1), current,
  ].map(content => ({ ...content, evidenceLoaded: !params.has("loading") && !params.has("error") })),
  remarks: params.has("live") ? [] : reviewFindings.remarks,
}
const issueReference = { repository: { provider: "github", organization: "https://github.com/example", nativeRepositoryId: "1442702952" },
  number: 55, issueId: "6430608264", webUrl: "https://github.com/example/commerce-api/issues/55" }
const seededIssue = { findingId: "FND-001", revisionId: "current-revision", title: "Earlier title", body: "Earlier text", confirmedVisibility: "Private" } as const
const seededIssues: FindingIssueReceipt[] = [
  ...(params.has("issueExists") ? [{ ...seededIssue, operationKey: "seeded-opened", status: "Opened" as const, issue: issueReference, message: null, openedAt: "2026-11-16T12:00:00Z" }] : []),
  ...(params.has("issueEarlierUncertain") ? [{ ...seededIssue, operationKey: "seeded-uncertain", status: "Uncertain" as const, issue: null,
    message: "The issue may have been opened. Check the repository before opening another issue.", openedAt: null }] : []),
]
async function readDetail() { if (params.has("error")) throw new Error("Evidence unavailable") }
function subscribeToRoute(onChange: () => void) {
  window.addEventListener("hashchange", onChange)
  return () => window.removeEventListener("hashchange", onChange)
}
function Quickview() {
  const pageId = useSyncExternalStore(subscribeToRoute, () => location.hash.slice(1) || (params.has("flags") ? "review/flags" : "review/findings"))
  const route = parseReviewRoute(pageId)
  const [filters, setFilters] = useState(emptyReviewFilters)
  const [url, setUrl] = useState("")
  const [publications, setPublications] = useState<FindingCommentReceipt[]>([])
  const [requests, setRequests] = useState<PostFindingComment[]>([])
  const posted = useRef(new Map<string, FindingCommentReceipt>()).current
  const [issues, setIssues] = useState<FindingIssueReceipt[]>(seededIssues)
  const [issueRequests, setIssueRequests] = useState<OpenFindingIssue[]>([])
  const [issueTargetReadCount, setIssueTargetReadCount] = useState(0)
  const issueTargetReads = useRef(0)
  const issueWrites = useRef(0)
  const [decisionAttempts, setDecisionAttempts] = useState<Record<string, FlagDecisionAttempt>>({})
  const [decisionRequests, setDecisionRequests] = useState<{ id: string; verdict: FlagVerdict; expectedRevisionId: string }[]>([])
  async function decideFlag(id: string, verdict: FlagVerdict, expectedRevisionId: string): Promise<FlagDecisionReceipt> {
    if (!params.has("decisionLost")) throw new Error("Unexpected decision")
    setDecisionRequests(current => [...current, { id, verdict, expectedRevisionId }])
    if (!decisionRequests.length) {
      setDecisionAttempts(current => ({ ...current, [id]: { verdict, expectedRevisionId } }))
      throw new Error("Decision response lost")
    }
    setDecisionAttempts(current => { const next = { ...current }; delete next[id]; return next })
    return { flagId: id, verdict, findingId: verdict === "Accepted" ? "accepted-finding" : null,
      decidedBy: "Reviewer", decidedAt: "2026-11-16T12:00:00Z" }
  }
  async function postComment(command: PostFindingComment): Promise<FindingCommentReceipt> {
    setRequests(current => [...current, structuredClone(command)])
    if (params.has("delayed")) await new Promise(resolve => setTimeout(resolve, 1000))
    if (params.has("reject")) return { ...command, status: "Rejected", comment: null, message: "Provider permission denied.", postedAt: null }
    const receipt: FindingCommentReceipt = posted.get(command.operationKey) ?? { ...command, status: params.has("uncertain") ? "Uncertain" : "Posted",
      comment: params.has("uncertain") ? null : { pullRequest: { repository: { provider: params.get("provider") ?? "github", organization: "example", nativeRepositoryId: "commerce-api" }, reference: "number:248" },
        kind: command.placement ? 1 : 0, commentId: "17", threadId: "23" }, message: params.has("uncertain") ? "Posting may have completed." : null, postedAt: new Date().toISOString() }
    posted.set(command.operationKey, receipt)
    setPublications(current => [...current.filter(item => item.operationKey !== command.operationKey), receipt])
    if (params.has("responseLost") && !requests.length) throw new Error("Response lost")
    return receipt
  }
  // The issue flow is scripted by query parameters, one per state of the draft:
  // issueVisibility=Private|Internal|Public, issueDisabled, issueTargetFails, issueUnsupported, issueDelayed,
  // issueReject, issueUncertain, issueStale, issueExists and issueEarlierUncertain.
  async function readIssueTarget(): Promise<FindingIssueTarget> {
    issueTargetReads.current++
    setIssueTargetReadCount(issueTargetReads.current)
    if (params.has("issueDelayed")) await new Promise(resolve => setTimeout(resolve, 1000))
    if (params.has("issueTargetFails")) throw new Error("The GitHub token lacks permission for this operation.")
    if (params.has("issueUnsupported")) throw new Error("Opening issues is not available for the provider of this checkout.")
    const visibility = params.has("issueStale") && issueTargetReads.current > 1 ? "Public" : (params.get("issueVisibility") ?? "Private") as RepositoryVisibility
    return { repositoryName: "example/commerce-api", webUrl: "https://github.com/example/commerce-api", visibility, acceptsIssues: !params.has("issueDisabled") }
  }
  async function openIssue(command: OpenFindingIssue): Promise<FindingIssueReceipt> {
    const first = issueWrites.current++ === 0
    setIssueRequests(current => [...current, structuredClone(command)])
    if (params.has("issueDelayed")) await new Promise(resolve => setTimeout(resolve, 1000))
    if (params.has("issueReject") || (params.has("issueStale") && first))
      return { ...command, status: "Rejected", issue: null, message: "The GitHub token lacks permission for this operation.", openedAt: null }
    const receipt: FindingIssueReceipt = params.has("issueUncertain")
      ? { ...command, status: "Uncertain", issue: null, message: "The issue may have been opened. Check the repository before opening another issue. This operation will not send a duplicate.", openedAt: null }
      : { ...command, status: "Opened", issue: issueReference, message: null, openedAt: new Date().toISOString() }
    setIssues(current => [...current.filter(item => item.operationKey !== command.operationKey), receipt])
    if (params.has("issueResponseLost")) throw new Error("Response lost after dispatch")
    return receipt
  }
  const liveModel = { ...model, commentPublications: publications, issuePublications: issues }
  return <>
    <ReviewPage model={liveModel} route={route} detail={route?.findingId ? findingDetail(liveModel, route.findingId) : null}
      collection={params.has("flags") ? "flags" : "findings"} filters={filters} setFilters={setFilters}
      loading={false} loadError={false} refreshFailedAfterDecision={false} onRefresh={async () => {}} hasMore={false} onLoadMore={async () => {}}
      onDecideFlag={decideFlag} decisionAttempts={decisionAttempts} onReadDetail={readDetail}
      onPostComment={postComment} onReadIssueTarget={readIssueTarget} onOpenIssue={openIssue} onReadIssueAttempts={async () => issues}
      openLink={async url => { if (params.has("blockedLink")) throw new Error("Blocked"); setUrl(url) }} />
    <output aria-label="Issue requests">{JSON.stringify(issueRequests)}</output>
    <output aria-label="Issue target reads">{issueTargetReadCount}</output>
    <output aria-label="Opened source URL">{url}</output>
    <output aria-label="Decision requests">{JSON.stringify(decisionRequests)}</output>
    <output aria-label="Comment requests">{JSON.stringify(requests)}</output>
    <output aria-label="External comment writes">{posted.size}</output>
  </>
}
createRoot(document.getElementById("root")!).render(<ThemeProvider><Quickview /></ThemeProvider>)
