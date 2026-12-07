import assert from "node:assert/strict"
import { test } from "node:test"
import { createFindingIssueDraft } from "../src/features/reviews/finding-issue-draft.ts"
import { ReviewWriteRejected } from "../src/features/reviews/review-gateway.ts"
import type { FindingIssueReceipt, FindingIssueTarget, OpenFindingIssue, RepositoryVisibility } from "../src/features/reviews/review-contracts.ts"
import type { ConcernContentRevisionViewModel } from "../src/features/reviews/findings.ts"

const content: ConcernContentRevisionViewModel = {
  id: "revision", repositoryId: "repository", title: "Order handler dereferences null", shortDescription: "The handler reads the order before the null check.",
  severity: { label: "High", tone: "high" }, reporter: null, claimRationale: null, likelihood: null,
  codeExcerpts: [{ id: "primary", path: "src/Handler.cs", language: "csharp", firstLine: 10, lines: ["var id = order.Id;"], highlightedLines: [] }],
  chainOfEvents: null, reproductionReport: { plan: "Send a request without an order.", runs: null, verification: null }, citations: null,
}
const reference = { repository: { provider: "github", organization: "https://github.com/acme", nativeRepositoryId: "42" },
  number: 55, issueId: "6430608264", webUrl: "https://github.com/acme/repo/issues/55" }
const target = (visibility: RepositoryVisibility = "Private", acceptsIssues = true): FindingIssueTarget =>
  ({ repositoryName: "repo", webUrl: "https://github.com/acme/repo", visibility, acceptsIssues, nativeRepositoryId: "42" })
const opened = (command: OpenFindingIssue): FindingIssueReceipt => ({ ...command, status: "Opened", issue: reference, message: null, openedAt: "2026-11-16T12:00:00Z" })
function scenario(answer: (command: OpenFindingIssue) => FindingIssueReceipt = opened, visibility: RepositoryVisibility = "Private") {
  const commands: OpenFindingIssue[] = []
  let saved: OpenFindingIssue | null = null
  let receipts: FindingIssueReceipt[] = []
  const draft = createFindingIssueDraft({ findingId: "finding", content, previous: null,
    readTarget: async () => target(visibility), readAttempts: async () => receipts,
    remember: command => { saved = command },
    publish: async command => { commands.push(command); return answer(command) },
  })
  return { draft, commands, saved: () => saved, setReceipts: (next: FindingIssueReceipt[]) => { receipts = next } }
}

test("a status-only entry with no attempt keeps repository verification separate", async () => {
  const { draft } = scenario()
  await draft.start([], true)
  assert.equal(draft.snapshot().phase, "history-checked")
  assert.equal(draft.snapshot().target, null)
})

test("public confirmation gates the exact edited command", async () => {
  const { draft, commands } = scenario(opened, "Public")
  await draft.start([])
  draft.edit({ title: "Edited", body: "Evidence" })
  await draft.submit()
  assert.equal(commands.length, 0)
  draft.edit({ confirmed: true })
  await draft.submit()
  assert.deepEqual(commands[0], { operationKey: commands[0].operationKey, findingId: "finding", revisionId: content.id,
    title: "Edited", body: "Evidence", confirmedVisibility: "Public", confirmedRepositoryId: "42" })
  assert.equal(draft.snapshot().phase, "opened")
})

test("edited text outlives a closed dialog and an audience confirmation does not", async () => {
  const { draft } = scenario(opened, "Public")
  await draft.start([])
  assert.equal(draft.edited(), false)
  draft.edit({ confirmed: true })
  assert.equal(draft.edited(), true)
  draft.close()
  assert.equal(draft.edited(), false)
  await draft.start([])
  draft.edit({ title: "Edited" })
  draft.close()
  assert.equal(draft.edited(), true)
  await draft.start([])
  assert.equal(draft.snapshot().title, "Edited")
  assert.equal(draft.snapshot().confirmed, false)
})

test("a lost acknowledgement retains the exact command until a read resolves it", async () => {
  const { draft, commands, saved, setReceipts } = scenario(() => { throw new Error("lost") })
  await draft.start([])
  await draft.submit()
  assert.deepEqual(saved(), commands[0])
  await draft.submit()
  await draft.check()
  assert.equal(draft.snapshot().phase, "uncertain")
  draft.close()
  await draft.start([])
  assert.equal(draft.snapshot().phase, "uncertain")
  setReceipts([opened(commands[0])])
  await draft.check()
  assert.equal(commands.length, 1)
  assert.equal(draft.snapshot().phase, "opened")
  assert.equal(saved(), null)
})

test("a request lost before dispatch can be retried with the same command after reopening", async () => {
  let lost = true
  const { draft, commands, saved } = scenario(command => {
    if (lost) throw new Error("request did not reach MCP")
    return opened(command)
  }, "Public")
  await draft.start([])
  draft.edit({ title: "Edited", body: "Exact text", confirmed: true })
  await draft.submit()
  const original = saved()
  draft.close()
  await draft.start([])
  assert.equal(draft.snapshot().phase, "uncertain")
  assert.deepEqual(commands, [original])
  lost = false
  await draft.retry()
  assert.deepEqual(commands, [original])
  await draft.verifyRetryTarget()
  await Promise.all([draft.retry(), draft.retry()])
  assert.deepEqual(commands, [original, original])
  assert.equal(draft.snapshot().phase, "opened")
  assert.equal(saved(), null)
})

test("legacy draft recovery keeps the attempt if history fails or a competing server claim appears", async () => {
  const previous: OpenFindingIssue = JSON.parse('{"operationKey":"previous-key","title":"Issue","body":"Evidence","confirmedVisibility":"Private"}')
  const pending: FindingIssueReceipt = {
    ...previous, findingId: "finding", revisionId: content.id, operationKey: "competing-key",
    status: "Uncertain", issue: null, openedAt: null, message: "Dispatch is still unresolved.",
  }
  let historyReads = 0
  let targetReads = 0
  const draft = createFindingIssueDraft({ findingId: "finding", content, previous,
    readTarget: async () => { targetReads++; return target() },
    readAttempts: async () => {
      historyReads++
      if (historyReads === 2) throw new Error("History unavailable")
      return historyReads < 4 ? [] : [pending]
    },
    publish: async () => { throw new Error("Must not publish") },
    remember() { assert.fail("Recovery must retain the saved attempt") },
  })

  await draft.start([], true)
  assert.equal(draft.canVerifyRetryTarget(), false)
  assert.equal(draft.canRetry(), false)
  assert.match(draft.snapshot().message, /no verified repository ID/)
  assert.equal(draft.canStartNewDraft(), true)
  await draft.startNewDraft()
  assert.match(draft.snapshot().message, /Issue history is unavailable/)
  assert.equal(draft.canStartNewDraft(), false)

  await draft.check()
  assert.equal(draft.canStartNewDraft(), true)
  await draft.startNewDraft()
  assert.equal(historyReads, 4)
  assert.equal(targetReads, 0)
  assert.equal(draft.snapshot().message, pending.message)
  assert.equal(draft.snapshot().title, previous.title)
  assert.equal(draft.snapshot().body, previous.body)
  assert.equal(draft.canStartNewDraft(), false)
  assert.equal(draft.canVerifyRetryTarget(), false)
  assert.equal(draft.canRetry(), false)
  assert.equal(draft.canSubmit(), false)
})

test("a definitive refusal refreshes the destination and gives a new submit a fresh key", async () => {
  let refused = true
  const { draft, commands } = scenario(command => refused ? { ...command, status: "Rejected", issue: null, message: "Refused", openedAt: null } : opened(command))
  await draft.start([])
  draft.edit({ body: "My text" })
  await draft.submit()
  assert.equal(draft.snapshot().phase, "draft")
  assert.equal(draft.snapshot().body, "My text")
  refused = false
  await draft.submit()
  assert.notEqual(commands[0].operationKey, commands[1].operationKey)
  assert.deepEqual({ ...commands[0], operationKey: commands[1].operationKey }, commands[1])
})

test("a refused exact resend keeps an earlier uncertain issue attempt", async () => {
  let resend = false
  const { draft, commands, saved, setReceipts } = scenario(() => {
    if (resend) throw new ReviewWriteRejected("Refused before dispatch")
    throw new Error("First response was lost")
  })

  await draft.start([])
  await draft.submit()
  resend = true
  await draft.retry()
  assert.deepEqual(commands, [commands[0], commands[0]])
  assert.deepEqual(saved(), commands[0])
  assert.equal(draft.snapshot().phase, "uncertain")
  assert.equal(draft.canRetry(), false)
  assert.equal(draft.canVerifyRetryTarget(), true)
  assert.equal(draft.canStartNewDraft(), false)
  await draft.check()
  assert.equal(draft.canStartNewDraft(), true)

  setReceipts([opened(commands[0])])
  await draft.check()
  assert.equal(draft.snapshot().phase, "opened")
})

test("a competing issue publication shows the existing issue rather than reopening the form", async () => {
  const { draft, commands, setReceipts } = scenario(() => { throw new ReviewWriteRejected("Already opened") })
  await draft.start([])
  setReceipts([opened({ findingId: "finding", revisionId: content.id, operationKey: "other-key", title: "Other issue",
    body: "Already published", confirmedVisibility: "Private", confirmedRepositoryId: "42" })])
  await draft.submit()

  assert.equal(commands.length, 1)
  assert.equal(draft.snapshot().phase, "opened")
  assert.equal(draft.snapshot().issue?.webUrl, reference.webUrl)
  assert.equal(draft.canSubmit(), false)
})

test("an uncertain attempt keeps its verified repository link when GitHub is unavailable", async () => {
  let networkReads = 0
  const receipt: FindingIssueReceipt = { findingId: "finding", revisionId: content.id, operationKey: "previous-key", title: "Issue",
    body: "Evidence", confirmedVisibility: "Private", status: "Uncertain", issue: null, message: null, openedAt: null,
    repositoryUrl: "https://github.com/acme/repo" }
  const draft = createFindingIssueDraft({ findingId: "finding", content, previous: null,
    readTarget: async () => { networkReads++; throw new Error("GitHub unavailable") },
    readAttempts: async () => [receipt], publish: async () => { throw new Error("Must not publish") },
    remember() {},
  })
  await draft.start([receipt])

  assert.equal(draft.snapshot().phase, "uncertain")
  assert.equal(draft.snapshot().repositoryUrl, "https://github.com/acme/repo")
  assert.equal(networkReads, 0)
})

for (const publishReturnsReceipt of [true, false]) {
  test(`a competing publication tracks the other attempt through rejection (${publishReturnsReceipt ? "receipt" : "write conflict"})`, async () => {
    const pending: FindingIssueReceipt = {
      findingId: "finding", revisionId: content.id, operationKey: "other-key",
      title: "Other reviewer’s title", body: "Other reviewer’s text", confirmedVisibility: "Private",
      status: "Uncertain", issue: null, message: null, openedAt: null,
    }
    const { draft, commands, saved, setReceipts } = scenario(() => {
      if (publishReturnsReceipt) return pending
      throw new ReviewWriteRejected("Publication already in progress")
    })
    await draft.start([])
    draft.edit({ title: "My title", body: "My text" })
    setReceipts([pending])
    await draft.submit()
    assert.equal(draft.snapshot().phase, "uncertain")
    assert.notEqual(commands[0].operationKey, pending.operationKey)
    assert.equal(draft.canRetry(), false)
    await draft.retry()

    setReceipts([{ ...pending, status: "Rejected", message: "GitHub refused the other attempt." }])
    await draft.check()

    assert.equal(draft.snapshot().phase, "unavailable")
    assert.equal(draft.snapshot().target, null)
    assert.equal(draft.snapshot().message, "GitHub refused the other attempt.")
    draft.close()
    await draft.start([])
    assert.equal(draft.snapshot().phase, "draft")
    assert.equal(draft.snapshot().title, "My title")
    assert.equal(draft.snapshot().body, "My text")
    assert.equal(saved(), null)
    assert.equal(commands.length, 1)
  })
}
