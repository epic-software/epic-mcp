import assert from "node:assert/strict"
import { test } from "node:test"
import { createFindingIssueDraft } from "../src/lib/finding-issue-draft.ts"
import type { FindingIssueReceipt, FindingIssueTarget, OpenFindingIssue, RepositoryVisibility } from "../src/lib/review-contracts.ts"
import type { ConcernContentRevisionViewModel } from "../src/viewmodels/findings.ts"

const content: ConcernContentRevisionViewModel = {
  id: "revision", repositoryId: "repository", title: "Order handler dereferences null", shortDescription: "The handler reads the order before the null check.",
  severity: { label: "High", tone: "high" }, reporter: null, claimRationale: null, likelihood: null,
  codeExcerpts: [{ id: "primary", path: "src/Handler.cs", language: "csharp", firstLine: 10, lines: ["var id = order.Id;"], highlightedLines: [] }],
  chainOfEvents: null, reproductionReport: { plan: "Send a request without an order.", runs: null, verification: null }, citations: null,
}
const reference = { repository: { provider: "github", organization: "https://github.com/acme", nativeRepositoryId: "42" },
  number: 55, issueId: "6430608264", webUrl: "https://github.com/acme/repo/issues/55" }
const target = (visibility: RepositoryVisibility = "Private", acceptsIssues = true): FindingIssueTarget =>
  ({ repositoryName: "repo", webUrl: "https://github.com/acme/repo", visibility, acceptsIssues })
const opened = (command: OpenFindingIssue): FindingIssueReceipt => ({ ...command, status: "Opened", issue: reference, message: null, openedAt: "2026-11-16T12:00:00Z" })
const settle = () => new Promise<void>(resolve => setTimeout(resolve, 0))

function draftOn(script: { targets?: (FindingIssueTarget | Error)[]; answer?: (command: OpenFindingIssue) => FindingIssueReceipt | Error } = {}) {
  const commands: OpenFindingIssue[] = []
  const targets = [...(script.targets ?? [target()])]
  let keys = 0
  let reads = 0
  const draft = createFindingIssueDraft({
    findingId: "finding", content, newOperationKey: () => `key-${++keys}`,
    async readTarget(findingId) {
      assert.equal(findingId, "finding")
      reads++
      const next = targets.length > 1 ? targets.shift()! : targets[0]
      if (next instanceof Error) throw next
      return next
    },
    async openIssue(command) {
      commands.push(structuredClone(command))
      const answer = (script.answer ?? opened)(command)
      if (answer instanceof Error) throw answer
      return answer
    },
  })
  return { draft, commands, state: () => draft.getSnapshot(), reads: () => reads }
}

test("a draft starts closed, reads the repository and offers the suggested title and text", async () => {
  const { draft, state } = draftOn()
  assert.equal(state().phase, "closed")
  assert.equal(state().canSubmit, false)
  draft.actions.start()
  assert.equal(state().phase, "loading-target")
  await settle()
  assert.equal(state().phase, "drafting")
  assert.deepEqual(state().target, { repositoryName: "repo", webUrl: "https://github.com/acme/repo", visibility: "Private" })
  assert.equal(state().title, "Order handler dereferences null")
  assert.match(state().body, /### Related code/)
  assert.deepEqual(state().include, { reproduction: false, code: true, documentation: false })
  assert.deepEqual(state().includeAvailable, { reproduction: true, code: true, documentation: false })
  assert.deepEqual(state().limits, { title: 256, body: 65536 })
  assert.equal(state().needsAudienceConfirmation, false)
  assert.equal(state().canSubmit, true)
})

test("a public repository needs the explicit confirmation before the issue can be sent", async () => {
  const { draft, state, commands } = draftOn({ targets: [target("Public")] })
  draft.actions.start()
  await settle()
  assert.equal(state().needsAudienceConfirmation, true)
  assert.equal(state().canSubmit, false)
  draft.actions.submit()
  await settle()
  assert.equal(commands.length, 0)
  draft.actions.confirmAudience(true)
  assert.equal(state().canSubmit, true)
  draft.actions.submit()
  await settle()
  assert.equal(commands[0].confirmedVisibility, "Public")
})

test("the issue is sent with the exact title, text, revision and the visibility that was shown", async () => {
  const { draft, state, commands } = draftOn({ targets: [target("Internal")] })
  draft.actions.start()
  await settle()
  draft.actions.setTitle("Exact title")
  draft.actions.setBody("Exact **text**")
  draft.actions.submit()
  assert.equal(state().phase, "opening")
  assert.equal(state().canSubmit, false)
  draft.actions.setTitle("Typed while opening")
  await settle()
  assert.deepEqual(commands, [{ findingId: "finding", revisionId: "revision", operationKey: "key-1", title: "Exact title", body: "Exact **text**", confirmedVisibility: "Internal" }])
  assert.equal(state().phase, "opened")
  assert.deepEqual(state().issue, { number: 55, webUrl: "https://github.com/acme/repo/issues/55" })
  draft.actions.close()
  assert.equal(state().phase, "exists")
  draft.actions.start()
  assert.equal(state().phase, "exists")
})

test("a title or text that cannot be sent blocks the issue and says why", async () => {
  const { draft, state } = draftOn()
  draft.actions.start()
  await settle()
  draft.actions.setTitle("Two\nlines")
  assert.match(state().titleError!, /one line/)
  assert.equal(state().canSubmit, false)
  draft.actions.setTitle("Fine")
  draft.actions.setBody(" ")
  assert.match(state().bodyError!, /needs a text/)
  assert.equal(state().canSubmit, false)
})

test("include switches rewrite the suggested text until it was typed over, and reset brings the suggestion back", async () => {
  const { draft, state } = draftOn()
  draft.actions.start()
  await settle()
  draft.actions.setInclude("reproduction", true)
  assert.match(state().body, /### Reproduction steps/)
  draft.actions.setInclude("documentation", true)
  assert.equal(state().include.documentation, false)
  draft.actions.setBody("My own words")
  assert.equal(state().bodyEdited, true)
  draft.actions.setInclude("code", false)
  assert.equal(state().body, "My own words")
  draft.actions.resetDraft()
  assert.equal(state().bodyEdited, false)
  assert.doesNotMatch(state().body, /### Related code/)
  assert.match(state().body, /### Reproduction steps/)
})

test("a repository that takes no issues ends the dialog without a form", async () => {
  const { draft, state } = draftOn({ targets: [target("Private", false)] })
  draft.actions.start()
  await settle()
  assert.equal(state().phase, "unavailable")
  assert.match(state().message!, /takes no issues/)
  assert.equal(state().canSubmit, false)
})

test("a failed repository read shows its message and can be tried again", async () => {
  const { draft, state, reads } = draftOn({ targets: [new Error("The GitHub token lacks permission for this operation."), target()] })
  draft.actions.start()
  await settle()
  assert.equal(state().phase, "target-failed")
  assert.equal(state().message, "The GitHub token lacks permission for this operation.")
  draft.actions.reloadTarget()
  await settle()
  assert.equal(state().phase, "drafting")
  assert.equal(reads(), 2)
})

test("a refusal keeps the form and its message; the same content is sent again under the same key", async () => {
  let refuse = true
  const { draft, state, commands } = draftOn({ answer: command => refuse
    ? { ...command, status: "Rejected", issue: null, message: "The GitHub token lacks permission for this operation.", openedAt: null } : opened(command) })
  draft.actions.start()
  await settle()
  draft.actions.submit()
  await settle()
  assert.equal(state().phase, "rejected")
  assert.equal(state().message, "The GitHub token lacks permission for this operation.")
  assert.equal(state().canSubmit, true)
  refuse = false
  draft.actions.submit()
  await settle()
  assert.deepEqual(commands.map(command => command.operationKey), ["key-1", "key-1"])
  assert.equal(state().phase, "opened")
})

test("changed content after a refusal is a new operation", async () => {
  const { draft, commands } = draftOn({ answer: command => ({ ...command, status: "Rejected", issue: null, message: "Refused.", openedAt: null }) })
  draft.actions.start()
  await settle()
  draft.actions.submit()
  await settle()
  draft.actions.setTitle("Another title")
  draft.actions.submit()
  await settle()
  assert.deepEqual(commands.map(command => command.operationKey), ["key-1", "key-2"])
})

test("a refusal because the repository became more visible asks for a new confirmation", async () => {
  let refuse = true
  const { draft, state, commands } = draftOn({ targets: [target("Private"), target("Public")], answer: command => refuse
    ? { ...command, status: "Rejected", issue: null, message: "The repository has another visibility.", openedAt: null } : opened(command) })
  draft.actions.start()
  await settle()
  draft.actions.submit()
  await settle()
  assert.equal(state().phase, "stale")
  assert.equal(state().target!.visibility, "Public")
  assert.match(state().message!, /now public: everyone can read the issue/)
  assert.equal(state().canSubmit, false)
  draft.actions.reloadTarget()
  await settle()
  assert.equal(state().phase, "drafting")
  assert.equal(state().canSubmit, false)
  refuse = false
  draft.actions.confirmAudience(true)
  draft.actions.submit()
  await settle()
  assert.deepEqual(commands.map(command => [command.operationKey, command.confirmedVisibility]), [["key-1", "Private"], ["key-2", "Public"]])
  assert.equal(state().phase, "opened")
})

test("an uncertain outcome offers no way to send again, and stays visible as a warning afterwards", async () => {
  const uncertain = (command: OpenFindingIssue): FindingIssueReceipt =>
    ({ ...command, status: "Uncertain", issue: null, message: "The issue may have been opened.", openedAt: null })
  const { draft, state, commands } = draftOn({ answer: uncertain })
  draft.actions.start()
  await settle()
  draft.actions.submit()
  await settle()
  assert.equal(state().phase, "uncertain")
  assert.equal(state().message, "The issue may have been opened.")
  assert.equal(state().canSubmit, false)
  draft.actions.submit()
  await settle()
  assert.equal(commands.length, 1)
  draft.setPublications([uncertain(commands[0])])
  draft.actions.close()
  assert.equal(state().phase, "closed")
  assert.match(state().warning!, /earlier attempt may already have opened an issue/)
})

test("a thrown failure, such as a conflict, is shown as a refusal", async () => {
  const { draft, state } = draftOn({ answer: () => new Error("This Finding already has an issue. Refresh the Finding.") })
  draft.actions.start()
  await settle()
  draft.actions.submit()
  await settle()
  assert.equal(state().phase, "rejected")
  assert.equal(state().message, "This Finding already has an issue. Refresh the Finding.")
})

test("a Finding with an opened issue shows that issue and never a form", async () => {
  const { draft, state, reads } = draftOn()
  draft.setPublications([opened({ findingId: "finding", revisionId: "revision", operationKey: "earlier", title: "T", body: "B", confirmedVisibility: "Private" })])
  assert.equal(state().phase, "exists")
  assert.deepEqual(state().issue, { number: 55, webUrl: "https://github.com/acme/repo/issues/55" })
  assert.equal(state().warning, null)
  draft.actions.start()
  await settle()
  assert.equal(state().phase, "exists")
  assert.equal(reads(), 0)
})

test("closing while the repository is read discards the late answer", async () => {
  const { draft, state } = draftOn()
  draft.actions.start()
  draft.actions.close()
  await settle()
  assert.equal(state().phase, "closed")
  assert.equal(state().target, null)
})

test("subscribers hear every change", async () => {
  const { draft } = draftOn()
  let changes = 0
  const unsubscribe = draft.subscribe(() => { changes++ })
  draft.actions.start()
  await settle()
  unsubscribe()
  draft.actions.setTitle("After unsubscribe")
  assert.equal(changes, 2)
})
