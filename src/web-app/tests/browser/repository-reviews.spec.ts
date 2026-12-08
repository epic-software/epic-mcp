import { expect } from "@playwright/test"
import { test } from "./fixtures/test"

test("a repository retry shows its progress until the catalog answers", async ({ page }) => {
  await page.goto(`/epic-app.html?view=workspace&reviews&twoWorkspaces&repositoryRetry&page=${encodeURIComponent("#/workspace/repositories/pull-requests")}`)
  const app = page.frameLocator("iframe")
  const repository = app.getByRole("region", { name: "Repository in Zulu", exact: true })
  await expect(repository.getByRole("alert")).toContainText("The provider is unavailable.")
  await page.evaluate(() => window.dispatchEvent(new Event("hold-repository-catalog")))
  await repository.getByRole("button", { name: "Try again", exact: true }).click()
  await expect(repository.getByRole("button", { name: "Trying again...", exact: true })).toBeDisabled()
  await expect(page.locator("html")).toHaveAttribute("data-held-repository-catalog", "true")
  await page.evaluate(() => window.dispatchEvent(new Event("release-repository-catalog")))
  await expect(repository.getByText("No active pull requests.", { exact: true })).toBeVisible()
  await expect(repository.getByRole("button", { name: /^Try/ })).toHaveCount(0)
})

test("Review retains the selected remote pull request before opening its detail", async ({ page }) => {
  const route = encodeURIComponent("#/workspace/repositories/pull-requests")
  await page.goto("/epic-app.html?view=workspace&reviews&twoWorkspaces&repositoryPull&page=" + route)
  const app = page.frameLocator("iframe")
  await app.getByRole("button", { name: "Review", exact: true }).click()
  await expect(page.locator("html")).toHaveAttribute("data-reviewed-pull", /external:reviews\/42/)
  await expect(app.getByText("Retained pull request").first()).toBeVisible()
})

test("a disabled Reviews feature opens its gate without calling Reviews tools", async ({ page }) => {
  await page.addInitScript(() => {
    if (window !== window.top) return
    window.addEventListener("message", event => {
      if (event.data?.method === "tools/call" && event.data?.params?.name?.startsWith("reviews_")) {
        document.documentElement.dataset.calledReviews = event.data.params.name
      }
    })
  })
  await page.goto("/epic-app.html?view=workspace&reviews&noReviews&twoWorkspaces")
  const app = page.frameLocator("iframe")
  await expect(app.getByText("Enable the Reviews module to open this page.")).toBeVisible()
  await app.getByRole("link", { name: "Settings", exact: true }).click()
  await expect(app.getByRole("checkbox", { name: "Ask before linking" })).toBeVisible()
  expect(await page.locator("html").getAttribute("data-called-reviews")).toBeNull()
})
