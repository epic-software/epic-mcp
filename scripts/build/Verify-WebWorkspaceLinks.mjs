import { realpathSync } from "node:fs"
import { createRequire } from "node:module"
import { resolve } from "node:path"

const sharedUi = ["@epic/web-ui/diagram-renderer", "src/web-ui/diagram-renderer.ts"]
const indexUi = ["@epic/index-ui/connected-index", "src/index-app/src/connected-index.tsx"]
const consumers = [
  ["src/web-app/src/main.tsx", [sharedUi, indexUi]],
  ["src/index-app/src/main.tsx", [sharedUi]],
]

for (const [entry, packages] of consumers) {
  const local = createRequire(resolve(entry))
  for (const [name, source] of packages) {
    try {
      const installed = realpathSync(local.resolve(name))
      const checkout = realpathSync(resolve(source))
      if (installed !== checkout) throw new Error("resolved to " + installed)
    } catch (error) {
      console.error(entry + " cannot use checkout source for " + name + ". " + error.message)
      process.exitCode = 1
    }
  }
}
