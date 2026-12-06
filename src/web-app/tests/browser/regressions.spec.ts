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

test("an unacknowledged dossier save retries its exact frozen draft", async ({ page }) => {
  await page.goto("/?mode=dossier&lostSave")
  await page.getByRole("button", { name: "Design", exact: false }).click()
  await page.getByRole("button", { name: "Edit dossier", exact: true }).click()
  const title = page.getByLabel("Dossier title")
  await title.fill("Pending revision")
  await page.getByRole("button", { name: "Save dossier", exact: true }).click()
  await expect(page.getByRole("alert")).toContainText("Dossier save could not be confirmed")
  await expect(title).toBeDisabled()
  await page.getByRole("button", { name: "Retry exact save" }).click()
  await expect(page.getByRole("heading", { name: "Pending revision" })).toBeVisible()
  await page.getByRole("button", { name: "Inspect saves" }).click()
  expect(JSON.parse(await page.getByLabel("Saved baselines").innerText())).toHaveLength(1)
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

test("Markdown edits, undo and redo keep the claim at its passage using raw offsets", async ({ page }) => {
  await page.goto("/?mode=pinned-dossier")
  await page.getByText("Pinned claims", { exact: true }).click()
  const offset = page.getByRole("spinbutton", { name: "Offset" })
  const markdown = page.getByRole("textbox", { name: "Markdown", exact: true })
  await markdown.focus()
  await markdown.evaluate((node: HTMLTextAreaElement) => node.setSelectionRange(0, 0))
  await page.keyboard.insertText("X\n")
  await expect(offset).toHaveValue("6")
  await markdown.press("ControlOrMeta+z")
  await expect(offset).toHaveValue("3")
  await markdown.press("ControlOrMeta+Shift+z")
  await expect(offset).toHaveValue("6")
  await page.getByRole("button", { name: "Save dossier", exact: true }).click()
  const saved = page.getByLabel("Submitted main page")
  await expect(saved).toContainText('"offset":6')
  expect(JSON.parse(await saved.innerText()).markdown).toBe("X\r\nA\r\nB")
})

test("closing a mixed Markdown gap keeps both breaks, the pin, and undo", async ({ page }) => {
  await page.goto("/?mode=pinned-dossier&mixedEndings")
  await page.getByText("Pinned claims", { exact: true }).click()
  const offset = page.getByRole("spinbutton", { name: "Offset" })
  const markdown = page.getByRole("textbox", { name: "Markdown", exact: true })
  await markdown.evaluate((node: HTMLTextAreaElement) => { node.focus(); node.setSelectionRange(2, 3) })
  await markdown.press("Delete")
  await expect(markdown).toHaveValue("A\n\nB")
  await expect(offset).toHaveValue("4")
  await markdown.press("ControlOrMeta+z")
  await expect(markdown).toHaveValue("A\nX\nB")
  await markdown.press("ControlOrMeta+Shift+z")
  await expect(markdown).toHaveValue("A\n\nB")
  await page.getByRole("button", { name: "Save dossier", exact: true }).click()
  const saved = page.getByLabel("Submitted main page")
  await expect(saved).toContainText('"offset":4')
  expect(JSON.parse(await saved.innerText()).markdown).toBe("A\r\n\nB")
})

test("manually adjusting a pin adds an undo step and preserves the earlier text edit", async ({ page }) => {
  await page.goto("/?mode=pinned-dossier")
  await page.getByText("Pinned claims", { exact: true }).click()
  const offset = page.getByRole("spinbutton", { name: "Offset" })
  const markdown = page.getByRole("textbox", { name: "Markdown", exact: true })
  await markdown.evaluate((node: HTMLTextAreaElement) => { node.focus(); node.setSelectionRange(0, 0) })
  await page.keyboard.insertText("X")
  await expect(offset).toHaveValue("4")
  await offset.fill("1")
  await markdown.press("ControlOrMeta+z")
  await expect(offset).toHaveValue("4")
  await expect(markdown).toHaveValue("XA\nB")
  await markdown.press("ControlOrMeta+z")
  await expect(offset).toHaveValue("3")
  await expect(markdown).toHaveValue("A\nB")
  await markdown.press("ControlOrMeta+Shift+z")
  await markdown.press("ControlOrMeta+Shift+z")
  await expect(markdown).toHaveValue("XA\nB")
  await expect(offset).toHaveValue("1")
})

test("removing one of two pins preserves text undo and redo for the surviving claim", async ({ page }) => {
  await page.goto("/?mode=pinned-dossier&twoPins")
  await page.getByText("Pinned claims", { exact: true }).click()
  const offsets = page.getByRole("spinbutton", { name: "Offset" })
  const markdown = page.getByRole("textbox", { name: "Markdown", exact: true })
  await markdown.evaluate((node: HTMLTextAreaElement) => { node.focus(); node.setSelectionRange(0, 0) })
  await page.keyboard.insertText("X")
  await expect(markdown).toHaveValue("XA\nB")
  await expect(offsets.nth(1)).toHaveValue("4")
  await offsets.first().fill("2")
  await page.getByRole("button", { name: "Remove pinned claim" }).first().click()
  await expect(offsets).toHaveCount(1)
  await markdown.press("ControlOrMeta+z")
  await expect(markdown).toHaveValue("A\nB")
  await expect(offsets).toHaveValue("3")
  await markdown.press("ControlOrMeta+Shift+z")
  await expect(markdown).toHaveValue("XA\nB")
  await expect(offsets).toHaveValue("4")
  await expect(offsets).toHaveCount(1)
})

test("removing an invalid Markdown file keeps the remaining dossier batch", async ({ page }) => {
  await page.goto("/?mode=dossier-batch")
  await page.getByRole("button", { name: /Drop Markdown files here or click to browse/ }).click()
  await page.getByLabel("Markdown files").setInputFiles([
    { name: "First.md", mimeType: "text/markdown", buffer: Buffer.from("# First") },
    { name: "Invalid.md", mimeType: "text/markdown", buffer: Buffer.from([255]) },
    { name: "Last.md", mimeType: "text/markdown", buffer: Buffer.from("# Last") },
  ])
  await page.getByRole("button", { name: "Upload", exact: true }).click()
  await expect(page.getByRole("alert")).toContainText("Invalid.md")
  await expect(page.getByLabel("Saved files")).toHaveText('["First.md"]')
  await page.getByRole("button", { name: "Remove Invalid.md", exact: true }).click()
  await expect(page.getByRole("list", { name: "Files to upload" })).toHaveText("Last.md")
  await page.getByRole("button", { name: "Upload", exact: true }).click()
  await expect(page.getByLabel("Saved files")).toHaveText('["First.md","Last.md"]')
})

test("a mixed dossier drop keeps valid Markdown queued after an unsupported file", async ({ page }) => {
  await page.goto("/?mode=dossier-batch")
  const data = await page.evaluateHandle(() => {
    const transfer = new DataTransfer()
    transfer.items.add(new File(["# First"], "First.md"))
    transfer.items.add(new File(["Unsupported"], "Invalid.txt"))
    transfer.items.add(new File(["# Last"], "Last.md"))
    return transfer
  })
  await page.getByRole("button", { name: /Drop Markdown files here or click to browse/ }).dispatchEvent("drop", { dataTransfer: data })
  await expect(page.getByRole("alert")).toContainText("Invalid.txt")
  await expect(page.getByLabel("Saved files")).toHaveText('["First.md"]')
  await page.getByRole("button", { name: "Remove Invalid.txt" }).click()
  await page.getByRole("button", { name: "Upload", exact: true }).click()
  await expect(page.getByLabel("Saved files")).toHaveText('["First.md","Last.md"]')
})

test("a dispatched dossier upload retries the exact request even when its file can no longer be read", async ({ page }) => {
  await page.addInitScript(() => {
    const read = File.prototype.arrayBuffer
    let retryReads = 0
    File.prototype.arrayBuffer = function () {
      if (this.name === "Retry.md" && ++retryReads > 1) return Promise.reject(new Error("File is no longer available"))
      return read.call(this)
    }
  })
  await page.goto("/?mode=dossier-batch&rejectRetry")
  await page.getByRole("button", { name: /Drop Markdown files here or click to browse/ }).click()
  await page.getByLabel("Markdown files").setInputFiles({ name: "Retry.md", mimeType: "text/markdown", buffer: Buffer.from("# Retry") })
  await page.getByRole("button", { name: "Upload", exact: true }).click()
  await expect(page.getByRole("alert")).toContainText("Publication could not be confirmed")
  await expect(page.getByRole("button", { name: "Remove Retry.md", exact: true })).toHaveCount(0)
  const dialog = page.getByRole("dialog", { name: "Upload dossier documents" })
  await dialog.getByRole("button", { name: "Pause upload", exact: true }).click()
  await expect(dialog).toBeHidden()
  await page.getByRole("button", { name: "Resume upload", exact: true }).click()
  await dialog.getByRole("button", { name: "Retry upload", exact: true }).click()
  await expect(dialog.getByRole("alert")).toContainText("Upload access denied.")
  await expect(dialog.getByRole("button", { name: "Remove Retry.md", exact: true })).toHaveCount(0)
  await dialog.getByRole("button", { name: "Pause upload", exact: true }).click()
  await page.getByRole("button", { name: "Resume upload", exact: true }).click()
  await dialog.getByRole("button", { name: "Retry upload", exact: true }).click()
  const requests = page.getByLabel("Upload requests")
  await expect.poll(async () => JSON.parse(await requests.innerText()).length).toBe(3)
  const [first, second, third] = JSON.parse(await requests.innerText())
  expect([second, third]).toEqual([first, first])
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

for (const failRead of [false, true]) test("upload replay retains authoritative metadata and foreign IDs, source read failure " + failRead, async ({ page }) => {
  await page.goto("/?mode=upload" + (failRead ? "&failRead" : ""))
  await page.getByRole("button", { name: "Sources", exact: true }).first().click()
  await page.getByRole("button", { name: "Upload", exact: true }).click()
  await page.getByLabel("Markdown file", { exact: true }).setInputFiles({ name: "Evidence.md", mimeType: "text/markdown", buffer: Buffer.from("Evidence") })
  await page.getByRole("button", { name: "Upload Markdown", exact: true }).click()
  await expect(page.getByRole("dialog")).toHaveCount(0)
  if (failRead) {
    await expect(page.getByText("Markdown uploaded. Sources unavailable", { exact: true })).toBeVisible()
    await page.getByRole("button", { name: "Refresh uploaded document" }).click()
  }
  await expect(page.getByRole("heading", { name: "Current title", exact: true })).toBeVisible()
  await page.getByRole("button", { name: "Inspect uploads" }).click()
  const operations = JSON.parse(await page.getByLabel("Upload operations").innerText())
  expect(operations.writes).toBe(1)
  expect(operations.summaries).toBe(0)
  expect(operations.catalogReads).toBe(1)
  expect(operations.sourceReads).toEqual(Array(failRead ? 3 : 2).fill({ workspaceId: "workspace", shortKey: "KB" }))
  expect(operations.uploadId).toMatch(/^[a-f0-9-]{36}$/)
  await page.getByRole("button", { name: "Other index", exact: true }).click()
  await page.getByRole("button", { name: "Sources", exact: true }).click()
  await page.getByRole("button", { name: "Foreign.md", exact: true }).click()
  await expect(page.getByRole("heading", { name: "Foreign title", exact: true })).toBeVisible()
  await expect(page.getByRole("article")).toContainText("Foreign bytes")
})

test("a late background source read leaves both receipts recoverable without resending either upload", async ({ page }) => {
  await page.goto("/?mode=upload&overlapReads")
  await page.getByRole("button", { name: "Sources", exact: true }).first().click()
  async function upload(name: string) {
    await page.getByRole("button", { name: "Upload", exact: true }).click()
    await page.getByLabel("Markdown file", { exact: true }).setInputFiles({
      name, mimeType: "text/markdown", buffer: Buffer.from(name),
    })
    await page.getByRole("button", { name: "Upload Markdown", exact: true }).click()
    await expect(page.getByRole("dialog")).toHaveCount(0)
  }
  async function inspect() {
    await page.getByRole("button", { name: "Inspect uploads" }).click()
    return JSON.parse(await page.getByLabel("Upload operations").innerText())
  }
  await upload("First.md")
  await expect(page.getByText("Markdown uploaded. Sources unavailable", { exact: true })).toBeVisible()
  await page.getByRole("button", { name: "Knowledge", exact: true }).first().click()
  await page.getByRole("button", { name: "Sources", exact: true }).click()
  await expect.poll(async () => (await inspect()).sourceReads.length).toBe(3)
  await upload("Second.md")
  await expect(page.getByText("Markdown uploaded. Sources unavailable", { exact: true })).toBeVisible()
  await page.getByRole("button", { name: "Release earlier source read" }).click()
  const retry = page.getByRole("button", { name: "Refresh uploaded document" })
  await retry.click()
  await expect(page.getByRole("heading", { name: "Second.md", exact: true })).toBeVisible()
  await expect(retry).toHaveCount(0)
  const operations = await inspect()
  expect(operations.writes).toBe(2)
  expect(operations.catalogReads).toBe(1)
  expect(operations.sourceReads).toEqual(Array(5).fill({ workspaceId: "workspace", shortKey: "KB" }))
})

for (const replay of ["committed", "conflict", "size"]) {
  test(`a document upload resumes the original request after a lost reply (${replay})`, async ({ page }) => {
    await page.goto("/?mode=upload&replay=" + replay)
    await page.getByRole("button", { name: "Sources", exact: true }).first().click()
    await page.getByRole("button", { name: "Upload", exact: true }).click()
    const dialog = page.getByRole("dialog", { name: "Upload Markdown" })
    await dialog.getByLabel("Markdown file", { exact: true }).setInputFiles({
      name: "Evidence.md", mimeType: "text/markdown", buffer: Buffer.from("# Evidence"),
    })
    await dialog.getByRole("button", { name: "Upload Markdown", exact: true }).click()
    await expect(dialog.getByRole("alert")).toHaveText("Upload reply was lost.")
    await dialog.getByRole("button", { name: "Pause upload" }).click()
    await expect(dialog).toBeHidden()
    await page.getByRole("button", { name: "Resume upload" }).click()
    await expect(dialog.getByLabel("Markdown file", { exact: true })).toHaveCount(0)
    await dialog.getByRole("button", { name: "Retry upload" }).click()
    if (replay === "size") {
      await expect(dialog.getByRole("alert")).toContainText("receipt for a different file upload")
      await expect(dialog.getByLabel("Markdown file", { exact: true })).toHaveCount(0)
      await dialog.getByRole("button", { name: "Retry upload" }).click()
    }
    if (replay === "conflict") {
      await expect(dialog.getByRole("alert")).toContainText("filename already exists")
      await dialog.getByLabel("Markdown file", { exact: true }).setInputFiles({
        name: "Replacement.md", mimeType: "text/markdown", buffer: Buffer.from("# Replacement"),
      })
      await dialog.getByRole("button", { name: "Upload Markdown", exact: true }).click()
    }
    await expect(dialog).toBeHidden()
    await expect(page.getByRole("heading", { name: "Current title", exact: true })).toBeVisible()
    await page.getByRole("button", { name: "Inspect uploads" }).click()
    const { requests } = JSON.parse(await page.getByLabel("Upload operations").innerText())
    expect(requests[1]).toEqual(requests[0])
    expect(requests.map((request: { fileName: string }) => request.fileName))
      .toEqual(replay === "conflict" ? ["Evidence.md", "Evidence.md", "Replacement.md"]
        : replay === "size" ? ["Evidence.md", "Evidence.md", "Evidence.md"] : ["Evidence.md", "Evidence.md"])
    if (replay === "size") expect(requests[2]).toEqual(requests[0])
  })
}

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

for (const kind of ["create", "edit"]) test("reloading a lost dossier " + kind + " updates the reader", async ({ page }) => {
  await page.goto("/?mode=dossier&lostSave")
  if (kind === "create") {
    await page.getByRole("button", { name: "Create dossier", exact: true }).click()
    await page.getByLabel("Executive summary").fill("Confirmed summary")
    await page.getByLabel("Page title").fill("Overview")
  } else {
    await page.getByRole("button", { name: "Design", exact: true }).click()
    await page.getByRole("button", { name: "Edit dossier", exact: true }).click()
  }
  await page.getByLabel("Dossier title").fill("Confirmed after reload")
  await page.getByRole("button", { name: "Save dossier", exact: true }).click()
  await page.getByRole("button", { name: "Reload saved dossier" }).click()
  await expect(page.getByLabel("Dossier title")).toHaveValue("Confirmed after reload")
  await page.getByRole("button", { name: "Cancel", exact: true }).click()
  await expect(page.getByRole("heading", { name: "Confirmed after reload", exact: true })).toBeVisible()
})

test("a scoped reload unlocks a refused first dossier save when no dossier exists", async ({ page }) => {
  await page.goto("/?mode=dossier&lostRefusal")
  await page.getByRole("button", { name: "Create dossier", exact: true }).click()
  const title = page.getByLabel("Dossier title")
  await title.fill("Refused draft")
  await page.getByLabel("Executive summary").fill("Keep this summary")
  await page.getByLabel("Page title").fill("Overview")
  await page.getByRole("button", { name: "Save dossier", exact: true }).click()
  await expect(title).toBeDisabled()
  await page.getByRole("button", { name: "Retry exact save" }).click()
  await expect(page.getByRole("alert")).toContainText("Title was refused")
  await page.getByRole("button", { name: "Reload saved dossier" }).click()
  await expect(title).toBeEditable()
  await expect(title).toHaveValue("Refused draft")
  await expect(page.getByLabel("Executive summary")).toHaveValue("Keep this summary")
  await title.fill("Corrected draft")
  await page.getByRole("button", { name: "Save dossier", exact: true }).click()
  await expect(page.getByRole("heading", { name: "Corrected draft", exact: true })).toBeVisible()
})
