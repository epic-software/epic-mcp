import { DossierEditor } from "../../../src/features/index/dossier-editor.tsx"
import { dossierEntry, initialDraft } from "./dossier"

export function CallbackFailure() {
  return <DossierEditor initial={initialDraft} documents={[]} onSave={async () => dossierEntry(initialDraft)}
    onSaved={() => { throw new Error("Presentation unavailable") }} onCancel={() => {}} />
}
