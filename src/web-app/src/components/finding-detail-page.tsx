import { useId, useState } from "react"
import {
  FileCode2,
  GitBranch,
  GitPullRequest,
  ScrollText,
  Zap,
} from "lucide-react"

import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { Card } from "@/components/ui/card"
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/components/ui/tabs"
import {
  CodeExcerpt,
  CopyButton,
  EmptyEvidence,
  RecordDetails,
  SeverityBadge,
} from "@/components/review-primitives"
import { chainEvidence, formatReviewDate, primaryCodeExcerpt } from "@/lib/finding-navigation"
import type {
  ConcernContentRevisionViewModel,
  FindingDetailViewModel,
  ReviewRemarkViewModel,
} from "@/viewmodels/findings"

export const reviewTabListClass =
  "flex-wrap justify-start gap-x-1 gap-y-2 rounded-none border-0 bg-transparent p-0 pb-1"
export const reviewTabClass =
  "relative shrink-0 text-sm data-[state=active]:bg-transparent data-[state=active]:text-foreground data-[state=active]:shadow-none after:absolute after:inset-x-0 after:-bottom-1 after:h-0.5 after:rounded-full data-[state=active]:after:bg-foreground"

function FindingSectionTitle({ number, children }: { number: string; children: string }) {
  return (
    <h2 className="flex items-center gap-3 text-lg font-semibold tracking-tight">
      <span aria-hidden="true" className="font-mono text-[10px] font-normal text-muted-foreground">{number}</span>
      {children}
    </h2>
  )
}

export function ReviewComment({ remark }: { remark: ReviewRemarkViewModel | null }) {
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

export function FindingRecord({ detail }: { detail: FindingDetailViewModel }) {
  const { finding, content, remark } = detail
  return (
    <aside aria-label="Finding record" className="min-w-0 md:sticky md:top-[calc(var(--app-header-height)+5rem)]">
      <Card className="min-w-0 gap-5 p-5 shadow-none">
        <h2 className="flex items-center gap-2 text-xs font-semibold">
          <ScrollText aria-hidden="true" className="size-4 text-muted-foreground" />
          Finding record
        </h2>
        <dl className="grid min-w-0 gap-5 sm:grid-cols-2 md:grid-cols-1">
          <RecordField label="Owner">
            {finding.owner.pullRequestNumber === null
              ? "Repository review"
              : `PR #${finding.owner.pullRequestNumber}`}
          </RecordField>
          <RecordField label="Relative path">
            <span className="font-mono text-[11px]">
              {remark?.path ?? primaryCodeExcerpt(content)?.path ?? "Not supplied"}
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
      </Card>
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
  const likelihoodHeading = useId()
  return (
    <section className="space-y-5">
      {!compact && <FindingSectionTitle number="01">Executive summary</FindingSectionTitle>}
      <p className="text-sm leading-7">{content.shortDescription}</p>
      {!compact && content.claimRationale && (
        <p className="whitespace-pre-line text-sm leading-7">{content.claimRationale}</p>
      )}
      {content.likelihood?.trim() && (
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

export function FindingDetailPage({ detail }: { detail: FindingDetailViewModel }) {
  const [tab, setTab] = useState("overview")
  const { finding, content, remark } = detail
  const primaryCode = primaryCodeExcerpt(content)
  const reproduction = content.reproductionReport
  const { steps, unlinkedExcerpts } = chainEvidence(content)
  return (
    <article aria-labelledby="finding-title" className="mx-auto w-full min-w-0 max-w-7xl px-4 py-6 sm:px-6">
      <header className="pb-8 sm:pb-10">
        <div className="mb-5 flex flex-wrap items-center justify-between gap-x-6 gap-y-3">
          <p className="flex min-w-0 flex-wrap items-center gap-2 text-xs font-medium text-muted-foreground">
            <GitPullRequest className="size-4" aria-hidden="true" />
            Code review<span aria-hidden="true" className="px-1">/</span>
            <span className="min-w-0 wrap-anywhere font-mono text-foreground">{finding.displayId ?? finding.id}</span>
          </p>
          <div className="ml-auto flex max-w-full shrink-0 flex-wrap justify-end gap-2">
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
        <div className="min-w-0 max-w-4xl">
          <h1 id="finding-title" className="wrap-anywhere text-3xl leading-tight font-semibold tracking-tight sm:text-4xl">
            {content.title}
          </h1>
          <p className="mt-4 max-w-3xl wrap-anywhere text-sm leading-7 text-muted-foreground">
            {content.shortDescription}
          </p>
        </div>
        <div className="mt-5 flex min-w-0 flex-wrap items-center gap-x-4 gap-y-2">
          <SeverityBadge severity={content.severity} />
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
      <Tabs value={tab} onValueChange={setTab} className="gap-8 sm:gap-10">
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
        <div className="grid min-w-0 items-start gap-10 md:grid-cols-[minmax(0,1fr)_15rem] lg:grid-cols-[minmax(0,1fr)_18rem] lg:gap-12 xl:gap-16">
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
              <FindingSectionTitle number="02">Chain of events</FindingSectionTitle>
              {content.chainOfEvents === null ? (
                <EmptyEvidence>No chain of events supplied.</EmptyEvidence>
              ) : steps.length === 0 ? (
                <EmptyEvidence>No events recorded.</EmptyEvidence>
              ) : (
                <ol className="space-y-7">
                  {steps.map(({ description, excerpt }, index) => (
                    <li key={index} className="flex min-w-0 gap-4">
                      <span className="flex size-7 shrink-0 items-center justify-center rounded-full border font-mono text-[11px] text-muted-foreground">
                        {index + 1}
                      </span>
                      <div className="min-w-0 flex-1 space-y-3">
                        <p className="text-sm leading-7 text-muted-foreground">
                          {description}
                        </p>
                        {excerpt && <CodeExcerpt excerpt={excerpt} />}
                      </div>
                    </li>
                  ))}
                </ol>
              )}
              {unlinkedExcerpts.length > 0 && (
                <section aria-label="Code excerpts" className="space-y-4 border-t pt-6">
                  <h3 className="text-sm font-semibold">Code excerpts</h3>
                  {unlinkedExcerpts.map((excerpt, index) => (
                    <CodeExcerpt key={excerpt.id ?? index} excerpt={excerpt} />
                  ))}
                </section>
              )}
              {steps.length > 0 && !content.codeExcerpts?.length && (
                <EmptyEvidence>No code excerpts supplied.</EmptyEvidence>
              )}
            </TabsContent>
            <TabsContent value="reproduction" className="space-y-6">
              <FindingSectionTitle number="03">Reproduction</FindingSectionTitle>
              {reproduction ? (
                <>
                  <p className="text-sm leading-7 text-muted-foreground">
                    {reproduction.preconditions}
                  </p>
                  <ol className="space-y-4">
                    {reproduction.instructions.map((step, index) => (
                      <li key={index} className="flex gap-3 text-sm leading-7">
                        <span className="flex size-7 shrink-0 items-center justify-center rounded-full border font-mono text-[11px] text-muted-foreground">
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
                    <section className="space-y-2 rounded-lg border bg-muted/40 p-4">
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
                <>
                  <p className="whitespace-pre-wrap text-sm leading-7 text-muted-foreground">{content.reproductionPlan}</p>
                  {content.reproductionRunCount == null && (
                    <p className="text-xs text-muted-foreground">Reproduction provenance is unavailable.</p>
                  )}
                  {content.reproductionRunCount === 0 && (
                    <p className="text-xs text-muted-foreground">No reproduction runs retained.</p>
                  )}
                </>
              ) : (
                <EmptyEvidence>No reproduction report supplied.</EmptyEvidence>
              )}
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
    </article>
  )
}
