export type DossierEntry = { id: string; revisionId: string; title: string; description: string }
export type DossierScope = { workspaceId: string; shortKey: string; dossierId: string }
export type DossierLink = { pageId: string; revisionId: string; title: string; parentPageId: string | null; hasContent: boolean }
export type DossierSource = { id: string; originalFileName: string; size: number; digest: string }
export type SourceReference = {
  title: string
  locator: string
  documentId: string | null
  passageLocation: string | null
  exactPassage: string
  retrievedAt: string
  publication: string | null
  publishedOn: string | null
}
export type DossierStatement = { id: string; revisionId: string; markdown: string; sources: SourceReference[] }
export type DossierPage = { id: string; revisionId: string; title: string; markdown: string; statements: DossierStatement[];
  window?: { nextOffset: number | null } }
export type DossierRead = { dossier: DossierEntry; executiveSummary: string; mainPage: DossierPage; subpages: DossierLink[]; sources: DossierSource[] }

export const dossierChangeKinds = [
  "dossierCreated", "titleUpdated", "descriptionUpdated", "summaryUpdated", "mainPageSelected", "mainPageUpdated", "pageAdded",
  "pageUpdated", "pageRemoved", "guidanceUpdated", "pageMoved", "pagesReordered", "sourceAdded", "sourceRemoved", "revisionSaved",
] as const
export type DossierChange = { kind: (typeof dossierChangeKinds)[number]; subject: string | null }
export type DossierRevision = { revisionId: string; sequence: number; createdAtUtc: string | null; changes: DossierChange[] }
export type DossierActivityPage = { revisions: DossierRevision[]; nextBeforeSequence: number | null }

export type PageDraft = { id: string; title: string; markdown: string; embeds: { statementRevisionId: string; offset: number }[] }
export type PageLinkDraft = { page: PageDraft; whenToRead?: string; parentPageId?: string | null }
export type DossierDraft = {
  dossierId: string
  revisionId: string
  expectedRevisionId: string | null
  title: string
  description: string
  executiveSummary: string
  mainPage: PageDraft
  subpages: PageLinkDraft[]
  sourceIds: string[]
  statements: DossierStatement[]
}

export function newPage(): PageDraft {
  return { id: crypto.randomUUID(), title: "", markdown: "", embeds: [] }
}

export function newDossier(): DossierDraft {
  return {
    dossierId: crypto.randomUUID(), revisionId: crypto.randomUUID(), expectedRevisionId: null,
    title: "", description: "", executiveSummary: "", mainPage: newPage(), subpages: [], sourceIds: [], statements: [],
  }
}

export function dossierDraftForSave(draft: DossierDraft, pages: PageLinkDraft[], sourceIds: string[]): DossierDraft {
  const used = new Set(pages.flatMap(({ page }) => page.embeds.map((embed) => embed.statementRevisionId)))
  return {
    ...draft, mainPage: pages[0].page, subpages: pages.slice(1), sourceIds,
    statements: draft.statements.filter((statement) => used.has(statement.revisionId)),
  }
}

export function dossierPagesByParent<T extends { parentPageId?: string | null }>(pages: T[]) {
  const groups = new Map<string | null, T[]>()
  for (const page of pages) {
    const parent = page.parentPageId ?? null
    const siblings = groups.get(parent)
    if (siblings) siblings.push(page)
    else groups.set(parent, [page])
  }
  return groups
}

export function filterDossierPages(pages: Map<string | null, DossierLink[]>, term: string) {
  if (!term) return pages

  const results = new Map<string | null, DossierLink[]>()
  function findPages(parent: string | null, includeBranch: boolean): boolean {
    const matches = (pages.get(parent) ?? []).filter((page) => {
      const matchesTitle = includeBranch || page.title.toLowerCase().includes(term)
      return findPages(page.pageId, matchesTitle) || matchesTitle
    })
    if (matches.length) results.set(parent, matches)
    return matches.length > 0
  }
  findPages(null, false)
  return results
}

export function pageParentOptions(pages: PageLinkDraft[], pageId: string) {
  const subpages = pages.slice(1)
  const children = dossierPagesByParent(subpages)
  const excluded = new Set([pageId])
  for (const id of excluded) {
    for (const child of children.get(id) ?? []) excluded.add(child.page.id)
  }
  return subpages.filter((link) => !excluded.has(link.page.id))
}

export function siblingPosition(pages: PageLinkDraft[], position: number, step: -1 | 1) {
  const parent = pages[position].parentPageId ?? null
  for (let index = position + step; index > 0 && index < pages.length; index += step) {
    if ((pages[index].parentPageId ?? null) === parent) return index
  }
  return -1
}

export function makeMainPage(pages: PageLinkDraft[], position: number) {
  const { page } = pages[position]
  return [{ page }, ...removeDossierPage(pages, position, null)]
}

export function removeDossierPage(pages: PageLinkDraft[], position: number, replacementParent = pages[position].parentPageId ?? null) {
  const removed = pages[position].page.id
  return pages.filter((_, index) => index !== position).map((link) =>
    link.parentPageId === removed ? { ...link, parentPageId: replacementParent } : link)
}
