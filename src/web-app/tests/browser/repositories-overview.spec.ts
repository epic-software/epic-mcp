import { expect, type FrameLocator, type Page } from "@playwright/test"
import type { WorktreeGit } from "./fixtures/repository-overview"
import { test } from "./fixtures/test"
import { moduleTitle, switchModule } from "./fixtures/modules"

const overview = "/epic-app.html?view=workspace&reviews&twoWorkspaces&overview"
const section = "@requirement:workspace-repositories-browser-overview"
const linking = "@requirement:workspace-repositories-browser-linking"

test("Repositories opens Overview and Details keeps the chosen worktree", { tag: section }, async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 })
  await page.goto(overview)
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("navigation", { name: "Epic pages" }).getByRole("link", { name: "Repositories" }).click()
  await expect(app.getByRole("heading", { name: "Overview", exact: true })).toBeVisible()
  const menu = app.getByRole("navigation", { name: "Repositories", exact: true })
  await expect(menu.getByRole("link")).toHaveText(["Overview", "Pull requests"])
  await expect(menu.getByRole("link", { name: "Overview" })).toHaveAttribute("aria-current", "page")
  const breadcrumb = app.getByRole("navigation", { name: "breadcrumb", exact: true })
  const repository = app.getByRole("region", { name: "Repository", exact: true })
  const worktrees = repository.getByRole("list", { name: "Repository worktrees" })
  const main = worktrees.getByRole("listitem").filter({ hasText: "Main checkout" })
  await expect(main.getByText("main", { exact: true })).toBeVisible()
  for (const detail of ["Uncommitted", "Changed files", "3", "Lines", "+5", "-2", "Commits", "1", "2"]) {
    await expect(main.getByText(detail, { exact: true })).toBeVisible()
  }
  await expect(main).toContainText("Example author")
  await expect(main.getByRole("button", { name: /Delete repository/ })).toHaveCount(0)
  await expect(repository.getByRole("button", { name: "Delete repository Repository" })).toBeVisible()
  await expect(main.locator("time")).toHaveAttribute("datetime", "2026-12-07T10:00:00.000Z")
  await expect(worktrees.getByText("feature/outside")).toHaveCount(0)
  await expect(page.locator("html")).toHaveAttribute("data-include-outside", "false")
  await repository.getByRole("button", { name: "Show 1 more" }).click()
  await expect(page.locator("html")).toHaveAttribute("data-include-outside", "true")
  const outside = worktrees.getByRole("listitem").filter({ hasText: "feature/outside" })
  await expect(outside.getByRole("button", { name: /Delete/ })).toHaveCount(0)
  const reviews = outside.getByRole("link", { name: "Reviews" })
  const details = outside.getByRole("link", { name: "Details" })
  await expect(reviews.locator("svg")).toHaveAttribute("aria-hidden", "true")
  await expect(reviews).toHaveAttribute("href", "#/workspace/review/checkout/repository/feature%2Foutside")
  await expect(details.locator("svg")).toHaveAttribute("aria-hidden", "true")
  const mainDetails = await main.getByRole("link", { name: "Details" }).boundingBox()
  const outsideDetails = await details.boundingBox()
  expect(mainDetails?.x).toBe(outsideDetails?.x)
  await breadcrumb.getByRole("button", { name: "Collapse sidebar" }).click()
  await expect(menu).toBeHidden()
  await details.click()
  await expect(page.locator("html")).toHaveAttribute("data-changes-checkout", /"worktreeId":"worktree-outside"/)
  await expect(app.getByRole("button", { name: "Default branch", exact: true })).toHaveAttribute("aria-pressed", "true")
  await breadcrumb.getByRole("button", { name: "Expand sidebar" }).click()
  await menu.getByRole("link", { name: "Pull requests" }).click()
  await expect(menu.getByRole("link", { name: "Pull requests" })).toHaveAttribute("aria-current", "page")
})

test("A worktree row opens its page, which sums up the worktree and opens on what it holds", { tag: section }, async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 900 })
  await page.goto(overview + "&page=%23%2Fworkspace%2Frepositories")
  const app = page.frameLocator("iframe[title=Epic]")
  const worktrees = app.getByRole("list", { name: "Repository worktrees" })
  const main = worktrees.getByRole("listitem").filter({ hasText: "Main checkout" })
  const branch = main.getByRole("link", { name: "main", exact: true })
  await expect(branch).toHaveAttribute("href", "#/workspace/repositories/repository/worktrees/worktree-main")
  // The branch link covers the row: a click on the metadata lands on it, a click on an action does not.
  await main.getByText("Example author").click({ force: true })
  const summary = app.getByRole("region", { name: "Worktree", exact: true })
  await expect(summary.getByRole("heading", { name: "main", exact: true })).toBeVisible()
  await expect(summary.getByText("Main checkout", { exact: true })).toBeVisible()
  await expect(summary.locator("code").first()).toHaveText("12345678")
  await expect(summary.getByText("Show what each worktree holds", { exact: true })).toBeVisible()
  const statistics = summary.getByLabel("Worktree statistics", { exact: true })
  for (const detail of ["Default branch", "origin/main", "Commits", "Changed files", "Lines", "+5", "-2", "Uncommitted", "Last commit"]) {
    await expect(statistics.getByText(detail, { exact: true })).toBeVisible()
  }
  await expect(statistics).toContainText("Example author")
  await expect(app.getByRole("button", { name: "Working tree", exact: true })).toHaveAttribute("aria-pressed", "true")
  await expect(app.getByRole("button", { name: /^Unstaged/ })).toContainText("2")
  await expect(app.getByLabel("Changed files", { exact: true })).toContainText("README.md")
  // The summary names the branch, so the comparison row leaves it out.
  await expect(app.getByText("main", { exact: true })).toHaveCount(1)

  // A clean worktree opens on Default branch, and a later choice of Working tree sticks after a refresh.
  await backToOverview(app)
  const outside = worktrees.getByRole("listitem").filter({ hasText: "feature/outside" })
  await outside.getByRole("link", { name: "feature/outside", exact: true }).focus()
  await page.keyboard.press("Enter")
  await expect(app.getByRole("region", { name: "Worktree", exact: true }).getByText("Outside workspace", { exact: true })).toBeVisible()
  await expect(app.getByRole("button", { name: "Default branch", exact: true })).toHaveAttribute("aria-pressed", "true")
  await app.getByRole("button", { name: "Working tree", exact: true }).click()
  await app.getByRole("button", { name: "Refresh", exact: true }).click()
  await expect(app.getByRole("button", { name: "Working tree", exact: true })).toHaveAttribute("aria-pressed", "true")
  await expect(app.getByText("No changes in this view.")).toBeVisible()

  // An action in the row keeps its own destination.
  await backToOverview(app)
  await outside.getByRole("link", { name: "Reviews" }).click()
  await expect(app.getByRole("region", { name: "Worktree", exact: true })).toHaveCount(0)
})

test("A comparison chosen before the first read of a worktree stays chosen", { tag: section }, async ({ page }) => {
  await page.goto(overview + "&failWorktreeChanges&page=%23%2Fworkspace%2Frepositories")
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("button", { name: "Show 1 more" }).click()
  await app.getByRole("link", { name: "feature/outside", exact: true }).click()
  await expect(app.getByRole("alert")).toHaveText("Git is busy in this worktree. Try again.")
  await app.getByRole("button", { name: "Previous commit", exact: true }).click()
  await git(page, { failChanges: false })
  await app.getByRole("button", { name: "Working tree", exact: true }).click()
  await expect(app.getByText("No changes in this view.")).toBeVisible()
  await expect(app.getByRole("button", { name: "Working tree", exact: true })).toHaveAttribute("aria-pressed", "true")
})

test("A worktree row leaves no blank space that ignores a click", { tag: section }, async ({ page }) => {
  const app = page.frameLocator("iframe[title=Epic]")
  for (const width of [1280, 375]) {
    await page.setViewportSize({ width, height: 900 })
    await page.goto(overview + "&page=%23%2Fworkspace%2Frepositories")
    await app.getByRole("button", { name: "Show 1 more" }).click()
    for (const row of await app.getByRole("list", { name: "Repository worktrees" }).getByRole("listitem").all()) {
      // Neither row can be deleted, so the place of Delete is blank.
      await expect(row.getByRole("button")).toHaveCount(0)
      await row.scrollIntoViewIfNeeded()
      expect(await row.evaluate(node => {
        const box = node.getBoundingClientRect()
        const ignored: string[] = []
        // The card's rounded corners cut the first pixels off the row.
        for (let x = box.left + 6; x < box.right - 6; x += 4) for (let y = box.top + 6; y < box.bottom - 6; y += 4) {
          if (!document.elementFromPoint(x, y)?.closest("a, button")) ignored.push(`${Math.round(x)},${Math.round(y)}`)
        }
        return ignored
      })).toEqual([])
    }
    const actions = app.getByRole("listitem").filter({ hasText: "feature/outside" }).getByRole("group", { name: "Worktree actions" })
    const box = await actions.boundingBox()
    if (!box) throw new Error("The worktree actions must be visible.")
    await actions.click({ position: { x: box.width - 16, y: box.height / 2 }, force: true })
    await expect(app.getByRole("region", { name: "Worktree", exact: true })).toBeVisible()
  }
})

test("A worktree page never shows one head with the statistics of another", { tag: section }, async ({ page }) => {
  await page.goto(overview + "&page=%23%2Fworkspace%2Frepositories")
  const app = page.frameLocator("iframe[title=Epic]")
  const summary = app.getByRole("region", { name: "Worktree", exact: true })
  const statistics = summary.getByLabel("Worktree statistics", { exact: true })
  const refresh = app.getByRole("button", { name: "Refresh", exact: true })
  await app.getByRole("button", { name: "Show 1 more" }).click()
  await app.getByRole("link", { name: "feature/outside", exact: true }).click()
  await expect(summary).toContainText("Show what each worktree holds")
  await expect(statistics).toContainText("Commits1")

  // The branch and head move, and the refresh cannot read them: the statistics are new, so the old head goes.
  await git(page, { failChanges: true, headCommit: "abcdef1234", row: { branch: "feature/next", commitsAhead: 7 } })
  await refresh.click()
  await expect(app.getByRole("alert")).toHaveText("Git is busy in this worktree. Try again.")
  await expect(statistics).toContainText("Commits7")
  await expect(summary.getByRole("heading")).toHaveText("feature/next")
  await expect(summary).not.toContainText("12345678")
  await expect(summary).not.toContainText("Show what each worktree holds")
  await git(page, { failChanges: false })
  await refresh.click()
  await expect(summary).toContainText("abcdef12")
  await expect(summary).toContainText("Move the head")

  // Another comparison finds a newer head: the statistics of the old one go, and are read again.
  await git(page, { headCommit: "fedcba0987", row: { branch: "feature/last", commitsAhead: 9 }, hold: "repository_worktrees_list" })
  await app.getByRole("button", { name: "Previous commit", exact: true }).click()
  await expect(summary).toContainText("fedcba09")
  await expect(statistics).toHaveCount(0)
  await git(page, { hold: undefined })
  await expect(statistics).toContainText("Commits9")

  // While a refresh still reads the head, the summary keeps the old head and its own statistics.
  const host = page.locator("html")
  const reads = await host.getAttribute("data-worktree-reads") ?? ""
  await git(page, { headCommit: "0123456789", row: { branch: "feature/end", commitsAhead: 11 }, hold: "repository_changes_list" })
  await refresh.click()
  await expect(host).toHaveAttribute("data-held", '"repository_changes_list"')
  await expect(host).toHaveAttribute("data-worktree-reads", reads)
  await expect(summary).toContainText("fedcba09")
  await expect(statistics).toContainText("Commits9")
  await git(page, { hold: undefined })
  await expect(summary).toContainText("01234567")
  await expect(statistics).toContainText("Commits11")
})

test("A clean worktree without a branch to compare with opens on Working tree", { tag: section }, async ({ page }) => {
  await page.goto(overview + "&page=%23%2Fworkspace%2Frepositories")
  const app = page.frameLocator("iframe[title=Epic]")
  const workingTree = app.getByRole("button", { name: "Working tree", exact: true })
  const defaultBranch = app.getByRole("button", { name: "Default branch", exact: true })
  const outside = app.getByRole("link", { name: "feature/outside", exact: true })
  await app.getByRole("button", { name: "Show 1 more" }).click()
  await git(page, { headCommit: null })
  await outside.click()
  await expect(app.getByText("No changes in this view.")).toBeVisible()
  await expect(app.getByRole("region", { name: "Worktree", exact: true })).toContainText("No commits yet")
  await expect(workingTree).toHaveAttribute("aria-pressed", "true")
  await expect(page.locator("html")).not.toHaveAttribute("data-comparisons", /againstMain/)

  // Without a default branch only the comparison itself can tell, so the page comes back from it.
  await backToOverview(app)
  await git(page, { headCommit: "1234567890", defaultBranch: false })
  await outside.click()
  await expect(page.locator("html")).toHaveAttribute("data-comparisons", /againstMain/)
  await expect(app.getByText("No changes in this view.")).toBeVisible()
  await expect(workingTree).toHaveAttribute("aria-pressed", "true")

  // The person's own choice stays, with its error, also after a refresh.
  await defaultBranch.click()
  await expect(app.getByRole("alert")).toContainText("No locally known default branch is available.")
  await app.getByRole("button", { name: "Refresh", exact: true }).click()
  await expect(app.getByRole("alert")).toContainText("No locally known default branch is available.")
  await expect(defaultBranch).toHaveAttribute("aria-pressed", "true")
})

/** Changes what Git reports for the outside worktree from the next read on. */
async function git(page: Page, detail: Partial<WorktreeGit>) {
  await page.evaluate(detail => { document.dispatchEvent(new CustomEvent("worktree-git", { detail })) }, detail)
}

async function backToOverview(app: FrameLocator) {
  await app.getByRole("navigation", { name: "breadcrumb", exact: true }).getByRole("link", { name: "Repositories" }).click()
  await app.getByRole("button", { name: "Show 1 more" }).click()
}

test("Overview stays available without Reviews, a folder or write permission", { tag: [section, linking] }, async ({ page }) => {
  await page.goto(overview + "&noReviews&noFolder&overviewReadOnly")
  const app = page.frameLocator("iframe")
  await app.getByRole("navigation", { name: "Epic pages" }).getByRole("link", { name: "Repositories" }).click()
  await expect(app.getByRole("list", { name: "Repository worktrees" })).toBeVisible()
  await expect(app.getByRole("navigation", { name: "Repositories", exact: true })).toHaveCount(0)
  await expect(app.getByRole("navigation", { name: "breadcrumb", exact: true })
    .getByRole("button", { name: /sidebar/ })).toHaveCount(0)
  await expect(app.getByRole("link", { name: "Workspace settings" })).toBeVisible()
  await expect(app.getByRole("button", { name: /Link by URL|Delete repository|New worktree/ })).toHaveCount(0)
  await expect(page.locator("html")).not.toHaveAttribute("data-synchronized")
})

test("an underlined link reacts to the pointer", { tag: "@requirement:epic-shell-browser-link-hover" }, async ({ page }) => {
  await page.goto(overview + "&noFolder")
  const app = page.frameLocator("iframe")
  await app.getByRole("navigation", { name: "Epic pages" }).getByRole("link", { name: "Repositories" }).click()
  const settings = app.getByRole("link", { name: "Workspace settings" })
  await expect(settings).toHaveCSS("text-decoration-thickness", "auto")
  await settings.hover()
  await expect(settings).toHaveCSS("text-decoration-thickness", "2px")
})

test("Overview lists keep long names and actions within a narrow screen", { tag: [section, linking] }, async ({ page }) => {
  await page.setViewportSize({ width: 375, height: 812 })
  await page.goto(overview + "&longOverviewNames&page=%23%2Fworkspace%2Frepositories")
  const app = page.frameLocator("iframe[title=Epic]")
  const worktrees = app.getByRole("list", { name: "Repository worktrees" })
  const candidates = app.getByRole("list", { name: "Remote repositories" })
  await expect(worktrees.getByText(/^feature\/workspace-provider-integration/)).toBeVisible()
  await expect(worktrees.getByRole("link", { name: "Details" })).toBeVisible()
  await expect(candidates.getByRole("button", { name: /^Link epic-workspace-provider-integration/ })).toBeVisible()
  await expect(candidates.getByText("GitHub / team", { exact: true })).toBeVisible()
  for (const list of [worktrees, candidates]) {
    await expect.poll(() => list.evaluate(node => node.scrollWidth - node.clientWidth)).toBeLessThanOrEqual(1)
  }
})

test("Overview lays out each row for the pane beside the expanded sidebar", { tag: section }, async ({ page }) => {
  await page.setViewportSize({ width: 656, height: 900 })
  await page.goto(overview + "&page=%23%2Fworkspace%2Frepositories")
  const app = page.frameLocator("iframe[title=Epic]")
  await expect(app.getByRole("button", { name: "Collapse sidebar" })).toBeVisible()
  const main = app.getByRole("list", { name: "Repository worktrees" }).getByRole("listitem").first()
  const metrics = await main.locator("dl").boundingBox()
  const actions = await main.getByRole("group", { name: "Worktree actions" }).boundingBox()
  if (!metrics || !actions) throw new Error("The worktree metrics and actions must be visible.")
  expect(actions.y).toBeGreaterThanOrEqual(metrics.y + metrics.height)
  expect((await main.boundingBox())!.height).toBeLessThan(160)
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

test("A custom Link retry stays with its provider candidate", { tag: linking }, async ({ page }) => {
  await page.goto(overview + "&sameNameCandidates&repositoryLifecycle&page=%23%2Fworkspace%2Frepositories")
  const app = page.frameLocator("iframe")
  const candidates = app.getByRole("list", { name: "Remote repositories" })
  const first = candidates.getByRole("listitem").filter({ hasText: "GitHub / team" })
  const other = candidates.getByRole("listitem").filter({ hasText: "GitHub / another" })
  await first.getByRole("button", { name: "Link broken" }).click()
  const dialog = app.getByRole("dialog", { name: "Link repository" })
  await dialog.getByLabel("Checkout name").fill("custom-checkout")
  await dialog.getByRole("button", { name: "Link", exact: true }).click()
  await expect(other.getByRole("button", { name: "Link broken" })).toBeVisible()
  await first.getByRole("button", { name: "Link again broken" }).click()
  await expect(dialog.getByLabel("Checkout name")).toHaveValue("custom-checkout")
  await dialog.getByRole("button", { name: "Link", exact: true }).click()
  await expect(app.getByRole("heading", { name: "custom-checkout", exact: true })).toBeVisible()
  await app.getByRole("link", { name: "Changes", exact: true }).first().click()
  await app.getByRole("combobox", { name: "Repository" }).click()
  await expect(app.getByRole("option", { name: "custom-checkout", exact: true })).toBeVisible()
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

test("Overview can remove a missing outside worktree entry after confirmation", {
  tag: "@requirement:workspace-repositories-browser-worktree-management",
}, async ({ page }) => {
  await page.goto(overview + "&missingOutsideWorktree&lockedMissingWorktree&changedMissingPreview&page=%23%2Fworkspace%2Frepositories")
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("button", { name: "Show 3 more" }).click()
  const worktrees = app.getByRole("list", { name: "Repository worktrees" })
  const stale = worktrees.getByRole("listitem").filter({ hasText: "Detached HEAD" })
  const locked = worktrees.getByRole("listitem").filter({ hasText: "feature/locked" })
  await expect(locked.getByText("Git has locked this worktree registration.")).toBeVisible()
  await expect(locked.getByRole("button", { name: /Remove/ })).toHaveCount(0)
  await expect(stale.getByText("Missing", { exact: true })).toBeVisible()
  await expect(stale.getByText("Worktree statistics are unavailable.")).toHaveCount(1)
  const remove = stale.getByRole("button", { name: "Remove worktree entry Detached HEAD" })
  await expect(remove.locator("svg")).toHaveAttribute("aria-hidden", "true")
  await remove.focus()
  await expect(app.getByRole("tooltip", { name: "Remove worktree entry Detached HEAD" })).toBeVisible()
  await remove.press("Enter")
  const dialog = app.getByRole("dialog")
  await expect(dialog.getByText("The Git registration can still hold staged changes or local commit history.")).toBeVisible()
  await expect(dialog).toHaveAccessibleDescription(/Removing the entry discards staged changes\. If the folder comes back, it will no longer open as a Git worktree\./)
  await expect(dialog.getByRole("button", { name: "Cancel" })).toBeFocused()
  await dialog.getByRole("button", { name: "Remove entry", exact: true }).press("Enter")
  await expect(dialog.getByRole("heading", { name: "Review updated worktree entry" })).toBeVisible()
  await expect(dialog.getByRole("alert")).toContainText("Git metadata changed")
  await expect(app.getByRole("heading", { name: "Detached HEAD", exact: true, includeHidden: true })).toBeVisible()
  await expect(dialog.getByRole("button", { name: "Cancel" })).toBeFocused()
  await dialog.getByRole("button", { name: "Remove entry", exact: true }).press("Enter")
  await expect(stale).toHaveCount(0)
  await expect(app.getByRole("heading", { name: "Repository", exact: true })).toBeFocused()
  await expect(worktrees.getByText("feature/outside", { exact: true })).toBeVisible()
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
  await expect(app.getByRole("navigation", { name: "breadcrumb", exact: true })
    .getByRole("button", { name: /sidebar/ })).toHaveCount(0)
  await expect(app.getByRole("navigation", { name: "Repositories", exact: true })).toHaveCount(0)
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
  await switchModule(app, "index")
  await expect(moduleTitle(app)).toHaveAccessibleName("Epic Index")
  await page.evaluate(() => document.dispatchEvent(new Event("release-pull-request-checkout")))
  await expect(host).toHaveAttribute("data-pull-request-settled", "true")
  await expect(moduleTitle(app)).toHaveAccessibleName("Epic Index")
  await expect(host).not.toHaveAttribute("data-changes-checkout")
  await switchModule(app, "workspace")
  await expect(app.getByRole("button", { name: "Open in worktree" })).toBeEnabled()
})
