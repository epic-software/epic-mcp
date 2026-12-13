import { ToolError } from "@epic/web-ui/tools"

// Apart from the other fixtures of a local copy, which the browser cases load too and which need no module of the app.

/** A refusal of local Epic that names what it is about. The words of it decide nothing. */
export function refusal(member: "connection" | "plan" | "operation", message = "Refused.") {
  return new ToolError("rejected", "index_local_copy", message, { code: "MOD103", member })
}
