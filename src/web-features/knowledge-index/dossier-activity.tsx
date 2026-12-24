import { useToolRead } from "../tool-read.ts"
import { useEffect, useState } from "react"
import { History } from "lucide-react"
import { Alert, AlertDescription } from "@epic/web-ui/components/alert"
import { Button } from "@epic/web-ui/components/button"

import type { DossierActivityPage, DossierChange, DossierScope } from "./dossier-model.ts"
import type { IndexGateway } from "./gateway.ts"
import { NotRead, useHostAccessEnded } from "./host-ended.tsx"

const changeLabels: Record<DossierChange["kind"], string> = {
  dossierCreated: "Created dossier",
  titleUpdated: "Updated title to",
  descriptionUpdated: "Updated description",
  summaryUpdated: "Updated executive summary",
  mainPageSelected: "Selected main page",
  mainPageUpdated: "Updated main page",
  pageAdded: "Added subpage",
  pageUpdated: "Updated subpage",
  pageRemoved: "Removed subpage",
  guidanceUpdated: "Updated reading guidance for",
  pageMoved: "Changed the parent page for",
  pagesReordered: "Reordered subpages",
  sourceAdded: "Attached source",
  sourceRemoved: "Removed source",
  revisionSaved: "Saved a revision with no content changes",
}

const timestamp = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" })

export function DossierActivity({ scope, gateway }: { scope: DossierScope; gateway: IndexGateway }) {
  const { workspaceId, shortKey, dossierId } = scope
  const accessEnded = useHostAccessEnded()
  const [page, setPage] = useState<DossierActivityPage>()
  const [request, setRequest] = useState<{ beforeSequence: number | null }>({ beforeSequence: null })
  const { data, status, error, reload } = useToolRead(
    ["dossierActivity", workspaceId, shortKey, dossierId, request.beforeSequence],
    signal => gateway.dossierActivity({ workspaceId, shortKey, dossierId, beforeSequence: request.beforeSequence }, { signal }),
  )
  const loading = status === "idle" || status === "loading"
  useEffect(() => {
    if (status !== "ready" || !data) return
    setPage(current => {
      if (request.beforeSequence === null || !current) return data
      const revisions = new Map(current.revisions.map(revision => [revision.revisionId, revision]))
      for (const revision of data.revisions) revisions.set(revision.revisionId, revision)
      return { ...data, revisions: [...revisions.values()] }
    })
  }, [data, request.beforeSequence, status])

  function load(beforeSequence: number | null) {
    if (beforeSequence === request.beforeSequence) reload()
    else setRequest({ beforeSequence })
  }

  return <section aria-labelledby="dossier-activity-heading" className="space-y-5">
    <header className="space-y-1">
      <h2 id="dossier-activity-heading" className="text-xl font-semibold tracking-tight">Activity log</h2>
      <p className="text-sm text-muted-foreground">Saved revisions, newest first.</p>
    </header>
    {page && (page.revisions.length ? <ol aria-label="Dossier revisions" className="ms-4 space-y-4 border-s ps-6">
      {page.revisions.map((revision) => <li key={revision.revisionId} className="relative rounded-lg border bg-card p-4 text-card-foreground">
        <span className="absolute -start-10 top-3.5 grid size-8 place-items-center rounded-full border bg-background text-muted-foreground">
          <History className="size-4" aria-hidden />
        </span>
        <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
          <h3 className="text-sm font-semibold tracking-[-0.018em]">Revision {revision.sequence}</h3>
          {revision.createdAtUtc
            ? <time dateTime={revision.createdAtUtc} className="text-xs text-muted-foreground">{timestamp.format(new Date(revision.createdAtUtc))}</time>
            : <span className="text-xs text-muted-foreground">Time not recorded</span>}
        </div>
        <ul className="mt-2 list-disc space-y-1 ps-4 text-sm">
          {revision.changes.map(({ kind, subject }, position) => <li key={position} className="wrap-anywhere">
            {changeLabels[kind]}{subject && <> <span className="font-medium">{subject}</span></>}
          </li>)}
        </ul>
      </li>)}
    </ol> : <p className="text-sm text-muted-foreground">No revisions yet.</p>)}
    {accessEnded && (loading || error) ? <NotRead /> : <>
    {loading && <p role="status" className="text-sm text-muted-foreground">Loading dossier activity…</p>}
    {error && <div className="space-y-3">
      <Alert variant="destructive" role="alert"><AlertDescription>{error.message}</AlertDescription></Alert>
      <Button type="button" variant="outline" size="sm" onClick={reload}>Try again</Button>
    </div>}
    </>}
    {!loading && !error && !accessEnded && page?.nextBeforeSequence != null &&
      <Button type="button" variant="outline" size="sm" onClick={() => load(page.nextBeforeSequence)}>Load older revisions</Button>}
  </section>
}
