import { createContext, useContext, useEffect, useLayoutEffect, useMemo, useRef, useState, useSyncExternalStore, type ReactNode } from "react"
import { PageNavigation } from "@epic/web-ui/chrome/leave-guard"
import type { DossierEntry } from "../dossier-model"
import { indexDocuments, indexKey, type IndexLocation, type IndexScope, type IndexSources, type KnowledgeIndex, type NamedStorage, type Workspace } from "../index-navigation"
import { indexHref } from "../routes"
import { FetchDialog } from "./fetch-dialog"
import { createFetchFlow, type FetchFlow } from "./fetch-flow"
import { localCopyMarks, nameAmong, type CompareRequest, type IndexTransfer, type LocalCopyMarks, type PairedThing } from "./local-copy"
import { LocalCopyServicesContext, type LocalCopyServices } from "./local-copy-services"
import { createPageComparison, lastComparison, type PageComparison } from "./page-comparison"
import { PublishDialog } from "./publish-dialog"
import { createPublishFlow, type PublishFlow } from "./publish-flow"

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
  children: ReactNode
}

/** Gives the Index pages of a connected installation the local copy of their index. Without a host it adds nothing. */
export function LocalCopy({ children, ...page }: LocalCopyProps) {
  const services = useContext(LocalCopyServicesContext)
  const { storage } = page
  return services && storage ? <PairedIndex {...page} storage={storage} services={services}>{children}</PairedIndex> : children
}

type OpenDialog = { kind: "publish"; title: string; flow: PublishFlow }
  | { kind: "fetch" | "take-host"; title: string; description: string; flow: FetchFlow }

function PairedIndex({ storage, services, location, index, workspace, sources, dossiers, busy, onChanged, children }: LocalCopyProps & {
  storage: NamedStorage
  services: LocalCopyServices
}) {
  const { tools, arrivals, destinations, join } = services
  const navigate = useContext(PageNavigation)
  const pageComparison = useMemo(() => createPageComparison(tools), [tools])
  const comparison = useSyncExternalStore(pageComparison.subscribe, pageComparison.getSnapshot)
  const arrival = useSyncExternalStore(arrivals.subscribe, arrivals.getSnapshot)
  const marks = useMemo(() => localCopyMarks(lastComparison(comparison)), [comparison])
  const [dialog, setDialog] = useState<OpenDialog>()
  // The run of the dialog on screen.
  const openRun = useRef<OpenDialog["flow"]>(null)
  // The fetch that opens the local copy when it is done. One that the person left behind finishes, and does not take them to another page.
  const shownFetch = useRef<FetchFlow>(null)

  const local = storage === "local"
  const { phase } = comparison
  const shown = useMemo(() => index && { ...(sources && indexDocuments(sources, index)), dossiers }, [dossiers, index, sources])
  useEffect(() => {
    if (local && index && shown && phase !== "standalone") pageComparison.show(index, shown)
  }, [index, local, pageComparison, phase, shown])

  const shownKey = location.view === "home" ? undefined : indexKey(location)
  // The person leaves this page when the address names another index, when another storage, workspace or module takes the
  // screen, and when Epic is opened again. A run that sent nothing by then ends with its dialog. A fetch or a publish
  // that is on its way keeps its dialog, so the person still reads what it did.
  // biome-ignore lint/correctness/useExhaustiveDependencies(shownKey): Each index has a page of its own to leave.
  useLayoutEffect(() => () => {
    shownFetch.current = null
    if (!openRun.current?.cancel()) return
    openRun.current = null
    setDialog(undefined)
  }, [shownKey])
  useEffect(() => {
    if (local && arrival && indexKey(arrival.index) !== shownKey) arrivals.dismiss()
  }, [arrival, arrivals, local, shownKey])

  function open(next: OpenDialog) {
    openRun.current?.cancel()
    openRun.current = next.flow
    setDialog(next)
  }

  function close() {
    openRun.current?.cancel()
    openRun.current = null
    shownFetch.current = null
    setDialog(undefined)
  }

  function settled(target: IndexScope) {
    void pageComparison.settled(target)
    onChanged(target)
  }

  function openPublish(target: KnowledgeIndex, title: string, choice?: Pick<CompareRequest, "dossierId" | "publishMine">) {
    const flow = createPublishFlow(tools, { workspaceId: target.workspaceId, shortKey: target.shortKey, ...choice }, () => settled(target))
    open({ kind: "publish", title, flow })
    void flow.start()
  }

  function openCopy(result: IndexTransfer) {
    arrivals.set(result)
    destinations.open(result.index, "local")
    // A draft can keep the person here. The dialog stays with its result until the page really changes, and leaving closes it.
    navigate?.(indexHref({ view: "index", workspaceId: result.index.workspaceId, shortKey: result.index.shortKey }, "local"))
  }

  function openFetch(target: KnowledgeIndex, owner: Workspace) {
    const flow: FetchFlow = createFetchFlow({
      tools,
      request: { workspaceId: target.workspaceId, shortKey: target.shortKey },
      join: join && (() => join(owner.id, owner.name)),
      onFetched(result, holdsIndex) { if (holdsIndex && shownFetch.current === flow) openCopy(result) },
    })
    shownFetch.current = flow
    open({ kind: "fetch", title: `Work on a local copy of ${target.title}`, flow,
      description: "Epic brings what is only on the host to this PC and opens it there. Nobody sees your changes until you publish them." })
    void flow.start()
  }

  const nameOf = (dossier: PairedThing) => nameAmong(dossier, lastComparison(comparison)?.things ?? [])

  function openTakeHost(target: KnowledgeIndex, dossier: PairedThing) {
    open({ kind: "take-host", title: `Take the version of the host for ${nameOf(dossier)}`,
      description: "Epic saves the version of the host as the next revision of this dossier on this PC. Your version stays readable as an earlier revision.",
      flow: createFetchFlow({
        tools,
        request: { workspaceId: target.workspaceId, shortKey: target.shortKey, dossierId: dossier.id, takeHost: true },
        onSettled: () => settled(target),
      }) })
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
    {dialog?.kind === "publish" && <PublishDialog title={dialog.title} flow={dialog.flow} onClose={close} />}
    {dialog && dialog.kind !== "publish" && <FetchDialog title={dialog.title} description={dialog.description} flow={dialog.flow}
      workspaceName={workspace?.name ?? ""} canJoin={Boolean(join)} onOpenCopy={dialog.kind === "fetch" ? openCopy : undefined} onClose={close} />}
  </LocalCopyPageContext.Provider>
}
