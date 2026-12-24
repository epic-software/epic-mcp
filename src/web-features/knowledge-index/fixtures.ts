import catalog from "./fixtures/catalog.json" with { type: "json" }
import createFolder from "./fixtures/create-folder.json" with { type: "json" }
import createIndex from "./fixtures/create-index.json" with { type: "json" }
import document from "./fixtures/document.json" with { type: "json" }
import dossierActivityLast from "./fixtures/dossier-activity-last.json" with { type: "json" }
import dossierActivity from "./fixtures/dossier-activity.json" with { type: "json" }
import dossierDraft from "./fixtures/dossier-draft.json" with { type: "json" }
import dossierPage from "./fixtures/dossier-page.json" with { type: "json" }
import dossierSource from "./fixtures/dossier-source.json" with { type: "json" }
import dossier from "./fixtures/dossier.json" with { type: "json" }
import dossiersEmpty from "./fixtures/dossiers-empty.json" with { type: "json" }
import dossiers from "./fixtures/dossiers.json" with { type: "json" }
import requestSummary from "./fixtures/request-summary.json" with { type: "json" }
import saveDossier from "./fixtures/save-dossier.json" with { type: "json" }
import sourcesEmpty from "./fixtures/sources-empty.json" with { type: "json" }
import sources from "./fixtures/sources.json" with { type: "json" }
import summaryStatus from "./fixtures/summary-status.json" with { type: "json" }
import textWhole from "./fixtures/text-whole.json" with { type: "json" }
import textWindow1 from "./fixtures/text-window-1.json" with { type: "json" }
import textWindow2 from "./fixtures/text-window-2.json" with { type: "json" }
import textWindow3 from "./fixtures/text-window-3.json" with { type: "json" }
import uploadSource from "./fixtures/upload-source.json" with { type: "json" }
import upload from "./fixtures/upload.json" with { type: "json" }
import type { IndexOperation } from "./payloads.ts"

/**
 * The answer of each operation. The reads are in the form of the gateway, each text in one window: a contract test holds the Epic server
 * to them. The writes are the envelopes that the server returns. Parse a value before use. The files are also exported by name, for a
 * reader without JavaScript.
 */
export const indexFixtures: Readonly<Partial<Record<IndexOperation, unknown>>> = { catalog, sources, document, dossiers, dossier, dossierPage,
  dossierSource, dossierActivity, createIndex, createFolder, upload, dossierDraft, saveDossier, uploadSource, requestSummary, summaryStatus }

/** One text in three windows and whole. A character of two UTF-16 units stands at the start of the second window. */
export const indexTextFixtures: { readonly windows: readonly [unknown, unknown, unknown]; readonly whole: unknown } = {
  windows: [textWindow1, textWindow2, textWindow3], whole: textWhole }

/** An index without folders and dossiers. */
export const emptyIndexFixtures: { readonly sources: unknown; readonly dossiers: unknown } = { sources: sourcesEmpty, dossiers: dossiersEmpty }

/** The page of the history after the one in `indexFixtures`, with the first revision. */
export const lastActivityFixture: unknown = dossierActivityLast
