import { createContext, useContext, useEffect, useLayoutEffect, useMemo, useRef, useState, useSyncExternalStore, type ReactNode } from "react"
import { PageNavigation } from "@epic/web-ui/chrome/leave-guard"
import type { DossierEntry } from "../dossier-model"
import { indexDocuments, indexKey, type IndexLocation, type IndexScope, type IndexSources, type KnowledgeIndex, type NamedStorage, type Workspace } from "../index-navigation"
import { indexHref } from "../routes"
import { FetchDialog } from "./fetch-dialog"
import { createFetchFlow, type FetchFlow } from "./fetch-flow"
import { localCopyMarks, namesAmong, type CompareRequest, type IndexTransfer, type LocalCopyMarks, type PairedThing } from "./local-copy"
import { LocalCopyServicesContext, type LocalCopyServices } from "./local-copy-services"
import { createPageComparison, lastComparison, type PageComparison } from "./page-comparison"
import { PublishDialog } from "./publish-dialog"
import { createPublishFlow } from "./publish-flow"

/** The local copy of the index on screen, as the marks, the notice and the actions of the page read it. */
export interface LocalCopyPage {
  /** The place the page shows: the host, or this PC. */
  storage: NamedStorage
  index: KnowledgeIndex
  comparison: PageComparison
  marks: LocalCopyMarks
  /** What the fetch that opened this page brought. Present until the person closes it or goes to another index. */
  arrival?: IndexTransfer
  busy: boolean
  compareAgain: () => void
  /** Says that the person opens the page of this index on the host, so that page opens in the workspace of the index. */
  openOnHost: () => void
  dismissArrival: () => void
  workOnLocalCopy: () => void
  publish: () => void
  publishMine: (dossier: PairedThing) => void
  takeHost: (dossier: PairedThing) => void
}

export const LocalCopyPageContext = createContext<LocalCopyPage | undefined>(undefined)

interface LocalCopyProps {
  storage?: NamedStorage
  location: IndexLocation
  /** The index on screen. Absent on a dashboard, which shows no marks and has no actions. */
  index?: KnowledgeIndex
  workspace?: Workspace
  sources?: IndexSources
  dossiers?: readonly DossierEntry[]
  busy: boolean
  /** Called after a run that may have changed what this PC holds of the index, so the page reads it again. */
  onChanged: (index: IndexScope) => void
  /** Opens the page of an index of the storage on screen, in the workspace of that index. */
  onOpenIndex: (index: IndexScope) => void
  children: ReactNode
}

/** Gives the Index pages of a connected installation the local copy of their index. Without a host it adds nothing. */
export function LocalCopy({ children, ...page }: LocalCopyProps) {
  const services = useContext(LocalCopyServicesContext)
  const { storage } = page
  return services && storage ? <PairedIndex {...page} storage={storage} services={services}>{children}</PairedIndex> : children
}

function PairedIndex({ storage, services, location, index, workspace, sources, dossiers, busy, onChanged, onOpenIndex, children }: LocalCopyProps & {
  storage: NamedStorage
  services: LocalCopyServices
}) {
  const { tools, arrivals, destinations, openRun, join } = services
  const navigate = useContext(PageNavigation)
  const pageComparison = useMemo(() => createPageComparison(tools), [tools])
  const comparison = useSyncExternalStore(pageComparison.subscribe, pageComparison.getSnapshot)
  const arrival = useSyncExternalStore(arrivals.subscribe, arrivals.getSnapshot)
  const marks = useMemo(() => localCopyMarks(lastComparison(comparison)), [comparison])
  // Names this page for as long as it lives, also while it is hidden.
  const [self] = useState(() => ({}))
  const dialog = useSyncExternalStore(openRun.subscribe, () => openRun.dialogOf(self))

  const local = storage === "local"
  const { phase } = comparison
  const shown = useMemo(() => index && { ...(sources && indexDocuments(sources, index)), dossiers }, [dossiers, index, sources])
  useEffect(() => {
    if (local && index && shown && phase !== "standalone") pageComparison.show(index, shown)
  }, [index, local, pageComparison, phase, shown])

  const shownKey = location.view === "home" ? undefined : indexKey(location)
  const place = shownKey ?? "start page"
  const entered = useRef<string>(null)
  // The person leaves this page when the address names another index, when another storage, workspace or module takes the
  // screen, and when Epic is opened again. A run that sent nothing by then ends with its dialog. A fetch or a publish
  // that is on its way keeps its dialog, so the person still reads what it did.
  useLayoutEffect(() => {
    entered.current = place
    return () => {
      entered.current = null
      // React's development probe leaves a page and enters it again at once, and nobody left then.
      queueMicrotask(() => { if (entered.current !== place) openRun.leave() })
    }
  }, [openRun, place])
  useEffect(() => {
    if (local && arrival) arrivals.visit(shownKey)
  }, [arrival, arrivals, local, shownKey])
  // Back can lead to this page from the other storage, and only here its workspace is known for sure.
  useEffect(() => {
    if (index) destinations.open(index, local ? "local" : undefined)
  }, [destinations, index, local])

  function settled(target: IndexScope, changed: NamedStorage) {
    if (local) void pageComparison.settled(target)
    // A page of the host shows nothing that a fetch changed.
    if (local || changed === "connected") onChanged(target)
  }

  function openPublish(target: KnowledgeIndex, title: string, choice?: Pick<CompareRequest, "dossierId" | "publishMine">) {
    const flow = createPublishFlow(tools, { workspaceId: target.workspaceId, shortKey: target.shortKey, ...choice },
      () => openRun.settled(target, "connected"))
    openRun.open({ kind: "publish", title, flow }, self)
    void flow.start()
  }

  function openCopy(result: IndexTransfer) {
    arrivals.set(result)
    destinations.open(result.index, "local")
    const behind = local && shownKey === indexKey(result.index)
    // A draft can keep the person here. The dialog stays with its result until the page really changes, and leaving closes it.
    if (!local) navigate?.(indexHref({ view: "index", workspaceId: result.index.workspaceId, shortKey: result.index.shortKey }, "local"))
    else if (!behind || !index) onOpenIndex(result.index)
    // The page behind the dialog has the address of the copy already, so no page is left.
    if (behind) openRun.close()
  }
  // Without a dependency list, so a run that ends reaches the page as it is now and not as it was when the run started.
  useLayoutEffect(() => { openRun.enter({ settled, openCopy }) })

  function openFetch(target: KnowledgeIndex, owner: Workspace) {
    const flow: FetchFlow = createFetchFlow({
      tools,
      request: { workspaceId: target.workspaceId, shortKey: target.shortKey },
      join: join && (() => join(owner.id, owner.name)),
      onSettled: () => openRun.settled(target, "local"),
      onFetched(result, holdsIndex) { if (holdsIndex) openRun.fetched(flow, result) },
    })
    openRun.open({ kind: "fetch", title: `Work on a local copy of ${target.title}`, flow, workspaceName: owner.name,
      description: "Epic brings what is only on the host to this PC and opens it there. Nobody sees your changes until you publish them." }, self)
    void flow.start()
  }

  const comparedThings = lastComparison(comparison)?.things
  const nameOf = useMemo(() => namesAmong(comparedThings ?? []), [comparedThings])

  function openTakeHost(target: KnowledgeIndex, dossier: PairedThing) {
    openRun.open({ kind: "take-host", title: `Take the version of the host for ${nameOf(dossier)}`, workspaceName: workspace?.name ?? "",
      description: "Epic saves the version of the host as the next revision of this dossier on this PC. Your version stays readable as an earlier revision.",
      flow: createFetchFlow({
        tools,
        request: { workspaceId: target.workspaceId, shortKey: target.shortKey, dossierId: dossier.id, takeHost: true },
        onSettled: () => openRun.settled(target, "local"),
      }) }, self)
  }

  const page: LocalCopyPage | undefined = index && {
    storage, index, comparison, marks, busy,
    arrival: local && arrival && indexKey(arrival.index) === shownKey ? arrival : undefined,
    compareAgain: () => void pageComparison.compare(index),
    openOnHost: () => destinations.open(index),
    dismissArrival: arrivals.dismiss,
    workOnLocalCopy: () => { if (workspace) openFetch(index, workspace) },
    publish: () => openPublish(index, `Publish ${index.title}`),
    publishMine: dossier => openPublish(index, `Publish your version of ${nameOf(dossier)}`, { dossierId: dossier.id, publishMine: true }),
    takeHost: dossier => openTakeHost(index, dossier),
  }
  return <LocalCopyPageContext.Provider value={page}>
    {children}
    {dialog?.kind === "publish" && <PublishDialog title={dialog.title} flow={dialog.flow} onClose={openRun.close} />}
    {dialog && dialog.kind !== "publish" && <FetchDialog title={dialog.title} description={dialog.description} flow={dialog.flow}
      workspaceName={dialog.workspaceName} canJoin={Boolean(join)} onOpenCopy={dialog.kind === "fetch" ? openCopy : undefined} onClose={openRun.close} />}
  </LocalCopyPageContext.Provider>
}
