import { expect, type Page } from "@playwright/test"
import { test } from "./fixtures/test"
import { answerStorages } from "./fixtures/index-storages"

// In a client that takes messages, Index asks for a summary of a document after its upload and offers one on its page.
// The storage on the host has no summaries and refuses their tools. A page of that storage asks for none and offers
// none, so the confirmation of the upload stays. The test host refuses as the real store does.

/** Uploads Evidence.md to the Guide index in a client that takes messages, up to the confirmed write and the document read back. */
async function uploadEvidence(page: Page, installation: "connected" | "standalone") {
  const storages = await answerStorages(page)
  await page.goto("/epic-app.html?guide&initial=research&messages&holdUploadRefresh" + (installation === "connected" ? "&connected" : ""))
  const app = page.frameLocator("iframe[title=Epic]")
  await app.getByRole("button", { name: "Sources", exact: true }).click()
  await app.getByRole("button", { name: "Upload", exact: true }).click()
  const dialog = app.getByRole("dialog", { name: "Upload Markdown" })
  await dialog.getByLabel("Markdown file").setInputFiles({ name: "Evidence.md", mimeType: "text/markdown", buffer: Buffer.from("Uploaded evidence") })
  await dialog.getByRole("button", { name: "Upload Markdown", exact: true }).click()
  await expect(app.getByText("Markdown uploaded.", { exact: true })).toBeVisible()
  await page.evaluate(() => window.dispatchEvent(new Event("release-upload-catalog")))
  await expect(app.getByRole("article", { name: "Evidence" })).toContainText("Uploaded evidence")
  // Uploading again waits for a summary that is under way, so by now nothing more follows from this upload.
  await expect(app.getByRole("button", { name: "Upload", exact: true })).toBeEnabled()
  const summaryCalls = async () => (await storages.calls()).filter(call => call.tool.startsWith("index_document_summary_"))
    .map(call => call.tool + ":" + call.storage)
  return { app, summaryCalls }
}

test("an upload to the Connected indexes keeps its confirmation and asks for no summary", async ({ page }) => {
  const { app, summaryCalls } = await uploadEvidence(page, "connected")

  await expect(app.getByText("Markdown uploaded.", { exact: true })).toBeVisible()
  await expect(app.getByRole("button", { name: "Summarize", exact: true })).toHaveCount(0)
  expect(await summaryCalls()).toEqual([])
})

test("an upload in an installation without a host asks for its summary and offers another one", async ({ page }) => {
  const { app, summaryCalls } = await uploadEvidence(page, "standalone")

  await expect(app.getByText("Summary saved.", { exact: true })).toBeVisible()
  await expect(app.getByRole("button", { name: "Summarize", exact: true })).toBeEnabled()
  expect(await summaryCalls()).toEqual(["index_document_summary_request:own", "index_document_summary_status:own"])
})
