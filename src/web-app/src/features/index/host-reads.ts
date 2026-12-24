import type { LiveReads } from "@epic/web-features/host"
import type { HostView } from "../../tools/host-view.ts"
import { ToolError, toolStandIn, type ToolBridge, type ToolResult, type ToolStandIn } from "../../tools/tool-client.ts"

/**
 * Reads the connected indexes from the host's read-only view surface, for a client that shows the app but does not run
 * its tool calls. Each read answers the Index tool call it stands in for with a value shaped like that tool's result,
 * so the parsers and the error paths of the pages stay those of the tool. Only calls that name the connected storage
 * are answered here. The host's answers are untrusted: their size is capped, a failure's words are cut to one short
 * line, an answer that repeats the ticket is refused, and an answer about something other than what was asked is too.
 * The arguments are checked before any request, so no request can leave the view surface with the ticket.
 */

/** The failure code of a read after the ticket has ended: the host answered 401, or the time it was given for has passed. */
export const hostViewEndedCode = "EPICVIEW401"
const hostViewEndedMessage = "Epic's access to the host has ended. Ask in the chat to open Epic again."
/** The failure code when the host has too many requests of the person, and when the host itself failed. Both pass; the last data stays useful. */
const hostViewThrottledCode = "EPICVIEW429"
const hostViewFailedCode = "EPICVIEW500"
const unreachableMessage = "Epic could not reach the host."
const invalidMessage = "The host sent an answer that Epic cannot use."

const maxJsonBytes = 8 * 1024 * 1024
const maxTextBytes = 32 * 1024 * 1024
const maxListPages = 50
/** What the pages of one list may hold together. */
const maxListBytes = 16 * 1024 * 1024
/** The host decides when a ticket ends. The page stops on its own only this long after the time it was given, for a clock that is behind. */
const clockSkew = 5 * 60 * 1000
const viewPath = "/api/view/index"
const maxCursorLength = 256
const listPageBytes = "1048576"
const failureStatuses = new Set([400, 403, 404, 409, 429])

export interface HostReads extends ToolStandIn {
  /** True once the host stopped accepting the ticket or its time has passed. Every read then fails without a request. */
  ended(): boolean
  /**
   * Calls `listener` once, as soon as a read meets the end of the access: the host refused the ticket, or a read was
   * asked for after the ticket's time. Returns the function that stops the calls.
   */
  onEnded(listener: () => void): () => void
}

type Fetch = (input: string, init: RequestInit) => Promise<Response>
type Options = { fetch?: Fetch; now?: () => number }
type Args = Record<string, unknown>
type Json = Record<string, unknown>

/** A failure with the shape of a tool result, which the tool client turns into a ToolError as it does for the host's. */
class HostFailure extends Error {
  readonly result: ToolResult
  constructor(result: ToolResult) {
    super("host failure")
    this.result = result
  }
}

function isRecord(value: unknown): value is Json {
  return typeof value === "object" && value !== null && !Array.isArray(value)
}

/** True when a string of the value, a member name included, holds `text`. JSON can write it with escapes the raw text does not show. */
function holds(value: unknown, text: string): boolean {
  if (typeof value === "string") return value.includes(text)
  if (Array.isArray(value)) return value.some(item => holds(item, text))
  if (isRecord(value)) return Object.entries(value).some(([name, item]) => name.includes(text) || holds(item, text))
  return false
}

// Control characters and the line and paragraph separators, which would break the one line a message is shown on.
// biome-ignore lint/suspicious/noControlCharactersInRegex: Control characters are exactly what this removes.
const controlCharacters = /[\u0000-\u001f\u007f-\u009f\u2028\u2029]+/g

/** The host's words as one line of at most 300 characters, without control characters. */
function hostText(text: string, limit = 300) {
  const line = text.replace(controlCharacters, " ").replace(/\s+/g, " ").trim()
  return line.length > limit ? line.slice(0, limit - 1).trimEnd() + "…" : line
}

function failureResult(message: string, failure: { code: string; failure: string; member?: string }): ToolResult {
  return { isError: true, content: [{ type: "text", text: message }], _meta: { "epic/failure": { ...failure, message } } }
}

const throttled = () => new HostFailure(failureResult("The host is handling too many requests from you. Try again in a minute.",
  { code: hostViewThrottledCode, failure: "Throttled" }))
const traceId = /^[A-Za-z0-9-]{1,64}$/

/** A failure of the host itself, which names no code: its words and the trace that finds it in the host's logs. */
function hostError(body: Json | undefined) {
  const words = typeof body?.message === "string" && hostText(body.message) || "The host failed while reading."
  const trace = typeof body?.traceId === "string" && traceId.test(body.traceId) ? " Trace: " + body.traceId + "." : ""
  return new HostFailure(failureResult(words + trace, { code: hostViewFailedCode, failure: "Unexpected" }))
}

/** The answer as an object, or undefined when it is empty or no JSON object. */
function lenientJson(text: string): Json | undefined {
  if (!text.trim()) return undefined
  try {
    const value: unknown = JSON.parse(text)
    return isRecord(value) ? value : undefined
  } catch {
    return undefined
  }
}

const ended = () => new HostFailure(failureResult(hostViewEndedMessage, { code: hostViewEndedCode, failure: "Unauthorized" }))
const invalid = (tool: string) => new ToolError("invalid-response", tool, invalidMessage)

/** A failure for a request that the view surface cannot serve as asked. No request reaches the host. */
const unanswerable = (message: string, member: string) =>
  new HostFailure(failureResult(message, { code: "EPICVIEW400", failure: "Validation", member }))

/** The widget's own failure codes. A host that sends one is not believed. */
const ownCodes = "EPICVIEW"

/** The Index tools that the view surface answers. Every other tool, and every write, is left to the host. */
const readTools = ["index_catalog", "index_sources", "index_document_read", "index_dossier_list", "index_dossier_read",
  "index_dossier_page_read", "index_dossier_source_read", "index_dossier_activity"] as const
type ReadTool = typeof readTools[number]
const isReadTool = (tool: string): tool is ReadTool => (readTools as readonly string[]).includes(tool)

// The host names workspaces, dossiers, revisions and pages by a GUID in its hyphenated form, an index by a short key and
// a document by eight characters of an alphabet without i, l, o and u. Only these forms are sent, so no part of a path
// can be a dot segment or carry a separator.
const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const shortKey = /^[a-z0-9-]{1,20}$/
const documentId = /^[0-9abcdefghjkmnpqrstvwxyz]{8}$/
const pathForms = { workspaceId: guid, shortKey, documentId, dossierId: guid, revisionId: guid, pageId: guid }

function pathArgument(args: Args, name: keyof typeof pathForms) {
  const value = args[name]
  if (typeof value !== "string" || !pathForms[name].test(value))
    throw unanswerable("Epic cannot read this from the host: " + name + " is not one the host can have.", name)
  return value
}

const sameId = (left: unknown, right: string) => typeof left === "string" && left.toLowerCase() === right.toLowerCase()

/** A page as the tool gives it: whole. A `window` the host might send would make the pages ask for an offset it cannot serve. */
function wholePage(tool: string, page: unknown) {
  if (!isRecord(page)) throw new ToolError("invalid-response", tool, invalidMessage)
  const { window: _window, ...rest } = page
  return rest
}

/** The host sends a whole text, so the only part to read is the one from the start. */
function wholeText(args: Args) {
  if (args.offset !== undefined && args.offset !== 0)
    throw unanswerable("The host sends the whole text at once, so it has no part that starts at an offset.", "offset")
}

/** Orders as the server does: by code units, the way C# compares ordinally, and not by the reader's language. */
function ordinal(...pairs: [unknown, unknown][]) {
  for (const [left, right] of pairs) {
    const a = String(left), b = String(right)
    if (a !== b) return a < b ? -1 : 1
  }
  return 0
}

export function createHostReads(view: HostView, { fetch: send = (input, init) => globalThis.fetch(input, init), now = Date.now }: Options = {}): HostReads {
  const expiresAt = Date.parse(view.expiresAt)
  let refused = false
  const isEnded = () => refused || now() >= expiresAt + clockSkew
  const listeners = new Set<() => void>()
  let announced = false

  /** A read met the end of the access: every listener hears it once. */
  function end() {
    if (announced) return ended()
    announced = true
    for (const listener of [...listeners]) {
      try {
        listener()
      } catch {
        // A listener's failure does not change what the read reports.
      }
    }
    return ended()
  }

  /** The address of a path of the view surface. One that would leave the surface is refused before it is sent. */
  function address(tool: string, path: string) {
    const url = new URL(view.origin + viewPath + path)
    if (url.origin !== view.origin || !url.pathname.startsWith(viewPath + "/")) throw invalid(tool)
    return url.href
  }

  async function body(tool: string, response: Response, limit: number): Promise<{ text: string; size: number }> {
    const declared = response.headers.get("Content-Length")
    if (declared !== null && !(Number(declared) <= limit)) throw invalid(tool)
    const bytes = await capped(tool, response, limit)
    let text: string
    try {
      text = new TextDecoder("utf-8", { fatal: true }).decode(bytes)
    } catch {
      throw invalid(tool)
    }
    // A host that echoes the ticket could hand it to whatever shows the answer.
    if (text.includes(view.ticket)) throw invalid(tool)
    return { text, size: bytes.byteLength }
  }

  /** Reads the answer up to its limit and refuses it as soon as it is longer, so a host cannot make the page hold more. */
  async function capped(tool: string, response: Response, limit: number) {
    const reader = response.body?.getReader()
    if (!reader) {
      const whole = new Uint8Array(await response.arrayBuffer())
      if (whole.byteLength > limit) throw invalid(tool)
      return whole
    }
    const chunks: Uint8Array[] = []
    let length = 0
    for (;;) {
      const { done, value } = await reader.read()
      if (done) break
      length += value.byteLength
      if (length > limit) {
        void reader.cancel().catch(() => undefined)
        throw invalid(tool)
      }
      chunks.push(value)
    }
    const bytes = new Uint8Array(length)
    let at = 0
    for (const chunk of chunks) {
      bytes.set(chunk, at)
      at += chunk.byteLength
    }
    return bytes
  }

  function json(tool: string, text: string): Json {
    let value: unknown
    try {
      value = JSON.parse(text)
    } catch {
      throw invalid(tool)
    }
    if (!isRecord(value) || holds(value, view.ticket)) throw invalid(tool)
    return value
  }

  async function get(tool: string, path: string, kind: "json" | "text", signal: AbortSignal): Promise<{ text: string; size: number }> {
    if (isEnded()) throw end()
    const url = address(tool, path)
    let response: Response
    try {
      response = await send(url, {
        method: "GET",
        headers: { Authorization: "EpicView " + view.ticket },
        credentials: "omit",
        cache: "no-store",
        redirect: "error",
        referrerPolicy: "no-referrer",
        signal,
      })
    } catch {
      signal.throwIfAborted()
      throw new ToolError("transport", tool, unreachableMessage)
    }
    if (response.status === 401) {
      refused = true
      throw end()
    }
    if (response.status === 200) return body(tool, response, kind === "json" ? maxJsonBytes : maxTextBytes)
    const serverFailure = response.status >= 500 && response.status <= 599
    if (!serverFailure && !failureStatuses.has(response.status)) throw invalid(tool)
    const { text } = await body(tool, response, maxJsonBytes)
    const failure = lenientJson(text)
    if (failure && holds(failure, view.ticket)) throw invalid(tool)
    const { code, message, member } = failure ?? {}
    if (typeof code !== "string" || typeof failure?.failure !== "string" || typeof message !== "string") {
      // The host's own refusals that come without the failure body of the Index API.
      if (response.status === 403) {
        // The ticket is valid, but the person it was given for is no longer admitted.
        refused = true
        throw end()
      }
      if (response.status === 429) throw throttled()
      // The host's own failure names its trace in a JSON object.
      if (response.status === 500 && failure) throw hostError(failure)
      // Any other answer of a server without a body that Epic can read, such as a gateway's page for a host it could
      // not reach or a host that is starting, says no more than that the host was not reached.
      if (serverFailure) throw new ToolError("transport", tool, unreachableMessage)
      throw invalid(tool)
    }
    // The code as the page will see it decides, so that no character the cleaning removes can hide the prefix.
    const cleaned = hostText(code, 64)
    if (cleaned.toUpperCase().startsWith(ownCodes)) throw invalid(tool)
    const words = hostText(message) || "The host could not complete this read."
    throw new HostFailure(failureResult(words, {
      code: cleaned, failure: hostText(failure.failure, 64),
      ...(typeof member === "string" ? { member: hostText(member, 64) } : {}),
    }))
  }

  /** Follows the cursors of a list until the host has no more, and joins the members of every page. */
  async function list<K extends string>(tool: string, path: string, members: readonly K[], signal: AbortSignal) {
    const joined = Object.fromEntries(members.map(member => [member, [] as unknown[]])) as Record<K, unknown[]>
    const seen = new Set<string>()
    let after: string | null = null
    let total = 0
    for (let page = 0; page < maxListPages; page++) {
      const query = "?maxBytes=" + listPageBytes + (after === null ? "" : "&after=" + encodeURIComponent(after))
      const { text, size } = await get(tool, path + query, "json", signal)
      total += size
      if (total > maxListBytes) throw invalid(tool)
      const answer = json(tool, text)
      for (const member of members) {
        const items = answer[member]
        if (!Array.isArray(items)) throw invalid(tool)
        joined[member].push(...items)
      }
      const next = answer.next
      if (next === null) return joined
      if (typeof next !== "string" || !next || next.length > maxCursorLength || seen.has(next)) throw invalid(tool)
      seen.add(next)
      after = next
    }
    throw invalid(tool)
  }

  function sorted(items: unknown[], tool: string, compare: (left: Json, right: Json) => number) {
    if (!items.every(isRecord)) throw invalid(tool)
    return [...items].sort(compare)
  }

  async function read(tool: ReadTool, args: Args, signal: AbortSignal): Promise<Json> {
    if (tool === "index_catalog") {
      const { workspaces, indexes } = await list(tool, "/catalog", ["workspaces", "indexes"], signal)
      return {
        workspaces: sorted(workspaces, tool, (a, b) => ordinal([a.name, b.name], [a.id, b.id])),
        indexes: sorted(indexes, tool, (a, b) => ordinal([a.title, b.title], [a.shortKey, b.shortKey], [a.workspaceId, b.workspaceId])),
      }
    }
    const index = "/" + pathArgument(args, "workspaceId") + "/" + pathArgument(args, "shortKey")
    switch (tool) {
      case "index_sources": {
        const { folders, documents } = await list(tool, index + "/sources", ["folders", "documents"], signal)
        const sources = {
          folders: sorted(folders, tool, (a, b) => ordinal([a.name, b.name], [a.id, b.id])),
          documents: sorted(documents, tool, (a, b) => ordinal([a.title, b.title], [a.id, b.id])),
        }
        // A document names its folder and no index, so only the folders of this index tell that it belongs here.
        const listed = new Set(sources.folders.map(folder => folder.id))
        if (!sources.documents.every(document => listed.has(document.folderId))) throw invalid(tool)
        return sources
      }
      case "index_document_read": {
        const documentId = pathArgument(args, "documentId")
        wholeText(args)
        return { markdown: (await get(tool, index + "/documents/" + documentId, "text", signal)).text }
      }
      case "index_dossier_list": {
        const { dossiers } = await list(tool, index + "/dossiers", ["dossiers"], signal)
        return { dossiers: sorted(dossiers, tool, (a, b) => ordinal([a.title, b.title], [a.id, b.id])) }
      }
    }
    const dossierId = pathArgument(args, "dossierId")
    const dossier = index + "/dossiers/" + dossierId
    switch (tool) {
      case "index_dossier_read": {
        const revision = args.revisionId === undefined || args.revisionId === null ? "" : "?revision=" + pathArgument(args, "revisionId")
        const read = json(tool, (await get(tool, dossier + revision, "json", signal)).text)
        if (!isRecord(read.dossier) || !sameId(read.dossier.id, dossierId)) throw invalid(tool)
        return { ...read, mainPage: wholePage(tool, read.mainPage) }
      }
      case "index_dossier_activity": {
        const before = args.beforeSequence
        if (before !== undefined && before !== null && !Number.isSafeInteger(before))
          throw unanswerable("Epic cannot read this from the host: beforeSequence is not a whole number.", "beforeSequence")
        const query = typeof before === "number" ? "?before=" + before : ""
        return json(tool, (await get(tool, dossier + "/activity" + query, "json", signal)).text)
      }
    }
    const revision = dossier + "/revisions/" + pathArgument(args, "revisionId")
    if (tool === "index_dossier_page_read") {
      const pageId = pathArgument(args, "pageId")
      wholeText(args)
      const page = wholePage(tool, json(tool, (await get(tool, revision + "/pages/" + pageId, "json", signal)).text))
      if (!sameId(page.id, pageId)) throw invalid(tool)
      return page
    }
    const documentId = pathArgument(args, "documentId")
    wholeText(args)
    return { markdown: (await get(tool, revision + "/sources/" + documentId, "text", signal)).text }
  }

  async function answer(tool: ReadTool, args: Args, signal: AbortSignal | undefined, timeout: number): Promise<ToolResult> {
    const limit = AbortSignal.timeout(timeout)
    const combined = signal ? AbortSignal.any([signal, limit]) : limit
    try {
      return { content: [], structuredContent: await read(tool, args, combined) }
    } catch (failure) {
      if (failure instanceof HostFailure) return failure.result
      signal?.throwIfAborted()
      // Only the time limit ends a read that its caller did not end. To the person that is a host that does not answer.
      if (limit.aborted) throw new ToolError("transport", tool, unreachableMessage)
      throw failure
    }
  }

  const reads: HostReads = {
    ended: isEnded,
    onEnded(listener) {
      const once = () => listener()
      listeners.add(once)
      return () => { listeners.delete(once) }
    },
    answer(tool, args, { signal, timeout }) {
      if (args.storage !== "connected" || !isReadTool(tool)) return undefined
      return answer(tool, args, signal, timeout)
    },
  }
  created.add(reads)
  return reads
}

const passing: ReadonlySet<string | undefined> = new Set([hostViewEndedCode, hostViewThrottledCode, hostViewFailedCode])

/** The host reads as the Index view follows them. The last lists stay on screen after each failure that is about the access or the host. */
export function hostLiveReads({ ended, onEnded }: Pick<HostReads, "ended" | "onEnded">): LiveReads {
  return { ended, onEnded, endedMessage: hostViewEndedMessage, keepsLast: ({ code }) => passing.has(code) }
}

const created = new WeakSet<ToolStandIn>()

/** The host reads that answer the calls of this bridge, when the current launch provided them. */
export function hostReadsOf(bridge: ToolBridge): HostReads | undefined {
  const standIn = toolStandIn(bridge)
  return standIn && created.has(standIn) ? standIn as HostReads : undefined
}
