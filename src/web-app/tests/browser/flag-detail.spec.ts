import { expect, test, type Page } from "@playwright/test"
import { hostedFlagSource, localFlagSource } from "./flag-detail-fixtures"

const flagRoute = "#/workspace/review/flags/flag%2Fretry"

for (const [theme, width] of [["dark", 390], ["light", 1440]] as const) {
  test(theme + " Flag details open from the list and survive a direct reload", async ({ page }) => {
    await page.setViewportSize({ width, height: 900 })
    await page.emulateMedia({ colorScheme: theme, reducedMotion: "reduce" })
    await page.goto("/?mode=flag-detail#/workspace/review/flags")
    await page.getByRole("link", { name: "Details FLG-1", exact: true }).click()
    expect(new URL(page.url()).hash).toBe(flagRoute)
    const detail = page.getByRole("article", { name: "Retry drops the payload" })
    await expect(detail).toBeVisible()
    await expect(detail.getByText(localFlagSource.branch, { exact: true })).toBeVisible()
    await expect(detail.getByText(localFlagSource.commit, { exact: true })).toBeVisible()
    await expect(detail.getByRole("button", { name: localFlagSource.commit, exact: true })).toHaveCount(0)
    await expect(detail.locator("dd").filter({ hasText: /^Repository$/ })).toBeVisible()
    await expect(detail.locator("time")).toHaveAttribute("datetime", "2026-11-12T10:00:00Z")
    await expect(detail.getByText("Retry constructs an empty replacement.")).toBeVisible()
    await expect(detail.getByText("Retry a job with stored input.")).toBeVisible()
    await expect(detail.getByRole("heading", { name: "Queue documentation" })).toBeVisible()
    const decision = page.getByRole("group", { name: "Flag decision" })
    await expect(decision.getByRole("button", { name: "Accept", exact: true })).toBeEnabled()
    await expect(decision.getByRole("button", { name: "Dismiss", exact: true })).toBeEnabled()
    await expect(page.getByRole("dialog")).toHaveCount(0)
    await expect(page.getByRole("button", { name: "Post to PR", exact: true })).toHaveCount(0)
    const surface = await page.locator("#page-content").evaluate(node => {
      const canvas = (element: Element | null) => {
        for (; element; element = element.parentElement) {
          const color = getComputedStyle(element).backgroundColor
          if (color !== "rgba(0, 0, 0, 0)") return color
        }
      }
      return {
        page: canvas(node.querySelector("[data-epic-page-content]")),
        breadcrumb: canvas(node.querySelector("nav[aria-label=breadcrumb]")),
        fits: node.scrollWidth <= node.clientWidth,
      }
    })
    expect(surface.fits).toBe(true)
    expect(surface.page).toBe(theme === "dark" ? "rgb(10, 10, 11)" : "rgb(248, 250, 252)")
    expect(surface.breadcrumb).toBe(theme === "dark" ? "rgb(10, 10, 11)" : "rgb(248, 250, 252)")
    await page.reload()
    await expect(detail.getByRole("heading", { level: 1 })).toBeVisible()
    await page.getByRole("button", { name: "Next flag", exact: true }).click()
    const legacy = page.getByRole("article", { name: "Legacy Flag" })
    await expect(legacy.getByText("Unrecorded", { exact: true })).toHaveCount(2)
    await expect(legacy.locator("time")).toHaveAttribute("datetime", "2026-11-12T10:00:00Z")
    await page.getByRole("link", { name: "Flags", exact: true }).click()
    await expect(page.getByRole("link", { name: "Details FLG-1" })).toBeVisible()
  })
}

for (const [theme, width] of [["light", 320], ["dark", 639], ["light", 1440]] as const) {
  test(`${theme} Flag opens its verified commit through the host at ${width}px`, async ({ page }) => {
    await page.setViewportSize({ width, height: 900 })
    await page.emulateMedia({ colorScheme: theme, reducedMotion: "reduce" })
    await page.goto("/?mode=flag-detail&hostedCommit" + flagRoute)
    const detail = page.getByRole("article", { name: "Retry drops the payload" })
    const trigger = page.getByRole("button", { name: hostedFlagSource.commit, exact: true })

    await trigger.press("Enter")

    await expect(page.getByLabel("Opened link")).toHaveText(hostedFlagSource.commitUrl)
    expect((await trigger.boundingBox())?.height).toBeGreaterThanOrEqual(24)
    const field = detail.locator("dd").filter({ has: trigger })
    expect(await field.evaluate(node => node.scrollWidth <= node.clientWidth)).toBe(true)
  })
}

for (const [theme, width] of [["dark", 390], ["light", 1440]] as const) {
  test(`${theme} Flag evidence with long lines and URLs stays inside the page at ${width}px`, async ({ page }) => {
    await page.setViewportSize({ width, height: 900 })
    await page.emulateMedia({ colorScheme: theme, reducedMotion: "reduce" })
    await page.goto("/?mode=flag-detail&longEvidence" + flagRoute)
    const code = page.getByRole("region", { name: "Scrollable code: docs/retry.md" })
    const output = page.getByRole("article").locator("pre").last()
    await expect(output).toHaveText(/^The retry handler/)

    const scrolls = (node: Element) => node.scrollWidth > node.clientWidth
    expect(await page.locator("#page-content").evaluate(scrolls)).toBe(false)
    expect(await page.locator("html").evaluate(scrolls)).toBe(false)
    expect(await code.evaluate(scrolls)).toBe(true)
    expect(await output.evaluate(scrolls)).toBe(true)
  })
}

test("a blocked Flag commit link offers the retained URL for copying", async ({ page }) => {
  await page.setViewportSize({ width: 320, height: 900 })
  await page.emulateMedia({ colorScheme: "dark", reducedMotion: "reduce" })
  await page.goto("/?mode=flag-detail&hostedCommit&blockedLink" + flagRoute)
  const detail = page.getByRole("article", { name: "Retry drops the payload" })
  const trigger = page.getByRole("button", { name: hostedFlagSource.commit, exact: true })
  const field = detail.locator("dd").filter({ has: trigger })

  await trigger.press("Enter")

  const alert = field.getByRole("alert")
  await expect(alert).toContainText("The host could not open this link.")
  const url = field.getByRole("textbox", { name: "Provider URL" })
  await expect(url).toBeVisible()
  await expect(url).toHaveValue(hostedFlagSource.commitUrl)
  await expect(url).toHaveJSProperty("readOnly", true)
  expect(await field.evaluate(node => node.scrollWidth <= node.clientWidth)).toBe(true)
})

test("a failed direct Flag read can be retried before a decision", async ({ page }) => {
  await page.goto("/?mode=flag-detail&readError" + flagRoute)
  await expect(page.getByRole("alert")).toHaveText("Could not load this Flag.")
  await expect(page.getByRole("article").getByText("Consequence", { exact: true })).toBeVisible()
  await expect(page.getByRole("button", { name: "Accept", exact: true })).toBeDisabled()
  await page.getByRole("button", { name: "Retry loading Flag", exact: true }).click()
  await expect(page.getByRole("button", { name: "Accept", exact: true })).toBeEnabled()
})

test("an uncertain Flag decision blocks new verdicts and reconciles the exact reviewed revision", async ({ page }) => {
  await page.goto("/?mode=flag-detail&decisionLost#/workspace/review/flags")
  const open = page.getByRole("link", { name: "FLG-1", exact: true })
  const accept = page.getByRole("button", { name: "Accept", exact: true })
  const dismiss = page.getByRole("button", { name: "Dismiss", exact: true })
  await open.click()
  await accept.click()
  await expect(accept).toBeDisabled()
  await expect(dismiss).toBeDisabled()
  await expect(page.getByRole("button", { name: "Check decision status", exact: true })).toBeFocused()
  await page.getByRole("link", { name: "Flags", exact: true }).click()
  await open.click()
  await expect(dismiss).toBeDisabled()
  await page.getByRole("button", { name: "Check decision status", exact: true }).click()
  await expect(page.getByText(/Accepted by Reviewer/)).toBeVisible()
  await expect(page.locator("#flag-title")).toBeFocused()
  await expect(page.getByRole("link", { name: "Open accepted Finding", exact: true })).toHaveAttribute("href", "#/workspace/review/findings/finding")
  await expect(accept).toHaveCount(0)
  expect(JSON.parse(await page.getByLabel("Decision requests").textContent() ?? "[]")).toEqual([
    { id: "flag/retry", verdict: "Accepted", expectedRevisionId: "flag-revision" },
    { id: "flag/retry", verdict: "Accepted", expectedRevisionId: "flag-revision" },
  ])
  await page.getByRole("link", { name: "Flags", exact: true }).click()
  await page.getByRole("tab", { name: /^Archive / }).click()
  await expect(open).toBeVisible()
  await open.click()
  await expect(page.getByText(/Accepted by Reviewer/)).toBeVisible()
  await page.getByRole("link", { name: "Open accepted Finding", exact: true }).click()
  await expect(page).toHaveURL(/#\/workspace\/review\/archive\/findings\/finding$/)
  await expect(page.getByRole("link", { name: "Archive", exact: true })).toBeVisible()
})


test("Dismiss names the Flag and asks before it records the verdict", async ({ page }) => {
  await page.goto("/?mode=flag-detail" + flagRoute)
  const dismiss = page.getByRole("button", { name: "Dismiss", exact: true })
  const dialog = page.getByRole("dialog", { name: "Dismiss FLG-1?" })
  const requests = page.getByLabel("Decision requests")
  for (const key of ["Enter", "Escape"]) {
    await dismiss.click()
    await expect(dialog.getByRole("button", { name: "Cancel", exact: true })).toBeFocused()
    await page.keyboard.press(key)
    await expect(dialog).toHaveCount(0)
    await expect(dismiss).toBeFocused()
    expect(await requests.textContent()).toBe("[]")
  }
  await dismiss.click()
  await dialog.getByRole("button", { name: "Dismiss Flag", exact: true }).click()
  await expect(dialog).toHaveCount(0)
  await expect(page.getByText(/Dismissed by Reviewer/)).toBeVisible()
  await expect(dismiss).toHaveCount(0)
  await expect(page.getByRole("heading", { level: 1, name: "Retry drops the payload" })).toBeFocused()
  expect(JSON.parse(await requests.textContent() ?? "")).toEqual([
    { id: "flag/retry", verdict: "Dismissed", expectedRevisionId: "flag-revision" },
  ])
})

test("a lost Dismiss response puts the status check beside its message in the Flag article, below the page header", async ({ page }) => {
  await page.setViewportSize({ width: 320, height: 220 })
  await page.emulateMedia({ reducedMotion: "reduce" })
  await page.goto("/?mode=flag-detail&decisionLost&longEvidence&projectControls" + flagRoute)
  const decision = page.getByRole("group", { name: "Flag decision" })
  const header = page.locator("header").filter({ has: page.getByRole("navigation", { name: "breadcrumb" }) })
  const headerBottom = () => header.evaluate(node => node.getBoundingClientRect().bottom)
  await expect(page.getByRole("button", { name: "Set project default", exact: true })).toBeVisible()
  await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight))
  await decision.getByRole("button", { name: "Dismiss", exact: true }).click()
  await page.getByRole("dialog").getByRole("button", { name: "Dismiss Flag", exact: true }).click()

  // A browser centers what it focuses, which at this size is under the header.
  const article = page.getByRole("article")
  const check = article.getByRole("button", { name: "Check decision status", exact: true })
  await expect(check).toBeFocused()
  await expect(check).toBeInViewport({ ratio: 1 })
  expect((await check.boundingBox())?.y).toBeGreaterThanOrEqual(await headerBottom())
  await expect(article.getByRole("status").filter({ hasText: "Decision unconfirmed." })).toHaveText("Decision unconfirmed. Check its status before choosing another verdict.")
  await expect(article.getByRole("alert")).toHaveText("Decision response lost")
  await expect(decision.getByRole("status")).toHaveCount(0)
  await expect(decision.getByRole("button", { name: "Check decision status", exact: true })).toHaveCount(0)

  // At the end of the page, the sticky header leaves the last evidence in view.
  await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight))
  const sources = await article.locator("section").last().evaluate(node => node.getBoundingClientRect().bottom)
  expect(sources).toBeGreaterThan(await headerBottom() + 16)

  // The settled check moves focus to the Flag title, which also lands below the header.
  await check.click()
  const title = page.locator("#flag-title")
  await expect(title).toBeFocused()
  await expect(title).toBeInViewport({ ratio: 1 })
  expect((await title.boundingBox())?.y).toBeGreaterThanOrEqual(await headerBottom())
})

for (const width of [320, 390, 1440]) {
  test(`the Flag decision stays beside the navigation while the page scrolls at ${width}px`, { tag: "@requirement:epic-shell-browser-workspace-breadcrumb" }, async ({ page }) => {
    await page.setViewportSize({ width, height: 500 })
    await page.emulateMedia({ reducedMotion: "reduce" })
    await page.goto("/?mode=flag-detail&longEvidence#/workspace/review/flags")
    await page.getByRole("link", { name: "Details FLG-1", exact: true }).click()
    const accept = page.getByRole("button", { name: "Accept", exact: true })
    const next = page.getByRole("button", { name: "Next flag", exact: true })
    await expect(accept).toBeEnabled()
    await page.getByRole("heading", { name: "Sources", exact: true }).scrollIntoViewIfNeeded()
    expect(await page.evaluate(() => window.scrollY)).toBeGreaterThan(0)
    await expect(accept).toBeInViewport({ ratio: 1 })
    await expect(next).toBeInViewport({ ratio: 1 })
    expect(await page.locator("html").evaluate(node => node.scrollWidth <= node.clientWidth)).toBe(true)
    const breadcrumb = await page.getByRole("navigation", { name: "breadcrumb" }).boundingBox()
    expect(breadcrumb?.width).toBeGreaterThanOrEqual(144)

    const before = await next.boundingBox()
    await accept.click()
    await expect(accept).toHaveCount(0)
    // Focus moves to the Flag title, which scrolls the page, so only the horizontal place of Next must hold.
    await expect(page.locator("#flag-title")).toBeFocused()
    if (width === 1440) expect((await next.boundingBox())?.x).toBe(before?.x)
    await next.click()
    await expect(page.getByRole("heading", { name: "Legacy Flag", exact: true })).toBeVisible()
    await expect(accept).toBeEnabled()
  })
}

test("Flag navigation stays in the filtered list", async ({ page }) => {
  await page.goto("/?mode=flag-detail#/workspace/review/flags")
  await page.getByPlaceholder("Search findings...").fill("FLG-1")
  await page.getByRole("link", { name: "Details FLG-1", exact: true }).click()
  await expect(page.getByRole("button", { name: "Next flag", exact: true })).toBeDisabled()
  await expect(page.getByRole("navigation", { name: "Flag navigation" })).toHaveText("1 of 1")
})

// A modified click opens the Flag elsewhere and leaves this list in place.
async function openFlagElsewhere(page: Page, name: string, modifier: "Control" | "Shift") {
  const opened = page.context().waitForEvent("page")
  await page.getByRole("link", { name, exact: true }).click({ modifiers: [modifier] })
  await (await opened).close()
  expect(new URL(page.url()).hash).toBe("#/workspace/review/flags")
}

for (const modifier of ["Control", "Shift"] as const) {
  test(`Flag navigation follows the list a Flag opens from after a ${modifier}-click on a Flag ID`, async ({ page }) => {
    await page.goto("/?mode=flag-detail#/workspace/review/flags")
    const search = page.getByPlaceholder("Search findings...")
    await search.fill("FLG-1")
    await expect(page.getByRole("link", { name: "Details FLG-2", exact: true })).toHaveCount(0)
    await openFlagElsewhere(page, "FLG-1", modifier)
    await search.fill("")
    await expect(page.getByRole("link", { name: "Details FLG-2", exact: true })).toBeVisible()
    await page.getByRole("link", { name: "Retry drops the payload", exact: true }).click()
    const navigation = page.getByRole("navigation", { name: "Flag navigation" })
    await expect(navigation).toHaveText("1 of 2")
    await expect(navigation.getByRole("button", { name: "Next flag", exact: true })).toBeEnabled()
  })

  test(`a Flag opened from Archive after a ${modifier}-click on a Flag ID names Archive`, async ({ page }) => {
    await page.goto("/?mode=flag-detail&legacyArchive#/workspace/review/flags")
    await openFlagElsewhere(page, "FLG-1", modifier)
    await page.getByRole("tab", { name: /^Archive / }).click()
    await page.getByRole("link", { name: "Details FLG-2", exact: true }).click()
    await expect(page.getByRole("navigation", { name: "Flag navigation" })).toHaveText("1 of 1")
    await expect(page.getByRole("navigation", { name: "breadcrumb" }).getByRole("link", { name: "Archive", exact: true })).toBeVisible()
  })
}


test("Flag navigation follows the list's grouping order", async ({ page }) => {
  await page.goto("/?mode=flag-detail&groupOrder#/workspace/review/flags")
  const first = page.getByRole("link", { name: "Details FLG-1", exact: true })
  await first.click()
  await page.getByRole("button", { name: "Next flag", exact: true }).click()
  await expect(page.getByRole("heading", { name: "Legacy Flag" })).toBeVisible()
  await page.getByRole("link", { name: "Flags", exact: true }).click()
  await page.getByRole("button", { name: "View", exact: true }).click()
  await page.getByRole("menuitemradio", { name: "None", exact: true }).click()
  await first.click()
  await page.getByRole("button", { name: "Previous flag", exact: true }).click()
  await expect(page.getByRole("heading", { name: "Legacy Flag" })).toBeVisible()
})

test("Archive finds legacy Flags by their retained PR branch", async ({ page }) => {
  await page.goto("/?mode=flag-detail&legacyArchive#/workspace/review/archive")
  await page.getByPlaceholder("Search findings...").fill("pull-request/topic")
  await expect(page.getByRole("row").filter({ hasText: "Legacy Flag" })).toContainText("pull-request/topic")
  await page.getByRole("link", { name: "Details FLG-2", exact: true }).click()
  await expect(page.getByRole("article").getByText("Unrecorded", { exact: true })).toHaveCount(2)
})


test("a verdict keeps the reviewed Flag in its originating navigation order", async ({ page }) => {
  await page.goto("/?mode=flag-detail#/workspace/review/flags")
  await page.getByRole("link", { name: "Details FLG-1", exact: true }).click()
  await page.getByRole("button", { name: "Accept", exact: true }).click()
  await expect(page.getByText(/Accepted by Reviewer/)).toBeVisible()
  const navigation = page.getByRole("navigation", { name: "Flag navigation" })
  await expect(navigation).toHaveText("1 of 2")
  await navigation.getByRole("button", { name: "Next flag", exact: true }).click()
  await expect(page.getByRole("heading", { name: "Legacy Flag", exact: true })).toBeVisible()
  await expect(navigation).toHaveText("2 of 2")
  await navigation.getByRole("button", { name: "Previous flag", exact: true }).click()
  await expect(page.getByText(/Accepted by Reviewer/)).toBeVisible()
  await page.getByRole("link", { name: "Flags", exact: true }).click()
  await expect(page.getByRole("link", { name: "Details FLG-1", exact: true })).toHaveCount(0)
  await expect(page.getByRole("link", { name: "Details FLG-2", exact: true })).toBeVisible()
})
