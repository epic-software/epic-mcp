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
