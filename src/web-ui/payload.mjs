// Parsers for data that crosses the MCP boundary. A parser returns the value it was given once the value
// has the declared shape, and throws a PayloadMismatch that names the first member that does not.
// The types are in payload.d.mts. This is JavaScript because the node tests load it from node_modules,
// where Node does not strip types.

export class PayloadMismatch extends Error {}

function describe(value) {
  if (value === null) return "null"
  if (value === undefined) return "nothing"
  if (Array.isArray(value)) return "a list"
  if (typeof value === "string") return JSON.stringify(value.length > 40 ? value.slice(0, 40) + "..." : value)
  return typeof value === "object" ? "an object" : String(value)
}

function mismatch(path, expected, value) {
  throw new PayloadMismatch(`${path || "the result"} must be ${expected}, received ${describe(value)}`)
}

function isRecord(value) {
  return typeof value === "object" && value !== null && !Array.isArray(value)
}

export const text = (value, path) => typeof value === "string" ? value : mismatch(path, "text", value)
export const number = (value, path) => typeof value === "number" ? value : mismatch(path, "a number", value)
export const flag = (value, path) => typeof value === "boolean" ? value : mismatch(path, "true or false", value)

export function oneOf(...allowed) {
  return (value, path) => {
    const match = allowed.find(item => item === value)
    return match === undefined ? mismatch(path, "one of " + allowed.join(", "), value) : match
  }
}

export function nullable(parser) {
  return (value, path) => value === null ? null : parser(value, path)
}

export function optional(parser) {
  return (value, path) => value === undefined ? undefined : parser(value, path)
}

export function list(parser) {
  return (value, path) => Array.isArray(value)
    ? value.map((item, index) => parser(item, `${path}[${index}]`))
    : mismatch(path, "a list", value)
}

export function dictionary(parser) {
  return (value, path) => isRecord(value)
    ? Object.fromEntries(Object.entries(value).map(([key, item]) => [key, parser(item, path ? `${path}.${key}` : key)]))
    : mismatch(path, "an object", value)
}

export function shape(members) {
  return (value, path) => {
    if (!isRecord(value)) return mismatch(path, "an object", value)
    for (const key in members) members[key](value[key], path ? `${path}.${key}` : key)
    // The same object goes back, so members the server adds beyond the declared ones are kept.
    return value
  }
}

export function parseToolResult(tool, parse, value) {
  try {
    return parse(value, "")
  } catch (error) {
    if (!(error instanceof PayloadMismatch)) throw error
    throw new Error(`The Epic server returned unexpected data for ${tool}: ${error.message}.`, { cause: error })
  }
}
