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

for (const saved of [false, true]) test(`a ${saved ? "saved" : "new"} pull request opens from its title by keyboard`, async ({ page }) => {
  const route = encodeURIComponent("#/workspace/repositories/pull-requests")
  await page.goto("/epic-app.html?view=workspace&reviews&twoWorkspaces&repositoryPull" + (saved ? "&savedPull" : "") + "&page=" + route)
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("button", { name: saved ? "Open review" : "Review", exact: true })).toBeEnabled()
  await app.getByRole("heading", { name: "Review", exact: true }).getByRole("link").press("Enter")
  await expect(app.getByText("Retained pull request").first()).toBeVisible()
  const reviewed = await page.locator("html").getAttribute("data-reviewed-pull")
  if (saved) expect(reviewed).toBeNull()
  else expect(reviewed).toContain("external:reviews/42")
})

test("the hover underline of a pull request title fits in the box that clips the title", async ({ page }) => {
  const route = encodeURIComponent("#/workspace/repositories/pull-requests")
  await page.goto("/epic-app.html?view=workspace&reviews&twoWorkspaces&repositoryPull&page=" + route)
  const link = page.frameLocator("iframe").getByRole("heading", { name: "Review", exact: true }).getByRole("link")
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

test("a pull request title is plain text while its review status is unavailable", async ({ page }) => {
  const route = encodeURIComponent("#/workspace/repositories/pull-requests")
  await page.goto("/epic-app.html?view=workspace&reviews&twoWorkspaces&repositoryPull&reviewStatusError&page=" + route)
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("button", { name: "Review", exact: true })).toBeDisabled()
  const title = app.getByRole("heading", { name: "Review", exact: true })
  await expect(title).toBeVisible()
  await expect(title.getByRole("link")).toHaveCount(0)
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
