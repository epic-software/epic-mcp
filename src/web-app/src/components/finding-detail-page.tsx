import { useState } from "react"
import {
  ArrowLeft,
  ChevronLeft,
  ChevronRight,
  FileCode2,
  GitBranch,
  GitPullRequest,
} from "lucide-react"

import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/components/ui/tabs"
import {
  CodeExcerpt,
  CopyButton,
  EmptyEvidence,
  PublicationBadge,
  RecordDetails,
  SeverityBadge,
} from "@/components/review-primitives"
import { findingHref, formatReviewDate } from "@/lib/finding-navigation"
import type {
  ConcernContentRevisionViewModel,
  FindingDetailViewModel,
  ReviewRemarkViewModel,
} from "@/viewmodels/findings"

export const reviewTabListClass =
  "w-full justify-start gap-1 overflow-x-auto rounded-none border-0 border-b bg-transparent p-0"
export const reviewTabClass =
  "shrink-0 rounded-none border-b-2 border-transparent px-3 py-3 data-[state=active]:border-primary data-[state=active]:bg-transparent data-[state=active]:shadow-none"

export function ReviewComment({ remark }: { remark: ReviewRemarkViewModel | null }) {
  if (!remark)
    return <EmptyEvidence>No review comment has been supplied.</EmptyEvidence>

  return (
    <section aria-label="Review comment" className="space-y-4">
      <div className="flex flex-wrap items-center gap-2">
        <h3 className="mr-auto text-sm font-semibold">Suggested review comment</h3>
        <CopyButton text={remark.body} label="Copy review comment" />
      </div>
      <p className="break-all font-mono text-xs text-muted-foreground">
        {remark.path ?? "No code placement supplied"} · {remark.lineLabel || "No lines supplied"}
      </p>
      <p className="whitespace-pre-wrap rounded-lg border bg-card p-4 text-sm leading-7">
        {remark.body || "No comment body supplied."}
      </p>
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
      <dt className="text-xs text-muted-foreground">{label}</dt>
      <dd className="break-words text-xs leading-6 [overflow-wrap:anywhere]">
        {children}
      </dd>
    </div>
  )
}

export function FindingRecord({ detail }: { detail: FindingDetailViewModel }) {
  const { finding, content, remark } = detail
  return (
    <aside
      aria-label="Finding record"
      className="min-w-0 space-y-6 border-t pt-6 xl:border-t-0 xl:border-l xl:pt-0 xl:pl-6"
    >
      <h2 className="text-sm font-semibold">Finding record</h2>
      <dl className="grid min-w-0 gap-5 sm:grid-cols-2 xl:grid-cols-1">
        <RecordField label="Publication">
          <PublicationBadge
            status={remark?.publicationStatus ?? "Not posted"}
          />
        </RecordField>
        <RecordField label="Owner">
          {finding.owner.pullRequestNumber === null
            ? "Repository review"
            : `PR #${finding.owner.pullRequestNumber}`}
        </RecordField>
        <RecordField label="Relative path">
          <span className="font-mono text-[11px]">
            {remark?.path ?? content.codeExcerpts?.[0]?.path ?? "Not supplied"}
          </span>
        </RecordField>
        <RecordField label="Category draft">
          {remark?.categoryDraft || "Unassigned"}
        </RecordField>
        <RecordField label={content.reporter || !finding.raisedBy ? "Reporter" : "Source Flag raised by"}>
          {content.reporter?.name ?? finding.raisedBy?.name ?? "Not supplied"}
        </RecordField>
        <RecordField label="Created">
          {formatReviewDate(finding.createdAt)}
        </RecordField>
      </dl>
      <RecordDetails>
        <dl className="grid gap-4">
          <RecordField label="Finding ID">
            <span className="min-w-0 wrap-anywhere font-mono">{finding.displayId ?? finding.id}</span>
          </RecordField>
          <RecordField label="Origin">
            {finding.origin.kind === "Direct"
              ? "Direct creation"
              : `Accepted Flag: ${finding.raisedBy?.flagDisplayId ?? finding.origin.flagId}`}
          </RecordField>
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
    </aside>
  )
}

export function ConcernSummary({
  content,
  compact = false,
}: {
  content: ConcernContentRevisionViewModel
  compact?: boolean
}) {
  return (
    <section className="space-y-5">
      {!compact && <h2 className="text-base font-semibold">Executive summary</h2>}
      <p className="text-sm leading-7 text-muted-foreground">{content.shortDescription}</p>
      {content.claimAssessment ? (
        <>
          {!compact && (
            <>
              <h3 className="text-sm font-semibold">Claim assessment</h3>
              <p className="whitespace-pre-line text-sm leading-7 text-muted-foreground">
                {content.claimAssessment.text}
              </p>
            </>
          )}
          {(!compact || content.claimAssessment.likelihood?.trim()) && (
            <div className="space-y-2">
              <h3 className="text-xs font-semibold">Likelihood to occur</h3>
              <p className="text-sm leading-7 text-muted-foreground">
                {content.claimAssessment.likelihood ??
                  "No likelihood assessment supplied."}
              </p>
            </div>
          )}
        </>
      ) : (
        !compact && <EmptyEvidence>No claim assessment supplied.</EmptyEvidence>
      )}
    </section>
  )
}

export function FindingDetailPage({
  detail,
  findingIds,
  backHref,
}: {
  detail: FindingDetailViewModel
  findingIds: readonly string[]
  backHref: string
}) {
  const [tab, setTab] = useState("overview")
  const { finding, content, remark } = detail
  const position = findingIds.indexOf(finding.id)
  const primaryCode = content.codeExcerpts?.[0]
  const reproduction = content.reproductionReport
  return (
    <div className="mx-auto w-full min-w-0 max-w-[1600px] space-y-7 px-4 py-6 sm:px-8 lg:px-12">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <Button
          asChild
          variant="ghost"
          size="sm"
          className="-ml-3 text-muted-foreground"
        >
          <a href={backHref}>
            <ArrowLeft />
            Back to findings
          </a>
        </Button>
        <div className="flex items-center gap-2">
          <span className="mr-2 text-xs text-muted-foreground">
            {position < 0
              ? "Archived finding"
              : `${position + 1} of ${findingIds.length}`}
          </span>
          <Button
            size="icon-sm"
            variant="outline"
            aria-label="Previous finding"
            disabled={position <= 0}
            onClick={() => {
              window.location.hash = findingHref(findingIds[position - 1])
            }}
          >
            <ChevronLeft />
          </Button>
          <Button
            size="icon-sm"
            variant="outline"
            aria-label="Next finding"
            disabled={position < 0 || position >= findingIds.length - 1}
            onClick={() => {
              window.location.hash = findingHref(findingIds[position + 1])
            }}
          >
            <ChevronRight />
          </Button>
        </div>
      </div>
      <div className="space-y-5">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <p className="flex items-center gap-2 text-xs text-muted-foreground">
            <GitPullRequest className="size-4" aria-hidden="true" />
            Code review<span aria-hidden="true">/</span>
            <span className="min-w-0 wrap-anywhere font-mono">{finding.displayId ?? finding.id}</span>
          </p>
          <div className="flex flex-wrap gap-2">
            <Button size="sm" variant="outline" onClick={() => setTab("code")}>
              <FileCode2 />
              Open reviewed code
            </Button>
            {finding.owner.pullRequestUrl ? (
              <Button asChild size="sm" variant="outline">
                <a
                  href={finding.owner.pullRequestUrl}
                  target="_blank"
                  rel="noreferrer"
                >
                  <GitPullRequest />
                  Open pull request
                </a>
              </Button>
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
        <h1 className="max-w-6xl text-2xl leading-tight font-semibold tracking-tight sm:text-3xl">
          {content.title}
        </h1>
        <p className="max-w-6xl text-sm leading-7 text-muted-foreground">
          {content.shortDescription}
        </p>
        <div className="flex flex-wrap items-center gap-x-5 gap-y-2">
          <SeverityBadge severity={content.severity} />
          <span className="flex items-center gap-1.5 text-xs text-muted-foreground">
            <FileCode2 className="size-3.5" aria-hidden="true" />
            {finding.owner.repositoryName}
          </span>
          {finding.owner.branch && (
            <span className="flex min-w-0 items-center gap-1.5 break-all text-xs text-muted-foreground">
              <GitBranch className="size-3.5 shrink-0" aria-hidden="true" />
              {finding.owner.branch}
            </span>
          )}
          <PublicationBadge
            status={remark?.publicationStatus ?? "Not posted"}
          />
        </div>
      </div>
      <Tabs value={tab} onValueChange={setTab} className="gap-6">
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
        <div className="grid min-w-0 gap-8 xl:grid-cols-[minmax(0,1fr)_16rem]">
          <div className="min-w-0">
            <TabsContent value="overview" className="space-y-8">
              <ConcernSummary content={content} />
              <section className="space-y-5 border-t pt-7">
                <h2 className="text-base font-semibold">Review comment</h2>
                {primaryCode ? (
                  <>
                    <p className="break-all text-xs text-muted-foreground">
                      Lines {primaryCode.firstLine} to{" "}
                      {primaryCode.firstLine + primaryCode.lines.length - 1}
                      <span className="ml-3">Source (right)</span>
                      <span className="mt-1 block font-mono text-[11px]">
                        {primaryCode.path}
                      </span>
                    </p>
                    <CodeExcerpt excerpt={primaryCode} />
                  </>
                ) : (
                  <EmptyEvidence>
                    No source excerpt supplied. A comment location alone does
                    not establish captured code evidence.
                  </EmptyEvidence>
                )}
                <ReviewComment
                  key={finding.id}
                  remark={remark}
                />
              </section>
            </TabsContent>
            <TabsContent value="chain" className="space-y-6">
              <h2 className="text-base font-semibold">Chain of events</h2>
              <p className="text-sm text-muted-foreground">
                Follow the affected execution path through the supplied source.
              </p>
              {content.chainOfEvents === null ? (
                <EmptyEvidence>No chain of events supplied.</EmptyEvidence>
              ) : content.chainOfEvents.length === 0 ? (
                <EmptyEvidence>No events recorded.</EmptyEvidence>
              ) : (
                <ol className="space-y-7">
                  {content.chainOfEvents.map((event, index) => {
                    const excerpt = event.codeExcerptId === null ? undefined
                      : content.codeExcerpts?.find((item) => item.id === event.codeExcerptId)
                    return (
                      <li key={index} className="flex min-w-0 gap-4">
                        <span className="flex size-7 shrink-0 items-center justify-center rounded-full border bg-muted text-xs font-semibold">
                          {index + 1}
                        </span>
                        <div className="min-w-0 flex-1 space-y-3">
                          <p className="text-sm leading-7 text-muted-foreground">
                            {event.description}
                          </p>
                          {excerpt && <CodeExcerpt excerpt={excerpt} />}
                        </div>
                      </li>
                    )
                  })}
                </ol>
              )}
            </TabsContent>
            <TabsContent value="reproduction" className="space-y-6">
              <h2 className="text-base font-semibold">Reproduction</h2>
              {reproduction ? (
                <>
                  <p className="text-sm leading-7 text-muted-foreground">
                    {reproduction.preconditions}
                  </p>
                  <ol className="space-y-4">
                    {reproduction.instructions.map((step, index) => (
                      <li key={index} className="flex gap-3 text-sm leading-7">
                        <span className="flex size-7 shrink-0 items-center justify-center rounded-full border bg-muted text-xs">
                          {index + 1}
                        </span>
                        {step}
                      </li>
                    ))}
                  </ol>
                  <div className="grid gap-4 md:grid-cols-2">
                    <section className="space-y-2 rounded-lg border bg-card p-4">
                      <h3 className="text-sm font-semibold">Expected result</h3>
                      <p className="text-sm leading-7 text-muted-foreground">
                        {reproduction.expectedResult}
                      </p>
                    </section>
                    <section className="space-y-2 rounded-lg border bg-card p-4">
                      <h3 className="text-sm font-semibold">Actual result</h3>
                      <p className="text-sm leading-7 text-muted-foreground">
                        {reproduction.actualResult ??
                          "No observed result supplied."}
                      </p>
                    </section>
                  </div>
                  <section className="space-y-3 border-t pt-5">
                    <h3 className="text-sm font-semibold">
                      Execution evidence
                    </h3>
                    {reproduction.runs === null ? (
                      <EmptyEvidence>
                        Execution provenance is unavailable.
                      </EmptyEvidence>
                    ) : reproduction.runs.length === 0 ? (
                      <EmptyEvidence>
                        No execution runs retained. This plan does not establish
                        reproduction or verification.
                      </EmptyEvidence>
                    ) : (
                      reproduction.runs.map((run, index) => (
                        <div
                          key={index}
                          className="space-y-2 rounded-lg border p-4"
                        >
                          <Badge variant="outline">{run.outcome}</Badge>
                          <p className="text-xs text-muted-foreground">
                            Supplied by {run.suppliedBy}
                          </p>
                          <pre className="overflow-x-auto text-xs">
                            {run.output}
                          </pre>
                        </div>
                      ))
                    )}
                  </section>
                </>
              ) : content.reproductionPlan ? (
                <p className="whitespace-pre-wrap text-sm leading-7 text-muted-foreground">{content.reproductionPlan}</p>
              ) : (
                <EmptyEvidence>No reproduction report supplied.</EmptyEvidence>
              )}
            </TabsContent>
            <TabsContent value="code" className="space-y-5">
              <h2 className="text-base font-semibold">Reviewed code</h2>
              <p className="break-words text-xs text-muted-foreground">
                Repository: {finding.owner.repositoryName}. Commit:{" "}
                <span className="font-mono">
                  {finding.owner.commit ?? "Not supplied"}
                </span>
                .
              </p>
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
              <h2 className="text-base font-semibold">Sources</h2>
              {content.citations === null ? (
                <EmptyEvidence>No citation inventory supplied.</EmptyEvidence>
              ) : content.citations.length === 0 ? (
                <EmptyEvidence>No citations retained.</EmptyEvidence>
              ) : (
                <ul className="space-y-4">
                  {content.citations.map((citation, index) => (
                    <li
                      key={index}
                      className="space-y-2 rounded-lg border bg-card p-5"
                    >
                      <h3 className="text-sm font-semibold">
                        {citation.url ? (
                          <a
                            className="text-primary underline"
                            href={citation.url}
                            target="_blank"
                            rel="noreferrer"
                          >
                            {citation.title}
                          </a>
                        ) : (
                          citation.title
                        )}
                      </h3>
                      <p className="text-sm leading-7 text-muted-foreground">
                        {citation.description}
                      </p>
                      <p className="break-all font-mono text-xs text-muted-foreground">
                        {citation.reference}
                      </p>
                    </li>
                  ))}
                </ul>
              )}
            </TabsContent>
          </div>
          <FindingRecord detail={detail} />
        </div>
      </Tabs>
    </div>
  )
}
