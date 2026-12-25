import assert from "node:assert/strict"
import { test } from "node:test"
import { ToolError } from "../src/tools/tool-client.ts"
import {
  asksToCompareAgain, attentionAdvice, countByKind, localCopyMarks, localCopySummary, namesAmong, needsAttention, notBrought, notPublished, sentAlong,
  refusedWithoutHost, stepsByFate, unfinished, unknownTo, withoutPlan,
} from "../src/features/index/local-copy/local-copy.ts"
import { comparison, step, thing, transfer } from "./index-local-copy-fixtures.ts"
import { refusal } from "./index-local-copy-refusal.ts"

test("the rows of this PC are marked by how they stand against the host", () => {
  const marks = localCopyMarks(comparison({ things: [
    thing("index", "guide", "same"),
    thing("folder", "Evidence", "onlyLocal"),
    thing("document", "same", "same"),
    thing("document", "new", "onlyLocal"),
    thing("document", "taken", "clash", { note: "The host holds another Notes.md in Evidence." }),
    thing("document", "theirs", "onlyOnHost"),
    thing("dossier", "20000000-0000-0000-0000-00000000000A", "localAhead"),
    thing("dossier", "behind", "hostAhead"),
    thing("dossier", "both", "changedInBoth"),
  ] }))

  assert.equal(marks.index, undefined)
  assert.deepEqual([...marks.documents], [
    ["new", { state: "onlyLocal", label: "Not published" }],
    ["taken", { state: "clash", label: "Clashes with the host", note: "The host holds another Notes.md in Evidence." }],
  ])
  // Two places may write one GUID in different case, and the row of the dossier finds its mark in either.
  assert.deepEqual([...marks.dossiers].map(([id, mark]) => [id, mark.label]), [
    ["2000000000000000000000000000000a", "Changes not published"],
    ["behind", "Newer on the host"],
    ["both", "Changed in both places"],
  ])
})

test("an index that only this PC holds is marked, and a page without a comparison or without a copy has no marks", () => {
  const things = [thing("index", "guide", "onlyLocal")]
  assert.deepEqual(localCopyMarks(comparison({ onTheHost: false, things })).index, { state: "onlyLocal", label: "Not published" })
  for (const marks of [localCopyMarks(undefined), localCopyMarks(comparison({ onThisPc: false, things }))]) {
    assert.equal(marks.index, undefined)
    assert.equal(marks.documents.size + marks.dossiers.size, 0)
  }
})

test("the summary says what is not published, what the host has more, and when nothing differs", () => {
  const local = [thing("folder", "Evidence", "onlyLocal"), thing("document", "one", "onlyLocal"), thing("document", "two", "onlyLocal"), thing("dossier", "brief", "localAhead")]
  const host = [thing("dossier", "handbook", "onlyOnHost")]

  // The comparison reads no titles and no summaries of documents, so the summary does not promise them.
  const settled = "Every folder, document and dossier on this PC is on the host. Changed titles and summaries of documents are not compared."
  assert.equal(localCopySummary(comparison({ things: [thing("index", "guide", "same")] })), settled)
  assert.equal(localCopySummary(comparison({ things: local })), "Not published yet: 1 folder, 2 documents and 1 dossier.")
  assert.equal(localCopySummary(comparison({ things: [...local, ...host] })),
    "Not published yet: 1 folder, 2 documents and 1 dossier. Only on the host, or newer there: 1 dossier.")
  assert.equal(localCopySummary(comparison({ things: host })), settled + " Only on the host, or newer there: 1 dossier.")
  // A dossier that waits for a choice is no finished index, and its own row says what to do.
  assert.equal(localCopySummary(comparison({ things: [thing("dossier", "both", "changedInBoth")] })), "")
  assert.match(localCopySummary(comparison({ onTheHost: false, things: local })), /on this PC only/)
  assert.match(localCopySummary(comparison({ onTheHost: false, workspaceOnTheHost: false, things: local })), /no workspace with the ID of this one/)
})

test("things are sorted by who has to act, and one clash is named once", () => {
  const note = "Both places hold Notes.md in Evidence."
  const things = [
    thing("document", "new", "onlyLocal"), thing("dossier", "ahead", "localAhead"), thing("dossier", "behind", "hostAhead"), thing("document", "theirs", "onlyOnHost"),
    thing("dossier", "both", "changedInBoth"),
    thing("document", "mine", "clash", { name: "Notes.md", folder: "Evidence", note, clashKey: "mine" }),
    thing("document", "other", "clash", { name: "notes.md", folder: "Evidence", note, clashKey: "mine" }),
  ]
  const ids = (list: { id: string }[]) => list.map(item => item.id)
  assert.deepEqual(ids(notPublished(comparison({ things }))), ["new", "ahead"])
  assert.deepEqual(ids(notBrought(comparison({ things }))), ["behind", "theirs"])
  assert.deepEqual(ids(needsAttention(comparison({ things }))), ["behind", "both", "mine"])
  assert.match(attentionAdvice(things[4]), /stays readable as an earlier revision/)
  assert.equal(attentionAdvice(things[5]), note + " It is not published. You can upload the text again under another filename.")
})

test("two dossiers with one title each wait for their own choice, and their IDs tell them apart", () => {
  const first = thing("dossier", "20000000-0000-0000-0000-000000000001", "changedInBoth", { name: "Brief" })
  const second = thing("dossier", "20000000-0000-0000-0000-000000000002", "changedInBoth", { name: "brief " })
  const plan = thing("dossier", "20000000-0000-0000-0000-000000000003", "hostAhead", { name: "Plan" })
  const file = thing("document", "7k3m9q2d", "same", { name: "Plan" })
  const things = [first, second, plan, file]
  assert.deepEqual(needsAttention(comparison({ things })), [first, second, plan])
  assert.deepEqual([first, second, plan, file].map(namesAmong(things)),
    [`Brief (${first.id})`, `brief  (${second.id})`, "Plan", "Plan"])
  // One dossier in two lists is one dossier, however its ID is written.
  assert.equal(namesAmong([{ ...plan, id: plan.id.replaceAll("-", "").toUpperCase() }])(plan), "Plan")
})

test("two documents with one filename are told apart by their folder", () => {
  const readme = (id: string, folder: string | null) => thing("document", id, "onlyLocal", { name: id === "two" ? "readme.md" : "README.md", folder })
  const things = [readme("one", "Decisions"), readme("two", "Evidence"), readme("three", null), thing("document", "four", "same", { name: "Notes.md", folder: "Evidence" }),
    thing("folder", "README.md", "same"), thing("dossier", "20000000-0000-0000-0000-000000000001", "same", { name: "Notes.md" })]
  assert.deepEqual(things.map(namesAmong(things)),
    ["README.md (Decisions)", "readme.md (Evidence)", "README.md (no folder)", "Notes.md", "README.md", "Notes.md"])
  // The steps of a run carry the folder too, and one document in two lists is one document.
  const sent = { ...step("document", "one"), name: "README.md", folder: "Decisions" }
  assert.equal(namesAmong([sent, { ...step("document", "two", "left"), name: "README.md", folder: "Evidence" }])(sent), "README.md (Decisions)")
  assert.equal(namesAmong([things[0]])(sent), "README.md")
})

test("the server pairs filename clashes even when browser case folding would join or split them", () => {
  const clash = (id: string, name: string, clashKey: string) => thing("document", id, "clash", { name, folder: "Evidence", clashKey })
  const things = [
    clash("one", "K.md", "one"), clash("two", "K.md", "two"), clash("three", "ς.md", "three"),
    clash("four", "K.md", "one"), clash("five", "K.md", "two"), clash("six", "σ.md", "three"),
  ]
  assert.deepEqual(needsAttention(comparison({ things })).map(item => item.id), ["one", "two", "three"])
})

test("the two sides of a filename clash have a note each and are one thing to look at", () => {
  // What the server says of such a clash: each document names the other one.
  const mine = thing("document", "7k3m9q2d", "clash", { name: "Notes.md", folder: "Evidence", clashKey: "7k3m9q2d", note: "The host has another document named Notes.md in folder Evidence, under the ID 9q2d7k3m." })
  const theirs = thing("document", "9q2d7k3m", "clash", { name: "notes.md", folder: "evidence", clashKey: "7k3m9q2d", note: "This PC has another document named notes.md in folder evidence, under the ID 7k3m9q2d." })
  const elsewhere = thing("document", "3m9q2d7k", "clash", { name: "Notes.md", folder: "Drafts", note: "Two sizes." })
  assert.deepEqual(needsAttention(comparison({ things: [mine, theirs, elsewhere] })), [mine, elsewhere])
})

test("a comparison does not cover a page that shows a new folder, a new document or another revision of a dossier", () => {
  const known = comparison({ things: [thing("folder", "Evidence", "same"), thing("folder", "Theirs", "onlyOnHost"), thing("document", "theirs", "onlyOnHost"),
    thing("document", "one", "same"), thing("dossier", "BRIEF-1", "same", { localRevision: "REVISION-1" })] })
  assert.equal(unknownTo(known, {}), undefined)
  assert.equal(unknownTo(known, { documents: [{ id: "one" }], dossiers: [{ id: "brief1", revisionId: "revision1" }] }), undefined)
  assert.equal(unknownTo(known, { folders: [{ name: "Evidence" }], documents: [{ id: "one" }] }), undefined)
  assert.equal(unknownTo(known, { folders: [{ name: "Evidence" }, { name: "Notes" }] }), "folder Notes")
  // A folder or a document that only the host had is on this PC now, so what the comparison says of it no longer holds.
  assert.equal(unknownTo(known, { folders: [{ name: "Theirs" }], documents: [{ id: "theirs" }] }), "document theirs\nfolder Theirs")
  assert.equal(unknownTo(known, { documents: [{ id: "one" }, { id: "two" }] }), "document two")
  assert.equal(unknownTo(known, { dossiers: [{ id: "brief-1", revisionId: "revision-2" }] }), "dossier brief-1 revision-2")
})

test("counts and reports keep the order and the fate of a run", () => {
  assert.equal(countByKind([]), "nothing")
  assert.equal(countByKind([step("dossier", "a"), step("index", "guide"), step("folder", "b")]), "the index, 1 folder and 1 dossier")
  const steps = [step("folder", "a", "alreadyThere"), step("document", "b"), step("dossier", "c", "left", "Fetch first."), step("dossier", "d"),
    step("document", "e", "unconfirmed", "The answer of the host was lost.")]
  const { done, alreadyThere, left, unconfirmed } = stepsByFate(steps)
  assert.deepEqual([done, alreadyThere, left, unconfirmed].map(list => list.map(item => item.id)), [["b", "d"], ["a"], ["c"], ["e"]])
})

test("a publish names the title and the description that go along with a thing, as far as its name does not say them", () => {
  const long = "What was measured.\n" + "x".repeat(5_000)
  const things = [
    thing("index", "guide", "onlyLocal", { name: "Guide", title: "Guide", description: "All of it." }),
    thing("document", "one", "onlyLocal", { name: "field.notes.md", title: "field.notes", description: "" }),
    thing("document", "two", "onlyLocal", { name: "Notes.md", title: "Field notes", description: long }),
    thing("document", "guide", "onlyLocal", { name: "Guide.md", title: " ", description: null }),
    thing("dossier", "brief", "onlyLocal"),
  ]
  assert.deepEqual(things.map(sentAlong(things)), [{ description: "All of it." }, {}, { title: "Field notes", description: long }, {}, {}])
  // A step that the comparison does not list has nothing to add.
  assert.deepEqual(sentAlong(things)(step("document", "three")), {})
})

test("a publish report indexes comparison rows once for names and metadata", () => {
  let recordsRead = 0
  const things = Array.from({ length: 1_000 }, (_, i) => {
    const document = thing("document", `id-${i}`, "onlyLocal", { name: `document-${i}.md`, description: "A description." })
    return {
      ...document,
      get id() { recordsRead++; return document.id },
      get name() { recordsRead++; return document.name },
    }
  })
  const nameOf = namesAmong(things)
  const detailsOf = sentAlong(things)
  const rows = Array.from({ length: things.length }, (_, i) => ({ ...step("document", `id-${i}`), name: `document-${i}.md` }))
  assert.equal(rows.every((row, i) => nameOf(row) === `document-${i}.md` && detailsOf(row).description === "A description."), true)
  assert.ok(recordsRead <= things.length * 4)
})

test("a list without a plan says that there is nothing only when nothing is left either", () => {
  assert.equal(withoutPlan(comparison()), "There is nothing to publish.")
  assert.equal(withoutPlan(comparison({ wouldLeave: [step("dossier", "brief", "left", "Fetch first.")] })), "Nothing can be sent now.")
  assert.equal(withoutPlan(comparison({ plan: "plan-1", wouldSend: [step("dossier", "brief")] })), undefined)
})

test("a run that was stopped or that lost an answer is not finished", () => {
  assert.equal(unfinished(transfer({ steps: [step("document", "a"), step("dossier", "b", "left", "Fetch first.")] })), false)
  assert.equal(unfinished(transfer({ complete: false, stopped: "The host is not reachable." })), true)
  assert.equal(unfinished(transfer({ steps: [step("document", "a", "unconfirmed", "The answer of the host was lost.")] })), true)
})

test("the refusals that change what the page does are told apart by what local Epic names, and never by words", () => {
  const withoutHost = "This installation is not connected to a host, so it has no connected indexes."
  const changed = "The two places changed. Compare again."
  assert.equal(refusedWithoutHost(refusal("connection")), true)
  assert.equal(asksToCompareAgain(refusal("plan")), true)
  assert.equal(asksToCompareAgain(new ToolError("write-rejected", "index_local_copy_publish", "Refused.", { code: "MOD105", member: "plan", writeOutcome: "Rejected" })), true)
  assert.equal(refusedWithoutHost(refusal("plan", withoutHost)), false)
  assert.equal(asksToCompareAgain(refusal("connection", changed)), false)

  // A host writes its own messages. A denial, a refused value and a conflict from there can hold any of these words.
  for (const code of ["MOD101", "MOD103", "MOD105", "MOD106", undefined]) {
    assert.equal(refusedWithoutHost(new ToolError("rejected", "index_local_copy_compare", withoutHost, { code })), false, String(code))
    assert.equal(asksToCompareAgain(new ToolError("rejected", "index_local_copy_publish", changed, { code })), false, String(code))
  }
  // A failure of another kind is no statement about the installation or the plan.
  assert.equal(refusedWithoutHost(new ToolError("rejected", "index_local_copy_compare", withoutHost, { code: "MOD101", member: "connection" })), false)
  assert.equal(asksToCompareAgain(new Error(changed)), false)
  assert.equal(asksToCompareAgain("compare again"), false)
})
