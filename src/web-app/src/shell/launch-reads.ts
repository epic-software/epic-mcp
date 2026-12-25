import type { App } from "@modelcontextprotocol/ext-apps"
import { readHostView } from "../tools/host-view.ts"
import { readLaunchAnswers } from "../tools/launch-answers.ts"
import { provideLaunchAnswers, provideToolStandIn, type ToolBridge } from "../tools/tool-client.ts"
import { createHostReads } from "../features/index/host-reads.ts"

/** Some clients show the app but refuse every call it makes. They offer no server tools. */
function runsToolCalls(app: Pick<App, "getHostCapabilities">) {
  return app.getHostCapabilities()?.serverTools !== undefined
}

export type LaunchReads = {
  /** When the server read the answers that this launch serves reads from, if it serves any. */
  answersReadAt?: string
  /** True when the connected indexes are read from the host itself. */
  readsHost: boolean
}

/**
 * Decides where the reads of a launch come from. A client that runs tool calls always reads live data through them: a
 * host can replay an old result into a new widget, and its answers would then stand in for current ones. A client that
 * does not run them reads the connected indexes from the host when the launch let it, and the rest from the answers
 * of the launch. Every launch replaces what the one before provided.
 */
export function provideLaunchReads(app: ToolBridge & Pick<App, "getHostCapabilities">, meta: unknown,
  options?: Parameters<typeof createHostReads>[1]): LaunchReads {
  const offline = !runsToolCalls(app)
  const answers = offline ? readLaunchAnswers(meta) : undefined
  const hostView = offline ? readHostView(meta) : undefined
  provideLaunchAnswers(app, answers)
  provideToolStandIn(app, hostView && createHostReads(hostView, options))
  return { answersReadAt: answers?.readAt, readsHost: Boolean(hostView) }
}
