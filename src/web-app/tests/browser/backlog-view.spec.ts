import { expect, test, type Page } from "@playwright/test"

// The shared Backlog view on the in-memory gateway, without a widget shell, a host or a bridge.
const mobile = "20000000-0000-0000-0000-000000000003"
type Operation = "read" | "change" | "decide" | "saveRequirement"

function calls(page: Page, ...operations: Operation[]) {
  return page.evaluate(wanted => window.backlogView.gateway.calls.filter(call => wanted.includes(call.operation as Operation))
    .map(call => call.request as { change?: { operationId: string } }), operations)
}

function failNext(page: Page, operation: Operation, kind: "rejected" | "write-rejected" | "transport", message: string,
  writeOutcome?: "Rejected" | "NotCommitted" | "Unknown", applied = false) {
  return page.evaluate(([operation, kind, message, writeOutcome, applied]) => {
    const { gateway, GatewayError } = window.backlogView
    gateway.failNext(operation, new GatewayError(kind, message, { writeOutcome }), { applied })
  }, [operation, kind, message, writeOutcome, applied] as const)
}

test("the view opens the first plan of a workspace from any gateway and shows its records", async ({ page }) => {
  await page.goto("/backlog-view.html")
  await expect(page.getByRole("heading", { name: "Backlog", level: 1 })).toBeVisible()
  await expect(page.getByText(/Connected · https:\/\/epic\.test · .* · Revision 12/)).toBeVisible()
  await expect(page.getByRole("combobox", { name: "Switch backlog" })).toHaveText("Main")
  await page.getByRole("button", { name: /Export opens|Review/ }).first().click()
  await expect(page.getByRole("dialog").getByText("Export opens").first()).toBeVisible()
  // Without a location the gateway chooses the plan. The view does not derive its ID from the workspace.
  const [request] = await calls(page, "read")
  expect(request).toEqual({ workspaceId: expect.any(String) })
})

test("the coverage ring, legend and bars have the tones of the portal dashboard in both themes", async ({ page }) => {
  await page.goto("/backlog-view.html")
  const summary = page.getByRole("region", { name: "Verification summary" })
  const tones = { Verified: "rgb(16, 185, 129)", Partial: "rgb(251, 191, 36)", Open: "rgb(251, 113, 133)" }
  for (const dark of [false, true]) {
    await page.evaluate(dark => document.documentElement.classList.toggle("dark", dark), dark)
    for (const [status, tone] of Object.entries(tones))
      await expect(summary.getByRole("button", { name: status, exact: false }).filter({ hasText: "%" }).locator("span span")).toHaveCSS("background-color", tone)
    await expect(summary.locator("circle").last()).toHaveCSS("stroke", tones.Open)
    await expect(summary.getByRole("button", { name: /Acceptance tests/ }).locator("[aria-hidden] > span")).toHaveCSS("background-color", tones.Verified)
  }
})

test("a status has the tone of the portal: an open result is quiet and only a blocked or failed one is an error", async ({ page }) => {
  await page.goto("/backlog-view.html")
  const row = page.getByRole("table").getByRole("row")
  const expectTone = async (label: string, token: string) => {
    const status = row.getByText(label, { exact: true }).first()
    await expect(status).toBeVisible()
    const [text, wanted] = await status.evaluate((element, token) => {
      const probe = element.parentElement!.appendChild(document.createElement("i"))
      probe.style.color = `var(--${token})`
      const colors = [getComputedStyle(element).color, getComputedStyle(probe).color]
      probe.remove()
      return colors
    }, token)
    expect(text).toBe(wanted)
  }
  await expectTone("Open", "muted-foreground")
  await page.getByRole("tab", { name: /Acceptance tests/ }).click()
  await expectTone("Verified", "positive")
  await page.getByRole("tab", { name: /Follow-up/ }).click()
  await expectTone("In progress", "amber")
  await page.getByRole("tab", { name: /Milestones/ }).click()
  await expectTone("Blocked", "destructive")
})

test("choosing and creating a plan are intents, and the view follows the location it is given", async ({ page }) => {
  await page.goto("/backlog-view.html?stay")
  const picker = page.getByRole("combobox", { name: "Switch backlog" })
  await picker.click()
  await page.getByRole("option", { name: "Mobile" }).click()
  expect(await page.evaluate(() => window.backlogView.intents)).toEqual(["open " + mobile])
  // This shell keeps its location, as one does while it asks about a draft.
  await expect(picker).toHaveText("Main")
  await page.getByRole("button", { name: "New backlog" }).click()
  await page.getByLabel("Backlog name").fill("Web")
  await page.getByRole("button", { name: "Create backlog" }).click()
  await expect(picker).toHaveText("Web")
  const [{ change }] = await calls(page, "change")
  expect(await page.evaluate(() => window.backlogView.intents)).toEqual(["open " + mobile, "created " + change!.operationId])
  await expect(page.getByText(/Revision 1$/)).toBeVisible()
})

test("a failed read shows its message and Retry reads again", async ({ page }) => {
  await page.goto("/backlog-view.html?unavailable")
  const alert = page.getByRole("alert")
  await expect(alert).toContainText("The backlog is unavailable.")
  await alert.getByRole("button", { name: "Retry" }).click()
  await expect(page.getByText(/Revision 12/)).toBeVisible()
  await expect(alert).toHaveCount(0)
})

for (const [outcome, kind, retry] of [["Unknown", "rejected", true], [undefined, "transport", true], ["Rejected", "write-rejected", false]] as const)
  test(`a save that failed as ${kind} with the outcome ${outcome ?? "missing"} ${retry ? "is held for the same request" : "stays editable"}`, async ({ page }) => {
    await page.goto("/backlog-view.html")
    await page.getByRole("button", { name: "New proposal" }).click()
    const dialog = page.getByRole("dialog")
    await dialog.getByLabel("Title").fill("Export customer history")
    await failNext(page, "change", kind, "The save failed.", outcome)
    await dialog.getByRole("button", { name: "Save work item" }).click()
    await expect(dialog.getByRole("alert")).toContainText("The save failed.")
    if (retry) await expect(dialog.getByLabel("Title")).toBeDisabled()
    else await expect(dialog.getByLabel("Title")).toBeEnabled()
    await dialog.getByRole("button", { name: retry ? "Retry same request" : "Save work item" }).click()
    await expect(dialog).toHaveCount(0)
    await expect(page.getByText("Export customer history")).toBeVisible()
    const [first, second] = await calls(page, "change")
    if (retry) expect(second).toEqual(first)
    else expect(second.change!.operationId).not.toBe(first.change!.operationId)
  })

for (const [operation, address, open, field, value, save, repeat] of [
  ["change", "", "New proposal", "Title", "Export history", "Save work item", "Retry same request"],
  ["decide", "?kind=gate&id=g1", "Record decision", "Decision reason", "Too early", "Save decision", "Retry same request"],
  ["saveRequirement", "", "New requirement", "Requirement wording", "Keep the date", "Save requirement", "Retry same request"],
  ["change", "", "Rename backlog", "Backlog name", "Release", "Save name", "Retry save"],
  ["change", "", "New backlog", "Backlog name", "Web", "Create backlog", "Retry save"],
] as const)
  test(`${open} that may have been saved stays so when its repeat is refused`, async ({ page }) => {
    await page.goto("/backlog-view.html" + address)
    await expect(page.getByText(/Revision 12/)).toBeVisible()
    if (operation === "saveRequirement") await page.getByRole("tab", { name: /Requirements/ }).click()
    await page.getByRole("button", { name: open, exact: true }).click()
    const dialog = page.getByRole("dialog")
    if (operation === "decide") await dialog.getByLabel("Decision *", { exact: true }).selectOption("Rejected")
    if (operation === "saveRequirement") await dialog.getByLabel("Requirement ID").fill("R9")
    await dialog.getByLabel(field).fill(value)
    await failNext(page, operation, "transport", "The reply was lost.", undefined, true)
    await dialog.getByRole("button", { name: save }).click()
    const uncertain = dialog.getByText(/may have (succeeded|been saved)\. Retry/)
    await expect(uncertain).toBeVisible()
    await failNext(page, operation, "write-rejected", "Sign in again.", "NotCommitted")
    await dialog.getByRole("button", { name: repeat }).click()
    await expect(dialog.getByRole("alert")).toContainText("This attempt was not accepted, but an earlier one may have been saved. Sign in again.")
    await expect(uncertain).toBeVisible()
    await expect(dialog.getByLabel(field)).toHaveJSProperty(open.endsWith("backlog") ? "readOnly" : "value", open.endsWith("backlog") ? true : value)
    await dialog.getByRole("button", { name: repeat }).click()
    await expect(dialog).toHaveCount(0)
    const sent = await calls(page, operation)
    expect(sent).toEqual([sent[0], sent[0], sent[0]])
  })

for (const idempotent of [false, true])
  test(`an uncertain wording edit ${idempotent ? "is sent again" : "is checked first"} when the gateway ${idempotent ? "keeps" : "does not keep"} its operation ID`, async ({ page }) => {
    await page.goto("/backlog-view.html?kind=requirement&id=R1" + (idempotent ? "&idempotent" : ""))
    const dialog = page.getByRole("dialog")
    await dialog.getByRole("button", { name: "Edit", exact: true }).click()
    await dialog.getByLabel("Requirement wording").fill("Keep all rows")
    await failNext(page, "saveRequirement", "transport", "The reply was lost.", undefined, true)
    await failNext(page, "read", "transport", "The connection was lost.")
    await dialog.getByRole("button", { name: "Save requirement" }).click()
    await expect(dialog.getByText("We’ll check the current wording before retrying this edit.")).toHaveCount(idempotent ? 0 : 1)
    await dialog.getByRole("button", { name: idempotent ? "Retry same request" : "Check and retry" }).click()
    await expect(dialog).toHaveCount(0)
    const sent = await calls(page, "saveRequirement")
    expect(sent).toEqual(idempotent ? [sent[0], sent[0]] : [sent[0]])
  })

/** Opens a requirement from the list, starts an edit and types into it. The list is then one entry back in the history. */
async function editWording(page: Page) {
  await page.goto("/backlog-view.html?idempotent")
  await page.getByRole("tab", { name: /Requirements/ }).click()
  await page.getByRole("tabpanel").locator("tbody button").first().click()
  const sheet = page.getByRole("dialog").filter({ hasText: "requirement" }).last()
  await sheet.getByRole("button", { name: "Edit", exact: true }).click()
  await sheet.getByLabel("Requirement wording").fill("Keep all rows")
}

test("Back and Forward ask about an open edit, and Keep keeps its text and its address", async ({ page }) => {
  await editWording(page)
  const address = page.url()
  const wording = page.getByLabel("Requirement wording")
  const question = page.getByRole("dialog", { name: "Discard drafts?" })
  await page.goBack()
  await expect(question).toBeVisible()
  await question.getByRole("button", { name: "Keep drafts" }).click()
  await expect(question).toHaveCount(0)
  await expect(wording).toHaveValue("Keep all rows")
  expect(page.url()).toBe(address)

  await page.goBack()
  await question.getByRole("button", { name: "Discard drafts" }).click()
  await expect(page.getByRole("dialog")).toHaveCount(0)
  expect(page.url()).not.toBe(address)
  await page.goForward()
  await expect(page.getByRole("dialog").getByRole("button", { name: "Edit", exact: true })).toBeVisible()
  expect(page.url()).toBe(address)
  // An open record without input is left without a question.
  await page.goBack()
  await expect(page.getByRole("dialog")).toHaveCount(0)
})

test("Back asks about a save that may have been done, and Keep keeps the retry of the same request", async ({ page }) => {
  await editWording(page)
  await failNext(page, "saveRequirement", "transport", "The reply was lost.", undefined, true)
  await failNext(page, "read", "transport", "The connection was lost.")
  await page.getByRole("button", { name: "Save requirement" }).click()
  const retry = page.getByRole("button", { name: "Retry same request" })
  await expect(retry).toBeVisible()
  await page.goBack()
  await page.getByRole("dialog", { name: "Discard drafts?" }).getByRole("button", { name: "Keep drafts" }).click()
  await retry.click()
  await expect(page.getByRole("dialog")).toHaveCount(0)
  const sent = await calls(page, "saveRequirement")
  expect(sent).toEqual([sent[0], sent[0]])
})

test("an unknown workspace asks for a choice instead of opening another one", async ({ page }) => {
  await page.goto("/backlog-view.html?workspace=elsewhere")
  await expect(page.getByText("Select an available workspace above.")).toBeVisible()
  expect(await calls(page, "read")).toEqual([])
})

test("the open plan and record are reported only to a host that takes them", async ({ page }) => {
  await page.goto("/backlog-view.html?host")
  await page.getByRole("button", { name: /Export opens|Review/ }).first().click()
  await expect(page.getByRole("dialog")).toBeVisible()
  const parts = await page.evaluate(() => window.backlogView.opened.filter(({ part }) => part))
  expect(parts.map(({ slot }) => slot)).toEqual(["page", "detail"])
  expect(parts[0].part).toMatchObject({ items: [{ kind: "backlog", title: "Main", ids: { storage: "connected" } }] })
  await page.goto("/backlog-view.html")
  await expect(page.getByText(/Revision 12/)).toBeVisible()
  expect(await page.evaluate(() => window.backlogView.opened)).toEqual([])
})

test("a shell that loads the shared views honours reduced motion in them and keeps its own page", async ({ page }) => {
  await page.emulateMedia({ reducedMotion: "reduce" })
  await page.goto("/backlog-view.html")
  await page.getByRole("button", { name: "Refresh backlog" }).evaluate(button => { button.style.transitionDuration = "1s" })
  await expect(page.getByRole("button", { name: "Refresh backlog" })).toHaveCSS("transition-duration", "1e-05s")
  await page.getByRole("button", { name: /Export opens|Review/ }).first().click()
  await expect(page.getByRole("dialog")).toHaveCSS("animation-duration", "1e-05s")
  // An element of the shell, beside the views.
  const own = await page.evaluate(() => {
    const element = document.body.appendChild(document.createElement("p"))
    element.style.transitionDuration = "1s"
    return getComputedStyle(element).transitionDuration
  })
  expect(own).toBe("1s")
})

test("the shared styles leave the Markdown and the classes of a consumer alone, and style the shared Markdown anywhere", async ({ page }) => {
  await page.goto("/backlog-view.html")
  await expect(page.getByText(/Revision 12/)).toBeVisible()
  // Blocks of the consumer beside the views, outside data-epic-ui.
  const styles = await page.evaluate(() => {
    function look(name: string) {
      const block = document.body.appendChild(document.createElement("div"))
      block.className = name
      block.innerHTML = '<h1>Title</h1><h2>Part</h2><p><a href="#x">Link</a> <code>code</code></p><pre><code>block</code></pre><ul><li>Item</li></ul><blockquote>Quote</blockquote><table><tbody><tr><th>Head</th><td>Cell</td></tr></tbody></table>'
      return [block, ...block.querySelectorAll("*")].map(element => {
        const { fontWeight, fontSize, lineHeight, color, borderTopWidth, borderLeftWidth, paddingLeft, marginTop, display, textDecorationLine, overflowY } = getComputedStyle(element)
        return [element.tagName, fontWeight, fontSize, lineHeight, color, borderTopWidth, borderLeftWidth, paddingLeft, marginTop, display, overflowY, textDecorationLine].join(" ")
      })
    }
    return { plain: look("consumer"), consumer: ["markdown-content", "backlog-id", "backlog-copy", "backlog-sheet", "knowledge-index-dialog-content"].map(look), own: look("epic-markdown") }
  })
  for (const found of styles.consumer) expect.soft(found).toEqual(styles.plain)
  const link = (rows: string[]) => rows.find(row => row.startsWith("A "))!
  expect(link(styles.own)).toMatch(/^A 500 .* underline$/)
  expect(link(styles.own)).not.toBe(link(styles.plain))
  // The same rules still hold in the views, also in a sheet that opens outside the page.
  await page.getByRole("button", { name: /Export opens|Review/ }).first().click()
  await expect(page.getByRole("dialog").getByRole("heading", { level: 2 }).last()).toHaveCSS("font-size", "24px")
})

const listWrites = ["Rename backlog", "New backlog", "New milestone", "New proposal"]
const tabWrites = { "Milestone gates": "New gate", Requirements: "New requirement", "Acceptance tests": "New test", Implementation: "Record evidence", "Follow-up": "New item" }
const sheetWrites = {
  "Milestone gates": ["Edit", "New test", "Link requirement", "Record evidence", "Record decision", "Create follow-up"],
  Requirements: ["Edit", "Link gate", "Create follow-up"],
  "Acceptance tests": ["Edit", "Record evidence", "Create follow-up"],
  "Follow-up": ["Edit"],
  Milestones: ["Edit", "New gate", "Capture baseline", "Record decision", "Create follow-up"],
}

for (const readOnly of [false, true])
  test(`the view ${readOnly ? "offers no control that writes to a shell that is read-only" : "offers every edit by default"}`, async ({ page }) => {
    await page.goto("/backlog-view.html" + (readOnly ? "?readOnly" : ""))
    await expect(page.getByText(/Revision 12/)).toBeVisible()
    const count = readOnly ? 0 : 1
    for (const name of listWrites) await expect(page.getByRole("button", { name, exact: true })).toHaveCount(count)
    for (const [tab, name] of Object.entries(tabWrites)) {
      await page.getByRole("tab", { name: tab }).click()
      await expect(page.getByRole("tabpanel").getByRole("button", { name, exact: true })).toHaveCount(count)
      await expect(page.getByRole("button", { name: "Export filtered CSV" })).toBeVisible()
    }
    for (const [tab, names] of Object.entries(sheetWrites)) {
      await page.getByRole("tab", { name: tab, exact: false }).first().click()
      await page.getByRole("tabpanel").locator("tbody button").first().click()
      const sheet = page.getByRole("dialog")
      await expect(sheet.getByRole("heading", { level: 2 }).first()).toBeVisible()
      if (readOnly) {
        // Only the close button and the links to related records are left.
        const left = await sheet.getByRole("button").evaluateAll(buttons =>
          buttons.filter(button => button.getAttribute("aria-label") !== "Close details" && !button.dataset.backlogLink).map(button => button.textContent))
        expect(left).toEqual([])
        expect(await sheet.locator('[data-backlog-link*="\\"edit\\""]').count()).toBe(0)
      }
      for (const name of names) await expect(sheet.getByRole("button", { name, exact: true })).toHaveCount(count)
      await sheet.getByRole("button", { name: "Close details" }).click()
      await expect(sheet).toHaveCount(0)
    }
    expect(await calls(page, "change", "decide", "saveRequirement")).toEqual([])
  })

const backlogWrites = ["change", "renameBacklog", "createBacklog", "decide", "saveRequirement"] as const
type BacklogWrite = typeof backlogWrites[number]

/** The write behind each control. Everything that is not named changes the plan. */
function writeOf(name: string, tab?: string): BacklogWrite {
  if (name === "Rename backlog") return "renameBacklog"
  if (name === "New backlog") return "createBacklog"
  if (name === "Record decision") return "decide"
  return name === "New requirement" || name === "Edit" && tab === "Requirements" ? "saveRequirement" : "change"
}

for (const write of backlogWrites) for (const only of [false, true])
  test(`a shell that ${only ? "takes only" : "does not take"} ${write} gets exactly the controls of what it takes`, async ({ page }) => {
    const writes = Object.fromEntries(backlogWrites.map(name => [name, (name === write) === only]))
    // A write that the shell does not name is allowed.
    await page.goto("/backlog-view.html?writes=" + encodeURIComponent(JSON.stringify(only ? writes : { [write]: false })))
    await expect(page.getByText(/Revision 12/)).toBeVisible()
    const count = (name: string, tab?: string) => writes[writeOf(name, tab)] ? 1 : 0
    for (const name of listWrites) await expect(page.getByRole("button", { name, exact: true })).toHaveCount(count(name))
    for (const [tab, name] of Object.entries(tabWrites)) {
      await page.getByRole("tab", { name: tab }).click()
      await expect(page.getByRole("tabpanel").getByRole("button", { name, exact: true })).toHaveCount(count(name))
    }
    for (const [tab, names] of Object.entries(sheetWrites)) {
      await page.getByRole("tab", { name: tab, exact: false }).first().click()
      await page.getByRole("tabpanel").locator("tbody button").first().click()
      const sheet = page.getByRole("dialog")
      await expect(sheet.getByRole("heading", { level: 2 }).first()).toBeVisible()
      for (const name of names) await expect(sheet.getByRole("button", { name, exact: true })).toHaveCount(count(name, tab))
      // The controls inside a closed part of the sheet count too.
      const kinds = await sheet.locator('[data-backlog-link]:not([data-backlog-link*="\\"id\\""])').evaluateAll(links =>
        links.map(link => (JSON.parse((link as HTMLElement).dataset.backlogLink!) as { kind: string }).kind))
      for (const kind of kinds) expect(writes[kind === "decision" ? "decide" : kind === "requirement" ? "saveRequirement" : "change"]).toBe(true)
      await sheet.getByRole("button", { name: "Close details" }).click()
      await expect(sheet).toHaveCount(0)
    }
  })

for (const [write, open, field, save] of [
  ["change", "New proposal", "Title", "Save work item"],
  ["decide", "Record decision", "Decision reason", "Save decision"],
  ["saveRequirement", "Edit", "Requirement wording", "Save requirement"],
  ["renameBacklog", "Rename backlog", "Backlog name", "Save name"],
  ["createBacklog", "New backlog", "Backlog name", "Create backlog"],
] as const)
  test(`an open dialog cannot save any more once the shell stops taking ${write}`, async ({ page }) => {
    await page.goto("/backlog-view.html" + (write === "decide" ? "?kind=gate&id=g1" : write === "saveRequirement" ? "?kind=requirement&id=R1" : ""))
    await page.getByRole("button", { name: open, exact: true }).click()
    const dialog = page.getByRole("dialog")
    if (write === "decide") await dialog.getByLabel("Decision *", { exact: true }).selectOption("Rejected")
    await dialog.getByLabel(field).fill("Something else")
    await expect(dialog.getByRole("button", { name: save })).toBeEnabled()
    const refuse = (name: string) => page.evaluate(name =>
      window.dispatchEvent(new CustomEvent("change-capabilities", { detail: { writes: { backlog: { [name]: false } } } })), name)
    // The end of another right does not touch this dialog.
    await refuse(backlogWrites.find(name => name !== write)!)
    await expect(dialog.getByRole("button", { name: save })).toBeEnabled()
    await refuse(write)
    await expect(dialog.getByRole("status")).toContainText("You can no longer save here.")
    await expect(dialog.getByRole("button", { name: save })).toBeDisabled()
    await expect(dialog.getByLabel(field)).toHaveValue("Something else")
    expect(await calls(page, "change", "decide", "saveRequirement")).toEqual([])
  })

test("an empty backlog invites a person to write only where writing is possible", async ({ page }) => {
  await page.goto("/backlog-view.html?empty")
  await expect(page.getByText("What should we work on next?")).toBeVisible()
  for (const shell of ["readOnly", "writes=" + encodeURIComponent('{"change":false}')]) {
    await page.goto("/backlog-view.html?empty&" + shell)
    await expect(page.getByText("Nothing is planned yet")).toBeVisible()
    await page.getByRole("tab", { name: "Milestone gates" }).click()
    await expect(page.getByText("No milestone gates in this scope yet.")).toBeVisible()
  }
})

test("a shell that becomes read-only keeps an open draft on the screen and does not save it", async ({ page }) => {
  await page.goto("/backlog-view.html")
  await page.getByRole("button", { name: "New proposal" }).click()
  const sheet = page.getByRole("dialog")
  await sheet.getByLabel("Title").fill("Export customer history")
  await page.evaluate(() => window.dispatchEvent(new CustomEvent("change-capabilities", { detail: { readOnly: true } })))
  await expect(sheet.getByRole("status")).toContainText("You can no longer save here.")
  await expect(sheet.getByLabel("Title")).toHaveValue("Export customer history")
  await expect(sheet.getByRole("button", { name: "Save work item" })).toBeDisabled()
  await sheet.getByLabel("Title").press("Enter")
  expect(await calls(page, "change")).toEqual([])
})

test("an open record is a location: it has an address, and back and forward follow it", async ({ page }) => {
  await page.goto("/backlog-view.html")
  await page.getByRole("tabpanel").locator("tbody button").first().click()
  const sheet = page.getByRole("dialog")
  const title = sheet.getByRole("region", { name: "Record details" }).getByRole("heading", { level: 2 })
  await expect(title).toHaveText("Review")
  await expect(page).toHaveURL(/kind=gate&id=g1/)
  // The shell now names the plan that the workspace opened with. That is no reason to read it again.
  await expect(page).toHaveURL(/plan=/)
  expect(await calls(page, "read")).toHaveLength(1)

  const link = sheet.getByRole("button", { name: /Open export/ })
  await link.click()
  await expect(title).toHaveText("Open export")
  await expect(page).toHaveURL(/kind=test&id=t1/)
  const deep = page.url()
  await page.goBack()
  await expect(title).toHaveText("Review")
  await expect(link).toBeFocused()
  await page.goBack()
  await expect(sheet).toHaveCount(0)
  await page.goForward()
  await expect(title).toHaveText("Review")
  await page.goForward()
  await expect(title).toHaveText("Open export")

  // The Back button of the sheet asks for the earlier record, and closing asks for none.
  await sheet.getByRole("button", { name: "Back", exact: true }).click()
  await expect(title).toHaveText("Review")
  await sheet.getByRole("button", { name: "Close details" }).click()
  await expect(sheet).toHaveCount(0)
  await expect(page).not.toHaveURL(/kind=/)
  expect(await page.evaluate(() => window.backlogView.intents)).toEqual(["record gate g1", "record test t1", "record gate g1", "record none"])
  expect(await calls(page, "read")).toHaveLength(1)

  await page.goto(deep)
  await expect(title).toHaveText("Open export")
  await expect(sheet.getByRole("button", { name: "Back", exact: true })).toHaveCount(0)
})

test("Back returns to the place in a record that was left while its sheet still slid in", async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 420 })
  await page.goto("/backlog-view.html")
  await page.addStyleTag({ content: "[data-slot=sheet-content] { animation-duration: 20s !important }" })
  await page.getByRole("table").getByRole("button", { name: /Review/ }).first().click()
  const body = page.getByRole("dialog").getByRole("region", { name: "Record details" })
  const link = body.getByRole("button", { name: /R1/ }).first()
  // The events of the page itself, because a click of Playwright scrolls the link that is still outside the window.
  const offset = await link.evaluate((element: HTMLElement) => {
    const area = element.closest("[aria-label='Record details']")!
    area.scrollTop += element.getBoundingClientRect().top - area.getBoundingClientRect().top - 40
    const { scrollTop } = area
    element.focus({ preventScroll: true })
    element.click()
    return scrollTop
  })
  expect(offset).toBeGreaterThan(0)
  const back = page.getByRole("button", { name: "Back", exact: true })
  await expect(back).toBeAttached()
  await expect(body).toHaveJSProperty("scrollTop", 0)
  await back.evaluate((element: HTMLElement) => element.click())
  await expect(link).toBeFocused()
  await expect(body).toHaveJSProperty("scrollTop", offset)
  expect(await page.getByRole("dialog").evaluate(element => element.getAnimations()[0]?.playState)).toBe("running")
})

test("a record that is opened before the refresh after a save ends takes the new values, and an open editor keeps its own", async ({ page }) => {
  await page.goto("/backlog-view.html")
  const row = page.getByRole("table").getByRole("button", { name: /Review/ }).first()
  await expect(row).toBeVisible()
  await page.evaluate(() => {
    const { gateway } = window.backlogView
    const read = gateway.read.bind(gateway)
    gateway.read = async (...request) => {
      const view = await read(...request)
      await new Promise<void>(resolve => window.addEventListener("answer", () => resolve(), { once: true }))
      return view
    }
  })
  const answer = () => page.evaluate(() => window.dispatchEvent(new Event("answer")))
  const dialog = page.getByRole("dialog")
  const refresh = page.getByRole("button", { name: "Refresh backlog", includeHidden: true })
  async function rename(title: string) {
    await dialog.getByRole("button", { name: "Edit", exact: true }).click()
    await dialog.getByLabel("Title *").fill(title)
    await dialog.getByRole("button", { name: "Save gate" }).click()
    await expect(dialog).toHaveCount(0)
    await expect(refresh).toBeDisabled()
  }
  await row.click()
  await rename("Second review")
  await row.click()
  await expect(dialog.getByRole("heading", { name: "Review", exact: true })).toBeVisible()
  await answer()
  await expect(dialog.getByRole("heading", { name: "Second review", exact: true })).toBeVisible()

  // What a person edits stays as it was, together with the version it was read with.
  await rename("Third review")
  await page.getByRole("table").getByRole("button", { name: /Second review/ }).first().click()
  await dialog.getByRole("button", { name: "Edit", exact: true }).click()
  await dialog.getByLabel("Owner").fill("Somebody")
  await answer()
  await expect(refresh).toBeEnabled()
  await expect(dialog.getByLabel("Title *")).toHaveValue("Second review")
  await expect(dialog.getByLabel("Owner")).toHaveValue("Somebody")
  await dialog.getByRole("button", { name: "Back", exact: true }).click()
  await dialog.getByRole("button", { name: "Discard draft" }).click()
  await expect(dialog.getByRole("heading", { name: "Third review", exact: true })).toBeVisible()
})

test("a link to a record that the plan does not have says so and can be closed", async ({ page }) => {
  await page.goto("/backlog-view.html?kind=gate&id=elsewhere")
  const sheet = page.getByRole("dialog")
  await expect(sheet.getByText("This backlog has no record elsewhere.")).toBeVisible()
  await sheet.getByRole("button", { name: "Close details" }).click()
  await expect(sheet).toHaveCount(0)
  await expect(page.getByRole("heading", { name: "Backlog", level: 1 })).toBeVisible()
})

test("an editor is no location: leaving it returns to its record, and saving closes the record", async ({ page }) => {
  await page.goto("/backlog-view.html?kind=gate&id=g1")
  const sheet = page.getByRole("dialog")
  await sheet.getByRole("button", { name: "Edit", exact: true }).click()
  await sheet.getByLabel("Title").fill("Final review")
  await sheet.getByRole("button", { name: "Cancel" }).click()
  await sheet.getByRole("button", { name: "Discard draft" }).click()
  await expect(sheet.getByRole("region", { name: "Record details" }).getByRole("heading", { level: 2 })).toHaveText("Review")
  expect(await page.evaluate(() => window.backlogView.intents)).toEqual([])
  await sheet.getByRole("button", { name: "Edit", exact: true }).click()
  await sheet.getByLabel("Title").fill("Final review")
  await sheet.getByRole("button", { name: "Save gate" }).click()
  await expect(sheet).toHaveCount(0)
  await expect(page).not.toHaveURL(/kind=/)
  await expect(page.getByRole("tabpanel").getByText("Final review")).toBeVisible()
  expect(await page.evaluate(() => window.backlogView.intents)).toEqual(["record none"])
})

for (const [kind, code, retry] of [
  ["transport", undefined, true], ["invalid-response", undefined, true],
  // The server is out of reach, the plan changed between two pages, or too many requests arrived.
  ["rejected", "MOD101", true], ["rejected", "MOD105", true], ["rejected", "MOD107", true],
  // No access: the person signs in or is given access outside the view, and reads again.
  ["rejected", "MOD106", true],
  // Invalid input, no such plan, a refusal without a known code, and the application around the view.
  ["rejected", "MOD103", false], ["rejected", "MOD104", false], ["rejected", undefined, false],
  ["host-refused", undefined, false],
] as const)
  for (const read of ["catalog", "read"])
    test(`a ${read} that failed as ${kind} ${code ?? "without a code"} ${retry ? "offers Retry" : "shows only its message"}`, async ({ page }) => {
      await page.goto(`/backlog-view.html?unavailable=${kind}${code ? "&code=" + code : ""}${read === "catalog" ? "&catalog" : ""}`)
      const alert = page.getByRole("alert")
      await expect(alert).toContainText("The backlog is unavailable.")
      await expect(alert.getByRole("button")).toHaveCount(retry ? 1 : 0)
      if (!retry) return
      await alert.getByRole("button", { name: "Retry" }).click()
      await expect(page.getByText(/Revision 12/)).toBeVisible()
    })
