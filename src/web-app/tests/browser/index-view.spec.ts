import { expect, test, type Page } from "@playwright/test"

// The shared Index view on the in-memory gateway, without a widget shell, a host, a local copy or a bridge.
const index = { workspaceId: "10000000-0000-0000-0000-000000000010", shortKey: "wire" }
const documentId = "7k2m9qxc"
const evidence = { view: "sources", ...index, documentId }

function address(place?: object, ...options: string[]) {
  return "/index-view.html?" + [...options, ...place ? ["place=" + encodeURIComponent(JSON.stringify(place))] : []].join("&")
}
function calls(page: Page, operation: string) {
  return page.evaluate(wanted => window.indexView.gateway.calls.filter(call => call.operation === wanted)
    .map(call => call.request as { operationId?: string; beforeSequence?: number | null }), operation)
}
const writes = /Create index|New folder|Upload|Create dossier|Edit dossier|Create page|Summarize/

async function openDossier(page: Page) {
  await page.getByRole("button", { name: /Pump test/ }).click()
  await expect(page.getByText("The pump holds for 40 hours.")).toBeVisible()
}

test("Index opens a source from any gateway, and choosing a place is an intent", async ({ page }) => {
  await page.goto(address({ view: "sources", ...index }, "stay"))
  await page.getByRole("button", { name: "evidence.md" }).click()
  expect(await page.evaluate(() => window.indexView.intents)).toEqual([evidence])
  // This shell keeps its location, as one does while it asks about a draft.
  await expect(page.getByRole("heading", { name: "Evidence", exact: true })).toHaveCount(0)
})

test("a reader sees every part of Index and no control that writes", async ({ page }) => {
  await page.goto(address(undefined, "reading"))
  await expect(page.getByText("Wire contracts").first()).toBeVisible()
  await expect(page.getByRole("button", { name: writes })).toHaveCount(0)
  await openDossier(page)
  await expect(page.getByRole("button", { name: writes })).toHaveCount(0)
  await expect(page.getByText(/Uploads/)).toHaveCount(0)
  await page.goto(address(evidence, "reading"))
  await expect(page.getByText("The pump ran for 40 hours.")).toBeVisible()
  await expect(page.getByRole("button", { name: writes })).toHaveCount(0)
})

test("a shell that is read-only leaves out the controls of a gateway that writes", async ({ page }) => {
  await page.goto(address(evidence, "readOnly"))
  await expect(page.getByText("The pump ran for 40 hours.")).toBeVisible()
  await expect(page.getByRole("button", { name: writes })).toHaveCount(0)
})

test("Index leaves out exactly the control of each write that the shell refuses", async ({ page }) => {
  const controls = { createIndex: "Create index", createFolder: "New folder", upload: "Upload" }
  for (const refused of Object.keys(controls)) {
    await page.goto(address(evidence, "writes=" + encodeURIComponent(JSON.stringify({ [refused]: false }))))
    await expect(page.getByText("The pump ran for 40 hours.")).toBeVisible()
    for (const [write, name] of Object.entries(controls))
      await expect(page.getByRole("button", { name, exact: true })).toHaveCount(write === refused ? 0 : 1)
  }
  for (const refused of ["none", "saveDossier", "uploadSource"]) {
    await page.goto(address(undefined, "writes=" + encodeURIComponent(JSON.stringify({ [refused]: false }))))
    await openDossier(page)
    for (const name of ["Edit dossier", "Create page"])
      await expect(page.getByRole("button", { name, exact: true })).toHaveCount(refused === "saveDossier" ? 0 : 1)
    await expect(page.getByRole("button", { name: /Uploads/ })).toHaveCount(refused === "uploadSource" ? 0 : 1)
  }
})

test("Index says in the words of the shell what it cannot serve", async ({ page }) => {
  await page.goto(address(evidence, "unavailable"))
  await expect(page.getByText("Copies are kept on a PC.")).toBeVisible()
  await expect(page.getByText("Summaries are made on a PC.")).toBeVisible()
  await expect(page.getByRole("button", { name: "Summarize" })).toHaveCount(0)
})

test("Index shows the guidance of its shell in a workspace without indexes", async ({ page }) => {
  await page.goto(address(undefined, "empty", "reading"))
  await expect(page.getByText("This workspace has no indexes yet.")).toBeVisible()
  await expect(page.getByText("Ask an editor to add one.")).toBeVisible()
})

test("a link of a document opens in a new tab, and a diagram without a renderer keeps its source", async ({ page }) => {
  await page.goto(address(evidence, "rich"))
  const link = page.getByRole("link", { name: "the manual" })
  await expect(link).toHaveAttribute("href", "https://example.com/manual")
  await expect(link).toHaveAttribute("target", "_blank")
  await expect(link).toHaveAttribute("rel", "noopener noreferrer")
  await expect(page.getByText("Pump --> Meter")).toBeVisible()
})

test("the history of a dossier comes page by page", async ({ page }) => {
  await page.goto(address(undefined, "reading"))
  await openDossier(page)
  await page.getByRole("button", { name: "Activity" }).click()
  await expect(page.getByText(/Added subpage/)).toBeVisible()
  await expect(page.getByText("Created dossier")).toHaveCount(0)
  await page.getByRole("button", { name: /older|more/i }).click()
  await expect(page.getByText("Created dossier")).toBeVisible()
  expect((await calls(page, "dossierActivity")).at(-1)?.beforeSequence).toBe(2)
})

test("a new folder whose reply was lost is sent again with the same operation ID", async ({ page }) => {
  await page.goto(address({ view: "sources", ...index }))
  await page.getByRole("button", { name: "New folder" }).click()
  const dialog = page.getByRole("dialog")
  await dialog.getByRole("textbox").fill("Notes")
  await page.evaluate(() => {
    const { gateway, GatewayError } = window.indexView
    gateway.failNext("createFolder", new GatewayError("transport", "The reply was lost."), { applied: true })
  })
  await dialog.getByRole("button", { name: /Create/ }).click()
  await expect(dialog.getByRole("alert")).toContainText("The reply was lost.")
  await dialog.getByRole("button", { name: /Create/ }).click()
  await expect(dialog).toHaveCount(0)
  const sent = await calls(page, "createFolder")
  expect(sent).toHaveLength(2)
  expect(sent[1].operationId).toBe(sent[0].operationId)
})

test("a refused folder in a new form says nothing about the lost one before it", async ({ page }) => {
  await page.goto(address({ view: "sources", ...index }))
  const fail = (kind: "transport" | "write-rejected", message: string) => page.evaluate(([kind, message]) => {
    const { gateway, GatewayError } = window.indexView
    gateway.failNext("createFolder", new GatewayError(kind, message, { writeOutcome: kind === "transport" ? undefined : "Rejected" }))
  }, [kind, message] as const)
  const dialog = page.getByRole("dialog")
  async function create(name: string) {
    await page.getByRole("button", { name: "New folder" }).click()
    await dialog.getByRole("textbox").fill(name)
    await dialog.getByRole("button", { name: /Create/ }).click()
  }
  await fail("transport", "The reply was lost.")
  await create("Notes")
  await expect(dialog.getByRole("alert")).toHaveText("The reply was lost.")
  await dialog.getByRole("button", { name: "Cancel" }).click()
  await fail("write-rejected", "This name is taken.")
  await create("Other")
  await expect(dialog.getByRole("alert")).toHaveText("This name is taken.")
})

test("a right that ends keeps the text of an open form and blocks its save", async ({ page }) => {
  await page.goto(address({ view: "sources", ...index }))
  await page.getByRole("button", { name: "New folder" }).click()
  const dialog = page.getByRole("dialog")
  await dialog.getByRole("textbox").fill("Notes")
  await page.evaluate(() => window.dispatchEvent(new CustomEvent("change-capabilities", { detail: { readOnly: true } })))
  await expect(dialog.getByText("You can no longer save here. Copy what you need before you close.")).toBeVisible()
  await expect(dialog.getByRole("textbox")).toHaveValue("Notes")
  await expect(dialog.getByRole("button", { name: /Create/ })).toBeDisabled()
})

test("the limit of an upload is the one of the gateway", async ({ page }) => {
  await page.goto(address({ view: "sources", ...index }, "small"))
  await expect(page.getByText(".md files up to 2 KiB each")).toBeVisible()
})

const question = (page: Page) => page.getByRole("dialog", { name: "Discard drafts?" })
const file = (name: string, content: string | Buffer) => ({ name, mimeType: "text/markdown", buffer: Buffer.from(content) })

/** Opens the sources from the dashboard, so Back has a place to go. */
async function openSources(page: Page, ...options: string[]) {
  await page.goto(address(undefined, ...options))
  await page.getByRole("region", { name: "Wire contracts" }).getByRole("button", { name: "Sources" }).click()
  await expect(page.getByRole("button", { name: "evidence.md" })).toBeVisible()
}

test("Back asks about an open Index form: Keep keeps the text and the address, Discard leaves", async ({ page }) => {
  await openSources(page)
  await page.getByRole("button", { name: "New folder" }).click()
  const form = page.getByRole("dialog", { name: "Create folder" })
  await form.getByRole("textbox").fill("Notes")
  const place = page.url()
  await page.goBack()
  await expect(question(page)).toContainText("the open draft in Index")
  await question(page).getByRole("button", { name: "Keep drafts" }).click()
  await expect(question(page)).toHaveCount(0)
  await expect(form.getByRole("textbox")).toHaveValue("Notes")
  expect(page.url()).toBe(place)

  await page.goBack()
  await question(page).getByRole("button", { name: "Discard drafts" }).click()
  await expect(page.getByRole("dialog")).toHaveCount(0)
  await expect(page.getByRole("button", { name: /Pump test/ })).toBeVisible()
  expect(page.url()).not.toBe(place)
  expect(await calls(page, "createFolder")).toEqual([])
  // Without input there is no question.
  await page.goForward()
  await expect(page.getByRole("button", { name: "New folder" })).toBeVisible()
  await expect(page.getByRole("dialog")).toHaveCount(0)
})

test("Back asks about a new folder that may have been stored, and Keep keeps the retry of the same request", async ({ page }) => {
  await openSources(page)
  await page.getByRole("button", { name: "New folder" }).click()
  const form = page.getByRole("dialog", { name: "Create folder" })
  await form.getByRole("textbox").fill("Notes")
  await page.evaluate(() => {
    const { gateway, GatewayError } = window.indexView
    gateway.failNext("createFolder", new GatewayError("transport", "The reply was lost."), { applied: true })
  })
  await form.getByRole("button", { name: "Create folder" }).click()
  await expect(form.getByRole("alert")).toHaveText("The reply was lost.")
  await page.goBack()
  await question(page).getByRole("button", { name: "Keep drafts" }).click()
  await form.getByRole("button", { name: "Create folder" }).click()
  await expect(page.getByRole("dialog")).toHaveCount(0)
  const sent = await calls(page, "createFolder")
  expect(sent).toEqual([sent[0], sent[0]])
})

test("Back asks about an open dossier editor and keeps its text", async ({ page }) => {
  await openSources(page)
  await page.getByRole("button", { name: "Dashboard" }).click()
  await openDossier(page)
  await page.getByRole("button", { name: "Edit dossier" }).click()
  await page.getByLabel("Dossier title").fill("Pump test 2")
  await page.goBack()
  await question(page).getByRole("button", { name: "Keep drafts" }).click()
  await expect(page.getByLabel("Dossier title")).toHaveValue("Pump test 2")
  await page.goBack()
  await question(page).getByRole("button", { name: "Discard drafts" }).click()
  await expect(page.getByLabel("Dossier title")).toHaveCount(0)
  await expect(page.getByRole("button", { name: "evidence.md" })).toBeVisible()
})

test("a right that ends keeps an open dossier editor and stops its save", async ({ page }) => {
  await page.goto(address(undefined, "http"))
  await openDossier(page)
  await page.getByRole("button", { name: "Edit dossier" }).click()
  await page.getByLabel("Dossier title").fill("Pump test 2")
  await page.evaluate(() => window.dispatchEvent(new CustomEvent("change-capabilities", { detail: { writes: { index: { saveDossier: false } } } })))
  await expect(page.getByText("You can no longer save here. Copy what you need before you close.")).toBeVisible()
  await expect(page.getByLabel("Dossier title")).toHaveValue("Pump test 2")
  await expect(page.getByRole("button", { name: "Save dossier" })).toBeDisabled()
  await page.getByRole("button", { name: "Cancel" }).click()
  await expect(page.getByRole("button", { name: "Edit dossier" })).toHaveCount(0)
})

test("a right that ends keeps the chosen dossier files on screen and says that they cannot be sent", async ({ page }) => {
  await page.goto(address(undefined, "http"))
  await openDossier(page)
  await page.getByRole("button", { name: /Drop Markdown files here/ }).click()
  const form = page.getByRole("dialog", { name: "Upload dossier documents" })
  await form.getByLabel("Markdown files").setInputFiles([file("log.md", "# Log\n")])
  await page.evaluate(() => window.dispatchEvent(new CustomEvent("change-capabilities", { detail: { writes: { index: { uploadSource: false } } } })))
  await expect(form.getByText("You can no longer add files here.")).toBeVisible()
  await expect(form.getByText("log.md")).toBeVisible()
  await expect(form.getByRole("button", { name: "Upload", exact: true })).toBeDisabled()
  await form.getByRole("button", { name: "Cancel" }).click()
  await expect(page.getByText("Upload documents")).toHaveCount(0)
  expect(await calls(page, "uploadSource")).toEqual([])
})

test("a shell without summaries and local copies offers every other write and names neither", async ({ page }) => {
  await page.goto(address(evidence, "http"))
  await expect(page.getByText("The pump ran for 40 hours.")).toBeVisible()
  for (const name of ["Create index", "New folder", "Upload"]) await expect(page.getByRole("button", { name, exact: true })).toBeVisible()
  await expect(page.getByText(/summar|copies/i)).toHaveCount(0)
  await page.getByRole("button", { name: "Upload", exact: true }).click()
  await page.getByLabel("Markdown file").setInputFiles(file("note.md", "# A note\n\nText of the note.\n"))
  await page.getByRole("dialog").getByRole("button", { name: "Upload Markdown" }).click()
  await expect(page.getByText("Text of the note.")).toBeVisible()
  await expect(page.getByText("Markdown uploaded.")).toBeVisible()
  await page.goto(address(undefined, "http"))
  await openDossier(page)
  for (const name of ["Edit dossier", "Create page"]) await expect(page.getByRole("button", { name, exact: true })).toBeVisible()
})

test("the form of a new index starts with the one workspace of its shell", async ({ page }) => {
  await page.goto(address(undefined, "http"))
  await page.getByRole("button", { name: "Create index" }).click()
  const form = page.getByRole("dialog", { name: "Create index" })
  await expect(form.getByRole("combobox", { name: "Workspace" })).toBeDisabled()
  await expect(form.getByText("Up to 20 lowercase letters, digits or hyphens.")).toBeVisible()
  await form.getByLabel("Short key").fill("notes")
  await form.getByLabel("Title").fill("Notes")
  await form.getByRole("button", { name: "Create index" }).click()
  await expect(page.getByRole("region", { name: "Notes", exact: true })).toBeVisible()
})

test("Index does not tell a person without a workspace to register one", async ({ page }) => {
  await page.goto(address(undefined, "http", "nowhere"))
  await expect(page.getByText("There is no workspace to show.")).toBeVisible()
})

test("a file over the limit of the gateway is refused by name and limit before it is sent", async ({ page }) => {
  const large = file("large.md", "x".repeat(2049))
  await page.goto(address({ view: "sources", ...index }, "http", "small"))
  await page.getByRole("button", { name: "Upload", exact: true }).click()
  const form = page.getByRole("dialog")
  await expect(form.getByText("Choose a folder and a UTF-8 Markdown file up to 2 KiB.")).toBeVisible()
  await form.getByLabel("Markdown file").setInputFiles(large)
  await form.getByRole("button", { name: "Upload Markdown" }).click()
  await expect(form.getByRole("alert")).toHaveText("Markdown uploads are limited to 2 KiB.")
  await form.getByLabel("Markdown file").setInputFiles(file("exact.md", "x".repeat(2048)))
  await form.getByRole("button", { name: "Upload Markdown" }).click()
  await expect(page.getByRole("dialog")).toHaveCount(0)
  expect(await calls(page, "upload")).toHaveLength(1)

  await page.goto(address(undefined, "http", "small"))
  await openDossier(page)
  await page.getByRole("button", { name: /Drop Markdown files here/ }).click()
  const files = page.getByRole("dialog", { name: "Upload dossier documents" })
  await files.getByLabel("Markdown files").setInputFiles([large])
  await files.getByRole("button", { name: "Upload", exact: true }).click()
  await expect(files.getByRole("alert")).toHaveText("large.md. Markdown uploads are limited to 2 KiB.")
  expect(await calls(page, "uploadSource")).toEqual([])
})

test("a file that is no UTF-8 is refused in words, and a heading that is too long for a title is left out", async ({ page }) => {
  await page.goto(address({ view: "sources", ...index }, "http"))
  await page.getByRole("button", { name: "Upload", exact: true }).click()
  const form = page.getByRole("dialog")
  await form.getByLabel("Markdown file").setInputFiles(file("latin.md", Buffer.from([0x23, 0x20, 0xe9])))
  await form.getByRole("button", { name: "Upload Markdown" }).click()
  await expect(form.getByRole("alert")).toHaveText("The Markdown file must contain valid UTF-8.")
  await form.getByLabel("Markdown file").setInputFiles(file("long.md", "# " + "Long ".repeat(50) + "\n"))
  await form.getByRole("button", { name: "Upload Markdown" }).click()
  await expect(page.getByRole("dialog")).toHaveCount(0)
  const [sent] = await page.evaluate(() => window.indexView.gateway.calls.filter(({ operation }) => operation === "upload")
    .map(({ request }) => (request as { title: string | null }).title))
  expect(sent).toBeNull()
})

const largest = 10 * 1024 * 1024
for (const [kind, text, title] of [
  ["one line", "x".repeat(largest), null],
  ["short lines", "short line\n".repeat(largest / 11).slice(0, largest - 10) + "\n# Titled\n", "Titled"],
] as const) {
  test("a file of the largest size is sent and shown when it is " + kind, async ({ page }) => {
    await page.goto(address({ view: "sources", ...index }, "http"))
    await page.getByRole("button", { name: "Upload", exact: true }).click()
    const form = page.getByRole("dialog")
    await form.getByLabel("Markdown file").setInputFiles(file("large.md", text))
    await form.getByRole("button", { name: "Upload Markdown" }).click()
    await expect(page.getByRole("dialog")).toHaveCount(0, { timeout: 15_000 })
    const sent = await page.evaluate(() => window.indexView.gateway.calls.filter(({ operation }) => operation === "upload")
      .map(({ request }) => (request as { title: string | null }).title))
    expect(sent).toEqual([title])
    await expect(page.getByText("This text is too long to format. It is shown as it was written.")).toBeVisible()
    await expect(page.locator("pre")).toBeVisible()
  })
}

test("the dossier editor sends nobody to an upload that the shell refuses", async ({ page }) => {
  for (const [writes, hint] of [[{}, "Upload Markdown in Sources to attach it here."], [{ upload: false }, "This index has no documents to attach."]] as const) {
    await page.goto(address(undefined, "http", "writes=" + encodeURIComponent(JSON.stringify(writes))))
    await page.getByRole("region", { name: "Empty" }).getByRole("button", { name: "Create dossier" }).click()
    await expect(page.getByText(hint)).toBeVisible()
  }
})
