import { spawnSync } from "node:child_process"
import { existsSync } from "node:fs"
import { cp, rm } from "node:fs/promises"
import { createRequire } from "node:module"
import { dirname, join, resolve } from "node:path"

// Compiles the workspace package in the current directory into dist: one module and one declaration per source file.
const typescript = dirname(createRequire(resolve("package.json")).resolve("typescript/package.json"))

// A module that was renamed or removed must not survive from an earlier build.
await rm("dist", { recursive: true, force: true })
const { error, status } = spawnSync(process.execPath, [join(typescript, "bin/tsc"), "--project", "tsconfig.build.json"], { stdio: "inherit" })
if (error) throw error
if (status !== 0) process.exit(status ?? 1)
// The compiler emits code only. The compiled modules import their assets from the same relative path.
if (existsSync("assets")) await cp("assets", "dist/assets", { recursive: true })
