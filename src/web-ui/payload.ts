// Parsers for data that crosses the MCP boundary. A parser returns the value it was given once the value
// has the declared shape, and throws a PayloadMismatch that names the first member that does not.
export type Parser<T> = (value: unknown, path: string) => T

export class PayloadMismatch extends Error {}

function describe(value: unknown) {
  if (value === null) return "null"
  if (value === undefined) return "nothing"
  if (Array.isArray(value)) return "a list"
  if (typeof value === "string") return JSON.stringify(value.length > 40 ? value.slice(0, 40) + "..." : value)
  return typeof value === "object" ? "an object" : String(value)
}

function mismatch(path: string, expected: string, value: unknown): never {
  throw new PayloadMismatch(`${path || "the result"} must be ${expected}, received ${describe(value)}`)
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value)
}

export const text: Parser<string> = (value, path) => typeof value === "string" ? value : mismatch(path, "text", value)
export const number: Parser<number> = (value, path) => typeof value === "number" ? value : mismatch(path, "a number", value)
export const flag: Parser<boolean> = (value, path) => typeof value === "boolean" ? value : mismatch(path, "true or false", value)

export function oneOf<const T extends string | number | boolean>(...allowed: T[]): Parser<T> {
  return (value, path) => {
    const match = allowed.find(item => item === value)
    return match === undefined ? mismatch(path, "one of " + allowed.join(", "), value) : match
  }
}

export function nullable<T>(parser: Parser<T>): Parser<T | null> {
  return (value, path) => value === null ? null : parser(value, path)
}

export function optional<T>(parser: Parser<T>): Parser<T | undefined> {
  return (value, path) => value === undefined ? undefined : parser(value, path)
}

export function list<T>(parser: Parser<T>): Parser<T[]> {
  return (value, path) => Array.isArray(value)
    ? value.map((item, index) => parser(item, `${path}[${index}]`))
    : mismatch(path, "a list", value)
}

export function dictionary<T>(parser: Parser<T>): Parser<Record<string, T>> {
  return (value, path) => isRecord(value)
    ? Object.fromEntries(Object.entries(value).map(([key, item]) => [key, parser(item, path ? `${path}.${key}` : key)]))
    : mismatch(path, "an object", value)
}

export function shape<T extends object>(members: { [K in keyof T]-?: Parser<T[K]> }): Parser<T> {
  return (value, path) => {
    if (!isRecord(value)) return mismatch(path, "an object", value)
    let result = value
    for (const key in members) {
      const parsed = members[key](value[key], path ? `${path}.${key}` : key)
      if (!Object.is(parsed, value[key])) {
        if (result === value) result = { ...value }
        result[key] = parsed
      }
    }
    // Preserve members outside the declared shape and the absence of omitted optional keys.
    return result as T
  }
}

export function parseToolResult<T>(tool: string, parse: Parser<T>, value: unknown): T {
  try {
    return parse(value, "")
  } catch (error) {
    if (!(error instanceof PayloadMismatch)) throw error
    throw new Error(`The Epic server returned unexpected data for ${tool}: ${error.message}.`, { cause: error })
  }
}

// What a failed tool call settled about its write. "Rejected": this attempt was refused before it could commit.
// "NotCommitted": the write did not commit, an earlier send of it included. "Unknown": it may have committed.
export type WriteOutcome = "Rejected" | "NotCommitted" | "Unknown"

// The server states the outcome in the result's _meta. Structured content belongs to the tool's output schema,
// so an error result carries none. A result without the member settles nothing about the write.
export function writeOutcome(result: { _meta?: Record<string, unknown> }): WriteOutcome | undefined {
  const value = result._meta?.["epic/writeOutcome"]
  return value === "Rejected" || value === "NotCommitted" || value === "Unknown" ? value : undefined
}
