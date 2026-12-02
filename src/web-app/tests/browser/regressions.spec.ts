import { expect, test } from "@playwright/test"

for (const deletion of [{ position: 1, key: "Delete", raw: "A\\nB" }, { position: 3, key: "Backspace", raw: "A\\r\\nB" }]) {
  test("native " + deletion.key + " preserves the adjacent untouched line ending and undo bytes", async ({ page }) => {
    await page.goto("/")
    const editor = page.getByRole("textbox", { name: "Markdown" })
    await editor.focus()
    await editor.evaluate((node: HTMLTextAreaElement, position) => node.setSelectionRange(position, position), deletion.position)
    await editor.press(deletion.key)
    await expect(page.getByLabel("Raw Markdown")).toHaveText('"' + deletion.raw + '"')
    await editor.press("ControlOrMeta+z")
    await expect(page.getByLabel("Raw Markdown")).toHaveText('"A\\r\\n\\nB"')
    await editor.press("ControlOrMeta+Shift+z")
    await expect(page.getByLabel("Raw Markdown")).toHaveText('"' + deletion.raw + '"')
  })
}

test("native range replacement and multiline insertion preserve untouched bytes", async ({ page }) => {
  await page.goto("/")
  const editor = page.getByRole("textbox", { name: "Markdown" })
  await editor.focus()
  await editor.evaluate((node: HTMLTextAreaElement) => node.setSelectionRange(2, 3))
  await editor.press("Backspace")
  await expect(page.getByLabel("Raw Markdown")).toHaveText('"A\\r\\nB"')
  await editor.press("ControlOrMeta+z")
  await editor.evaluate((node: HTMLTextAreaElement) => node.setSelectionRange(0, 1))
  await page.keyboard.insertText("X\nY")
  await expect(page.getByLabel("Raw Markdown")).toHaveText('"X\\r\\nY\\r\\n\\nB"')
})

test("Index preserves the Mermaid viewBox around a thick node outline", async ({ page }) => {
  await page.goto("/?mode=index-diagram")
  const diagram = page.getByLabel("Mermaid diagram")
  await expect(diagram).toHaveAttribute("viewBox", "-20 -20 140 140")
  await expect(diagram.locator("rect")).toHaveAttribute("stroke-width", "15")
})

test("saved dossier survives a failed read and the next edit uses its new baseline", async ({ page }) => {
  await page.goto("/?mode=dossier")
  await page.getByRole("button", { name: "Design", exact: true }).click()
  await page.getByRole("button", { name: "Edit dossier", exact: true }).click()
  await page.getByLabel("Dossier title").fill("Design revised")
  await page.getByRole("button", { name: "Save dossier", exact: true }).click()
  await expect(page.getByRole("alert")).toContainText("Dossier saved. Read unavailable")
  await expect(page.getByRole("button", { name: "Save dossier", exact: true })).toHaveCount(0)
  await page.getByRole("button", { name: "Design revised", exact: true }).click()
  await page.getByRole("button", { name: "Edit dossier", exact: true }).click()
  await page.getByLabel("Dossier title").fill("Design final")
  await page.getByRole("button", { name: "Save dossier", exact: true }).click()
  await expect(page.getByRole("heading", { name: "Design final" })).toBeVisible()
  await page.getByRole("button", { name: "Inspect saves" }).click()
  const baselines = JSON.parse(await page.getByLabel("Saved baselines").innerText()) as string[]
  expect(baselines).toHaveLength(2)
  expect(baselines[0]).not.toBe(baselines[1])
})

test("a presentation callback failure cannot reopen a committed dossier form", async ({ page }) => {
  const errors: string[] = []
  page.on("pageerror", error => errors.push(error.message))
  await page.goto("/?mode=callback")
  await page.getByRole("button", { name: "Save dossier", exact: true }).click()
  await expect(page.getByRole("status")).toContainText("Dossier saved.")
  await expect(page.getByRole("button", { name: "Save dossier", exact: true })).toHaveCount(0)
  await expect(page.getByRole("alert")).toHaveCount(0)
  await expect.poll(() => errors).toContain("Presentation unavailable")
})

test("rendered review hook completes Finding navigation started during a Flag decision", async ({ page }) => {
  await page.goto("/?mode=reviews")
  await expect(page.getByLabel("Review loading")).toHaveText("false")
  await page.getByRole("button", { name: "Decide Flag" }).click()
  await page.getByRole("button", { name: "Open Finding" }).click()
  await expect(page.getByLabel("Review loading")).toHaveText("true")
  await page.getByRole("button", { name: "Commit decision" }).click()
  await page.getByRole("button", { name: "Deliver Finding" }).click()
  await expect(page.getByLabel("Review loading")).toHaveText("false")
  await expect(page.getByLabel("Review error")).toHaveText("false")
  await expect(page.getByLabel("Finding title")).toHaveText("Concern")
})

for (const failRead of [false, true]) test("upload replay retains authoritative metadata and foreign IDs, catalog read failure " + failRead, async ({ page }) => {
  await page.goto("/?mode=upload" + (failRead ? "&failRead" : ""))
  await page.getByRole("button", { name: "Sources", exact: true }).first().click()
  await page.getByRole("button", { name: "Upload", exact: true }).click()
  await page.getByLabel("Markdown file", { exact: true }).setInputFiles({ name: "Evidence.md", mimeType: "text/markdown", buffer: Buffer.from("Evidence") })
  await page.getByRole("button", { name: "Upload Markdown", exact: true }).click()
  await expect(page.getByRole("dialog")).toHaveCount(0)
  if (failRead) {
    await expect(page.getByText("Markdown uploaded. Catalog unavailable", { exact: true })).toBeVisible()
    await page.getByRole("button", { name: "Refresh uploaded document" }).click()
  }
  await expect(page.getByRole("heading", { name: "Current title", exact: true })).toBeVisible()
  await page.getByRole("button", { name: "Inspect uploads" }).click()
  const operations = JSON.parse(await page.getByLabel("Upload operations").innerText())
  expect(operations.writes).toBe(1)
  expect(operations.summaries).toBe(0)
  expect(operations.uploadId).toMatch(/^[a-f0-9-]{36}$/)
  await page.getByRole("button", { name: "Other index", exact: true }).click()
  await page.getByRole("button", { name: "Sources", exact: true }).click()
  await page.getByRole("button", { name: "Foreign.md", exact: true }).click()
  await expect(page.getByRole("heading", { name: "Foreign title", exact: true })).toBeVisible()
  await expect(page.getByRole("article")).toContainText("Foreign bytes")
})

test("native IME composition preserves mixed endings and groups undo into one raw edit", async ({ page }) => {
  await page.goto("/")
  const editor = page.getByRole("textbox", { name: "Markdown" })
  await editor.focus()
  await editor.evaluate((node: HTMLTextAreaElement) => node.setSelectionRange(1, 1))
  const session = await page.context().newCDPSession(page)
  await session.send("Input.imeSetComposition", { text: "語", selectionStart: 1, selectionEnd: 1 })
  await session.send("Input.insertText", { text: "語" })
  await expect(page.getByLabel("Raw Markdown")).toHaveText('"A語\\r\\n\\nB"')
  await editor.press("ControlOrMeta+z")
  await expect(page.getByLabel("Raw Markdown")).toHaveText('"A\\r\\n\\nB"')
  await session.detach()
})
