import { expect, test, type Page } from "@playwright/test"

// The shared Designer view on the in-memory gateway, without a widget shell, a host or a bridge.
const shared = { tag: "@requirement:designer-browser-shared-view" }
const lost = ["transport", "The reply was lost.", undefined] as const
const signedOut = ["write-rejected", "Sign in again.", "NotCommitted"] as const
type Write = "saveScenario" | "reorderScenarios" | "saveFlow" | "linkWorkItem" | "unlinkWorkItem"
type Failure = readonly [kind: "write-rejected" | "transport", message: string, writeOutcome: "Rejected" | "NotCommitted" | undefined]

function calls(page: Page, operation: string) {
  return page.evaluate(wanted => window.designerView.gateway.calls.filter(call => call.operation === wanted)
    .map(call => call.request as { operationId: string; title?: string }), operation)
}

function failNext(page: Page, operation: Write, [kind, message, writeOutcome]: Failure, applied = false) {
  return page.evaluate(([operation, kind, message, writeOutcome, applied]) => {
    const { gateway, GatewayError } = window.designerView
    gateway.failNext(operation, new GatewayError(kind, message, { writeOutcome }), { applied })
  }, [operation, kind, message, writeOutcome, applied] as const)
}

const intents = (page: Page) => page.evaluate(() => window.designerView.intents)
const heading = (page: Page, name: string) => page.getByRole("heading", { name, level: 1 })

async function openSteps(page: Page) {
  await page.getByRole("tab", { name: "Process", exact: true }).click()
  await page.getByRole("tab", { name: "Steps" }).click()
}

test("Designer opens a scenario from any gateway, and choosing another is an intent", shared, async ({ page }) => {
  await page.goto("/designer-view.html?stay")
  await expect(heading(page, "Settle")).toBeVisible()
  await page.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "Orders", exact: true }).click()
  expect(await intents(page)).toEqual(["open accept"])
  // This shell keeps its location, as one does while it asks about a draft.
  await expect(heading(page, "Settle")).toBeVisible()
})

test("Designer follows a location whose IDs are free text", shared, async ({ page }) => {
  await page.goto("/designer-view.html?contexts")
  await page.getByRole("combobox", { name: "Context definition" }).click()
  await page.getByRole("option", { name: "Orders" }).click()
  await expect(heading(page, "Settle")).toBeVisible()
  await page.goto("/designer-view.html?contexts&context=" + encodeURIComponent("Billing & tax/1"))
  await expect(page.getByRole("combobox", { name: "Context definition" })).toHaveText("Billing")
  await page.goto("/designer-view.html?scenario=" + encodeURIComponent("a/b?c"))
  await expect(page.getByRole("alert")).toHaveText("The requested scenario is unavailable.")
})

test("Designer shows the guidance of its shell in a workspace without context definitions", shared, async ({ page }) => {
  await page.goto("/designer-view.html?empty")
  await expect(page.getByText("No context definitions in this workspace. Ask a designer to add one.")).toBeVisible()
})

test("a reader sees everything in Designer and no control that writes", shared, async ({ page }) => {
  await page.goto("/designer-view.html?readOnly&scenario=accept")
  await expect(heading(page, "Accept")).toBeVisible()
  await expect(page.getByRole("button", { name: /Edit scenario|New process|Create process|Reorder|Move/ })).toHaveCount(0)
  await openSteps(page)
  await expect(page.getByRole("heading", { name: "Quote", exact: true })).toBeVisible()
  await expect(page.getByRole("button", { name: /Edit steps|Add steps/ })).toHaveCount(0)
  await page.getByRole("tab", { name: "Work items" }).click()
  await expect(page.getByRole("link", { name: /42/ })).toBeVisible()
  await expect(page.getByRole("button", { name: /Unlink|Link work item/ })).toHaveCount(0)
})

for (const [write, control] of [
  ["saveScenario", "Edit scenario"], ["saveFlow", "Edit steps"], ["linkWorkItem", "Link work item"], ["unlinkWorkItem", /^Unlink/],
] as const)
  test(`Designer leaves out exactly the control of ${write} when the shell refuses it`, shared, async ({ page }) => {
    await page.goto("/designer-view.html?scenario=accept&writes=" + encodeURIComponent(JSON.stringify({ [write]: false })))
    await expect(heading(page, "Accept")).toBeVisible()
    const seen: Record<string, number> = { saveScenario: await page.getByRole("button", { name: "Edit scenario" }).count() }
    await openSteps(page)
    await expect(page.getByRole("heading", { name: "Quote", exact: true })).toBeVisible()
    seen.saveFlow = await page.getByRole("button", { name: "Edit steps" }).count()
    await page.getByRole("tab", { name: "Work items" }).click()
    await expect(page.getByRole("link", { name: /42/ })).toBeVisible()
    seen.linkWorkItem = await page.getByRole("button", { name: "Link work item" }).count()
    seen.unlinkWorkItem = await page.getByRole("button", { name: /^Unlink/ }).count()
    expect(seen).toEqual({ saveScenario: 1, saveFlow: 1, linkWorkItem: 1, unlinkWorkItem: 1, [write]: 0 })
    await expect(page.getByRole("button", { name: control })).toHaveCount(0)
  })

for (const write of ["createScenario", "createFlow", "reorderScenarios"] as const)
  test(`Designer leaves out exactly ${write} when the shell refuses it`, shared, async ({ page }) => {
    await page.goto("/designer-view.html?scenario=settle&writes=" + encodeURIComponent(JSON.stringify({ [write]: false })))
    await openSteps(page)
    await expect(page.getByRole("heading", { name: "Process steps" })).toBeVisible()
    const count = (allowed: boolean) => allowed ? 1 : 0
    await expect(page.getByRole("button", { name: "New process in Intake" })).toHaveCount(count(write !== "createScenario"))
    await expect(page.getByRole("button", { name: "Create flow" })).toHaveCount(count(write !== "createFlow"))
    await expect(page.getByText("This scenario has no process flow.")).toHaveCount(count(write === "createFlow"))
    await expect(page.getByText(/^Drag the scenario/)).toHaveCount(count(write !== "reorderScenarios"))
    await expect(page.getByRole("button", { name: "Edit scenario" })).toBeVisible()
  })

test("a Designer order that was refused shows the reason and the order that the server holds", shared, async ({ page }) => {
  await page.goto("/designer-view.html")
  const settle = page.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "Settle", exact: true })
  await expect(settle).toBeVisible()
  await failNext(page, "reorderScenarios", ["write-rejected", "The scenarios changed.", "Rejected"])
  await settle.press("Alt+ArrowDown")
  await expect(page.getByText("The scenarios changed.")).toBeVisible()
  await settle.press("Alt+ArrowDown")
  await expect.poll(async () => (await calls(page, "reorderScenarios")).length).toBe(2)
  await expect(page.getByText("The scenarios changed.")).toHaveCount(0)
  // The person opened no scenario, so the view first names the one it shows. The new order would replace it.
  expect(await intents(page)).toContain("show settle")
})

test("a right that ends leaves the text of an open Designer edit and stops its save", shared, async ({ page }) => {
  await page.goto("/designer-view.html?scenario=accept")
  await page.getByRole("button", { name: "Edit scenario" }).click()
  const dialog = page.getByRole("dialog")
  await dialog.getByLabel("Title").fill("Accept an order")
  await page.evaluate(() => window.dispatchEvent(new CustomEvent("change-capabilities", { detail: { readOnly: true } })))
  await expect(dialog.getByText("You can no longer save here. Copy what you need before you close.")).toBeVisible()
  await expect(dialog.getByLabel("Title")).toHaveValue("Accept an order")
  await expect(dialog.getByRole("button", { name: "Save scenario" })).toBeDisabled()
})

test("an edit that is too large for the server stays open in Designer with the reason", shared, async ({ page }) => {
  await page.goto("/designer-view.html?idempotent&scenario=accept")
  await page.getByRole("button", { name: "Edit scenario" }).click()
  const dialog = page.getByRole("dialog")
  await dialog.getByLabel("Business purpose").fill("x".repeat(100_000))
  await failNext(page, "saveScenario", ["write-rejected", "This scenario is too large to save here. Nothing was saved.", "Rejected"])
  await dialog.getByRole("button", { name: "Save scenario" }).click()
  await expect(dialog.getByRole("alert")).toHaveText("This scenario is too large to save here. Nothing was saved.")
  await expect(dialog.getByText(/may have/)).toHaveCount(0)
  await dialog.getByLabel("Business purpose").fill("Accept orders of customers")
  await dialog.getByRole("button", { name: "Save scenario" }).click()
  await expect(dialog).toHaveCount(0)
  await expect(page.getByText("Accept orders of customers")).toBeVisible()
  const [first, second] = await calls(page, "saveScenario")
  expect(second.operationId).not.toBe(first.operationId)
})

for (const { name, operation, open, field, save } of [
  { name: "scenario", operation: "saveScenario", open: async (page: Page) => { await page.getByRole("button", { name: "Edit scenario" }).click() },
    field: "Title", save: "Save scenario" },
  { name: "step", operation: "saveFlow", open: async (page: Page) => { await openSteps(page); await page.getByRole("button", { name: "Edit steps" }).click() },
    field: "Step 1", save: "Save steps" },
] as const) {
  test(`a Designer ${name} edit that may have been saved repeats the same request where the server keeps it`, shared, async ({ page }) => {
    await page.goto("/designer-view.html?idempotent&scenario=accept")
    await open(page)
    const dialog = page.getByRole("dialog")
    await dialog.getByLabel(field, { exact: true }).fill("Changed")
    await failNext(page, operation, lost, true)
    await dialog.getByRole("button", { name: save }).click()
    const uncertain = dialog.getByText(/The save may have succeeded\. Retry the same request/)
    await expect(uncertain).toBeVisible()
    await expect(dialog.getByLabel(field, { exact: true })).toBeDisabled()
    await failNext(page, operation, signedOut)
    await dialog.getByRole("button", { name: "Retry same request" }).click()
    await expect(dialog.getByRole("alert")).toHaveText("This attempt was not accepted, but an earlier one may have been saved. Sign in again.")
    await expect(uncertain).toBeVisible()
    await dialog.getByRole("button", { name: "Retry same request" }).click()
    await expect(dialog).toHaveCount(0)
    const sent = await calls(page, operation)
    expect(sent).toHaveLength(3)
    expect(sent[1]).toEqual(sent[0])
    expect(sent[2]).toEqual(sent[0])
  })

  test(`a Designer ${name} edit stays editable after a lost reply where the server cannot tell a repeat`, shared, async ({ page }) => {
    await page.goto("/designer-view.html?scenario=accept")
    await open(page)
    const dialog = page.getByRole("dialog")
    await failNext(page, operation, lost)
    await dialog.getByRole("button", { name: save }).click()
    await expect(dialog.getByRole("alert")).toHaveText("The reply was lost.")
    await dialog.getByLabel(field, { exact: true }).fill("Changed")
    await failNext(page, operation, signedOut)
    await dialog.getByRole("button", { name: save }).click()
    await expect(dialog.getByRole("alert")).toContainText("an earlier one may have been saved. Sign in again.")
    await dialog.getByRole("button", { name: save }).click()
    await expect(dialog).toHaveCount(0)
  })
}

test("a new Designer scenario is shown by an intent that is no departure", shared, async ({ page }) => {
  await page.goto("/designer-view.html")
  await page.getByRole("button", { name: /New process/ }).first().click()
  const dialog = page.getByRole("dialog")
  for (const field of ["Title", "Business purpose", "Participant", "Trigger"]) await dialog.getByLabel(field, { exact: true }).fill("Return")
  await dialog.getByRole("button", { name: "Create process" }).click()
  await expect(heading(page, "Return")).toBeVisible()
  expect(await intents(page)).toEqual([expect.stringMatching(/^show /)])
  expect(await calls(page, "saveScenario")).toEqual([expect.objectContaining({ title: "Return", expectedVersion: null })])
})

for (const [name, address, evidence, items] of [
  ["states", "unavailable", "Evidence is recorded on a PC.", "Work items are kept on a PC."],
  ["lacks", "without=implementation&without=workItems", "Implementation evidence is not available here.", "Work items are not available here."],
] as const)
  test(`Designer says what its shell ${name} in place of evidence and work items, and calls neither`, shared, async ({ page }) => {
    await page.goto("/designer-view.html?scenario=accept&" + address)
    await page.getByRole("tab", { name: "Requirements" }).click()
    await expect(page.getByText(evidence)).toBeVisible()
    await expect(page.getByText("Preserve the quoted price.").first()).toBeVisible()
    await expect(page.getByRole("button", { name: /evidence/i })).toHaveCount(0)
    await expect(page.getByText(/Referenced work-items/)).toHaveCount(0)
    await page.getByRole("tab", { name: "Work items" }).click()
    const panel = page.getByRole("tabpanel", { name: "Work items" })
    await expect(panel).toHaveText(items)
    await expect(panel.getByRole("button")).toHaveCount(0)
    for (const operation of ["implementation", "workItemProviders", "workItems"]) expect(await calls(page, operation)).toEqual([])
  })

test("Designer shows what a host recorded, by whom and when, with the statement of the shell", shared, async ({ page }) => {
  await page.goto("/designer-view.html?recorded&origin&without=providers&scenario=accept")
  await page.getByRole("tab", { name: "Requirements" }).click()
  const panel = page.getByRole("tabpanel", { name: "Requirements" })
  await expect(panel.getByText("Evidence as the sender reported it.")).toBeVisible()
  await expect(panel.getByText("Work items as the sender reported them.")).toBeVisible()
  await expect(panel.getByText("energy/pricing", { exact: true })).toBeVisible()
  await expect(panel.getByText(/^Recorded by person-one on /)).toBeVisible()
  await expect(panel.getByText(/^Referenced work-items: 43 \(recorded by person-one on /)).toBeVisible()
  await expect(panel.getByText(/There are more/)).toHaveCount(0)
  await panel.getByRole("button", { name: "Show Git evidence" }).click()
  await expect(panel.getByLabel("Code excerpt from src/Quote.cs")).toContainText("Store(quote);")
  const left = panel.getByRole("listitem").filter({ hasText: "Reads the price." }).last()
  await expect(left).toContainText("src/Price.cs")
  await expect(left).toContainText("Lines 1 to 2")
  await expect(left).toContainText("last changed in 11111111")
  await expect(left.getByText("The source text of these lines is not kept here.")).toBeVisible()
  await expect(left.getByRole("button")).toHaveCount(0)
})

test("Designer tells a source text that is withheld from the reader from one that is not kept", shared, async ({ page }) => {
  await page.goto("/designer-view.html?recorded&withheld&scenario=accept")
  await page.getByRole("tab", { name: "Requirements" }).click()
  const panel = page.getByRole("tabpanel", { name: "Requirements" })
  await panel.getByRole("button", { name: "Show Git evidence" }).click()
  await expect(panel.getByText(/^The source text of these lines is withheld from you\./)).toHaveCount(2)
  await expect(panel.getByText("The source text of these lines is not kept here.")).toHaveCount(0)
  await expect(panel.getByText("src/Quote.cs")).toBeVisible()
})

test("Designer states no origin of its records for a shell that gives none", shared, async ({ page }) => {
  await page.goto("/designer-view.html?recorded&scenario=accept")
  await page.getByRole("tab", { name: "Requirements" }).click()
  await expect(page.getByText(/^Recorded by person-one on /)).toBeVisible()
  await expect(page.getByText(/sender/)).toHaveCount(0)
})

test("Designer never shows an item of a server without a provider as read there, also when its record says nothing", shared, async ({ page }) => {
  await page.goto("/designer-view.html?without=providers&scenario=accept")
  await page.getByRole("tab", { name: "Requirements" }).click()
  await expect(page.getByText(/^Referenced work-items: .*\(as recorded\)/)).toBeVisible()
  await page.getByRole("tab", { name: "Work items" }).click()
  await expect(page.getByRole("tabpanel", { name: "Work items" }).getByText("Shown as recorded", { exact: true })).toBeVisible()
  // A server that reaches the provider reads the item there.
  await page.goto("/designer-view.html?scenario=accept")
  await page.getByRole("tab", { name: "Work items" }).click()
  await expect(page.getByRole("tabpanel", { name: "Work items" }).getByRole("listitem")).not.toHaveCount(0)
  await expect(page.getByText(/as recorded/)).toHaveCount(0)
})

test("Designer says that there are more updates and links than it shows", shared, async ({ page }) => {
  await page.goto("/designer-view.html?more&scenario=accept")
  await page.getByRole("tab", { name: "Requirements" }).click()
  await expect(page.getByText(/^There are more implementation updates than are shown here\./)).toBeVisible()
  await expect(page.getByText("There are more work-item links than are shown here.")).toBeVisible()
})

test("Designer lists recorded links and removes them on a server that reaches no provider", shared, async ({ page }) => {
  await page.goto("/designer-view.html?recorded&origin&without=providers&scenario=accept&writes=" + encodeURIComponent('{"linkWorkItem":false}'))
  await page.getByRole("tab", { name: "Work items" }).click()
  const panel = page.getByRole("tabpanel", { name: "Work items" })
  await expect(panel.getByRole("link", { name: /42/ })).toHaveAttribute("href", "https://dev.azure.com/northwind/Sales/_workitems/edit/42")
  await expect(panel.getByText("Original board title")).toBeVisible()
  await expect(panel.getByText(/^Shown as recorded by person-one on /)).toBeVisible()
  await expect(panel.getByText("Work items as the sender reported them.")).toBeVisible()
  await expect(panel.getByLabel("Work-item ID or URL")).toHaveCount(0)
  await panel.getByRole("button", { name: "Unlink 42 from northwind" }).click()
  await expect(panel.getByText("No work items linked to this scenario.")).toBeVisible()
  expect(await calls(page, "workItemProviders")).toEqual([])
})

test("Designer sends no text over the limit, names the field and keeps the edit", shared, async ({ page }) => {
  await page.goto("/designer-view.html?scenario=accept")
  await page.getByRole("button", { name: "Edit scenario" }).click()
  const dialog = page.getByRole("dialog")
  await dialog.getByLabel("Business purpose").fill("x".repeat(100_001))
  await dialog.getByRole("button", { name: "Save scenario" }).click()
  await expect(dialog.getByRole("alert")).toHaveText("Business purpose has 100,001 characters, and at most 100,000 can be saved. Shorten it and save again.")
  await expect(dialog.getByLabel("Business purpose")).toHaveValue("x".repeat(100_001))
  expect(await calls(page, "saveScenario")).toEqual([])
  await dialog.getByLabel("Business purpose").fill("x".repeat(100_000))
  await dialog.getByRole("button", { name: "Save scenario" }).click()
  await expect(dialog).toHaveCount(0)
})

test("Designer reads again after a refusal for a missing sign-in", shared, async ({ page }) => {
  await page.goto("/designer-view.html?scenario=accept")
  await expect(heading(page, "Accept")).toBeVisible()
  await page.evaluate(() => {
    const { gateway, GatewayError } = window.designerView
    gateway.failNext("scenarios", new GatewayError("rejected", "Sign in to read this context.", { code: "MOD106" }))
  })
  const refresh = page.getByRole("button", { name: "Refresh Designer" })
  await refresh.click()
  await expect(page.getByRole("alert")).toHaveText("Sign in to read this context.")
  await refresh.click()
  await expect(heading(page, "Accept")).toBeVisible()
  await expect(page.getByRole("alert")).toHaveCount(0)
})

test("Designer shows the source of a diagram without a renderer, and the drawing of the shell that brings one", shared, async ({ page }) => {
  await page.goto("/designer-view.html?scenario=accept")
  await page.getByRole("tab", { name: "Process", exact: true }).click()
  await expect(page.getByRole("figure").getByText("Order --> Quote")).toBeVisible()
  await expect(page.getByRole("region", { name: "Process flow diagram" })).toHaveCount(0)
  await page.goto("/designer-view.html?diagrams&scenario=accept")
  await page.getByRole("tab", { name: "Process", exact: true }).click()
  await expect(page.getByRole("region", { name: "Process flow diagram" }).getByText("Drawn")).toBeVisible()
})

test("a work item in Designer is an ordinary link without a host that opens it", shared, async ({ page }) => {
  await page.goto("/designer-view.html?scenario=accept")
  await page.getByRole("tab", { name: "Work items" }).click()
  const link = page.getByRole("link", { name: /42/ })
  await expect(link).toHaveAttribute("target", "_blank")
  await expect(link).toHaveAttribute("rel", "noopener noreferrer")
  await expect(link).toHaveAttribute("href", "https://dev.azure.com/Sales/_workitems/edit/42")
})

const question = (page: Page) => page.getByRole("dialog", { name: "Discard drafts?" })

/** Opens Accept from Settle, so Back has a place to go. */
async function openAccept(page: Page) {
  await page.goto("/designer-view.html?scenario=settle")
  await expect(heading(page, "Settle")).toBeVisible()
  await page.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "Orders", exact: true }).click()
  await expect(heading(page, "Accept")).toBeVisible()
}

test("Back asks about an open Designer edit: Keep keeps the text and the address, Discard leaves", shared, async ({ page }) => {
  await openAccept(page)
  await page.getByRole("button", { name: "Edit scenario" }).click()
  const title = page.getByRole("dialog", { name: "Edit scenario" }).getByLabel("Title")
  await title.fill("Accept an order")
  const place = page.url()
  await page.goBack()
  await expect(question(page)).toContainText("the open draft in Designer")
  await question(page).getByRole("button", { name: "Keep drafts" }).click()
  await expect(question(page)).toHaveCount(0)
  await expect(title).toHaveValue("Accept an order")
  expect(page.url()).toBe(place)

  await page.goBack()
  await question(page).getByRole("button", { name: "Discard drafts" }).click()
  await expect(heading(page, "Settle")).toBeVisible()
  await expect(page.getByRole("dialog")).toHaveCount(0)
  expect(await calls(page, "saveScenario")).toEqual([])
  await page.goForward()
  await expect(heading(page, "Accept")).toBeVisible()
  await expect(question(page)).toHaveCount(0)
})

test("Back asks about a Designer save that may have been done, and Keep keeps the retry of the same request", shared, async ({ page }) => {
  await openAccept(page)
  await page.getByRole("button", { name: "Edit scenario" }).click()
  const form = page.getByRole("dialog", { name: "Edit scenario" })
  await form.getByLabel("Title").fill("Accept an order")
  await failNext(page, "saveScenario", lost, true)
  await form.getByRole("button", { name: "Save scenario" }).click()
  await expect(form.getByRole("alert")).toContainText("The reply was lost.")
  await page.goBack()
  await question(page).getByRole("button", { name: "Keep drafts" }).click()
  await expect(question(page)).toHaveCount(0)
  await form.getByRole("button", { name: /Save scenario|Retry/ }).click()
  await expect.poll(async () => (await calls(page, "saveScenario")).length).toBe(2)
  const sent = await calls(page, "saveScenario")
  expect(sent[1]).toEqual(sent[0])
})

test("Back asks about an open Designer step edit: Keep keeps the text, Discard leaves and drops the edit", shared, async ({ page }) => {
  await openAccept(page)
  await openSteps(page)
  await page.getByRole("button", { name: "Edit steps" }).click()
  const form = page.getByRole("dialog", { name: "Edit process steps" })
  await form.getByRole("textbox").first().fill("Draft a quote")
  await page.goBack()
  await question(page).getByRole("button", { name: "Keep drafts" }).click()
  await expect(question(page)).toHaveCount(0)
  await expect(form.getByRole("textbox").first()).toHaveValue("Draft a quote")

  await page.goBack()
  await question(page).getByRole("button", { name: "Discard drafts" }).click()
  await expect(heading(page, "Settle")).toBeVisible()
  await expect(question(page)).toHaveCount(0)
  await page.goForward()
  await expect(heading(page, "Accept")).toBeVisible()
  await expect(form).toHaveCount(0)
})

/** Holds the answer of a write until the page gets the event "answer". */
async function hold(page: Page, operation: "unlinkWorkItem" | "saveScenario" | "reorderScenarios") {
  await page.evaluate(operation => {
    const { gateway } = window.designerView
    const answered = new Promise<void>(resolve => window.addEventListener("answer", () => resolve(), { once: true }))
    const held = <Request, Answer>(write: (request: Request) => Promise<Answer>) => async (request: Request) => {
      const answer = await write(request)
      await answered
      return answer
    }
    if (operation === "unlinkWorkItem") gateway.workItems!.unlink = held(gateway.workItems!.unlink)
    else if (operation === "saveScenario") gateway.saveScenario = held(gateway.saveScenario)
    else gateway.reorderScenarios = held(gateway.reorderScenarios)
  }, operation)
}

for (const { name, operation, from, to, title, send } of [
  { name: "an unlink of a work item", operation: "unlinkWorkItem", from: "Settle", to: "Orders", title: "Accept", async send(page: Page) {
    await page.getByRole("tab", { name: "Work items" }).click()
    await page.getByRole("button", { name: /^Unlink/ }).first().click()
  } },
  { name: "a new process flow", operation: "saveScenario", from: "Accept", to: "Settle", title: "Settle", async send(page: Page) {
    await page.getByRole("tab", { name: "Process", exact: true }).click()
    await page.getByRole("tab", { name: "Steps" }).click()
    await page.getByRole("button", { name: "Create flow" }).click()
  } },
  { name: "a new order of scenarios", operation: "reorderScenarios", from: "Accept", to: "Settle", title: "Settle", async send(page: Page) {
    await page.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: "Settle", exact: true }).press("Alt+ArrowDown")
  } },
] as const) test(`Back asks in Designer while ${name} is on its way, and no longer after its answer`, shared, async ({ page }) => {
  await page.goto("/designer-view.html?scenario=" + from.toLowerCase())
  await expect(heading(page, from)).toBeVisible()
  await page.getByRole("navigation", { name: "Scenarios" }).getByRole("button", { name: to, exact: true }).click()
  await expect(heading(page, title)).toBeVisible()
  await hold(page, operation)
  await send(page)
  await expect.poll(async () => (await calls(page, operation)).length).toBe(1)

  await page.goBack()
  await expect(question(page)).toContainText("the open draft in Designer")
  await question(page).getByRole("button", { name: "Keep drafts" }).click()
  await expect(question(page)).toHaveCount(0)
  await expect(heading(page, title)).toBeVisible()

  await page.evaluate(() => window.dispatchEvent(new Event("answer")))
  await expect(page.getByRole("button", { name: operation === "saveScenario" ? "Add steps" : "Edit scenario" })).toBeEnabled()
  await expect.poll(() => page.locator("[data-epic-draft]").count()).toBe(0)
  await page.goBack()
  await expect(heading(page, from)).toBeVisible()
  await expect(question(page)).toHaveCount(0)
})

test("Designer says that the work items of its requirements are missing, next to missing evidence", shared, async ({ page }) => {
  const [evidence, items] = ["Some implementation evidence could not be loaded.", "The work items of these requirements could not be loaded."]
  for (const [missing, seen] of [["evidence", [1, 0]], ["workItems", [0, 1]], ["evidence,workItems", [1, 1]]] as const) {
    await page.goto("/designer-view.html?scenario=accept&missing=" + missing)
    await page.getByRole("tab", { name: "Requirements" }).click()
    await expect(page.getByText(/linked to/)).toBeVisible()
    await expect(page.getByText(evidence)).toHaveCount(seen[0])
    await expect(page.getByText(items)).toHaveCount(seen[1])
  }
})
