import { designerParsers } from "../src/features/designer/designer-payloads.ts"
import { indexToolParsers } from "../src/features/index/gateway.ts"
import { reviewParsers } from "../src/features/reviews/review-tools.ts"
import { settingsParsers } from "../src/features/workspace/settings-tools.ts"
import { workspaceParsers } from "../src/features/workspace/workspace-tools.ts"
import { launchParsers, readEpicLaunch } from "../src/shell/launch.ts"
import { workspaceLinkParsers } from "../src/shell/workspace-links.ts"

type Registry = Record<string, (value: unknown, path: string) => unknown>

export const callers: Record<string, Registry> = {
  "features/designer/designer-gateway.ts": designerParsers,
  "features/index/gateway.ts": indexToolParsers,
  "features/workspace/workspace-tools.ts": workspaceParsers,
  "features/workspace/settings-tools.ts": settingsParsers,
  "features/reviews/review-tools.ts": reviewParsers,
  "shell/workspace-links.ts": workspaceLinkParsers,
  "shell/workspace-launch.ts": launchParsers,
}
// workspace_create belongs to the Workspace caller registry and is also checked as a host launch.
const hostResults: Registry = { epic_open: readEpicLaunch }
export const registries = [...Object.values(callers), hostResults]
export const parsers: Registry = Object.assign({}, ...registries)
for (const tool of Object.keys(hostResults)) {
  parsers[tool] = (value, path) => {
    const result = hostResults[tool](value, path)
    if (result === undefined) throw new Error(tool + " must return a valid Epic launch.")
    return result
  }
}
