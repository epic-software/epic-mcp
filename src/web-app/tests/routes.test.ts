import assert from "node:assert/strict"
import { test } from "node:test"
import { href, match, route, routeView } from "@epic/web-ui/router"
import { changesRoute, settingsRoute } from "../src/features/workspace/routes.ts"
import { archiveRoute, findingRoute, flagRoute, flagsRoute, pullRequestRoute, repositoriesRoute, reviewRoute } from "../src/features/reviews/routes.ts"
import { designerContext, designerHome, designerScenario } from "../src/features/designer/routes.ts"

test("route declarations round-trip ids and reject malformed paths", () => {
  const values = { id: "a/b #c", repositoryId: "repo/42", provider: "github", organization: "https://github.com/x", nativeRepositoryId: "abc/42", reference: "number:77",
    contextId: "a/b", scenarioId: "draft 2" }
  for (const page of [changesRoute, settingsRoute, archiveRoute, findingRoute, flagRoute, flagsRoute, pullRequestRoute, repositoriesRoute,
    reviewRoute, designerContext, designerHome, designerScenario]) {
    const hash = href(page, values)
    const keys = page.path.split("/").filter(segment => segment.startsWith(":")).map(segment => segment.slice(1))
    assert.deepEqual(match(page, hash), Object.fromEntries(keys.map(key => [key, values[key as keyof typeof values]])), hash)
    assert.equal(routeView(hash), page.view)
    assert.equal(match(page, hash + "/extra"), undefined)
  }
  assert.equal(match(findingRoute, "#/workspace/review/findings/%"), undefined)
  assert.equal(match(changesRoute, "#changes"), undefined)
  const source = route("index", ":shortKey/sources/:documentId")
  assert.deepEqual(match(source, href(source, { shortKey: "guide", documentId: "a/b" })), { shortKey: "guide", documentId: "a/b" })
})
