import { realpathSync } from "node:fs"
import { createRequire } from "node:module"
import { resolve } from "node:path"

const entry = "src/web-app/src/main.tsx"
const name = "@epic/web-ui/diagram-renderer"

try {
  const installed = realpathSync(createRequire(resolve(entry)).resolve(name))
  const checkout = realpathSync(resolve("src/web-ui/diagram-renderer.ts"))
  if (installed !== checkout) throw new Error("resolved to " + installed)
} catch (error) {
  console.error(entry + " cannot use checkout source for " + name + ". " + error.message)
  process.exitCode = 1
}
