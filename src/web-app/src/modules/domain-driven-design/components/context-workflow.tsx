import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card"
import { ConceptText } from "@/modules/domain-driven-design/components/concept-definitions"
import type { ContextWorkflowViewModel } from "@/modules/domain-driven-design/viewmodels/context-workflow"

export function ContextWorkflow({ workflow }: { workflow: ContextWorkflowViewModel }) {
  return (
    <Card aria-labelledby="workflow-heading" className="min-w-0 shadow-none">
      <CardHeader className="gap-3">
        <CardTitle><h2 id="workflow-heading" className="text-base">{workflow.title}</h2></CardTitle>
        <p className="text-sm leading-6"><strong className="font-semibold">{workflow.note}</strong></p>
      </CardHeader>
      <CardContent className="min-w-0">
        <div role="region" aria-label="Workflow stages" tabIndex={0} className="max-w-full overflow-x-auto rounded-lg border outline-none focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-inset">
          <table className="w-full min-w-[960px] table-fixed text-left text-sm">
            <caption className="sr-only">Main review workflow</caption>
            <colgroup><col className="w-[20%]" /><col className="w-[23%]" /><col className="w-[32%]" /><col className="w-[25%]" /></colgroup>
            <thead className="border-b bg-muted/40 text-xs text-muted-foreground"><tr><th scope="col" className="px-4 py-3 font-medium">Stage</th><th scope="col" className="px-4 py-3 font-medium">Business intent</th><th scope="col" className="px-4 py-3 font-medium">Information to collect</th><th scope="col" className="px-4 py-3 font-medium">Outcome to define</th></tr></thead>
            <tbody className="divide-y">
              {workflow.stages.map((stage) => <tr key={stage.stage} className="align-top"><th scope="row" className="px-4 py-4 leading-6 font-semibold"><ConceptText>{stage.stage}</ConceptText></th><td className="px-4 py-4 leading-6 text-muted-foreground"><ConceptText>{stage.businessIntent}</ConceptText></td><td className="px-4 py-4 leading-6 text-muted-foreground"><ConceptText>{stage.information}</ConceptText></td><td className="px-4 py-4 leading-6 text-muted-foreground"><ConceptText>{stage.outcome}</ConceptText></td></tr>)}
            </tbody>
          </table>
        </div>
      </CardContent>
    </Card>
  )
}
