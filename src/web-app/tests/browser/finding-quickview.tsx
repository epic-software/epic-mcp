import { useRef, useState } from "react"
import { createRoot } from "react-dom/client"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import { FindingsPage } from "@/components/findings-page"
import { emptyReviewFilters } from "@/lib/finding-navigation"
import type { FindingCommentReceipt, PostFindingComment, FlagDecisionAttempt, FlagDecisionReceipt, FlagVerdict } from "@/lib/review-contracts"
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
async function readDetail() { if (params.has("error")) throw new Error("Evidence unavailable") }
function Quickview() {
  const [filters, setFilters] = useState(emptyReviewFilters)
  const [url, setUrl] = useState("")
  const [publications, setPublications] = useState<FindingCommentReceipt[]>([])
  const [requests, setRequests] = useState<PostFindingComment[]>([])
  const posted = useRef(new Map<string, FindingCommentReceipt>()).current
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
  return <>
    <FindingsPage model={{ ...model, commentPublications: publications }} collection={params.has("flags") ? "flags" : "findings"} filters={filters} setFilters={setFilters}
      onDecideFlag={decideFlag} decisionAttempts={decisionAttempts} onReadDetail={readDetail}
      onPostComment={postComment}
      openLink={async url => { if (params.has("blockedLink")) throw new Error("Blocked"); setUrl(url) }} />
    <output aria-label="Opened source URL">{url}</output>
    <output aria-label="Decision requests">{JSON.stringify(decisionRequests)}</output>
    <output aria-label="Comment requests">{JSON.stringify(requests)}</output>
    <output aria-label="External comment writes">{posted.size}</output>
  </>
}
createRoot(document.getElementById("root")!).render(<ThemeProvider><Quickview /></ThemeProvider>)
