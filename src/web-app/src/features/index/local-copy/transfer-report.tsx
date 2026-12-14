import { Alert, AlertDescription } from "@epic/web-ui/components/alert"
import { kindLabel, namesAmong, sentAlong, stepsByFate, type IndexTransfer, type NamedThing, type PairedThing, type TransferStep } from "./local-copy"

/** Names the things of a fetch or a publish under one heading, each with the reason when it was left. */
export function TransferSteps({ title, steps, among, sends }: {
  title: string
  steps: readonly TransferStep[]
  /** Everything that the person sees next to these, so that two dossiers with one title or two documents with one filename are told apart. */
  among: readonly NamedThing[]
  /** The things of the comparison, for a list of what a publish would send. Each row then says what goes along with its thing. */
  sends?: readonly PairedThing[]
}) {
  if (!steps.length) return null
  const nameOf = namesAmong(among)
  const detailsOf = sends && sentAlong(sends)
  return <section aria-label={title} className="space-y-1.5">
    <h3 className="text-sm font-medium">{title} ({steps.length})</h3>
    <ul className="divide-y rounded-md border text-sm">
      {steps.map(step => {
        const along = detailsOf?.(step) ?? {}
        return <li key={step.kind + "/" + step.id} className="px-3 py-2">
          <span className="wrap-anywhere"><span className="text-muted-foreground">{kindLabel(step.kind)}</span> {nameOf(step)}</span>
          {along.title && <span className="block wrap-anywhere text-xs text-muted-foreground">Title: {along.title}</span>}
          {along.description && <span className="block whitespace-pre-wrap wrap-anywhere text-xs text-muted-foreground">Description: {along.description}</span>}
          {step.reason && <span className="block wrap-anywhere text-xs text-muted-foreground">{step.reason}</span>}
        </li>
      })}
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
