import { useContext, useId } from "react"
import { RefreshCw, X } from "lucide-react"
import { Button } from "@epic/web-ui/components/button"
import { indexHref } from "../routes"
import { attentionAdvice, kindLabel, localCopySummary, markOf, namesAmong, needsAttention, notBrought, type PairedThing } from "./local-copy"
import { LocalCopyBadge } from "./local-copy-mark"
import { LocalCopyPageContext, type LocalCopyPage } from "./local-copy-page"
import { lastComparison } from "./page-comparison"
import { TransferReport } from "./transfer-report"

/** Says above an index on this PC what a fetch just brought, how the index stands against the host, and what needs a choice. */
export function LocalCopyNotice() {
  const page = useContext(LocalCopyPageContext)
  if (page?.storage !== "local") return null
  return <>
    {page.arrival && <section aria-label="Local copy" className="space-y-3 border-b px-5 py-4">
      <div className="flex items-start justify-between gap-3">
        <h2 className="text-sm font-medium">You are working on a local copy</h2>
        <Button type="button" variant="ghost" size="icon-sm" aria-label="Close this message" onClick={page.dismissArrival}><X aria-hidden /></Button>
      </div>
      <p className="text-sm text-muted-foreground">Changes you make here stay on this PC until you publish them.</p>
      <TransferReport result={page.arrival} done="Brought to this PC" alreadyThere="Already on this PC" nothing="This PC already had everything."
        rest="What is listed as brought is on this PC. Choose Work on a local copy again in Connected indexes to bring the rest." />
    </section>}
    <ComparisonNotice page={page} />
  </>
}

function ComparisonNotice({ page }: { page: LocalCopyPage }) {
  const { comparison: state, index } = page
  if (state.phase === "idle" || state.phase === "standalone") return null
  const compared = lastComparison(state)
  const comparing = state.phase === "comparing"
  const attention = compared ? needsAttention(compared) : []
  const summary = compared && localCopySummary(compared)
  const nameOf = namesAmong(compared?.things ?? [])
  return <section aria-label="Compared with the host" className="space-y-3 border-b px-5 py-3 text-sm">
    <div className="flex items-start justify-between gap-3">
      <div className="min-w-0 space-y-1 wrap-anywhere">
        {comparing && <p role="status" className={compared ? "sr-only" : "text-muted-foreground"}>Comparing with the host…</p>}
        {/* A host that cannot be reached stops nothing on this PC, so this is no alert. */}
        {state.phase === "failed" && <p role="status">Could not compare with the host. {state.error}{" "}
          <span className="text-muted-foreground">You can go on working on this PC.</span></p>}
        {summary && <p>{summary}</p>}
        {compared && notBrought(compared).length > 0 && <p>
          {/* The shell follows the link after this handler, so a question about a draft comes first. */}
          <a className="underline underline-offset-4" onClick={page.openOnHost}
            href={indexHref({ view: "index", workspaceId: index.workspaceId, shortKey: index.shortKey })}>Open in Connected indexes</a>
        </p>}
      </div>
      <Button type="button" variant="ghost" size="icon-sm" aria-label="Compare with the host again" title="Compare with the host again"
        aria-busy={comparing} aria-disabled={comparing || undefined} onClick={() => { if (!comparing) page.compareAgain() }}>
        <RefreshCw aria-hidden className={comparing ? "motion-safe:animate-spin" : undefined} />
      </Button>
    </div>
    {attention.length > 0 && <ul aria-label="Needs your attention" className="divide-y rounded-md border">
      {attention.map(thing => <AttentionRow key={thing.kind + "/" + thing.id} thing={thing} name={nameOf(thing)} page={page} />)}
    </ul>}
  </section>
}

function AttentionRow({ thing, name, page }: { thing: PairedThing; name: string; page: LocalCopyPage }) {
  const mark = markOf(thing)
  // Every row has the same two buttons, so each button says which thing it is for.
  const label = useId()
  return <li className="space-y-2 px-3 py-2.5">
    <div className="flex flex-wrap items-center gap-2">
      <span id={label} className="min-w-0 wrap-anywhere"><span className="text-muted-foreground">{kindLabel(thing.kind)}</span> {name}</span>
      {mark && <LocalCopyBadge state={mark.state} label={mark.label} />}
    </div>
    <p className="wrap-anywhere text-muted-foreground">{attentionAdvice(thing)}</p>
    {thing.kind === "dossier" && thing.state === "changedInBoth" && <div className="flex flex-wrap gap-2">
      <Button type="button" variant="outline" size="sm" aria-describedby={label} disabled={page.busy} onClick={() => page.takeHost(thing)}>Take the version of the host</Button>
      <Button type="button" variant="outline" size="sm" aria-describedby={label} disabled={page.busy} onClick={() => page.publishMine(thing)}>Publish mine</Button>
    </div>}
  </li>
}
