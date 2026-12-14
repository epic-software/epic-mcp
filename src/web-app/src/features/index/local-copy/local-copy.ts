import { ToolError } from "@epic/web-ui/tools"
import type { IndexScope } from "../index-navigation.ts"

// An index on the host and the index on this PC with the same workspace ID and short key are one index in two
// places. The server compares the two, brings what is only on the host and sends what is only on this PC.
// These types mirror what its three tools for the view return.

export const pairedKinds = ["index", "folder", "document", "dossier"] as const
type PairedKind = (typeof pairedKinds)[number]

export const pairedStates = ["onlyLocal", "onlyOnHost", "same", "localAhead", "hostAhead", "changedInBoth", "clash"] as const
export type PairedState = (typeof pairedStates)[number]

// `unconfirmed` is a step that was sent and whose answer was lost, so it may or may not be stored.
export const transferFates = ["done", "alreadyThere", "left", "unconfirmed"] as const
type TransferFate = (typeof transferFates)[number]

/** One thing of an index and how it stands on this PC against the host. The ID of an index is its short key, that of a folder its name. */
export type PairedThing = {
  kind: PairedKind
  id: string
  name: string
  state: PairedState
  localRevision: string | null
  hostRevision: string | null
  folder: string | null
  note: string | null
  /** What a publish sends along with an index or a document that is only on this PC. Null for everything else. */
  title: string | null
  description: string | null
}

/** One thing of a fetch or a publish and what happened to it, or what a publish would do with it. */
export type TransferStep = {
  kind: PairedKind
  id: string
  name: string
  fate: TransferFate
  reason: string | null
  previousRevision: string | null
  revision: string | null
  /** The name of the folder of a document. Null for another kind, and for a document without a folder. */
  folder: string | null
}

export type NamedThing = Pick<PairedThing, "kind" | "id" | "name" | "folder">

/** A comparison of one index, or of one dossier with its sources, and what a publish of it would do. */
export type IndexComparison = {
  index: IndexScope
  dossierId: string | null
  onThisPc: boolean
  onTheHost: boolean
  workspaceOnThisPc: boolean
  workspaceOnTheHost: boolean
  things: PairedThing[]
  /** The text a publish takes. Null when this PC does not hold the index or nothing would be sent. */
  plan: string | null
  wouldSend: TransferStep[]
  wouldLeave: TransferStep[]
}

/** What a fetch or a publish did. A publish that still needs the person's yes has no steps and carries the question. */
export type IndexTransfer = {
  index: IndexScope
  dossierId: string | null
  steps: TransferStep[]
  complete: boolean
  stopped: string | null
  requiresConfirmation: boolean
  question: string | null
}

export type CompareRequest = IndexScope & { dossierId?: string; publishMine?: boolean }
export type FetchRequest = IndexScope & { dossierId?: string; takeHost?: boolean }

/** The three tools of a local copy, as the pages call them. */
export interface LocalCopyTools {
  compare(request: CompareRequest, signal?: AbortSignal): Promise<IndexComparison>
  fetch(request: FetchRequest): Promise<IndexTransfer>
  publish(plan: string, confirmed?: boolean): Promise<IndexTransfer>
}

/** What a row of the Local indexes page says about a thing that differs from the host. */
export type LocalCopyMark = { state: PairedState; label: string; note?: string }

const markLabels: Partial<Record<PairedState, string>> = {
  onlyLocal: "Not published",
  localAhead: "Changes not published",
  hostAhead: "Newer on the host",
  changedInBoth: "Changed in both places",
  clash: "Clashes with the host",
}

/** The mark of one thing, or nothing when there is none to show. */
export function markOf(thing: PairedThing): LocalCopyMark | undefined {
  const label = markLabels[thing.state]
  return label ? { state: thing.state, label, ...(thing.note ? { note: thing.note } : {}) } : undefined
}

/** A GUID as a key. Two places may write one GUID in different case, with or without dashes. */
export const guidKey = (id: string) => id.replace(/[-{}]/g, "").toLowerCase()

/**
 * The marks of one comparison, for the rows of the Local indexes page. A thing that is the same in both places has
 * none, and neither has one that only the host holds: this PC has no row for it.
 */
export function localCopyMarks(comparison: IndexComparison | undefined) {
  const documents = new Map<string, LocalCopyMark>()
  const dossiers = new Map<string, LocalCopyMark>()
  let index: LocalCopyMark | undefined
  for (const thing of comparison?.onThisPc ? comparison.things : []) {
    const mark = markOf(thing)
    if (!mark) continue
    if (thing.kind === "index") index = mark
    else if (thing.kind === "document") documents.set(thing.id, mark)
    else if (thing.kind === "dossier") dossiers.set(guidKey(thing.id), mark)
  }
  return { index, documents, dossiers }
}

export type LocalCopyMarks = ReturnType<typeof localCopyMarks>

/** What this PC holds and the host does not: things that are only here, and dossiers with a newer version here. */
export function notPublished(comparison: IndexComparison): PairedThing[] {
  return comparison.things.filter(thing => thing.state === "onlyLocal" || thing.state === "localAhead")
}

/**
 * What a person has to look at: dossiers where the host is ahead or both places changed, and clashes. Dossiers are
 * paired by ID, so each of them is named, also when two have one title. Two documents with one filename in one folder
 * are the two sides of one clash, and it is named once.
 */
export function needsAttention(comparison: IndexComparison): PairedThing[] {
  const clashes = new Set<string>()
  return comparison.things.filter(thing => {
    if (thing.state !== "hostAhead" && thing.state !== "changedInBoth" && thing.state !== "clash") return false
    if (thing.kind !== "document" || thing.state !== "clash") return true
    const filename = JSON.stringify([thing.folder?.toLowerCase(), thing.name.toLowerCase()])
    if (clashes.has(filename)) return false
    clashes.add(filename)
    return true
  })
}

/**
 * What a row or a dialog calls a thing among the others that the person sees. Two dossiers can have one title. Each
 * then has its ID behind it, so a choice for one is not taken for the other. Two documents can have one filename in two
 * folders, and each then has its folder behind it.
 */
export function namesAmong(things: readonly NamedThing[]) {
  const identities = new Map<string, string | null>()
  for (const thing of things) {
    if (thing.kind !== "dossier" && thing.kind !== "document") continue
    const name = nameKey(thing)
    const id = thing.kind === "dossier" ? guidKey(thing.id) : thing.id
    const known = identities.get(name)
    if (known === undefined) identities.set(name, id)
    else if (known !== id) identities.set(name, null)
  }

  return (thing: NamedThing): string => {
    if (thing.kind !== "dossier" && thing.kind !== "document") return thing.name
    const id = thing.kind === "dossier" ? guidKey(thing.id) : thing.id
    const known = identities.get(nameKey(thing))
    if (known === undefined || known === id) return thing.name
    return `${thing.name} (${thing.kind === "dossier" ? thing.id : thing.folder ?? "no folder"})`
  }
}

function nameKey(thing: NamedThing) {
  return `${thing.kind}/${thing.name.trim().toLowerCase()}`
}

/** What the host holds and this PC does not: things that are only there, and dossiers with a newer version there. */
export function notBrought(comparison: IndexComparison): PairedThing[] {
  return comparison.things.filter(thing => thing.state === "onlyOnHost" || thing.state === "hostAhead")
}

// A document is compared by its ID and its size, so what else of it changed is not known.
const everythingIsThere = "Every folder, document and dossier on this PC is on the host. Changed titles and summaries of documents are not compared."

/** Says in a sentence or two how the index on this PC stands against the host. Empty when only the things that need attention differ. */
export function localCopySummary(comparison: IndexComparison): string {
  if (!comparison.workspaceOnTheHost) return "The host has no workspace with the ID of this one, so this index cannot be published. It stays on this PC."
  if (!comparison.onTheHost) return "This index is on this PC only. Nobody else can read it until you publish it."
  const here = notPublished(comparison)
  const there = notBrought(comparison)
  const settled = !here.length && !needsAttention(comparison).some(thing => thing.state !== "hostAhead")
  return [
    here.length ? `Not published yet: ${countByKind(here)}.` : settled ? everythingIsThere : "",
    there.length ? `Only on the host, or newer there: ${countByKind(there)}.` : "",
  ].filter(Boolean).join(" ")
}

/** What a person can do about a thing that needs attention. */
export function attentionAdvice(thing: PairedThing): string {
  switch (thing.state) {
    case "changedInBoth": return "This dossier changed on this PC and on the host, and nothing merges the two. Choose the version that goes on. The other one stays readable as an earlier revision."
    case "hostAhead": return "The host has a newer version. Open the index in Connected indexes and choose Work on a local copy to bring it to this PC."
    default: return [thing.note ?? "The host holds another document here.", "It is not published. You can upload the text again under another filename."].join(" ")
  }
}

/** What a page shows of the index on this PC. A list that is still loading is left out. */
export type ShownThings = {
  folders?: readonly { name: string }[]
  documents?: readonly { id: string }[]
  dossiers?: readonly { id: string; revisionId: string }[]
}

/**
 * Names what the page shows and the comparison does not know: a folder or a document that it does not list on this PC,
 * or a dossier that it lists with another revision. Then something changed on this PC after the comparison, and its
 * marks and what a publish would send are out of date. Returns nothing when the comparison covers the page.
 */
export function unknownTo(comparison: IndexComparison, shown: ShownThings): string | undefined {
  const onThisPc = comparison.things.filter(thing => thing.state !== "onlyOnHost")
  const folders = new Set(onThisPc.flatMap(thing => thing.kind === "folder" ? [thing.name] : []))
  const documents = new Set(onThisPc.flatMap(thing => thing.kind === "document" ? [thing.id] : []))
  const dossiers = new Map(comparison.things.flatMap(thing => thing.kind === "dossier" ? [[guidKey(thing.id), thing.localRevision] as const] : []))
  const unknown = [
    ...(shown.folders ?? []).flatMap(folder => folders.has(folder.name) ? [] : ["folder " + folder.name]),
    ...(shown.documents ?? []).flatMap(document => documents.has(document.id) ? [] : ["document " + document.id]),
    ...(shown.dossiers ?? []).flatMap(dossier => {
      const revision = dossiers.get(guidKey(dossier.id))
      return revision && guidKey(revision) === guidKey(dossier.revisionId) ? [] : ["dossier " + dossier.id + " " + dossier.revisionId]
    }),
  ]
  return unknown.length ? unknown.sort().join("\n") : undefined
}

const kindNames: Record<PairedKind, [one: string, many: string]> = {
  index: ["index", "indexes"],
  folder: ["folder", "folders"],
  document: ["document", "documents"],
  dossier: ["dossier", "dossiers"],
}

/** Counts things by kind in the order a run handles them: "the index, 1 folder, 2 documents and 1 dossier". */
export function countByKind(things: readonly { kind: PairedKind }[]): string {
  const parts = pairedKinds.flatMap(kind => {
    const count = things.filter(thing => thing.kind === kind).length
    if (!count) return []
    return [kind === "index" ? "the index" : `${count} ${kindNames[kind][count === 1 ? 0 : 1]}`]
  })
  return parts.length > 1 ? parts.slice(0, -1).join(", ") + " and " + parts.at(-1) : parts[0] ?? "nothing"
}

/** The name of a kind as a row shows it. */
export function kindLabel(kind: PairedKind) {
  const [one] = kindNames[kind]
  return one[0].toUpperCase() + one.slice(1)
}

/**
 * What a publish sends along with a thing, as far as its name does not say it already: the title and the description of
 * an index or a document that is only on this PC. The host and everyone who signs in there get them too, so the person
 * reads them before the yes.
 */
export function sentAlong(things: readonly PairedThing[]) {
  const byId = new Map<string, PairedThing>()
  for (const thing of things) {
    const key = `${thing.kind}/${thing.id}`
    if (!byId.has(key)) byId.set(key, thing)
  }

  return (step: NamedThing): { title?: string; description?: string } => {
    const thing = byId.get(`${step.kind}/${step.id}`)
    if (!thing) return {}
    const name = thing.kind === "document" ? thing.name.replace(/\.[^.]*$/, "") : thing.name
    return {
      ...(thing.title?.trim() && thing.title !== name ? { title: thing.title } : {}),
      ...(thing.description?.trim() ? { description: thing.description } : {}),
    }
  }
}

/** What a comparison without a plan means for a publish. Things that are left have their reasons, so there is something to publish then, only not now. */
export function withoutPlan(comparison: IndexComparison): string | undefined {
  if (comparison.plan) return undefined
  return comparison.wouldLeave.length ? "Nothing can be sent now." : "There is nothing to publish."
}

/** The steps of a run by what happened to them. */
export function stepsByFate(steps: readonly TransferStep[]) {
  return {
    done: steps.filter(step => step.fate === "done"),
    alreadyThere: steps.filter(step => step.fate === "alreadyThere"),
    left: steps.filter(step => step.fate === "left"),
    unconfirmed: steps.filter(step => step.fate === "unconfirmed"),
  }
}

/** Whether a new run has something to do or to find out: this one was stopped, or the answer to one of its steps was lost. */
export function unfinished(result: IndexTransfer) {
  return result.stopped !== null || result.steps.some(step => step.fate === "unconfirmed")
}

/** The codes of a refusal of what was asked: the input or the state it speaks of does not hold. No other failure changes what the page does. */
const refusalCodes: ReadonlySet<string | undefined> = new Set(["MOD103", "MOD105"])

/** Local Epic names what a refusal of its own is about. A refusal that came from a host has no name, whatever its message says. */
function refusedOver(failure: unknown, member: "connection" | "plan") {
  return failure instanceof ToolError && failure.member === member && refusalCodes.has(failure.code)
}

/** A standalone installation refuses the three tools over its connection. It has no host to compare with. */
export const refusedWithoutHost = (failure: unknown) => refusedOver(failure, "connection")

/** A publish refuses a plan that no longer matches the two places. */
export const asksToCompareAgain = (failure: unknown) => refusedOver(failure, "plan")

/**
 * Whether the server says that a write which failed stored nothing. After any other failure, such as a lost answer or
 * an answer that cannot be read, the write may have stored something.
 */
export function storedNothing(failure: unknown) {
  return failure instanceof ToolError && (failure.writeOutcome === "Rejected" || failure.writeOutcome === "NotCommitted")
}

export function failureMessage(failure: unknown, fallback: string) {
  return failure instanceof Error && failure.message ? failure.message : fallback
}
