import { ToolError } from "../src/tools/tool-client.ts"

// Apart from the other fixtures of a local copy, which the browser cases load too and which need no module of the app.

/** A refusal of local Epic that names what it is about. The words of it decide nothing. */
export function refusal(member: "connection" | "plan" | "operation", message = "Refused.") {
  return new ToolError("rejected", "index_local_copy", message, { code: "MOD103", member })
}

/** A refusal of a write. The server says that the write stored nothing. */
export function refusedWrite(message: string, options: { code?: string; member?: "plan" } = {}) {
  return new ToolError("write-rejected", "index_local_copy", message, { code: "MOD106", ...options, writeOutcome: "Rejected" })
}

/** The refusal of a plan that no longer matches the two places. */
export const changedPlan = () => refusedWrite("Either place changed. This call sent nothing.", { code: "MOD103", member: "plan" })

/** A call whose answer never came. It may have stored something. */
export function lostAnswer(message = "The connection was lost.") {
  return new ToolError("transport", "index_local_copy", message)
}
