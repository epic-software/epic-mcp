import { expect, test as base } from "@playwright/test"

export const test = base.extend<{ parsedReplies: void }>({
  parsedReplies: [async ({ page }, use) => {
    await use()
    if (!page.isClosed()) expect(await page.locator("html").getAttribute("data-unparsed-fake-reply")).toBeNull()
  }, { auto: true }],
})
