import { resolveReviewLocation } from "../review-route-fixture"
import { useCallback, useEffect, useRef, useState, useSyncExternalStore } from "react"
import { createRoot } from "react-dom/client"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import type { CommentAttempt } from "../../src/features/reviews/comment-attempt"
import { ReviewPage, type ReviewPageFeed } from "../../src/features/reviews/review-page"
import { emptyReviewFilters, findingDetail } from "../../src/features/reviews/finding-navigation"
import type { FindingCommentReceipt, FindingIssueConfirmation, FindingIssueReceipt, FindingIssueTarget, OpenFindingIssue, PostFindingComment, RepositoryVisibility } from "../../src/features/reviews/review-contracts"
import { ReviewWriteRejected } from "../../src/features/reviews/review-gateway"
import type { ReviewWorkspaceViewModel } from "../../src/features/reviews/findings"
import { reviewFindings } from "../review-fixtures"
import "./finding-quickview.css"

const params = new URLSearchParams(location.search)
const original = reviewFindings.contentRevisions[0]
const initial = { ...original, codeExcerpts: original.codeExcerpts!.map(excerpt => ({ ...excerpt, commit: "4f8a2c1" })),
  citations: reviewFindings.contentRevisions[0].citations?.map(citation => ({ ...citation, url: params.get("citationUrl") })) ?? null }
function evidenceFor(version: string, revisionId: string) {
  return {
    chainOfEvents: [{ description: `${version} chain step`, codeExcerptId: initial.codeExcerpts[0].id }],
    reproductionReport: {
      plan: `${version} reproduction plan`, runs: [],
      verification: [{ id: `${version} observation`, revisionRepositoryKey: "REPO", revisionId, sourceRepositoryKey: "REPO",
        sourceCommit: "4f8a2c1", outcome: "Verified", location: null, recordedAt: null, reproductionDate: null,
        suppliedAuthority: null, preconditions: null, scope: null }],
    },
  }
}
const current = { ...initial, id: "current-revision", ...(params.has("noPR") ? evidenceFor("Current", "current-revision") : {}) }
const refreshed = { ...current, id: "refreshed-revision", title: "Refreshed Finding evidence" }
const withoutPullRequest = (id: string) => params.has("noPR") || (params.has("mixedPullRequests") && id !== "FND-001")
const model: ReviewWorkspaceViewModel = {
  ...reviewFindings,
  findings: reviewFindings.findings.map(finding => ({
    ...finding,
    hasLinkedGitHubRepository: !params.has("noGithubProvider"),
    owner: { ...finding.owner, hasPullRequest: !withoutPullRequest(finding.id), pullRequestNumber: withoutPullRequest(finding.id) ? null : 248, pullRequestUrl: withoutPullRequest(finding.id) ? null
      : params.get("provider") === "ado" ? "https://dev.azure.com/example/project/_git/commerce-api/pullrequest/248" : "https://github.com/example/commerce-api/pull/248" },
    currentContentRevisionId: finding.id === "FND-001" ? current.id : finding.currentContentRevisionId,
  })),
  contentRevisions: [
    { ...initial, claimRationale: "Initial assessment before the comment was revised.",
      ...(params.has("noPR") ? evidenceFor("Initial", initial.id) : {}) },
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
const delayedLookup = params.has("lateLookup")
  ? new Promise<void>(resolve => window.addEventListener("fail-comment-lookup", () => resolve(), { once: true }))
  : undefined
const heldCommentWrite = params.has("heldCommentRefusal")
  ? new Promise<void>(resolve => window.addEventListener("release-comment-write", () => resolve(), { once: true }))
  : undefined
const heldCommentReceipt = params.has("heldCommentReceipt")
  ? new Promise<void>(resolve => window.addEventListener("release-comment-receipt", () => resolve(), { once: true }))
  : undefined
const heldIssueStatus = params.has("holdIssueStatus")
  ? new Promise<void>(resolve => window.addEventListener("release-issue-status", () => resolve(), { once: true }))
  : undefined
function subscribeToRoute(onChange: () => void) {
  window.addEventListener("hashchange", onChange)
  return () => window.removeEventListener("hashchange", onChange)
}
function Quickview() {
  const pageId = useSyncExternalStore(subscribeToRoute, () => location.hash || (params.has("flags") ? "#/workspace/review/flags" : "#/workspace/review"))
  const matched = resolveReviewLocation(pageId)
  const commentState = useState(() => new Map<string, CommentAttempt>())
  const route = matched?.page === "review" ? matched : { page: "review", collection: "findings", record: null } as const
  const [filters, setFilters] = useState(emptyReviewFilters)
  const [grouping, setGrouping] = useState<import("../../src/features/reviews/findings").ReviewGrouping>("severity")
  const [url, setUrl] = useState("")
  const [publications, setPublications] = useState<FindingCommentReceipt[]>([])
  const [commentReceiptPending, setCommentReceiptPending] = useState(false)
  const [requests, setRequests] = useState<PostFindingComment[]>([])
  const posted = useRef(new Map<string, FindingCommentReceipt>()).current
  useEffect(() => {
    const refresh = () => setPublications([...posted.values()])
    window.addEventListener("refresh-comment-receipts", refresh)
    return () => window.removeEventListener("refresh-comment-receipts", refresh)
  }, [posted])
  const [issues, setIssues] = useState<FindingIssueReceipt[]>(seededIssues)
  const [issueRequests, setIssueRequests] = useState<OpenFindingIssue[]>([])
  const [issueTargetReadCount, setIssueTargetReadCount] = useState(0)
  const issueTargetReads = useRef(0)
  const issueWrites = useRef(0)
  const [revisionState, setRevisionState] = useState<"initial" | "summary" | "loaded">("initial")
  const advancing = useRef(false)
  useEffect(() => {
    const advance = () => {
      advancing.current = true
      setRevisionState("summary")
    }
    window.addEventListener("advance-finding-evidence", advance)
    return () => window.removeEventListener("advance-finding-evidence", advance)
  }, [])
  const [commentHistoryAvailable, setCommentHistoryAvailable] = useState(!params.has("missingCommentHistory"))
  const [issueHistoryAvailable, setIssueHistoryAvailable] = useState(!params.has("missingIssueHistory"))
  const [githubRepositoryLinked, setGithubRepositoryLinked] = useState(!params.has("noGithubProvider"))
  useEffect(() => {
    const unlink = () => setGithubRepositoryLinked(false)
    window.addEventListener("unlink-issue-repository", unlink)
    return () => window.removeEventListener("unlink-issue-repository", unlink)
  }, [])
  const commentHistoryReads = useRef(0)
  const issueHistoryReads = useRef(0)
  const [newEvidence, setNewEvidence] = useState(false)
  const [retiredCommentEvidence, setRetiredCommentEvidence] = useState(false)
  const readDetail: ReviewPageFeed["readDetail"] = useCallback(async (_kind, id, signal) => {
    if (params.has("error")) throw new Error("Evidence unavailable")
    if (id !== "FND-001") return
    const read = ++commentHistoryReads.current
    if (read === 1 && params.has("initialHistoryReadFails")) throw new Error("Initial evidence read failed")
    if (read === 2 && params.has("historyRetryRace")) {
      try {
        await new Promise<void>(resolve => window.addEventListener("release-comment-history-retry", () => resolve(), { once: true }))
        signal?.throwIfAborted()
        setCommentHistoryAvailable(false)
        setNewEvidence(false)
      } finally {
        window.dispatchEvent(new CustomEvent("comment-history-retry-finished", { detail: signal?.aborted === true }))
      }
      return
    }
    if (advancing.current && params.has("failRevisionReload")) {
      advancing.current = false
      throw new Error("Current evidence is unavailable")
    }
    if (advancing.current && params.has("holdRevisionReload")) {
      await new Promise<void>(resolve => window.addEventListener("release-finding-evidence", () => resolve(), { once: true }))
      advancing.current = false
    }
    signal?.throwIfAborted()
    setRevisionState(state => state === "summary" ? "loaded" : state)
    if (read === 1 && params.has("historyMissingOnOpen")) setCommentHistoryAvailable(false)
    if (read > 1) {
      setCommentHistoryAvailable(true)
      if (params.has("historyRetryRace")) setNewEvidence(true)
    }

    if (posted.size) {
      if (heldCommentReceipt !== undefined) {
        setCommentReceiptPending(true)
        await heldCommentReceipt
        setCommentReceiptPending(false)
      }
      if (delayedLookup !== undefined) await delayedLookup
      signal?.throwIfAborted()
      if (params.has("lookupRefused") || delayedLookup !== undefined) throw new ReviewWriteRejected("Lookup access denied.")
      setPublications([...posted.values()])
    }
    return (read > 1 || !params.has("missingCommentHistory") && !params.has("historyMissingOnOpen")) ? [...posted.values()] : undefined
  }, [posted])
  async function readIssueAttempts() {
    if (heldIssueStatus !== undefined) await heldIssueStatus
    if (!issueHistoryAvailable && ++issueHistoryReads.current === 1) throw new Error("Issue history is unavailable.")
    setIssueHistoryAvailable(true)
    return issues
  }
  async function postComment(command: PostFindingComment): Promise<FindingCommentReceipt> {
    setRequests(current => [...current, structuredClone(command)])
    if (params.has("writeNeverReachedHost") && !requests.length) throw new Error("Write never reached the host")
    if (params.has("delayed")) await new Promise(resolve => setTimeout(resolve, 1000))
    if (heldCommentWrite !== undefined) {
      await heldCommentWrite
      throw new ReviewWriteRejected("Permission denied.")
    }
    if (params.has("resendAlwaysRejected") && requests.length > 0) {
      setRetiredCommentEvidence(true)
      throw new ReviewWriteRejected("The reviewed revision is no longer available.")
    }
    if (params.has("toolRejected") || params.has("resendRejected") && requests.length === 1)
      throw new ReviewWriteRejected("Permission denied.")
    if (params.has("followupResponseLost") && requests.length === 1) throw new Error("Write never reached the host")
    if (params.has("reject")) {
      const rejection: FindingCommentReceipt = { ...command, status: "Rejected", comment: null, message: "Provider permission denied.", postedAt: null }
      if (params.has("responseLost") && !requests.length) {
        posted.set(command.operationKey, rejection)
        throw new Error("Response lost")
      }
      return rejection
    }
    const receipt: FindingCommentReceipt = posted.get(command.operationKey) ?? { ...command, status: params.has("uncertain") ? "Uncertain" : "Posted",
      comment: params.has("uncertain") ? null : { pullRequest: { repository: { provider: params.get("provider") ?? "github", organization: "example", nativeRepositoryId: "commerce-api" }, reference: "number:248" },
        kind: command.placement ? "File" : "General", commentId: "17", threadId: "23" }, message: params.has("uncertain") ? "Posting may have completed." : null, postedAt: new Date().toISOString() }
    posted.set(command.operationKey, receipt)
    if (params.has("responseLost") && !requests.length) throw new Error("Response lost")
    setPublications(current => [...current.filter(item => item.operationKey !== command.operationKey), receipt])
    return receipt
  }
  // The issue flow is scripted by query parameters, one per state of the draft:
  // issueVisibility=Private|Internal|Public, issueDisabled, issueTargetFails, issueUnsupported, issueDelayed,
  // issueReject, issueUncertain, issueStale, issueExists and issueEarlierUncertain.
  async function readIssueTarget(_id: string, confirmation?: FindingIssueConfirmation): Promise<FindingIssueTarget> {
    issueTargetReads.current++
    setIssueTargetReadCount(issueTargetReads.current)
    if (params.has("issueDelayed")) await new Promise(resolve => setTimeout(resolve, 1000))
    if (params.has("issueTargetFails")) throw new Error("The GitHub token lacks permission for this operation.")
    if (params.has("issueUnsupported")) throw new Error("Opening issues is not available for the provider of this checkout.")
    const visibility = params.has("issueStale") && issueTargetReads.current > 1 ? "Public" : (params.get("issueVisibility") ?? "Private") as RepositoryVisibility
    const nativeRepositoryId = params.get("issueRepositoryId") ?? issueReference.repository.nativeRepositoryId
    const acceptsIssues = !params.has("issueDisabled")
    if (confirmation) {
      if (confirmation.confirmedRepositoryId !== nativeRepositoryId) throw new Error("Repository changed since this attempt.")
      if (!acceptsIssues) throw new Error("This repository does not accept issues.")
      if (confirmation.confirmedVisibility !== visibility) throw new Error("Repository visibility changed since this attempt.")
    }
    setGithubRepositoryLinked(true)
    return { repositoryName: "example/commerce-api", webUrl: "https://github.com/example/commerce-api", visibility, acceptsIssues, nativeRepositoryId }
  }
  async function openIssue(command: OpenFindingIssue): Promise<FindingIssueReceipt> {
    const first = issueWrites.current++ === 0
    setIssueRequests(current => [...current, structuredClone(command)])
    if (first && params.has("issueRequestLostBeforeDispatch")) throw new Error("Request lost before dispatch")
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
  const nextRevision = { ...current, id: "next-current-revision" }
  const liveModel = { ...model, commentPublications: publications, issuePublications: issues,
    contentRevisions: revisionState !== "initial" ? [...model.contentRevisions, { ...refreshed,
      codeExcerpts: revisionState === "summary" ? null : refreshed.codeExcerpts, evidenceLoaded: revisionState === "loaded" }]
      : retiredCommentEvidence ? [...model.contentRevisions, nextRevision]
        : newEvidence ? model.contentRevisions.map(content => content.id === current.id
        ? { ...content, title: "Refreshed Finding evidence" } : content) : model.contentRevisions,
    findings: model.findings.map(finding => finding.id === "FND-001" ? {
      ...finding,
      hasLinkedGitHubRepository: githubRepositoryLinked,
      detailLoaded: revisionState !== "summary",
      currentContentRevisionId: revisionState !== "initial" ? refreshed.id : retiredCommentEvidence ? nextRevision.id : current.id,
      ...(!commentHistoryAvailable || !issueHistoryAvailable
        ? { publicationHistoryUnavailable: { comments: !commentHistoryAvailable, issues: !issueHistoryAvailable } } : {}),
    } : finding) }
  const detail = route?.record?.kind === "Finding" ? findingDetail(liveModel, route.record.id) : null
  const feed: ReviewPageFeed = { model: liveModel, detailStatus: "ready", retryDetail: async () => {},
    overviewLoading: false, loadError: false, refreshFailedAfterDecision: false, refresh: async () => {}, hasMore: false, loadMore: async () => {},
    decideFlag: async () => { throw new Error("Unexpected decision") }, decisionAttempts: {}, readDetail,
    postComment,
    readIssueTarget, openIssue, readIssueAttempts }
  return <>
    <ReviewPage route={route} commentState={commentState} collection="findings" feed={feed}
      listView={{ filters, setFilters, grouping, setGrouping }} finding={detail} flag={null}
      openLink={async url => { if (params.has("blockedLink")) throw new Error("Blocked"); setUrl(url) }} />
    <output aria-label="Issue requests">{JSON.stringify(issueRequests)}</output>
    <output aria-label="Issue target reads">{issueTargetReadCount}</output>
    <output aria-label="Issue repository link">{githubRepositoryLinked ? "Linked" : "Unlinked"}</output>
    <output aria-label="Opened source URL">{url}</output>
    <output aria-label="Comment requests">{JSON.stringify(requests)}</output>
    <output aria-label="External comment writes">{posted.size}</output>
    <output aria-label="Comment receipt lookup">{commentReceiptPending ? "Pending" : "Idle"}</output>
  </>
}
createRoot(document.getElementById("root")!).render(<ThemeProvider><Quickview /></ThemeProvider>)
