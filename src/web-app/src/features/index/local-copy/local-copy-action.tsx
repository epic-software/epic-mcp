import { useContext } from "react"
import { CloudUpload, HardDriveDownload } from "lucide-react"
import { Button } from "@epic/web-ui/components/button"
import { LocalCopyPageContext } from "./local-copy-page"
import { lastComparison } from "./page-comparison"

/** The action an index has for its other place: Work on a local copy on a page of the host, Publish on a page of this PC. */
export function LocalCopyAction() {
  const page = useContext(LocalCopyPageContext)
  if (!page) return null
  if (page.storage === "connected") return <Button type="button" variant="outline" size="sm" disabled={page.busy} onClick={page.workOnLocalCopy}>
    <HardDriveDownload aria-hidden /><span className="sr-only sm:not-sr-only">Work on a local copy</span>
  </Button>
  if (page.comparison.phase === "idle" || page.comparison.phase === "standalone") return null
  const compared = lastComparison(page.comparison)
  const settled = compared !== undefined && !compared.wouldSend.length && !compared.wouldLeave.length
  return <Button type="button" variant="outline" size="sm" disabled={page.busy || settled} onClick={page.publish}>
    <CloudUpload aria-hidden /><span className="sr-only sm:not-sr-only">Publish</span>
  </Button>
}
