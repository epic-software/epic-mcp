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
  // The seeded pull request is titled Review, so its title is a second button with that name.
  await app.locator('[data-slot="card-footer"]').getByRole("button", { name: "Review", exact: true }).click()
  await expect(page.locator("html")).toHaveAttribute("data-reviewed-pull", /external:reviews\/42/)
  await expect(app.getByText("Retained pull request").first()).toBeVisible()
})

const pullRequestList = { tag: "@requirement:workspace-repositories-browser-pull-request-list" }

for (const saved of [false, true]) test(`a ${saved ? "saved" : "new"} pull request opens from its title by keyboard`, pullRequestList, async ({ page }) => {
  const route = encodeURIComponent("#/workspace/repositories/pull-requests")
  await page.goto("/epic-app.html?view=workspace&reviews&twoWorkspaces&repositoryPull" + (saved ? "&savedPull" : "") + "&page=" + route)
  const app = page.frameLocator("iframe")
  await expect(app.locator('[data-slot="card-footer"]').getByRole("button", { name: saved ? "Open review" : "Review", exact: true })).toBeEnabled()
  const heading = app.getByRole("heading", { name: "Review", exact: true })
  // A new pull request is retained before its page opens, so only a saved one offers a link for another tab.
  await expect(heading.getByRole("link")).toHaveCount(saved ? 1 : 0)
  if (saved) await expect(heading.getByRole("link")).toHaveAttribute("href", /^#\/workspace\/repositories\/[^/]+\/pull-requests\//)
  await heading.getByRole(saved ? "link" : "button").press("Enter")
  await expect(app.getByText("Retained pull request").first()).toBeVisible()
  const reviewed = await page.locator("html").getAttribute("data-reviewed-pull")
  if (saved) expect(reviewed).toBeNull()
  else expect(reviewed).toContain("external:reviews/42")
})

for (const saved of [false, true]) test(`the hover underline of a ${saved ? "saved" : "new"} pull request title fits in the box that clips the title`, pullRequestList, async ({ page }) => {
  const route = encodeURIComponent("#/workspace/repositories/pull-requests")
  await page.goto("/epic-app.html?view=workspace&reviews&twoWorkspaces&repositoryPull" + (saved ? "&savedPull" : "") + "&page=" + route)
  const link = page.frameLocator("iframe").getByRole("heading", { name: "Review", exact: true }).getByRole(saved ? "link" : "button")
  await link.hover()
  await expect(link).toHaveCSS("text-decoration-line", "underline")
  // An empty inline block sits on the baseline of the text.
  const roomUnderBaseline = await link.locator("span").evaluate(title => {
    const baseline = document.createElement("i")
    baseline.style.display = "inline-block"
    title.append(baseline)
    return title.getBoundingClientRect().bottom - baseline.getBoundingClientRect().bottom
  })
  const offset = await link.evaluate(node => parseFloat(getComputedStyle(node).textUnderlineOffset))
  // One pixel for the line itself, and one because display scaling can put the baseline a pixel lower.
  expect(offset + 2).toBeLessThanOrEqual(roomUnderBaseline)
})

test("a pull request title is plain text while its review status is unavailable", pullRequestList, async ({ page }) => {
  const route = encodeURIComponent("#/workspace/repositories/pull-requests")
  await page.goto("/epic-app.html?view=workspace&reviews&twoWorkspaces&repositoryPull&reviewStatusError&page=" + route)
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("button", { name: "Review", exact: true })).toBeDisabled()
  const title = app.getByRole("heading", { name: "Review", exact: true })
  await expect(title).toBeVisible()
  await expect(title.getByRole("link")).toHaveCount(0)
  await expect(title.getByRole("button")).toHaveCount(0)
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
