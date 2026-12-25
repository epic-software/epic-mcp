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

/** Keeps the answer of the next read of a finding back until `release`. */
function hold(page: Page) {
  return page.evaluate(() => {
    const { gateway } = window.reviewsView
    const read = gateway.finding
    const held = new Promise<void>(resolve => { window.reviewsView.release = resolve })
    gateway.finding = async (...args) => {
      gateway.finding = read
      await held
      return read(...args)
    }
  })
}
function release(page: Page) {
  return page.evaluate(() => window.reviewsView.release?.())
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
  // The author of the oldest loaded entry is not the person who began the finding, so nobody is named until the first entry is here.
  await expect(sheet.getByText("Initiated by")).toHaveCount(0)
  await sheet.getByRole("button", { name: "Load older history" }).click()
  await expect(history).toHaveCount(3)
  await expect(history.first()).toContainText("A. Reviewer")
  await expect(sheet.locator("dl > div").filter({ hasText: "Initiated by" }).locator("dd")).toHaveText("A. Reviewer")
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
  await expect(sheet.locator("dt")).toHaveText(["Repository", "Source", "Branch", "HEAD", "Investigator"])
  await expect(sheet.locator("dd").first()).toHaveText("orders-api")
  await expect(sheet.getByText("All fields sent to Epic")).toHaveCount(0)
  expect(await calls(page, "excerpt")).toEqual([])
})

test("a finding whose first entry names nobody was initiated by a workspace member", async ({ page }) => {
  await page.goto(address())
  await page.getByRole("button", { name: "Load more findings" }).click()
  await page.getByRole("button", { name: /An expired session/ }).click()
  await expect(page.getByRole("dialog").locator("dl > div").last()).toHaveText("Initiated byWorkspace member")
})

test("a shell with addresses opens the finding of its address, and Back and Forward follow it", async ({ page }) => {
  await page.goto(address("addressed"))
  const sheet = page.getByRole("dialog", { name: "Workspace Finding" })
  await page.getByRole("button", { name: refund }).click()
  await expect(sheet).toBeVisible()
  const opened = page.url()
  expect(new URL(opened).searchParams.get("finding")).toMatch(/^[^/]+\/[^/]+$/)
  await page.goBack()
  await expect(sheet).toHaveCount(0)
  await page.goForward()
  await expect(sheet.getByRole("heading", { name: refund })).toBeVisible()
  await page.keyboard.press("Escape")
  await expect(sheet).toHaveCount(0)
  expect(new URL(page.url()).searchParams.has("finding")).toBe(false)

  await page.goto(opened)
  await expect(sheet.getByRole("heading", { name: refund })).toBeVisible()
  await expect(page.getByText("2 findings shown", { exact: true })).toBeAttached()
  expect(await calls(page, "finding")).toHaveLength(1)
  await sheet.getByRole("button", { name: "Workspace findings" }).click()
  await expect(sheet).toHaveCount(0)
  await expect(page.getByRole("button", { name: refund })).toBeVisible()
})

test("an address of a finding that is not there keeps the list and says so until the address changes", async ({ page }) => {
  await page.goto(address("addressed", "finding=no/where"))
  await expect(page.getByRole("alert")).toHaveText("The finding is unavailable.")
  await expect(page.getByText("2 findings shown", { exact: true })).toBeVisible()
  await expect(page.getByRole("dialog")).toHaveCount(0)
  await page.getByRole("button", { name: "Refresh" }).click()
  await expect.poll(async () => (await calls(page, "finding")).length).toBe(2)
  await expect(page.getByRole("alert")).toHaveText("The finding is unavailable.")
  await page.getByRole("button", { name: refund }).click()
  await expect(page.getByRole("dialog", { name: "Workspace Finding" })).toBeVisible()
  await expect(page.getByRole("alert")).toHaveCount(0)
})

for (const option of ["", "addressed"]) {
  test("a finding that failed to open opens at the next click" + (option && " in a shell with addresses"), async ({ page }) => {
    await page.goto(address(option))
    await expect(page.getByText("2 findings shown", { exact: true })).toBeVisible()
    await fail(page, "finding", "The connection was lost.")
    await page.getByRole("button", { name: refund }).click()
    await expect(page.getByRole("alert")).toHaveText("The connection was lost.")
    await expect(page.getByRole("dialog")).toHaveCount(0)
    await page.getByRole("button", { name: refund }).click()
    await expect(page.getByRole("dialog", { name: "Workspace Finding" })).toBeVisible()
    await expect(page.getByRole("alert")).toHaveCount(0)
  })
}

for (const option of ["", "addressed"]) {
  const shell = option && " in a shell with addresses"

  test("the row keeps the focus while its finding is read, and has it when the sheet closes" + shell, async ({ page }) => {
    await page.goto(address(option))
    const row = page.getByRole("button", { name: refund })
    await expect(page.getByText("2 findings shown", { exact: true })).toBeVisible()
    await hold(page)
    await row.focus()
    await page.keyboard.press("Enter")
    await expect(row).toBeDisabled()
    await expect(row).toBeFocused()
    // A second Enter during the read asks for nothing.
    await page.keyboard.press("Enter")
    await release(page)
    const sheet = page.getByRole("dialog", { name: "Workspace Finding" })
    await expect(sheet).toBeVisible()
    await page.keyboard.press("Escape")
    await expect(sheet).toHaveCount(0)
    await expect(row).toBeFocused()
    await expect(row).toBeEnabled()
    expect(await calls(page, "finding")).toHaveLength(1)
  })

  test("the row has the focus after its finding could not be read" + shell, async ({ page }) => {
    await page.goto(address(option))
    const row = page.getByRole("button", { name: refund })
    await expect(page.getByText("2 findings shown", { exact: true })).toBeVisible()
    await fail(page, "finding", "The connection was lost.")
    await hold(page)
    await row.click()
    await expect(row).toBeDisabled()
    await release(page)
    await expect(page.getByRole("alert")).toHaveText("The connection was lost.")
    await expect(row).toBeEnabled()
    await expect(row).toBeFocused()
    await page.keyboard.press("Enter")
    await expect(page.getByRole("dialog", { name: "Workspace Finding" })).toBeVisible()
  })
}

test("a list that cannot be read shows its error apart from the heading and no empty box", async ({ page }) => {
  await page.goto(address("refused"))
  const alert = page.getByRole("alert")
  const heading = page.getByRole("heading", { name: "Workspace findings" })
  await expect(alert).toHaveText("The server refused the list.")
  const [box, title] = [await alert.boundingBox(), await heading.boundingBox()]
  expect(title!.y - box!.y - box!.height).toBeGreaterThanOrEqual(12)
  await expect(page.locator(".queue-list")).toHaveCount(0)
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
