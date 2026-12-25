import type { IndexDossierEditing } from "./gateway.ts"
import type { DossierDraft, DossierEntry } from "./dossier-model.ts"

export interface DossierDestination { workspaceId: string; shortKey: string }

export function saveDossier(editing: Pick<IndexDossierEditing, "save">, destination: DossierDestination,
  draft: DossierDraft): Promise<DossierEntry> {
  return editing.save({ ...destination, draft })
}
