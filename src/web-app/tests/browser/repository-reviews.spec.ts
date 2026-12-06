import { expect, test } from "@playwright/test"

test("a repository retry shows its progress until the catalog answers", async ({ page }) => {
  await page.goto(`/epic-app.html?view=workspace&reviews&repositoryRetry&page=${encodeURIComponent("#/workspace/repositories")}`)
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
