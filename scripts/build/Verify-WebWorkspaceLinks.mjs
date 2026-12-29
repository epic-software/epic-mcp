import { realpathSync } from "node:fs"
import { createRequire } from "node:module"
import { resolve } from "node:path"

// Run with --conditions=epic-source: that condition selects the source of a package instead of its compiled output.
const entry = "src/web-app/src/main.tsx"
const sources = {
  "@epic/web-tokens/theme.css": "src/web-tokens/theme.css",
  "@epic/web-ui/diagram-renderer": "src/web-ui/diagram-renderer.ts",
  "@epic/web-features/errors": "src/web-features/errors.ts",
}

for (const [name, source] of Object.entries(sources)) {
  try {
    const installed = realpathSync(createRequire(resolve(entry)).resolve(name))
    const checkout = realpathSync(resolve(source))
    if (installed !== checkout) throw new Error("resolved to " + installed)
  } catch (error) {
    console.error(entry + " cannot use checkout source for " + name + ". " + error.message)
    process.exitCode = 1
  }
}
