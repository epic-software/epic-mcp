import { createRoot } from "react-dom/client"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import { CallbackFailure, Dossier, DossierBatch, IndexDiagram, Markdown, PinnedDossier, Upload, uploadOptions } from "./harness"
import { FlagDetails, flagDetailOptions } from "./fixtures/flag-detail"
import { Reviews } from "./fixtures/reviews"

// The mode query parameter selects one fixture. A fixture that takes URL flags reads them here, once,
// through its own options function.
const params = new URLSearchParams(location.search)
const mode = params.get("mode")
if (mode === "flag-detail") await import("./finding-quickview.css")
if (mode === "index-diagram") await import("../../src/index.css")
const view = mode === "dossier" ? <Dossier lostSave={params.has("lostSave")} lostRefusal={params.has("lostRefusal")}
  concurrentSave={params.has("concurrentSave")} holdSavedRefresh={params.has("holdSavedRefresh")} />
  : mode === "pinned-dossier" ? <PinnedDossier mixedEndings={params.has("mixedEndings")} twoPins={params.has("twoPins")} />
  : mode === "dossier-batch" ? <DossierBatch rejectRetry={params.has("rejectRetry")} />
  : mode === "callback" ? <CallbackFailure />
  : mode === "flag-detail" ? <FlagDetails options={flagDetailOptions(params)} />
  : mode === "reviews" ? <Reviews />
  : mode === "upload" ? <Upload options={uploadOptions(params)} />
  : mode === "index-diagram" ? <IndexDiagram />
  : <Markdown />
createRoot(document.getElementById("root")!).render(<ThemeProvider>{view}</ThemeProvider>)
