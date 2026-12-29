import { CopyButton } from "@epic/web-ui/components/copy-button"
import { ChainDetails, CitationDetails, EvidenceVersionPicker, ReproductionDetails } from "./review-evidence"
import { useId, useState } from "react"
import {
  FileCode2, GitCommitHorizontal,
  GitBranch,
  GitPullRequest,
  ScrollText,
  Zap,
} from "lucide-react"

import { FindingIssueDialog, type FindingIssueActions } from "./finding-issue-dialog"
import { ProviderLink } from "@epic/web-ui/components/provider-link"
import { Button } from "@epic/web-ui/components/button"
import { Card } from "@epic/web-ui/components/card"
import { Tabs, TabsContent, TabsList, TabsTrigger, reviewTabClass, reviewTabListClass } from "@epic/web-ui/components/tabs"
import {
  CodeExcerpt,
  EmptyEvidence,
  RecordDetails,
  SeverityBadge,
} from "./review-primitives"
import { formatReviewDate, primaryCodeExcerpt } from "./finding-navigation"
import type {
  ConcernContentRevisionViewModel,
  FindingDetailViewModel,
  ReviewRemarkViewModel,
} from "./findings"

function FindingSectionTitle({ number, children }: { number: string; children: string }) {
  return (
    <h2 className="flex items-center gap-3 text-lg font-semibold tracking-tight">
      <span aria-hidden="true" className="collection-number">{number}</span>
      {children}
    </h2>
  )
}

function ReviewComment({ remark }: { remark: ReviewRemarkViewModel | null }) {
  if (!remark)
    return <EmptyEvidence>No review comment has been supplied.</EmptyEvidence>

  return (
    <section aria-label="Review comment" className="overflow-hidden rounded-lg border bg-card ">
      <div className="space-y-2 border-b bg-muted/40 px-4 py-3 sm:px-5">
        <div className="flex flex-wrap items-center gap-2">
          <h3 className="mr-auto text-xs font-semibold">Suggested review comment</h3>
          <CopyButton text={remark.body} label="Copy review comment" />
        </div>
        <p className="wrap-anywhere font-mono text-[11px] text-muted-foreground">
          {remark.path ?? "No code placement supplied"} · {remark.lineLabel || "No lines supplied"}
        </p>
      </div>
      <blockquote className="whitespace-pre-wrap px-4 py-5 text-sm leading-7 sm:px-5">
        {remark.body || "No comment body supplied."}
      </blockquote>
    </section>
  )
}
function RecordField({
  label,
  children,
}: {
  label: string
  children: React.ReactNode
}) {
  return (
    <div className="min-w-0 space-y-1.5">
      <dt className="text-[11px] text-muted-foreground">{label}</dt>
      <dd className="break-words text-xs leading-6 [overflow-wrap:anywhere]">
        {children}
      </dd>
    </div>
  )
}

function FindingRecord({ detail }: { detail: FindingDetailViewModel }) {
  const { finding, content, remark } = detail
  return (
    <aside aria-label="Finding record" className="min-w-0 md:sticky md:top-[calc(var(--page-header-height)+1rem)]">
      <Card className="collection-record min-w-0 gap-5 p-5 shadow-none">
        <h2 className="flex items-center gap-2 text-xs font-semibold">
          <ScrollText aria-hidden="true" className="size-4 text-muted-foreground" />
          Finding record
        </h2>
        <dl className="grid min-w-0 gap-5 sm:grid-cols-2 md:grid-cols-1">
          <RecordField label="Owner">
            {finding.owner.pullRequestNumber !== null
              ? `PR #${finding.owner.pullRequestNumber}`
              : finding.owner.hasPullRequest ? "Pull request" : "Repository review"}
          </RecordField>
          <RecordField label="Current relative path">
            <span className="font-mono text-[11px]">
              {remark?.path ?? primaryCodeExcerpt(content)?.path ?? content.location?.path ?? "Not supplied"}
            </span>
          </RecordField>
          <RecordField label="Category draft">
            {remark?.categoryDraft || "Unassigned"}
          </RecordField>
          <RecordField label={content.reporter || !finding.raisedBy ? "Reporter" : "Source Flag raised by"}>
            {content.reporter?.name ?? finding.raisedBy?.name ?? "Not supplied"}
          </RecordField>
          <RecordField label="First seen at">
            {formatReviewDate(finding.createdAt)}
          </RecordField>
        </dl>
        <RecordDetails>
          <dl className="grid gap-4">
            <RecordField label="Finding ID">
              <span className="min-w-0 wrap-anywhere font-mono">{finding.displayId ?? finding.id}</span>
            </RecordField>
            {finding.origin.kind === "Direct" ? (
              <RecordField label="Origin">Direct creation</RecordField>
            ) : (
              <RecordField label="Source Flag">{finding.raisedBy?.flagDisplayId ?? finding.origin.flagId}</RecordField>
            )}
            <RecordField label="Initial content revision">
              <span className="font-mono">
                {finding.initialContentRevisionId}
              </span>
            </RecordField>
            <RecordField label="Current content revision">
              <span className="font-mono">
                {finding.currentContentRevisionId}
              </span>
            </RecordField>
            <RecordField label="Source commit">
              <span className="font-mono">
                {finding.owner.commit ?? "Not supplied"}
              </span>
            </RecordField>
            <RecordField label="Updated">
              {formatReviewDate(finding.updatedAt)}
            </RecordField>
          </dl>
        </RecordDetails>
      </Card>
    </aside>
  )
}

export function ConcernSummary({
  content,
  compact = false,
  showEvidence = true,
}: {
  content: ConcernContentRevisionViewModel
  compact?: boolean
  showEvidence?: boolean
}) {
  const likelihoodHeading = useId()
  return (
    <section className="space-y-5">
      {!compact && <FindingSectionTitle number="01">Executive summary</FindingSectionTitle>}
      <p className="text-sm leading-7">{content.shortDescription}</p>
      {showEvidence && !compact && content.claimRationale && (
        <p className="whitespace-pre-line text-sm leading-7">{content.claimRationale}</p>
      )}
      {showEvidence && content.likelihood?.trim() && (
        <aside aria-labelledby={likelihoodHeading} className="mt-6 rounded-lg border bg-muted/40 p-4 sm:p-5">
          <h3 id={likelihoodHeading} className="flex items-center gap-2 text-xs font-semibold">
            <Zap aria-hidden="true" className="size-4 text-muted-foreground" />
            Likelihood to occur
          </h3>
          <p className="mt-2.5 wrap-anywhere whitespace-pre-line text-sm leading-7">{content.likelihood}</p>
        </aside>
      )}
    </section>
  )
}

export function FindingDetailPage({ detail, openLink, ...actions }: FindingIssueActions & { detail: FindingDetailViewModel; openLink: (url: string) => Promise<void> }) {
  const [tab, setTab] = useState("overview")
  const [showInitial, setShowInitial] = useState(false)
  const { finding, content: currentContent, initialContent, remark } = detail
  const hasPreviousVersion = initialContent.id !== currentContent.id
  const isInitial = showInitial && hasPreviousVersion
  const content = isInitial ? initialContent : currentContent
  const primaryCode = primaryCodeExcerpt(content)
  return (
    <article aria-labelledby="finding-title" className="reviews-collection reviews-detail mx-auto w-full min-w-0 max-w-7xl px-4 py-6 wrap-break-word sm:px-6">
      <header className="pb-6">
        <div className="mb-5 flex flex-wrap items-center justify-between gap-x-6 gap-y-3">
          <p className="collection-kicker">
            <GitPullRequest className="size-4" aria-hidden="true" />
            Code review<span aria-hidden="true" className="px-1">/</span>
            <span className="min-w-0 wrap-anywhere font-mono text-foreground">{finding.displayId ?? finding.id}</span>
          </p>
          <div className="ml-auto flex max-w-full shrink-0 flex-wrap justify-end gap-2">
            <FindingIssueDialog key={finding.id + ":" + currentContent.id} detail={detail} openLink={openLink} {...actions} />
            <Button size="sm" variant="outline" onClick={() => setTab("code")}>
              <FileCode2 />
              Open reviewed code
            </Button>
            {finding.owner.pullRequestUrl ? (
              <ProviderLink url={finding.owner.pullRequestUrl} openLink={openLink}>
                <GitPullRequest />
                Open pull request
              </ProviderLink>
            ) : (
              <Button
                size="sm"
                variant="outline"
                disabled
                title="No pull request URL supplied."
              >
                <GitPullRequest />
                Open pull request
              </Button>
            )}
          </div>
        </div>
        <div className="min-w-0 max-w-4xl">
          <h1 id="finding-title" className="wrap-anywhere text-3xl leading-[1.1] font-semibold tracking-[-0.045em] sm:text-4xl">
            {currentContent.title}
          </h1>
          {tab !== "overview" && <p className="mt-3 max-w-3xl wrap-anywhere text-sm leading-6 text-muted-foreground">{currentContent.shortDescription}</p>}
        </div>
        <div className="mt-5 flex min-w-0 flex-wrap items-center gap-x-4 gap-y-2">
          <SeverityBadge severity={currentContent.severity} />
          {finding.owner.commit && <span className="collection-commit" title={finding.owner.commit}>
            <GitCommitHorizontal size={15} aria-hidden="true" /><code>{finding.owner.commit.slice(0, 8)}</code>
          </span>}
          <span className="flex min-w-0 items-center gap-1.5 wrap-anywhere text-xs text-muted-foreground">
            <FileCode2 className="size-3.5 shrink-0" aria-hidden="true" />
            {finding.owner.repositoryName}
          </span>
          {finding.owner.branch && (
            <span className="flex min-w-0 items-center gap-1.5 wrap-anywhere text-xs text-muted-foreground">
              <GitBranch className="size-3.5 shrink-0" aria-hidden="true" />
              {finding.owner.branch}
            </span>
          )}
        </div>
      </header>
      {hasPreviousVersion && <div className="mb-4"><EvidenceVersionPicker isInitial={isInitial} hasPrevious onChange={setShowInitial} /></div>}
      <Tabs value={tab} onValueChange={setTab} className="gap-5">
        <TabsList aria-label="Finding details" className={reviewTabListClass}>
          {[
            ["overview", "Overview"],
            ["chain", "Chain of events"],
            ["reproduction", "Reproduction"],
            ["code", "Reviewed code"],
            ["sources", "Sources"],
          ].map(([value, label]) => (
            <TabsTrigger key={value} value={value} className={reviewTabClass}>
              {label}
            </TabsTrigger>
          ))}
        </TabsList>
        <div className="collection-layout grid min-w-0 items-start gap-5 md:grid-cols-[minmax(0,1fr)_16rem] lg:grid-cols-[minmax(0,1fr)_19rem]">
          <div className="collection-evidence min-w-0">
            <TabsContent value="overview" className="space-y-8">
              <ConcernSummary content={content} />
              {content.location && !primaryCode && <button type="button" className="collection-source" onClick={() => setTab("code")}>
                <FileCode2 aria-hidden="true" size={18} /><code>{content.location.path}</code>
                <span>{content.location.sourceLines ? `Lines ${content.location.sourceLines}` : "Whole file"}</span>
              </button>}
              {finding.owner.hasPullRequest && !isInitial && <section className="space-y-5 border-t pt-7">
                <h2 className="text-base font-semibold">Review comment</h2>
                {primaryCode ? (
                  <>
                    <p className="break-all text-xs text-muted-foreground">
                      {primaryCode.firstLine === null ? "Source line numbers unknown" : <>Lines {primaryCode.firstLine} to {primaryCode.firstLine + primaryCode.lines.length - 1}</>}
                      <span className="ml-3">Reviewed source</span>
                      <span className="mt-1 block font-mono text-[11px]">
                        {primaryCode.path}
                      </span>
                    </p>
                    <CodeExcerpt excerpt={primaryCode} />
                  </>
                ) : remark && (
                  <EmptyEvidence>No source excerpt was captured for this comment.</EmptyEvidence>
                )}
                <ReviewComment
                  key={finding.id}
                  remark={remark}
                />
              </section>}
            </TabsContent>
            <TabsContent value="chain" className="space-y-6">
              <FindingSectionTitle number="02">Chain of events</FindingSectionTitle>
              <ChainDetails content={content} />
            </TabsContent>
            <TabsContent value="reproduction" className="space-y-6">
              <FindingSectionTitle number="03">Reproduction</FindingSectionTitle>
              <ReproductionDetails content={content} />
            </TabsContent>
            <TabsContent value="code" className="space-y-5">
              <FindingSectionTitle number="04">Reviewed code</FindingSectionTitle>
              <p className="break-words text-xs text-muted-foreground">
                Repository: {finding.owner.repositoryName}. Commit:{" "}
                <span className="font-mono">
                  {finding.owner.commit ?? "Not supplied"}
                </span>
                .
              </p>
              {!primaryCode && content.location && <p className="collection-commit"><FileCode2 size={16} aria-hidden="true" />
                <code>{content.location.path}{content.location.sourceLines && ` · Lines ${content.location.sourceLines}`}</code></p>}
              {content.codeExcerpts === null ? (
                <EmptyEvidence>No code excerpts supplied.</EmptyEvidence>
              ) : content.codeExcerpts.length === 0 ? (
                <EmptyEvidence>No code excerpts retained.</EmptyEvidence>
              ) : (
                content.codeExcerpts.map((excerpt, index) => (
                  <CodeExcerpt key={index} excerpt={excerpt} />
                ))
              )}
            </TabsContent>
            <TabsContent value="sources" className="space-y-5">
              <FindingSectionTitle number="05">Sources</FindingSectionTitle>
              <CitationDetails content={content} openLink={openLink} />
            </TabsContent>
          </div>
          <FindingRecord detail={detail} />
        </div>
      </Tabs>
    </article>
  )
}
