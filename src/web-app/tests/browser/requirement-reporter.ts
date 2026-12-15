import { readFileSync } from "node:fs"
import type { FullConfig, Reporter, Suite } from "@playwright/test/reporter"

const prefix = "@requirement:"
const catalogs = ["backlog-acceptance.json", "designer-business-acceptance.json", "epic-shell-browser-acceptance.json"]

export default class BrowserRequirementReporter implements Reporter {
  private errors: string[] = []

  private readonly target: "browser" | "published"

  constructor(options?: { suite?: "browser" | "published" }) {
    this.target = options?.suite ?? "browser"
  }

  onBegin(_config: FullConfig, suite: Suite) {
    const target = this.target
    const expected = new Set(catalogs.flatMap(file => {
      const catalog = new URL("../../../../tests/Epic.ContractTests/Requirements/" + file, import.meta.url)
      const { requirements } = JSON.parse(readFileSync(catalog, "utf8")) as { requirements: Record<string, { suite: string }> }
      return Object.keys(requirements).filter(id => requirements[id].suite === target)
    }))
    const covered = new Set<string>()
    if (!expected.size) this.errors.push("The acceptance catalogs have no requirements for this suite.")

    for (const test of suite.allTests()) {
      const tags = test.tags.filter(tag => tag.startsWith(prefix))
      if (target === "browser" && /\bDesigner\b/.test(test.title) && tags.length === 0) {
        this.errors.push("Missing browser requirement for " + test.title)
      }
      for (const tag of tags) {
        const id = tag.slice(prefix.length)
        if (!expected.has(id)) this.errors.push("Unknown browser requirement " + id + " on " + test.title)
        covered.add(id)
      }
    }
    for (const id of expected) {
      if (!covered.has(id)) this.errors.push("No Playwright test covers " + id)
    }
  }

  async onEnd() {
    if (this.errors.length) {
      for (const error of this.errors) console.error(error)
      return { status: "failed" as const }
    }
  }
}
