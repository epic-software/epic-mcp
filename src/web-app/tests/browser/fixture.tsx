import { createRoot } from "react-dom/client"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import { CallbackFailure } from "./fixtures/callback"
import { Dossier, DossierBatch, PinnedDossier } from "./fixtures/dossier"
import { FlagDetails, flagDetailOptions } from "./fixtures/flag-detail"
import { IndexDiagram } from "./fixtures/index-diagram"
import { Markdown } from "./fixtures/markdown"
import { Reviews } from "./fixtures/reviews"
import { Upload, uploadOptions } from "./fixtures/upload"

// The mode query parameter selects one fixture. A fixture that takes URL flags reads them here, once,
// through its own options function.
const params = new URLSearchParams(location.search)
const mode = params.get("mode")
if (mode === "flag-detail") await import("./finding-quickview.css")
const view = mode === "dossier" ? <Dossier />
  : mode === "pinned-dossier" ? <PinnedDossier mixedEndings={params.has("mixedEndings")} twoPins={params.has("twoPins")} />
  : mode === "dossier-batch" ? <DossierBatch rejectRetry={params.has("rejectRetry")} />
  : mode === "callback" ? <CallbackFailure />
  : mode === "flag-detail" ? <FlagDetails options={flagDetailOptions(params)} />
  : mode === "reviews" ? <Reviews />
  : mode === "upload" ? <Upload options={uploadOptions(params)} />
  : mode === "index-diagram" ? <IndexDiagram />
  : <Markdown />
createRoot(document.getElementById("root")!).render(<ThemeProvider>{view}</ThemeProvider>)
