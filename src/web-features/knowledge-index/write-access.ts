import { useHostCapabilities, useWrites } from "../host.tsx"
import type { IndexGateway } from "./gateway.ts"

/** What the person can change here: the server takes the write, and the shell allows it. */
export function useIndexWrites(gateway: IndexGateway) {
  const may = useWrites("index")
  const { readOnly } = useHostCapabilities()
  return {
    createIndex: gateway.createIndex !== undefined && may("createIndex"),
    createFolder: gateway.createFolder !== undefined && may("createFolder"),
    upload: gateway.upload !== undefined && may("upload"),
    saveDossier: gateway.dossierEditing !== undefined && may("saveDossier"),
    uploadSource: gateway.dossierEditing !== undefined && may("uploadSource"),
    // A summary is written to the document, and no shell decides on it by a name of its own.
    summarize: gateway.summaries !== undefined && !readOnly,
  }
}
