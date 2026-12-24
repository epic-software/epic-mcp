import { useEffect, useMemo, useRef, useState } from "react"
import { ChevronDown, FileCode2, GitBranch } from "lucide-react"
import { Badge } from "@epic/web-ui/components/badge"
import { Button } from "@epic/web-ui/components/button"
import { Card, CardContent, CardHeader } from "@epic/web-ui/components/card"
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@epic/web-ui/components/collapsible"
import { CopyButton } from "@epic/web-ui/components/copy-button"
import { Textarea } from "@epic/web-ui/components/textarea"
import { highlightCode } from "@epic/web-ui/code-highlighting"
import { useAbsence } from "./absence.ts"
import { useDesignerData } from "./designer-read.ts"
import type { DesignerGateway } from "./gateway.ts"
import type { ImplementationUpdate, TraceFlow, TraceStep } from "./payloads.ts"
import { OriginNote, RecordedNote, useOrigins } from "./recorded.tsx"
import { ReferencedWorkItems } from "./scenario-work-items.tsx"
import type { ScenarioScope } from "./scenario-model.ts"

/** Reads the code behind an update. Only a gateway with implementation evidence has it. */
type ReadImplementation = NonNullable<DesignerGateway["implementation"]>

const assessmentStatuses: Record<ImplementationUpdate["assessment"], { label: string; tone: string }> = {
  Implemented: { label: "Implemented", tone: "text-positive" },
  Partial: { label: "Partially implemented", tone: "text-amber" },
  NoImplementationFound: { label: "Not implemented", tone: "text-muted-foreground" },
}

function groupBy<T>(items: T[], keyOf: (item: T) => string) {
  const groups = new Map<string, T[]>()
  for (const item of items) {
    const key = keyOf(item)
    const group = groups.get(key)
    if (group) group.push(item)
    else groups.set(key, [item])
  }
  return groups
}

function inProcessOrder(flows: TraceFlow[], steps: TraceStep[]) {
  const stepsByFlow = groupBy(steps, step => step.processFlowId)
  const childrenByFlow = groupBy(flows.filter(flow => flow.parentFlowId), flow => flow.parentFlowId!)
  const ordered: { flow: TraceFlow; step: TraceStep }[] = []

  function append(flow: TraceFlow) {
    const children = [
      ...(stepsByFlow.get(flow.id) ?? []).map(step => ({ position: step.position, step })),
      ...(childrenByFlow.get(flow.id) ?? []).map(child => ({ position: child.position ?? 0, child })),
    ].sort((a, b) => a.position - b.position)
    for (const entry of children) {
      if ("step" in entry) ordered.push({ flow, step: entry.step })
      else append(entry.child)
    }
  }

  for (const root of flows.filter(flow => !flow.parentFlowId)) append(root)
  return ordered
}

export function ScenarioRequirements({ gateway, scope, scenarioId }: { gateway: DesignerGateway; scope: ScenarioScope; scenarioId: string }) {
  const [result] = useDesignerData(["trace", { ...scope, scenarioId }], signal => gateway.trace({ ...scope, scenarioId }, { signal }))
  const origins = useOrigins()
  const absent = useAbsence(gateway)
  const implementation = absent.implementation ? undefined : gateway.implementation
  if (!result) return <p role="status" className="text-sm text-muted-foreground">Loading requirements…</p>
  if (result.error !== undefined) return <p role="alert" className="text-sm text-destructive">{result.error}</p>

  const { flows, steps, requirements, evidenceUnavailable, requirementWorkItems, workItemsUnavailable, moreEvidence, moreWorkItems } = result.data
  if (!requirements.length) return <p className="text-sm text-muted-foreground">No requirements linked to this scenario.</p>

  const byStep = groupBy(requirements, link => link.stepId)
  const ordered = inProcessOrder(flows, steps).filter(({ step }) => byStep.has(step.id))
  const count = new Set(requirements.map(link => link.requirement.id)).size
  const updated = requirements.some(link => link.latestUpdates.length > 0)
  const referenced = !absent.workItems && requirements.some(link => requirementWorkItems[link.requirement.id]?.length)

  return <div className="grid w-full min-w-0 gap-4">
    <p className="text-sm text-muted-foreground">
      <strong className="font-semibold text-foreground tabular-nums">{count}</strong> {count === 1 ? "requirement" : "requirements"} linked to{" "}
      <strong className="font-semibold text-foreground tabular-nums">{byStep.size}</strong> {byStep.size === 1 ? "process step" : "process steps"}
    </p>
    {absent.implementation ? <p className="text-sm text-muted-foreground">{absent.implementation}</p> : evidenceUnavailable
      ? <p role="status" className="text-sm text-muted-foreground">Some implementation evidence could not be loaded.</p>
      : !updated && !moreEvidence &&
        <p className="text-sm text-muted-foreground">No implementation updates are available for this scenario.</p>}
    {!absent.workItems && workItemsUnavailable &&
      <p role="status" className="text-sm text-muted-foreground">The work items of these requirements could not be loaded.</p>}
    {!absent.implementation && moreEvidence &&
      <p className="text-sm text-muted-foreground">There are more implementation updates than are shown here. A requirement without an update can have one.</p>}
    {!absent.workItems && moreWorkItems &&
      <p className="text-sm text-muted-foreground">There are more work-item links than are shown here.</p>}
    {!absent.implementation && updated && <OriginNote>{origins?.implementation}</OriginNote>}
    {referenced && !(updated && !absent.implementation && origins?.implementation === origins?.workItems) &&
      <OriginNote>{origins?.workItems}</OriginNote>}

    {ordered.map(({ flow, step }) =>
      <Card key={step.id} className="min-w-0 gap-0 overflow-hidden py-0 shadow-none">
        <CardHeader className="gap-1 border-b bg-muted/30 px-4 py-3 [.border-b]:pb-3">
          {flows.length > 1 && <p className="wrap-anywhere text-xs text-muted-foreground">{flow.name}</p>}
          <h3 className="wrap-anywhere text-sm font-semibold tracking-[-0.018em]">{step.label}</h3>
        </CardHeader>
        <CardContent className="px-4">
          <ul className="divide-y">
            {byStep.get(step.id)?.sort((a, b) => a.requirement.id.localeCompare(b.requirement.id)).map(link =>
              <li key={link.requirement.id} className="grid min-w-0 items-start gap-2 py-4 sm:grid-cols-[auto_minmax(0,1fr)] sm:gap-3">
                <Badge variant="outline" className="bg-muted/35 font-mono">{link.requirement.id}</Badge>
                <div className="min-w-0 space-y-3 text-sm">
                  <p className="wrap-anywhere whitespace-pre-wrap leading-6">{link.requirement.description}</p>
                  {!absent.workItems && <ReferencedWorkItems references={requirementWorkItems[link.requirement.id]}
                    readAtProvider={gateway.workItems?.providers !== undefined} />}
                  {implementation && link.latestUpdates.map(update =>
                    <RequirementEvidence key={update.id} read={implementation} workspaceId={scope.workspaceId} update={update} />)}
                </div>
              </li>)}
          </ul>
        </CardContent>
      </Card>)}
  </div>
}

function RequirementEvidence({ read, workspaceId, update }: {
  read: ReadImplementation; workspaceId: string; update: ImplementationUpdate
}) {
  const [open, setOpen] = useState(false)
  const { baseline } = update
  const status = assessmentStatuses[update.assessment]
  return <Collapsible open={open} onOpenChange={setOpen} className="min-w-0 overflow-hidden rounded-lg border">
    <div className="grid grid-cols-[minmax(0,1fr)_auto] items-start gap-2 border-b bg-muted/25 px-3 py-2.5 sm:gap-3">
      <div className="min-w-0 space-y-1">
        <p className="wrap-anywhere font-semibold">{update.source.repositoryName}</p>
        {update.source.recordedAtUtc && <p className="wrap-anywhere text-xs text-muted-foreground">{update.source.repositoryLocator}</p>}
        <div className="flex min-w-0 items-start gap-1.5 text-xs text-muted-foreground">
          <GitBranch aria-hidden className="size-3.5 shrink-0" />
          <code className="min-w-0 wrap-anywhere">{baseline.refName}</code>
        </div>
      </div>
      <Badge variant="status" className={`max-w-28 justify-self-end px-2.5 text-center whitespace-normal sm:max-w-none ${status.tone}`}>
        {status.label}
      </Badge>
    </div>
    <div className="space-y-3 p-3">
      <p className="wrap-anywhere leading-6 whitespace-pre-wrap">{update.summary}</p>
      {update.gaps && <div className="space-y-1 rounded-e-md border-s-2 bg-muted/25 px-3 py-2">
        <p className="text-xs font-semibold">Gaps</p>
        <p className="wrap-anywhere whitespace-pre-wrap text-muted-foreground">{update.gaps}</p>
      </div>}
      {(update.earlierRequirementWording || update.earlierStepWording) &&
        <p className="text-xs text-muted-foreground">Reviewed against earlier wording.</p>}
      <RecordedNote by={update.recordedBy} at={update.recordedAtUtc} />
      <CollapsibleTrigger asChild>
        <Button type="button" size="sm" variant="outline"
          className="bg-sidebar-accent text-sidebar-accent-foreground shadow-none hover:bg-sidebar-accent/75 hover:text-sidebar-accent-foreground">
          {open ? "Hide Git evidence" : "Show Git evidence"}
          <ChevronDown aria-hidden className={open ? "rotate-180" : undefined} />
        </Button>
      </CollapsibleTrigger>
    </div>
    <CollapsibleContent className="min-w-0 space-y-3 border-t bg-muted/15 p-3">
      <dl className="flex flex-wrap gap-x-6 gap-y-2 text-xs">
        <div className="space-y-1">
          <dt className="text-muted-foreground">Scanned branch head</dt>
          <dd><ShortCommit sha={baseline.scannedHeadCommit} /></dd>
        </div>
        <div className="space-y-1">
          <dt className="text-muted-foreground">Inspected</dt>
          <dd><time dateTime={baseline.scannedAtUtc}>{new Date(baseline.scannedAtUtc).toLocaleString()}</time></dd>
        </div>
      </dl>
      {open && <CodeLocations read={read} workspaceId={workspaceId} updateId={update.id} />}
    </CollapsibleContent>
  </Collapsible>
}

function CodeLocations({ read, workspaceId, updateId }: { read: ReadImplementation; workspaceId: string; updateId: string }) {
  const [result] = useDesignerData(["implementation", { workspaceId, updateId }], signal => read({ workspaceId, updateId }, { signal }))
  if (!result) return <p role="status" className="text-xs text-muted-foreground">Loading code evidence…</p>
  if (result.error !== undefined) return <p role="alert" className="text-xs text-destructive">{result.error}</p>
  if (!result.data.locations.length) return <p className="text-xs text-muted-foreground">No code excerpts in this update.</p>
  return <ul className="grid min-w-0 gap-3">
    {result.data.locations.map((location, index) =>
      <li key={index} className="min-w-0 overflow-hidden rounded-md border bg-card">
        <div className="space-y-2 border-b px-3 py-2.5">
          <p className="flex min-w-0 items-start gap-2 text-xs font-semibold">
            <FileCode2 aria-hidden className="size-4 shrink-0 text-muted-foreground" />
            <span className="min-w-0 wrap-anywhere font-mono">{location.archiveEntryPath ?? location.relativePath}</span>
          </p>
          {location.archiveEntryPath && <p className="wrap-anywhere text-xs text-muted-foreground">
            Package <code>{location.relativePath}</code>
          </p>}
          <div className="flex flex-wrap items-center gap-x-4 gap-y-1 text-xs text-muted-foreground">
            <span>{location.startLine === location.endLine ? `Line ${location.startLine}` : `Lines ${location.startLine} to ${location.endLine}`}</span>
            <span>{location.archiveEntryPath ? "Package" : "File"} last changed in <ShortCommit sha={location.lastChangedCommit} /></span>
          </div>
          <p className="wrap-anywhere whitespace-pre-wrap text-xs text-muted-foreground">{location.explanation}</p>
        </div>
        {location.excerpt === null
          ? <p className="px-3 py-2.5 text-xs text-muted-foreground">{result.data.excerptsWithheld
            ? "The source text of these lines is withheld from you. You can read where they are and what they show."
            : "The source text of these lines is not kept here."}</p>
          : <HighlightedExcerpt path={location.archiveEntryPath ?? location.relativePath} excerpt={location.excerpt} />}
      </li>)}
  </ul>
}

function ShortCommit({ sha }: { sha: string }) {
  return <code className="rounded bg-muted px-1.5 py-0.5 font-mono text-xs text-foreground" title={sha}>{sha.slice(0, 8)}</code>
}

function HighlightedExcerpt({ path, excerpt }: { path: string; excerpt: string }) {
  // Bound highlighting input even when the excerpt contains a single long source line.
  const pages = useMemo(() => excerpt.match(/[\s\S]{1,8192}/gu) ?? [""], [excerpt])
  const [page, setPage] = useState(0)
  const [manualCopy, setManualCopy] = useState(false)
  const copyField = useRef<HTMLTextAreaElement>(null)
  useEffect(() => {
    if (manualCopy) {
      copyField.current?.focus()
      copyField.current?.select()
    }
  }, [manualCopy])
  const content = pages[page] ?? pages[0]
  const lines = useMemo(() => highlightCode(path, "", content.split(/\r\n|\r|\n/)), [path, content])
  return <>
    <div className="flex flex-wrap items-center justify-between gap-2 border-b px-3 py-1">
      {pages.length > 1 ? <div className="flex flex-wrap items-center gap-2">
        <Button type="button" size="sm" variant="outline" aria-label="Previous excerpt page"
          aria-disabled={page === 0} onClick={() => setPage(current => Math.max(0, current - 1))}>Previous</Button>
        <span role="status" className="text-xs text-muted-foreground">Page {page + 1} of {pages.length}</span>
        <Button type="button" size="sm" variant="outline" aria-label="Next excerpt page"
          aria-disabled={page >= pages.length - 1} onClick={() => setPage(current => Math.min(pages.length - 1, current + 1))}>Next</Button>
      </div> : <span />}
      <CopyButton text={excerpt} label={`Copy full excerpt from ${path}`} onUnavailable={() => {
        if (manualCopy) {
          copyField.current?.focus()
          copyField.current?.select()
        } else {
          setManualCopy(true)
        }
      }} />
    </div>
    {manualCopy && <label className="grid gap-2 p-3 text-xs font-medium">
      The browser blocked clipboard access. Copy the selected text manually.
      <Textarea ref={copyField} aria-label={`Full excerpt from ${path}`} readOnly value={excerpt} rows={6} className="font-mono" />
    </label>}
    <pre tabIndex={0} aria-label={`Code excerpt from ${path}`}
      className="max-h-96 overflow-auto bg-code-background p-3 font-mono text-xs leading-6 text-code-foreground outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-ring">
      <code className="epic-source-code">{lines.map((line, index) => <span key={index}>
        {index > 0 && "\n"}
        {line.map((token, tokenIndex) => <span key={tokenIndex} className={token.className}>{token.text}</span>)}
      </span>)}</code>
    </pre>
  </>
}
