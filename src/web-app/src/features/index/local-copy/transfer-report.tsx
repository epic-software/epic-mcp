import { Alert, AlertDescription } from "@epic/web-ui/components/alert"
import { kindLabel, nameAmong, stepsByFate, type IndexTransfer, type NamedThing, type TransferStep } from "./local-copy"

/** Names the things of a fetch or a publish under one heading, each with the reason when it was left. */
export function TransferSteps({ title, steps, among }: {
  title: string
  steps: readonly TransferStep[]
  /** Everything that the person sees next to these, so that two dossiers with one title or two documents with one filename are told apart. */
  among: readonly NamedThing[]
}) {
  if (!steps.length) return null
  return <section aria-label={title} className="space-y-1.5">
    <h3 className="text-sm font-medium">{title} ({steps.length})</h3>
    <ul className="divide-y rounded-md border text-sm">
      {steps.map(step => <li key={step.kind + "/" + step.id} className="px-3 py-2">
        <span className="wrap-anywhere"><span className="text-muted-foreground">{kindLabel(step.kind)}</span> {nameAmong(step, among)}</span>
        {step.reason && <span className="block wrap-anywhere text-xs text-muted-foreground">{step.reason}</span>}
      </li>)}
    </ul>
  </section>
}

/** Shows what a run did: what it stored, what it sent without an answer, what was there already, what it left and why, and what stopped it. */
export function TransferReport({ result, done, alreadyThere, nothing, rest }: {
  result: IndexTransfer
  /** The heading over the things this run stored. */
  done: string
  /** The heading over the things the other place held already. */
  alreadyThere: string
  /** What to say when the run had nothing to do. */
  nothing: string
  /** How a person gets the rest after a run that stopped. */
  rest: string
}) {
  const steps = stepsByFate(result.steps)
  return <div className="space-y-4">
    {result.stopped !== null && <Alert variant="destructive" role="alert">
      <AlertDescription><p>{result.stopped}</p><p>{rest}</p></AlertDescription>
    </Alert>}
    {result.stopped === null && !result.steps.length && <p className="text-sm">{nothing}</p>}
    <TransferSteps title={done} steps={steps.done} among={result.steps} />
    <TransferSteps title="Not confirmed" steps={steps.unconfirmed} among={result.steps} />
    <TransferSteps title={alreadyThere} steps={steps.alreadyThere} among={result.steps} />
    <TransferSteps title="Left as it is" steps={steps.left} among={result.steps} />
  </div>
}
