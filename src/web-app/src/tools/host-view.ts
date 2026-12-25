/** The member of the launch result's metadata that lets the page read the connected indexes from the host itself. */
export const hostViewKey = "epic/hostView"

export interface HostView {
  /** The `https:` origin of the host, without a path. */
  origin: string
  /** Opaque. It goes in the Authorization header of a request to the host and nowhere else. */
  ticket: string
  /** When the host stops accepting the ticket, as the ISO 8601 date-time with a zone that the server sent. */
  expiresAt: string
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value)
}

const ticketPattern = /^[A-Za-z0-9_-]{16,512}$/
/** An ISO 8601 date-time with its zone, so every reader takes it for the same moment. */
const zonedDateTime = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(?::\d{2}(?:\.\d{1,7})?)?(?:Z|[+-]\d{2}:\d{2})$/

/** The origin itself when the text is an `https:` origin with nothing after it, and undefined otherwise. */
function httpsOrigin(text: string) {
  let url: URL
  try {
    url = new URL(text)
  } catch {
    return undefined
  }
  if (url.protocol !== "https:" || url.username || url.password || url.search || url.hash) return undefined
  // The URL parser adds the root path, so a text with a path of its own is longer than the origin and its slash.
  return text === url.origin || text === url.origin + "/" ? url.origin : undefined
}

/** Reads the host view of a launch result. A member of any other shape gives none, and the page then reads as it would without it. */
export function readHostView(meta: unknown): HostView | undefined {
  const member = isRecord(meta) ? meta[hostViewKey] : undefined
  if (!isRecord(member)) return undefined
  const { origin, ticket, expiresAt } = member
  if (typeof origin !== "string" || typeof ticket !== "string" || typeof expiresAt !== "string") return undefined
  const checked = httpsOrigin(origin)
  if (!checked || !ticketPattern.test(ticket) || !zonedDateTime.test(expiresAt) || Number.isNaN(Date.parse(expiresAt))) return undefined
  return { origin: checked, ticket, expiresAt }
}
