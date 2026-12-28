import { resolveReviewLocation } from "../../review-route-fixture"
import { EpicChrome } from "@epic/web-ui/chrome/epic-chrome"
import { PageHeaderControls } from "@epic/web-ui/chrome/page"
import { Button } from "@epic/web-ui/components/button"
import { useRef, useState } from "react"
import { ReviewProvider, ReviewsView } from "../../../src/features/reviews/reviews-view"
import { WorkspaceControls } from "../../../src/shell/workspace-controls"
import { useHash } from "@epic/web-ui/router"
import type { WorkspaceReviewGateway } from "../../../src/features/reviews/review-gateway"
import type { FlagSummary, FlagVerdict } from "../../../src/features/reviews/review-contracts"
import { hostedFlagSource, localFlagSource } from "../flag-detail-fixtures"
import { workspace } from "../index-data"
import { evidence, finding, flag, receipt, revision } from "./review-data"

export interface FlagDetailOptions {
  /** The first evidence read fails. */
  readError: boolean
  /** The response to the first decision is lost. */
  decisionLost: boolean
  /** The overview lists the legacy Flag before the reviewed one. */
  groupOrder: boolean
  /** The legacy Flag is a dismissed pull request Flag, so it sits in Archive. */
  legacyArchive: boolean
  /** The reviewed Flag has a verified hosted commit. */
  hostedCommit: boolean
  /** The host refuses to open external links. */
  blockedLink: boolean
  /** The evidence holds a code excerpt and a run output that are each one long line, and a reproduction plan with a long URL. */
  longEvidence: boolean
  /** The page header holds the project controls of a chat on its project default workspace, in a host that offers fullscreen. */
  projectControls: boolean
}

type Selection = Parameters<typeof WorkspaceControls>[0]["selection"]

const projectControls = <WorkspaceControls workspace={workspace} linkContext={{ authority: "test", threadId: "thread", projectId: "project" }}
  canLinkWorkspaces showWorkspaceLinks blocked={false} selection={{ source: "project", transition: { phase: "idle" } } as unknown as Selection}
  displayControl={<Button variant="ghost" size="sm">Fullscreen</Button>} />

export function flagDetailOptions(params: URLSearchParams): FlagDetailOptions {
  return { readError: params.has("readError"), decisionLost: params.has("decisionLost"),
    groupOrder: params.has("groupOrder"), legacyArchive: params.has("legacyArchive"),
    hostedCommit: params.has("hostedCommit"), blockedLink: params.has("blockedLink"), longEvidence: params.has("longEvidence"),
    projectControls: params.has("projectControls") }
}

const flagRevision = { ...revision, id: "flag-revision", title: "Retry drops the payload" }
const reviewFlag: FlagSummary = { ...flag, id: "flag/retry", revision: flagRevision }
const olderFlag: FlagSummary = { ...flag, id: "legacy", displayId: "FLG-2", source: null,
  revision: { ...flagRevision, id: "legacy-revision", title: "Legacy Flag", severity: "Low" } }
const details = {
  ...evidence.evidence,
  claimAssessment: "The replacement omits the original payload.",
  chainOfEvents: [{ description: "Retry constructs an empty replacement.", codeExcerptId: null }],
  reproduction: { plan: "Retry a job with stored input.", runs: null, verification: null },
  citations: [{ reference: "Queue documentation", description: null, captures: null }],
}
const longLine = "The retry handler keeps the stored input of every job. ".repeat(12).trim()
const longUrl = `https://example.invalid/?${Array.from({ length: 12 }, (_, index) => `retryOption${index}`).join("&")}`
const longDetails = {
  ...details,
  codeExcerpts: [{ id: "excerpt", repositoryKey: "REPO", path: "docs/retry.md", sourceLines: "1", startLine: 1, text: longLine,
    commit: localFlagSource.commit, highlightedRanges: [] }],
  chainOfEvents: [{ description: "Retry constructs an empty replacement.", codeExcerptId: "excerpt" }],
  reproduction: { plan: `Open ${longUrl} and retry a job.`, runs: [{ outcome: "Reproduced" as const, suppliedBy: "Reviewer", output: longLine }], verification: null },
}

export function FlagDetails({ options }: { options: FlagDetailOptions }) {
  const hash = useHash()
  const reads = useRef(0)
  const commands = useRef<{ id: string; verdict: FlagVerdict; expectedRevisionId: string }[]>([])
  const retained = useRef<FlagSummary>(options.hostedCommit ? { ...reviewFlag, source: hostedFlagSource } : reviewFlag)
  const [openedLink, setOpenedLink] = useState("")
  const legacy: FlagSummary = options.legacyArchive ? {
    ...olderFlag,
    scope: { ...olderFlag.scope, pullRequest: { branch: "pull-request/topic", number: 42, url: null } },
    status: "Dismissed",
    decision: { ...receipt, flagId: olderFlag.id, verdict: "Dismissed", findingId: null },
  } : olderFlag
  const [requests, setRequests] = useState<typeof commands.current>([])
  const [gateway] = useState<WorkspaceReviewGateway>(() => {
    const unused = async () => { throw new Error("Unexpected workspace operation") }
    return {
      readReviewCatalog: unused,
      readPullRequestDetail: unused,
      reviewPullRequest: unused,
      postFindingComment: unused,
      readFindingIssueTarget: unused,
      openFindingIssue: unused,
      readReviewOverview: async () => ({
        findings: { items: [], nextCursor: null },
        flags: { items: options.groupOrder ? [legacy, retained.current] : [retained.current, legacy], nextCursor: null },
      }),
      readFlagDetail: async (id: string) => {
        if (++reads.current === 1 && options.readError) throw new Error("Read unavailable")
        if (id !== reviewFlag.id && id !== olderFlag.id) throw new Error("Unknown Flag")
        const summary = id === reviewFlag.id ? retained.current : legacy
        return { summary, revision: { ...evidence, ...summary.revision, evidence: options.longEvidence ? longDetails : details } }
      },
      readFindingDetail: async () => ({ summary: finding, initialRevision: evidence, currentRevision: evidence, comments: [], issues: [] }),
      decideFlag: async (id: string, verdict: FlagVerdict, expectedRevisionId: string) => {
        commands.current = [...commands.current, { id, verdict, expectedRevisionId }]
        setRequests(commands.current)
        if (commands.current.length === 1 && options.decisionLost) throw new Error("Decision response lost")
        const decision = { ...receipt, flagId: id, verdict, findingId: verdict === "Accepted" ? finding.id : null }
        retained.current = { ...retained.current, status: verdict, decision }
        return decision
      },
      openExternalLink: async url => {
        if (options.blockedLink) throw new Error("Host refused the link")
        setOpenedLink(url)
      },
    }
  })
  return <>
    <PageHeaderControls.Provider value={options.projectControls ? projectControls : null}><EpicChrome home="#/workspace/review" navigation={[]}
      modules={[{ id: "workspace", title: "Workspace" }]} active="workspace" onSelectModule={() => undefined}>
      <ReviewProvider hash={hash || "#/workspace/review"} gateway={gateway} workspace={workspace}
        location={resolveReviewLocation(hash || "#/workspace/review")}><ReviewsView /></ReviewProvider>
    </EpicChrome></PageHeaderControls.Provider>
    <output aria-label="Decision requests" hidden>{JSON.stringify(requests)}</output>
    <output aria-label="Opened link" hidden>{openedLink}</output>
  </>
}
