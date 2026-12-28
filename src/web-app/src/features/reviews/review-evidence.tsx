import { ExternalLinkFallback } from "@epic/web-ui/components/external-link-fallback"
import { externalHttpUrl } from "@epic/web-ui/links"
import { ChevronLeft, ChevronRight } from "lucide-react"

import { useExternalLink } from "@epic/web-ui/components/use-external-link"
import { chainEvidence } from "./finding-navigation"
import { Badge } from "@epic/web-ui/components/badge"
import { Button } from "@epic/web-ui/components/button"
import { CodeExcerpt, EmptyEvidence } from "./review-primitives"
import type { ConcernContentRevisionViewModel } from "./findings"

export function EvidenceVersionPicker({ isInitial, hasPrevious, onChange }: {
  isInitial: boolean
  hasPrevious: boolean
  onChange: (initial: boolean) => void
}) {
  return <nav aria-label="Evidence versions" className="flex items-center gap-2">
    <Button type="button" variant="outline" size="icon-sm" aria-label="Previous evidence version"
      disabled={isInitial || !hasPrevious} onClick={() => onChange(true)}><ChevronLeft aria-hidden="true" /></Button>
    <span role="status" className="text-xs text-muted-foreground">{isInitial ? "Initial version" : "Current version"}</span>
    <Button type="button" variant="outline" size="icon-sm" aria-label="Next evidence version"
      disabled={!isInitial} onClick={() => onChange(false)}><ChevronRight aria-hidden="true" /></Button>
  </nav>
}

export function EvidenceSections({ content, openLink }: {
  content: ConcernContentRevisionViewModel
  openLink: (url: string) => Promise<void>
}) {
  return <>
    <section className="space-y-3"><h4 className="text-sm font-semibold">Chain of events</h4><ChainDetails content={content} /></section>
    <section className="space-y-3 border-t pt-4"><h4 className="text-sm font-semibold">Reproduction and verification</h4><ReproductionDetails content={content} /></section>
    <section className="space-y-3 border-t pt-4"><h4 className="text-sm font-semibold">Sources</h4><CitationDetails content={content} openLink={openLink} /></section>
  </>
}

export function ReproductionDetails({ content }: { content: ConcernContentRevisionViewModel }) {
  const reproduction = content.reproductionReport
  return <div className="space-y-6">
{reproduction ? (
                <>
                  <p className="whitespace-pre-wrap text-sm leading-7 text-muted-foreground">{reproduction.plan}</p>
                  <section className="space-y-3 border-t pt-5">
                    <h3 className="text-sm font-semibold">Execution evidence</h3>
                    {reproduction.runs === null ? <EmptyEvidence>Execution provenance is unavailable.</EmptyEvidence>
                      : reproduction.runs.length === 0 ? <EmptyEvidence>No execution runs retained. This plan does not establish reproduction or verification.</EmptyEvidence>
                      : reproduction.runs.map((run, index) => (
                        <div key={index} className="space-y-2 rounded-lg border p-4">
                          <Badge variant="outline">{run.outcome}</Badge>
                          <p className="text-xs text-muted-foreground">Supplied by {run.suppliedBy ?? "Not supplied"}</p>
                          <pre className="overflow-x-auto text-xs">{run.output ?? "Output not supplied."}</pre>
                        </div>
                      ))}
                  </section>
                  <section className="space-y-3 border-t pt-5">
                    <h3 className="text-sm font-semibold">Verification observations</h3>
                    {reproduction.verification === null ? <EmptyEvidence>Verification provenance is unavailable.</EmptyEvidence>
                      : reproduction.verification.length === 0 ? <EmptyEvidence>No verification observations retained.</EmptyEvidence>
                      : reproduction.verification.map(observation => (
                        <div key={observation.id} className="space-y-2 rounded-lg border p-4 text-sm">
                          <p className="font-semibold">{observation.outcome}</p>
                          <p>Observation: {observation.id}</p>
                          <p>Evidence revision: {observation.revisionRepositoryKey} / {observation.revisionId}</p>
                          <p>Source: {observation.sourceRepositoryKey} / {observation.sourceCommit}</p>
                          {observation.location && <p>Location: {observation.location.repositoryKey} / {observation.location.commit} / {observation.location.path}, {observation.location.sourceLines ?? "lines unknown"}</p>}
                          <p>Supplied authority: {observation.suppliedAuthority ?? "Not supplied"}</p>
                          <p>Recorded at: {observation.recordedAt ?? "Not supplied"}</p>
                          <p>Reproduction date: {observation.reproductionDate ?? "Not supplied"}</p>
                          <p className="whitespace-pre-wrap">Preconditions: {observation.preconditions ?? "Not supplied"}</p>
                          <p className="whitespace-pre-wrap">Scope: {observation.scope ?? "Not supplied"}</p>
                        </div>
                      ))}
                  </section>
                </>
              ) : <EmptyEvidence>No reproduction report supplied.</EmptyEvidence>}
  </div>
}

type Citation = NonNullable<ConcernContentRevisionViewModel["citations"]>[number]

// A citation URL is supplied evidence, so it opens through the host like every other external link.
function CitationTitle({ citation, openLink }: { citation: Citation; openLink: (url: string) => Promise<void> }) {
  const link = useExternalLink(openLink)
  const url = citation.url ? externalHttpUrl(citation.url) : null
  return <>
    <h3 className="text-sm font-semibold">
      {url ? <Button type="button" variant="link" className="h-auto max-w-full justify-start p-0 text-left font-semibold whitespace-normal underline hover:decoration-2"
        onClick={() => link.open(url)}>
        <span className="min-w-0 wrap-anywhere">{citation.title}</span>
      </Button> : citation.title}
    </h3>
    {link.blockedUrl !== null && url && <ExternalLinkFallback url={url} />}
  </>
}

export function CitationDetails({ content, openLink }: { content: ConcernContentRevisionViewModel; openLink: (url: string) => Promise<void> }) {
  return <div className="space-y-5">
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
                      <CitationTitle citation={citation} openLink={openLink} />
                      <p className="text-sm leading-7 text-muted-foreground">
                        {citation.description}
                      </p>
                      <p className="break-all font-mono text-xs text-muted-foreground">
                        {citation.reference}
                      </p>
                      {citation.captures === null && <p className="text-xs text-muted-foreground">Capture provenance unavailable.</p>}
                      {citation.captures?.map((capture, captureIndex) => <blockquote key={captureIndex} className="whitespace-pre-wrap border-l-2 pl-3 text-sm">{capture.passage}<footer className="text-xs text-muted-foreground">Supplied by {capture.suppliedBy ?? "Not supplied"}</footer></blockquote>)}
                    </li>
                  ))}
                </ul>
              )}
  </div>
}

export function ChainDetails({ content }: { content: ConcernContentRevisionViewModel }) {
  const { steps, unlinkedExcerpts } = chainEvidence(content)
  return <div className="space-y-6">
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
  </div>
}
