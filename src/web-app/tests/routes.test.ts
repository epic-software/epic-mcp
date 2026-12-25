import assert from "node:assert/strict"
import { test } from "node:test"
import { href, match, routeView } from "@epic/web-ui/router"
import { changesRoute, repositoriesRoute, settingsRoute, worktreeRoute } from "../src/features/workspace/routes.ts"
import { archiveRoute, findingRoute, checkoutReviewRoute, flagRoute, flagsRoute, pullRequestRoute, pullRequestsRoute, reviewRoute } from "../src/features/reviews/routes.ts"
import { connectedDesignerContext, connectedDesignerHome, connectedDesignerScenario, designerContext, designerHome, designerScenario } from "../src/features/designer/routes.ts"
import { indexDetails, indexHome, indexSource, indexSources, localIndexDetails, localIndexHome, localIndexSource, localIndexSources } from "../src/features/index/routes.ts"

test("route declarations round-trip ids and reject malformed paths", () => {
  const values = { id: "a/b #c", repositoryId: "repo/42", provider: "github", organization: "https://github.com/x", nativeRepositoryId: "abc/42", reference: "number:77",
    worktreeId: "worktree/a", branch: "feature/a", contextId: "a/b", scenarioId: "draft 2", workspaceId: "workspace/a", shortKey: "guide", documentId: "a/b" }
  for (const page of [changesRoute, settingsRoute, archiveRoute, findingRoute, flagRoute, flagsRoute, pullRequestRoute, pullRequestsRoute, repositoriesRoute, worktreeRoute, checkoutReviewRoute,
    reviewRoute, designerContext, designerHome, designerScenario,
    connectedDesignerHome, connectedDesignerContext, connectedDesignerScenario, indexHome, indexDetails, indexSources, indexSource,
    localIndexHome, localIndexDetails, localIndexSources, localIndexSource]) {
    const hash = href(page, values)
    const keys = page.path.split("/").filter(segment => segment.startsWith(":")).map(segment => segment.slice(1))
    assert.deepEqual(match(page, hash), Object.fromEntries(keys.map(key => [key, values[key as keyof typeof values]])), hash)
    assert.equal(routeView(hash), page.view)
    assert.equal(match(page, hash + "/extra"), undefined)
  }
  assert.equal(match(findingRoute, "#/workspace/review/findings/%"), undefined)
  assert.equal(match(changesRoute, "#changes"), undefined)
})
