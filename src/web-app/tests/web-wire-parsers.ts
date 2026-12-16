import { backlogParsers } from "../src/features/backlog/gateway.ts"
import { designerParsers } from "../src/features/designer/designer-payloads.ts"
import { indexToolParsers } from "../src/features/index/gateway.ts"
import { localCopyParsers } from "../src/features/index/local-copy/local-copy-tools.ts"
import { liveParsers } from "../src/features/reviews/live-tools.ts"
import { reviewParsers } from "../src/features/reviews/review-tools.ts"
import { settingsParsers } from "../src/features/workspace/settings-tools.ts"
import { workspaceParsers } from "../src/features/workspace/workspace-tools.ts"
import { launchParsers, readEpicLaunch } from "../src/shell/launch.ts"
import { workspaceLinkParsers } from "../src/shell/workspace-links.ts"

type Registry = Record<string, (value: unknown, path: string) => unknown>

export const callers: Record<string, Registry> = {
  "features/backlog/gateway.ts": backlogParsers,
  "features/designer/designer-gateway.ts": designerParsers,
  "features/index/gateway.ts": indexToolParsers,
  "features/index/local-copy/local-copy-tools.ts": localCopyParsers,
  "features/workspace/workspace-tools.ts": workspaceParsers,
  "features/workspace/settings-tools.ts": settingsParsers,
  "features/reviews/review-tools.ts": reviewParsers,
  "features/reviews/live-tools.ts": liveParsers,
  "shell/workspace-links.ts": workspaceLinkParsers,
  "shell/workspace-launch.ts": launchParsers,
}
// The host shows the app these results, and the app reads each one as a launch (shell/connect.tsx).
const hostResults: Registry = { epic_open: readEpicLaunch, workspace_create: readEpicLaunch }
export const registries = [...Object.values(callers), hostResults]
export const parsers: Registry = Object.assign({}, ...registries)
for (const tool of Object.keys(hostResults)) {
  parsers[tool] = (value, path) => {
    const result = hostResults[tool](value, path)
    if (result === undefined) throw new Error(tool + " must return a valid Epic launch.")
    return result
  }
}
