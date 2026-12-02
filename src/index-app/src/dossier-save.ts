import type { IndexGateway } from "./gateway.ts"
import type { DossierDraft, DossierEntry } from "./dossier-model.ts"

export interface DossierDestination { workspaceId: string; shortKey: string }

export function saveDossier(gateway: Pick<IndexGateway, "call">, destination: DossierDestination,
  draft: DossierDraft): Promise<DossierEntry> {
  return gateway.call<DossierEntry>("dossierSave", { ...destination, draft })
}
