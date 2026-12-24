import { expect, test, type Page } from "@playwright/test"

// The shared view of the workspace findings on the in-memory gateway, without a widget shell, a host or a bridge.
const address = (...options: string[]) => "/reviews-view.html?" + options.join("&")
const refund = /Cancelling a dispatched order/

function calls(page: Page, operation: string) {
  return page.evaluate(wanted => window.reviewsView.gateway.calls.filter(call => call.operation === wanted).map(call => call.request), operation)
}

/** Lets the next call fail. A member says what the failure is about. */
function fail(page: Page, operation: "findings" | "finding" | "excerpt", message: string, member?: string) {
  return page.evaluate(([operation, message, member]) => {
    const { gateway, GatewayError } = window.reviewsView
    gateway.failNext(operation, new GatewayError("rejected", message, { member }))
  }, [operation, message, member] as const)
}

test("the findings of a workspace come page by page, and one opens with its history and its code", async ({ page }) => {
  await page.goto(address())
  await expect(page.getByText("2 findings shown", { exact: true })).toBeVisible()
  await expect(page.getByRole("button", { name: refund })).toContainText("In Progress")
  await page.getByRole("button", { name: "Load more findings" }).click()
  await expect(page.getByText("3 findings shown", { exact: true })).toBeVisible()
  await expect(page.getByRole("button", { name: "Load more findings" })).toHaveCount(0)
  await expect(page.getByRole("button", { name: /An expired session/ })).toContainText("Workspace member")

  const opener = page.getByRole("button", { name: refund })
  await opener.click()
  const sheet = page.getByRole("dialog", { name: "Workspace Finding" })
  await expect(sheet.getByRole("status")).toContainText("Shared in Orders")
  await expect(sheet.locator(".local-code [data-selected=true]")).toContainText("order.Paid")
  const history = sheet.getByRole("list", { name: "Workspace history" }).getByRole("listitem")
  await expect(history).toHaveCount(2)
  await sheet.getByRole("button", { name: "Load older history" }).click()
  await expect(history).toHaveCount(3)
  await expect(history.first()).toContainText("A. Reviewer")
  await expect(sheet.getByRole("button", { name: "Load older history" })).toHaveCount(0)
  await page.keyboard.press("Escape")
  await expect(opener).toBeFocused()
  expect((await calls(page, "finding")).map(call => (call as { before?: number }).before)).toEqual([undefined, 2])
})

test("a shell without a checkout and without the identity of the author says so", async ({ page }) => {
  await page.goto(address("elsewhere", "repository=orders-api"))
  await expect(page.getByText("The code was not read here.")).toBeVisible()
  await page.getByRole("button", { name: refund }).click()
  const sheet = page.getByRole("dialog")
  await expect(sheet.getByText("The code was not read here.")).toBeVisible()
  await expect(sheet.getByText("Open Epic on a PC with the checkout to see the code.")).toBeVisible()
  await expect(sheet.locator("dt")).toHaveText(["Repository", "Source", "Branch", "HEAD", "Investigator", "Initiated by"])
  await expect(sheet.locator("dd").first()).toHaveText("orders-api")
  await expect(sheet.locator("dd").last()).toHaveText("Workspace member")
  await expect(sheet.getByText("All fields sent to Epic")).toHaveCount(0)
  expect(await calls(page, "excerpt")).toEqual([])
})

test("a repository without a name is not shown", async ({ page }) => {
  await page.goto(address("elsewhere"))
  await page.getByRole("button", { name: refund }).click()
  await expect(page.getByRole("dialog").locator("dt").first()).toHaveText("Source")
})

test("a title and an impact are text, whatever they hold", async ({ page }) => {
  await page.goto(address("text"))
  await page.getByRole("button", { name: /\*\*bold\*\*/ }).first().click()
  const sheet = page.getByRole("dialog")
  await expect(sheet.locator("h3").first()).toHaveText("<img src=x onerror=alert(1)> **bold** [link](https://example.com)")
  await expect(sheet.locator(".finding-summary p")).toHaveText("# Impact\n<b>none</b>")
  await expect(page.locator("img, .reviews-live a, .reviews-drawer a, .reviews-drawer .finding-summary b")).toHaveCount(0)
})

test("a page that is refused keeps the list, and Refresh starts again", async ({ page }) => {
  await page.goto(address())
  await expect(page.getByText("2 findings shown", { exact: true })).toBeVisible()
  await fail(page, "findings", "The cursor is malformed.")
  await page.getByRole("button", { name: "Load more findings" }).click()
  await expect(page.getByRole("alert")).toHaveText("The cursor is malformed.")
  await expect(page.getByText("2 findings shown", { exact: true })).toBeVisible()
  await page.getByRole("button", { name: "Refresh" }).click()
  await expect(page.getByRole("alert")).toHaveCount(0)
  expect((await calls(page, "findings")).at(-1)).not.toHaveProperty("cursor")
})

test("a reader who became another one gets a new first page", async ({ page }) => {
  await page.goto(address())
  await page.getByRole("button", { name: "Load more findings" }).click()
  await expect(page.getByText("3 findings shown", { exact: true })).toBeVisible()
  await fail(page, "finding", "The connected account changed.", "account")
  await page.getByRole("button", { name: refund }).click()
  await expect(page.getByText("2 findings shown", { exact: true })).toBeVisible()
  await expect(page.getByRole("dialog")).toHaveCount(0)
})

test("code that cannot be read leaves the finding readable", async ({ page }) => {
  await page.goto(address())
  await expect(page.getByText("2 findings shown", { exact: true })).toBeVisible()
  await fail(page, "excerpt", "The checkout is gone.")
  await page.getByRole("button", { name: refund }).click()
  await expect(page.getByRole("dialog").getByText("Code unavailable on this PC at the reviewed commit.")).toBeVisible()
  await expect(page.getByRole("alert")).toHaveCount(0)
})

test("a workspace without findings says so, and a shell that serves none asks for none", async ({ page }) => {
  await page.goto(address("empty"))
  await expect(page.getByText("No Findings have been promoted to this workspace.")).toBeVisible()
  await page.goto(address("absent"))
  await expect(page.getByText("Findings are kept elsewhere.")).toBeVisible()
  await expect(page.getByRole("button", { name: "Refresh" })).toHaveCount(0)
  expect(await calls(page, "findings")).toEqual([])
})
