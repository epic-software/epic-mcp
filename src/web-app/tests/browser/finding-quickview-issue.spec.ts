import { expect, test, type Page } from "@playwright/test"

// Smoke cases on the placeholder view. They pin behaviour, not layout: roles, names and what reaches the gateway.
async function openSection(page: Page, query: string) {
  await page.goto("/finding-quickview.html?" + query)
  await page.getByRole("button", { name: "Comment FND-001", exact: true }).click()
  return page.getByRole("dialog").getByRole("region", { name: "GitHub issue", exact: true })
}

const requests = async (page: Page) => JSON.parse(await page.getByLabel("Issue requests", { exact: true }).innerText())

test("opens one issue with the edited title, the suggested text and the visibility that was shown", async ({ page }) => {
  const section = await openSection(page, "issueVisibility=Internal")
  await section.getByRole("button", { name: "Open issue", exact: true }).click()
  await expect(section).toContainText("commerce-api")
  await expect(section).toContainText("Members of the organization can read the issue.")
  await section.getByRole("textbox", { name: "Title", exact: true }).fill("Submit handler is not idempotent")
  await section.getByRole("button", { name: "Open issue", exact: true }).click()
  await expect(section.getByText("Issue opened.", { exact: true })).toBeVisible()
  const sent = await requests(page)
  expect(sent).toHaveLength(1)
  expect(sent[0].findingId).toBe("FND-001")
  expect(sent[0].revisionId).toBe("current-revision")
  expect(sent[0].operationKey).toMatch(/^[a-f0-9-]{36}$/)
  expect(sent[0].title).toBe("Submit handler is not idempotent")
  expect(sent[0].body).toContain("### Related code")
  expect(sent[0].confirmedVisibility).toBe("Internal")
  await section.getByRole("button", { name: "Issue #55", exact: true }).click()
  await expect(page.getByLabel("Opened source URL")).toHaveText("https://github.com/example/commerce-api/issues/55")
  await expect(section.getByRole("button", { name: "Open issue", exact: true })).toHaveCount(0)
})

test("a public repository needs the explicit confirmation before the issue can be sent", async ({ page }) => {
  const section = await openSection(page, "issueVisibility=Public")
  await section.getByRole("button", { name: "Open issue", exact: true }).click()
  await expect(section).toContainText("Everyone can read the issue.")
  const submit = section.getByRole("button", { name: "Open issue", exact: true })
  await expect(submit).toBeDisabled()
  await section.getByRole("checkbox", { name: "This repository is public. Everyone can read this issue.", exact: true }).check()
  await submit.click()
  await expect(section.getByText("Issue opened.", { exact: true })).toBeVisible()
  expect((await requests(page))[0].confirmedVisibility).toBe("Public")
})

test("an uncertain outcome offers the repository to check and no way to send again", async ({ page }) => {
  const section = await openSection(page, "issueUncertain")
  await section.getByRole("button", { name: "Open issue", exact: true }).click()
  await section.getByRole("button", { name: "Open issue", exact: true }).click()
  await expect(section.getByRole("alert").filter({ hasText: "The issue may have been opened." })).toBeVisible()
  await expect(section.getByRole("button", { name: "Open issue", exact: true })).toHaveCount(0)
  await section.getByRole("button", { name: "Open repository", exact: true }).click()
  await expect(page.getByLabel("Opened source URL")).toHaveText("https://github.com/example/commerce-api")
  expect(await requests(page)).toHaveLength(1)
})

test("a refusal shows its message and the same content is sent again under the same operation", async ({ page }) => {
  const section = await openSection(page, "issueReject")
  await section.getByRole("button", { name: "Open issue", exact: true }).click()
  await section.getByRole("button", { name: "Open issue", exact: true }).click()
  await expect(section.getByRole("alert").filter({ hasText: "The GitHub token lacks permission for this operation." })).toBeVisible()
  await section.getByRole("button", { name: "Open issue", exact: true }).click()
  await expect.poll(async () => (await requests(page)).length).toBe(2)
  const sent = await requests(page)
  expect(sent[1].operationKey).toBe(sent[0].operationKey)
})

test("a Finding with an issue shows the issue and reads no repository", async ({ page }) => {
  const section = await openSection(page, "issueExists")
  await expect(section.getByRole("button", { name: "Issue #55", exact: true })).toBeVisible()
  await expect(section.getByRole("button", { name: "Open issue", exact: true })).toHaveCount(0)
  await expect(page.getByLabel("Issue target reads", { exact: true })).toHaveText("0")
})

test("a repository that takes no issues shows why and no form", async ({ page }) => {
  const section = await openSection(page, "issueDisabled")
  await section.getByRole("button", { name: "Open issue", exact: true }).click()
  await expect(section).toContainText("This repository takes no issues.")
  await expect(section.getByRole("textbox", { name: "Title", exact: true })).toHaveCount(0)
  expect(await requests(page)).toHaveLength(0)
})
