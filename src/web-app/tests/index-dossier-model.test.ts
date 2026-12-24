import assert from "node:assert/strict"
import { test } from "node:test"
import { dossierDraftForSave, dossierPagesByParent, filterDossierPages, makeMainPage, newDossier, newPage, pageParentOptions, removeDossierPage, siblingPosition } from "@epic/web-features/knowledge-index/dossier-model"

test("dossier drafts preserve the selected main page and subpage order and retain only used claim revisions", () => {
  const initial = newDossier()
  const subpage = newPage()
  const claim = { id: "claim", revisionId: "pinned", markdown: "A claim.", sources: [] }
  const promoted = { ...subpage, embeds: [{ statementRevisionId: claim.revisionId, offset: 0 }] }
  const draft = dossierDraftForSave({ ...initial, executiveSummary: "**Key finding.**", statements: [claim, { ...claim, revisionId: "removed" }] }, [
    { page: promoted, whenToRead: "" }, { page: initial.mainPage, whenToRead: "Read for context." },
  ], ["source"])

  assert.equal(draft.dossierId, initial.dossierId)
  assert.equal(draft.executiveSummary, "**Key finding.**")
  assert.equal(draft.mainPage.id, subpage.id)
  assert.deepEqual(draft.subpages, [{ page: initial.mainPage, whenToRead: "Read for context." }])
  assert.deepEqual(draft.statements, [claim])
  assert.deepEqual(draft.sourceIds, ["source"])
})

test("Topics groups top-level entries and each parent orders its children", () => {
  const { mainPage } = newDossier()
  const parent = newPage()
  const child = newPage()
  const grandchild = newPage()
  const sibling = newPage()
  const pages = [
    { page: mainPage }, { page: parent }, { page: child, parentPageId: parent.id },
    { page: sibling, parentPageId: null }, { page: grandchild, parentPageId: child.id },
  ]

  const groups = dossierPagesByParent(pages.slice(1))
  assert.deepEqual(groups.get(null)?.map(({ page }) => page.id), [parent.id, sibling.id])
  assert.equal(groups.get(child.id)?.[0].page.id, grandchild.id)
  assert.deepEqual(pageParentOptions(pages, parent.id).map(({ page }) => page.id), [sibling.id])
  assert.equal(siblingPosition(pages, 1, 1), 3)
  assert.equal(siblingPosition(pages, 2, 1), -1)

  const removed = removeDossierPage(pages, 2)
  assert.equal(removed.find(({ page }) => page.id === grandchild.id)?.parentPageId, parent.id)
  const promoted = makeMainPage(pages, 2)
  assert.equal(promoted[0].page.id, child.id)
  assert.equal(promoted.find(({ page }) => page.id === grandchild.id)?.parentPageId, null)
})

test("navigation search keeps ancestors of matching pages and the children of matching groups", () => {
  const pages = dossierPagesByParent([
    { pageId: "architecture", revisionId: "1", title: "Architecture LLM reviews", parentPageId: null, hasContent: true },
    { pageId: "intent", revisionId: "2", title: "Intent and review judgment", parentPageId: "architecture", hasContent: true },
    { pageId: "cost", revisionId: "3", title: "Selective retrieval and review cost", parentPageId: "architecture", hasContent: true },
    { pageId: "extra", revisionId: "4", title: "Budget notes", parentPageId: "cost", hasContent: true },
    { pageId: "unrelated", revisionId: "5", title: "Other notes", parentPageId: null, hasContent: true },
  ])

  const byChild = filterDossierPages(pages, "budget")
  assert.deepEqual(byChild.get(null)?.map(({ pageId }) => pageId), ["architecture"])
  assert.deepEqual(byChild.get("architecture")?.map(({ pageId }) => pageId), ["cost"])
  assert.deepEqual(byChild.get("cost")?.map(({ pageId }) => pageId), ["extra"])
  assert.deepEqual(filterDossierPages(pages, "architecture").get("architecture"), pages.get("architecture"))
  assert.equal(filterDossierPages(pages, "missing").size, 0)
  assert.equal(filterDossierPages(pages, ""), pages)
})
