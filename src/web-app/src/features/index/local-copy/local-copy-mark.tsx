import { useContext } from "react"
import { CloudDownload, CloudOff, CloudUpload, GitCompareArrows, TriangleAlert, type LucideIcon } from "lucide-react"
import { Badge } from "@epic/web-ui/components/badge"
import { indexKey, type IndexScope } from "@epic/web-features/knowledge-index/navigation"
import { guidKey, type LocalCopyMark as Mark, type PairedState } from "./local-copy"
import { LocalCopyPageContext } from "./local-copy-page"

const icons: Partial<Record<PairedState, LucideIcon>> = {
  onlyLocal: CloudOff, localAhead: CloudUpload, hostAhead: CloudDownload, changedInBoth: GitCompareArrows, clash: TriangleAlert,
}

/** The mark as words with a shape of its own, so no state is told by colour alone. */
export function LocalCopyBadge({ state, label }: Pick<Mark, "state" | "label">) {
  const Icon = icons[state]
  return <Badge variant={state === "changedInBoth" || state === "clash" ? "secondary" : "outline"}>{Icon && <Icon aria-hidden />}{label}</Badge>
}

/**
 * Marks an index, a document or a dossier of this PC that stands differently on the host. It shows nothing for a thing
 * that is the same in both places, on a page of the host and without a host. `compact` is for a narrow list: the
 * shape is on screen, and the words are its tooltip and what a screen reader says.
 */
export function LocalCopyMark({ kind, id, index, compact = false }: {
  kind: "index" | "document" | "dossier"
  id?: string
  /** The index the row belongs to, on a page that can show rows of several. */
  index?: IndexScope
  compact?: boolean
}) {
  const page = useContext(LocalCopyPageContext)
  if (page?.storage !== "local" || (index && indexKey(index) !== indexKey(page.index))) return null
  const { marks } = page
  const mark = kind === "index" ? marks.index : kind === "document" ? marks.documents.get(id ?? "") : marks.dossiers.get(guidKey(id ?? ""))
  if (!mark) return null
  const Icon = icons[mark.state]
  if (compact) return <span title={mark.label} className="ms-auto shrink-0 text-muted-foreground">
    {Icon && <Icon aria-hidden />}<span className="sr-only">{mark.label}</span>
  </span>
  return <span className="flex flex-wrap items-center gap-x-2 gap-y-1 font-normal">
    <LocalCopyBadge state={mark.state} label={mark.label} />
    {mark.note && <span className="min-w-0 wrap-anywhere text-xs text-muted-foreground">{mark.note}</span>}
  </span>
}
