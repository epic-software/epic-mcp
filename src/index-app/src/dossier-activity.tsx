import { useEffect, useState } from "react"
import { History } from "lucide-react"
import { Alert, AlertDescription } from "@epic/web-ui/components/alert"
import { Button } from "@epic/web-ui/components/button"

import type { DossierScope } from "./dossier-model"
import type { IndexGateway } from "./gateway"

const changeLabels = {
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

type Revision = {
  revisionId: string
  sequence: number
  createdAtUtc: string | null
  changes: { kind: keyof typeof changeLabels; subject?: string | null }[]
}

type ActivityPage = { revisions: Revision[]; nextBeforeSequence: number | null }

const timestamp = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" })

export function DossierActivity({ scope, gateway }: { scope: DossierScope; gateway: IndexGateway }) {
  const { workspaceId, shortKey, dossierId } = scope
  const { call } = gateway
  const [page, setPage] = useState<ActivityPage>()
  const [request, setRequest] = useState<{ beforeSequence: number | null }>({ beforeSequence: null })
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState("")

  useEffect(() => {
    const abort = new AbortController()
    const { beforeSequence } = request
    void call<ActivityPage>("dossierActivity", { workspaceId, shortKey, dossierId, beforeSequence }, abort.signal).then(
      (result) => {
        if (abort.signal.aborted) return
        setPage((current) => beforeSequence === null || !current
          ? result : { ...result, revisions: [...current.revisions, ...result.revisions] })
        setLoading(false)
      },
      (failure: unknown) => {
        if (abort.signal.aborted) return
        setError(failure instanceof Error ? failure.message : "Could not load dossier activity.")
        setLoading(false)
      },
    )
    return () => abort.abort()
  }, [call, dossierId, request, shortKey, workspaceId])

  function load(beforeSequence: number | null) {
    setError("")
    setLoading(true)
    setRequest({ beforeSequence })
  }

  return <section aria-labelledby="dossier-activity-heading" className="space-y-5">
    <header className="space-y-1">
      <h2 id="dossier-activity-heading" className="text-xl font-semibold">Activity log</h2>
      <p className="text-sm text-muted-foreground">Saved revisions, newest first.</p>
    </header>
    {page && (page.revisions.length ? <ol aria-label="Dossier revisions" className="ms-4 space-y-4 border-s ps-6">
      {page.revisions.map((revision) => <li key={revision.revisionId} className="relative rounded-lg border bg-card p-4 text-card-foreground">
        <span className="absolute -start-10 top-3.5 grid size-8 place-items-center rounded-full border bg-background text-muted-foreground">
          <History className="size-4" aria-hidden />
        </span>
        <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
          <h3 className="text-sm font-semibold">Revision {revision.sequence}</h3>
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
    {loading && <p role="status" className="text-sm text-muted-foreground">Loading dossier activity…</p>}
    {error && <div className="space-y-3">
      <Alert variant="destructive" role="alert"><AlertDescription>{error}</AlertDescription></Alert>
      <Button type="button" variant="outline" size="sm" onClick={() => load(request.beforeSequence)}>Try again</Button>
    </div>}
    {!loading && !error && page?.nextBeforeSequence != null &&
      <Button type="button" variant="outline" size="sm" onClick={() => load(page.nextBeforeSequence)}>Load older revisions</Button>}
  </section>
}
