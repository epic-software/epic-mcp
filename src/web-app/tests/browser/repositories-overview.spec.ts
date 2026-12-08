import { expect } from "@playwright/test"
import { test } from "./fixtures/test"

const overview = "/epic-app.html?view=workspace&reviews&twoWorkspaces&overview"
const section = "@requirement:workspace-repositories-browser-overview"
const linking = "@requirement:workspace-repositories-browser-linking"

test("Repositories opens Overview and Details keeps the chosen worktree", { tag: section }, async ({ page }) => {
  await page.goto(overview)
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("navigation", { name: "Epic pages" }).getByRole("link", { name: "Repositories" }).click()
  await expect(app.getByRole("heading", { name: "Overview", exact: true })).toBeVisible()
  const menu = app.getByRole("navigation", { name: "Repositories", exact: true })
  await expect(menu.getByRole("link")).toHaveText(["Overview", "Pull requests"])
  await expect(menu.getByRole("link", { name: "Overview" })).toHaveAttribute("aria-current", "page")
  const table = app.getByRole("table", { name: "Repository worktrees" })
  await expect(table.getByRole("rowheader", { name: /main/ })).toBeVisible()
  await expect(table.getByText("Example author", { exact: true })).toHaveCount(1)
  await expect(table.getByText("2 uncommitted")).toBeVisible()
  await expect(table.getByText("feature/outside")).toHaveCount(0)
  await table.getByRole("button", { name: "Show 1 more" }).click()
  const outside = table.getByRole("row", { name: /feature\/outside/ })
  await expect(outside.getByRole("button", { name: /Delete/ })).toHaveCount(0)
  await expect(outside.getByRole("link", { name: "Reviews" })).toHaveAttribute("href", "#/workspace/review/checkout/repository/feature%2Foutside")
  await outside.getByRole("link", { name: "Details" }).click()
  await expect(page.locator("html")).toHaveAttribute("data-changes-checkout", /"worktreeId":"worktree-outside"/)
  await expect(app.getByRole("button", { name: "Default branch", exact: true })).toBeVisible()
  await menu.getByRole("link", { name: "Pull requests" }).click()
  await expect(menu.getByRole("link", { name: "Pull requests" })).toHaveAttribute("aria-current", "page")
})

test("Overview stays available without Reviews, a folder or write permission", { tag: [section, linking] }, async ({ page }) => {
  await page.goto(overview + "&noReviews&noFolder&overviewReadOnly")
  const app = page.frameLocator("iframe")
  await app.getByRole("navigation", { name: "Epic pages" }).getByRole("link", { name: "Repositories" }).click()
  await expect(app.getByRole("table", { name: "Repository worktrees" })).toBeVisible()
  await expect(app.getByRole("navigation", { name: "Repositories", exact: true })).toHaveCount(0)
  await expect(app.getByRole("link", { name: "Workspace settings" })).toBeVisible()
  await expect(app.getByRole("button", { name: /Link by URL|Delete repository|New worktree/ })).toHaveCount(0)
  await expect(page.locator("html")).not.toHaveAttribute("data-synchronized")
})

test("Overview reports untracked clones without calling sync on a read-only host", { tag: linking }, async ({ page }) => {
  await page.goto(overview + "&repositoryLifecycle&overviewReadOnly&page=%23%2Fworkspace%2Frepositories")
  const app = page.frameLocator("iframe")
  await expect(app.getByText("Clones waiting to be tracked: discovered.")).toBeVisible()
  await expect(app.getByRole("button", { name: /New worktree|Clone again|Adopt|Link by URL/ })).toHaveCount(0)
  await expect(page.locator("html")).not.toHaveAttribute("data-synchronized")
})

test("Overview syncs clones, tracks clone failures, retries and adopts", { tag: linking }, async ({ page }) => {
  await page.goto(overview + "&repositoryLifecycle&page=%23%2Fworkspace%2Frepositories")
  const app = page.frameLocator("iframe")
  await expect(app.getByRole("heading", { name: "discovered", exact: true })).toBeVisible()
  await app.getByRole("button", { name: "Refresh" }).click()
  await expect(page.locator("html")).toHaveAttribute("data-synchronized", "2")
  await app.getByRole("button", { name: "Link broken", exact: true }).click()
  const dialog = app.getByRole("dialog")
  await dialog.getByRole("button", { name: "Link", exact: true }).click()
  await expect(app.getByRole("status").filter({ hasText: "Linking..." }).first()).toBeVisible()
  await expect(app.getByRole("alert").filter({ hasText: "Git sign-in is required." })).toBeVisible()
  await app.getByRole("button", { name: "Link again broken", exact: true }).click()
  await dialog.getByRole("button", { name: "Link", exact: true }).click()
  await expect(app.getByRole("heading", { name: "broken", exact: true })).toBeVisible()
  await app.getByRole("button", { name: "Link by URL" }).click()
  await dialog.getByLabel("Repository URL").fill("https://github.com/team/other")
  await expect(dialog.getByLabel("Checkout name")).toHaveValue("other")
  await expect(dialog.getByLabel("Short key")).toHaveValue("other")
  await dialog.getByRole("button", { name: "Link", exact: true }).click()
  await expect(page.locator("html")).toHaveAttribute("data-link-repository", /github\.com\/team\/other/)
  await expect(app.getByRole("heading", { name: "other", exact: true })).toBeVisible()
  const missing = app.getByRole("region", { name: "Missing", exact: true })
  await missing.getByRole("button", { name: "Clone again" }).click()
  await expect(missing.getByRole("status")).toContainText("Cloning...")
  await expect(missing.getByRole("button", { name: "Clone again" })).toHaveCount(0)
  const external = app.getByRole("region", { name: "External", exact: true })
  await external.getByRole("button", { name: "Check adoption" }).click()
  await dialog.getByRole("button", { name: "Adopt", exact: true }).click()
  await expect(external.getByText("Managed", { exact: true })).toBeVisible()
})

test("Adoption explains a different origin and offers no confirmation", { tag: linking }, async ({ page }) => {
  await page.goto(overview + "&repositoryLifecycle&adoptionMismatch&page=%23%2Fworkspace%2Frepositories")
  const app = page.frameLocator("iframe")
  const external = app.getByRole("region", { name: "External", exact: true })
  const check = external.getByRole("button", { name: "Check adoption" })
  await check.click()
  const dialog = app.getByRole("dialog", { name: "Check adoption" })
  await expect(dialog.getByRole("status")).toHaveText("The managed clone and the original repository have different Git origins.")
  await expect(dialog.getByRole("button", { name: "Adopt", exact: true })).toHaveCount(0)
  await dialog.getByRole("button", { name: "Close", exact: true }).click()
  await expect(check).toBeFocused()
  await expect(external.getByText("External", { exact: true }).last()).toBeVisible()
})

test("An accepted clone keeps polling after the first catalog read fails", { tag: linking }, async ({ page }) => {
  await page.goto(overview + "&repositoryLifecycle&failFirstCheckoutCatalog&page=%23%2Fworkspace%2Frepositories")
  const app = page.frameLocator("iframe")
  const missing = app.getByRole("region", { name: "Missing", exact: true })
  await missing.getByRole("button", { name: "Clone again" }).click()
  await expect(app.getByRole("alert").filter({ hasText: "Workspace storage is temporarily unavailable." })).toBeVisible()
  await expect(missing.getByText("Cloning...")).toBeVisible()
  await expect(missing.getByRole("button", { name: "New worktree" })).toBeVisible()
})

test("A changed deletion preview needs a fresh confirmation", {
  tag: "@requirement:workspace-repositories-browser-worktree-management",
}, async ({ page }) => {
  await page.goto(overview + "&changedDeletionPreview&page=%23%2Fworkspace%2Frepositories")
  const app = page.frameLocator("iframe")
  await app.getByRole("button", { name: "Delete repository Repository" }).click()
  const dialog = app.getByRole("dialog")
  await dialog.getByRole("button", { name: "Delete", exact: true }).click()
  await expect(dialog.getByText("One unpushed commit")).toBeVisible()
  await dialog.getByRole("button", { name: "Discard and delete" }).click()
  await expect(dialog.getByText("One ignored file")).toBeVisible()
  await expect(app.getByRole("region", { name: "Repository", exact: true, includeHidden: true })).toBeVisible()
  await dialog.getByRole("button", { name: "Discard and delete" }).click()
  await expect(app.getByRole("region", { name: "Repository", exact: true })).toHaveCount(0)
})

test("Worktree and repository deletion preserve the second confirmation", {
  tag: "@requirement:workspace-repositories-browser-worktree-management",
}, async ({ page }) => {
  await page.goto(overview + "&page=%23%2Fworkspace%2Frepositories")
  const app = page.frameLocator("iframe")
  await app.getByRole("button", { name: "New worktree" }).click()
  const dialog = app.getByRole("dialog")
  await dialog.getByLabel("Create a new branch").check()
  await dialog.getByLabel("New branch name").fill("feature/local")
  await dialog.getByRole("button", { name: "Create worktree" }).click()
  await expect(page.locator("html")).toHaveAttribute("data-create-worktree", /"newBranch":"feature\/local","from":"HEAD"/)
  await app.getByRole("button", { name: "Delete worktree feature/local" }).click()
  await dialog.getByRole("button", { name: "Delete", exact: true }).click()
  await expect(dialog.getByText("This worktree has uncommitted changes.")).toBeVisible()
  await dialog.getByRole("button", { name: "Discard and delete" }).click()
  await expect(app.getByText("feature/local", { exact: true })).toHaveCount(0)

  await app.getByRole("button", { name: "Delete repository Repository" }).click()
  await expect(dialog).toContainText("Its findings and Git evidence stay")
  await dialog.getByRole("button", { name: "Delete", exact: true }).click()
  await expect(dialog.getByText("One unpushed commit")).toBeVisible()
  await dialog.getByRole("button", { name: "Discard and delete" }).click()
  await expect(app.getByRole("region", { name: "Repository", exact: true })).toHaveCount(0)
  await expect(app.getByText("These outside worktrees were left on disk.")).toBeVisible()
})

test("Repository deletion lists outside worktrees even when the checkout is clean", {
  tag: "@requirement:workspace-repositories-browser-worktree-management",
}, async ({ page }) => {
  await page.goto(overview + "&outsideOnly&page=%23%2Fworkspace%2Frepositories")
  const app = page.frameLocator("iframe")
  await app.getByRole("button", { name: "Delete repository Repository" }).click()
  const dialog = app.getByRole("dialog")
  await dialog.getByRole("button", { name: "Delete", exact: true }).click()
  await expect(dialog.getByRole("heading", { name: "Delete with outside worktrees?" })).toBeVisible()
  await expect(dialog.getByText("feature/outside", { exact: true })).toBeVisible()
  await expect(dialog.getByRole("button", { name: "Cancel" })).toBeFocused()
  await dialog.getByRole("button", { name: "Continue deletion" }).click()
  await expect(app.getByRole("region", { name: "Repository", exact: true })).toHaveCount(0)
})

test("Pull request detail opens Changes at the created worktree", {
  tag: "@requirement:workspace-repositories-browser-pull-request-worktree",
}, async ({ page }) => {
  await page.goto(overview + "&pullRequestWorktree")
  const app = page.frameLocator("iframe")
  await app.getByRole("button", { name: "Open in worktree" }).click()
  await expect(page.locator("html")).toHaveAttribute("data-pull-request-checkout", /"reference":"number:42"/)
  await expect(page.locator("html")).toHaveAttribute("data-changes-checkout", /"worktreeId":"worktree-pr-42"/)
  await expect(app.getByText("Detached HEAD", { exact: true })).toBeVisible()
})

test("A review worktree can finish while the Reviews detail is hidden", {
  tag: "@requirement:workspace-repositories-browser-pull-request-worktree",
}, async ({ page }) => {
  await page.goto(overview + "&pullRequestWorktree&holdPullRequestCheckout&views=workspace,index")
  const app = page.frameLocator("iframe")
  const host = page.locator("html")
  await app.getByRole("button", { name: "Open in worktree" }).click()
  await expect(host).toHaveAttribute("data-pull-request-checkout", /number:42/)
  const modules = app.getByRole("combobox", { name: "Epic module" })
  await modules.selectOption("index")
  await expect(modules).toHaveValue("index")
  await page.evaluate(() => document.dispatchEvent(new Event("release-pull-request-checkout")))
  await expect(host).toHaveAttribute("data-pull-request-settled", "true")
  await expect(modules).toHaveValue("index")
  await expect(host).not.toHaveAttribute("data-changes-checkout")
  await modules.selectOption("workspace")
  await expect(app.getByRole("button", { name: "Open in worktree" })).toBeEnabled()
})
