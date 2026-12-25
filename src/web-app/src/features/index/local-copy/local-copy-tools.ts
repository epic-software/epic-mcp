import { flag, list, nullable, oneOf, shape, text } from "@epic/web-ui/payload"
import type { ToolBridge } from "../../../tools/tool-client.ts"
import { workspaceToolClient } from "../../../lib/workspace-tool-client.ts"
import type { IndexScope } from "@epic/web-features/knowledge-index/navigation"
import {
  guidKey, pairedKinds, pairedStates, transferFates, type IndexComparison, type IndexTransfer, type LocalCopyTools, type PairedThing,
  type TransferStep,
} from "./local-copy.ts"

// Parsers for the three tools of a local copy. As in the other Index results, a member the server can leave empty
// is written as null, never left out.

const index = shape<IndexScope>({ workspaceId: text, shortKey: text })
const kind = oneOf(...pairedKinds)
const step = shape<TransferStep>({
  kind, id: text, name: text, fate: oneOf(...transferFates), reason: nullable(text), previousRevision: nullable(text), revision: nullable(text),
  folder: nullable(text),
})
const comparison = shape<IndexComparison>({
  index,
  dossierId: nullable(text),
  onThisPc: flag,
  onTheHost: flag,
  workspaceOnThisPc: flag,
  workspaceOnTheHost: flag,
  things: list(shape<PairedThing>({
    kind, id: text, name: text, state: oneOf(...pairedStates), localRevision: nullable(text), hostRevision: nullable(text),
    folder: nullable(text), note: nullable(text), clashKey: nullable(text), title: nullable(text), description: nullable(text),
  })),
  plan: nullable(text),
  wouldSend: list(step),
  wouldLeave: list(step),
})
const transfer = shape<IndexTransfer>({
  index, dossierId: nullable(text), steps: list(step), complete: flag, stopped: nullable(text), requiresConfirmation: flag, question: nullable(text),
})

/** The parser of each tool of a local copy. Every call below takes it from here. */
export const localCopyParsers = {
  index_local_copy_compare: comparison,
  index_local_copy_fetch: transfer,
  index_local_copy_publish: transfer,
}

// A comparison reads both places. A fetch and a publish run a step for each folder, document and dossier, and a
// publish can wait for the person's answer in the client.
const compareTimeout = 2 * 60_000
const transferTimeout = 6 * 60_000

/** The result must speak of the index, and of the dossier, that the page asked about. */
function answers(request: IndexScope & { dossierId?: string }, result: { index: IndexScope; dossierId: string | null }) {
  const sameIndex = guidKey(result.index.workspaceId) === guidKey(request.workspaceId)
    && result.index.shortKey.toLowerCase() === request.shortKey.toLowerCase()
  const sameDossier = guidKey(result.dossierId ?? "") === guidKey(request.dossierId ?? "")
  if (!sameIndex || !sameDossier) throw new Error("Epic answered for a different index or dossier.")
}

/**
 * The tools of a local copy. They speak of both storages at once, so they take no storage argument: a comparison
 * reads both, a fetch writes to this PC only, and a publish is the one that writes to the host.
 */
export function createLocalCopyTools(bridge: ToolBridge): LocalCopyTools {
  const { call } = workspaceToolClient(bridge, localCopyParsers)
  return {
    compare: ({ workspaceId, shortKey, dossierId, publishMine, forFetch }, signal) => call("index_local_copy_compare",
      { workspaceId, shortKey, ...(dossierId ? { dossierId } : {}), ...(publishMine ? { publishMine: true } : {}), ...(forFetch ? { forFetch: true } : {}) },
      signal, result => answers({ workspaceId, shortKey, dossierId }, result), compareTimeout),
    fetch: ({ workspaceId, shortKey, dossierId, takeHost }) => call("index_local_copy_fetch",
      { workspaceId, shortKey, ...(dossierId ? { dossierId } : {}), ...(takeHost ? { takeHost: true } : {}) },
      undefined, result => answers({ workspaceId, shortKey, dossierId }, result), transferTimeout),
    publish: (request, plan, confirmed) => call("index_local_copy_publish", { plan, ...(confirmed ? { confirmed: true } : {}) },
      undefined, result => answers(request, result), transferTimeout),
  }
}
