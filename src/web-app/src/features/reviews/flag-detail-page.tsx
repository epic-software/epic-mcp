import { useState, type ReactNode } from "react"
import { CalendarDays, GitBranch, GitCommitHorizontal } from "lucide-react"

import { ConcernSummary } from "./finding-detail-page"
import { ProviderLink } from "@epic/web-ui/components/provider-link"
import { ChainDetails, CitationDetails, ReproductionDetails } from "./review-evidence"
import { SeverityBadge } from "./review-primitives"
import { Badge } from "@epic/web-ui/components/badge"
import { Button } from "@epic/web-ui/components/button"
import { Card, CardContent, CardHeader } from "@epic/web-ui/components/card"
import { Separator } from "@epic/web-ui/components/separator"
import { canDecideFlag, findingHref, formatReviewTimestamp } from "./finding-navigation"
import type { FlagDecisionAttempt, FlagDecisionReceipt, FlagReviewSource, FlagVerdict } from "./review-contracts"
import { ReviewDecisionConflict } from "./review-feed"
import type { ReadStatus } from "./review-state"
import type { ReviewRowViewModel } from "./findings"

function DetailField({ label, children }: { label: ReactNode; children: ReactNode }) {
  return (
    <div className="min-w-0 space-y-2">
      <dt className="flex items-center gap-2 text-xs text-muted-foreground">{label}</dt>
      <dd className="wrap-anywhere text-sm">{children}</dd>
    </div>
  )
}

function FlagCommit({ source, openLink }: {
  source: FlagReviewSource | null
  openLink: (url: string) => Promise<void>
}) {
  if (!source?.commitUrl) {
    return <span className="font-mono">{source?.commit ?? "Unrecorded"}</span>
  }

  return (
    <ProviderLink url={source.commitUrl} openLink={openLink} inline title="Open verified commit">
      <span className="min-w-0 wrap-anywhere text-left font-mono whitespace-normal">{source.commit}</span>
    </ProviderLink>
  )
}

export function FlagDetailPage({ flag, detailStatus, attempt, onDecide, openLink, fromArchive = false }: {
  flag: ReviewRowViewModel
  detailStatus: ReadStatus
  attempt?: Readonly<FlagDecisionAttempt>
  onDecide: (id: string, verdict: FlagVerdict, expectedRevisionId: string) => Promise<FlagDecisionReceipt>
  openLink: (url: string) => Promise<void>
  fromArchive?: boolean
}) {
  const [saving, setSaving] = useState(false)
  const [decisionError, setDecisionError] = useState("")
  const { content, owner, source, decision } = flag
  const evidenceReady = detailStatus === "ready" && content.evidenceLoaded === true
  const canDecide = canDecideFlag(flag, evidenceReady)
  const date = formatReviewTimestamp(flag.date)

  async function decide(verdict: FlagVerdict) {
    if (flag.flagState !== "Raised" || saving || (attempt ? attempt.verdict !== verdict : !canDecide)) return
    setSaving(true)
    setDecisionError("")
    try {
      await onDecide(flag.id, verdict, attempt?.expectedRevisionId ?? content.id)
    } catch (error) {
      setDecisionError(error instanceof ReviewDecisionConflict ? "This Flag already has a saved or pending decision. Refresh reviews."
        : error instanceof Error ? error.message : "Could not save the Flag decision.")
    } finally {
      setSaving(false)
    }
  }

  return (
    <article aria-labelledby="flag-title" className="mx-auto grid w-full min-w-0 max-w-5xl gap-8 px-4 py-6 sm:px-6 sm:py-10">
      <header className="space-y-4">
        <div className="flex flex-wrap items-center gap-3">
          <span className="wrap-anywhere font-mono text-sm text-muted-foreground">{flag.displayId ?? flag.id}</span>
          <SeverityBadge severity={content.severity} />
          <Badge variant="outline">{flag.flagState}</Badge>
        </div>
        <h1 id="flag-title" className="wrap-anywhere text-3xl leading-[1.1] font-semibold tracking-[-0.045em] sm:text-4xl">{content.title}</h1>
      </header>

      <Card className="min-w-0 gap-4 shadow-none">
        <CardHeader><h2 className="font-semibold">Flag record</h2></CardHeader>
        <CardContent className="space-y-5">
          <dl className="grid gap-x-6 gap-y-5 sm:grid-cols-[minmax(0,1fr)_minmax(0,1.5fr)_minmax(0,1fr)]">
            <DetailField label={<><GitBranch className="size-4" aria-hidden="true" />Branch</>}>
              <span className="font-mono">{source ? source.branch ?? "Unknown" : "Unrecorded"}</span>
            </DetailField>
            <DetailField label={<><GitCommitHorizontal className="size-4" aria-hidden="true" />Commit</>}>
              <FlagCommit source={source ?? null} openLink={openLink} />
            </DetailField>
            <DetailField label={<><CalendarDays className="size-4" aria-hidden="true" />Raised at</>}>
              {date ? <time dateTime={flag.date}>{date}</time> : "Unrecorded"}
            </DetailField>
          </dl>
          <Separator />
          <dl className="grid gap-x-6 gap-y-5 sm:grid-cols-3">
            <DetailField label="Repository">{owner.repositoryName}</DetailField>
            <DetailField label="Raised by">{flag.raisedBy?.name ?? "Not supplied"}</DetailField>
            <DetailField label="Evidence reporter">{content.reporter?.name ?? "Not supplied"}</DetailField>
          </dl>
          {decision && <div className="flex flex-wrap items-center gap-3 border-t pt-4">
            <p className="grow text-sm text-muted-foreground">
              {decision.verdict} by {decision.decidedBy} at {formatReviewTimestamp(decision.decidedAt) ?? "an unrecorded time"}.
            </p>
            {decision.findingId && <Button asChild size="sm" variant="outline"><a href={findingHref(decision.findingId, fromArchive)}>Open accepted Finding</a></Button>}
          </div>}
        </CardContent>
      </Card>

      <section aria-labelledby="flag-assessment" className="space-y-4">
        <h2 id="flag-assessment" className="text-lg font-semibold">Assessment</h2>
        <ConcernSummary content={content} compact showEvidence={evidenceReady} />
        {evidenceReady && content.claimRationale && <p className="wrap-anywhere whitespace-pre-line text-sm leading-7">{content.claimRationale}</p>}
      </section>
      {detailStatus === "loading" && <p role="status">Loading evidence...</p>}
      {evidenceReady && <>
        <section aria-labelledby="flag-chain" className="space-y-4 border-t pt-6">
          <h2 id="flag-chain" className="text-lg font-semibold">Chain of events and source evidence</h2>
          <ChainDetails content={content} />
        </section>
        <section aria-labelledby="flag-reproduction" className="space-y-4 border-t pt-6">
          <h2 id="flag-reproduction" className="text-lg font-semibold">Reproduction and verification</h2>
          <ReproductionDetails content={content} />
        </section>
        <section aria-labelledby="flag-sources" className="space-y-4 border-t pt-6">
          <h2 id="flag-sources" className="text-lg font-semibold">Sources</h2>
          <CitationDetails content={content} openLink={openLink} />
        </section>
      </>}

      {flag.flagState === "Raised" && <section aria-labelledby="flag-decision" className="space-y-3 border-t pt-6">
        <h2 id="flag-decision" className="text-lg font-semibold">Decision</h2>
        {decisionError && <p role="alert" className="text-sm text-destructive">{decisionError}</p>}
        {attempt && <p role="status" className="text-sm">Decision unconfirmed. Check its status before choosing another verdict.</p>}
        <div className="flex flex-wrap gap-2">
          <Button variant="outline" disabled={Boolean(attempt) || saving || !canDecide} onClick={() => void decide("Dismissed")}>Dismiss</Button>
          <Button variant="contrast" disabled={Boolean(attempt) || saving || !canDecide} onClick={() => void decide("Accepted")}>Accept</Button>
          {attempt && <Button variant="outline" disabled={saving} onClick={() => void decide(attempt.verdict)}>
            {saving ? "Checking..." : "Check decision status"}
          </Button>}
        </div>
      </section>}
    </article>
  )
}
