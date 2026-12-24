import type { ScenarioNarrative } from "./scenario-model.ts"

// The rules of the Epic server: Scenario.MaximumTitleLength, DefinitionRules.Text and ScenarioNarrative.MaximumEntries in
// Epic.Designer.Domain. It counts UTF-16 code units after trimming, as `length` does. A host can refuse a request over them without
// a reason, so the view checks them first and can name the field.
const titleLimit = 500
const textLimit = 100_000
const entryLimit = 200

const count = (value: number) => value.toLocaleString("en-US")

/** Why this text cannot be saved, or nothing when it can. */
function tooLong(field: string, text: string | null | undefined, limit = textLimit) {
  const length = text?.trim().length ?? 0
  if (length > limit) return `${field} has ${count(length)} characters, and at most ${count(limit)} can be saved. Shorten it and save again.`
}

/** Why these entries cannot be saved. Blank ones are not sent and do not count. */
export function entriesProblem(list: string, entry: string, texts: string[]) {
  const filled = texts.filter(text => text.trim()).length
  if (filled > entryLimit) return `${list} has ${count(filled)} entries, and at most ${count(entryLimit)} can be saved. Remove some and save again.`
  return first(texts.map((text, index) => tooLong(`${entry} ${index + 1}`, text)))
}

/** The first problem of the texts that a person edits in a scenario, apart from its lists. */
export function scenarioProblem(title: string, { businessPurpose, interaction, processDiagram }: ScenarioNarrative) {
  return first([tooLong("Title", title, titleLimit), tooLong("Business purpose", businessPurpose),
    tooLong("Participant", interaction.participant), tooLong("Trigger", interaction.trigger), tooLong("Process diagram", processDiagram)])
}

export function stepsProblem(steps: { label: string; description: string }[]) {
  return first(steps.flatMap((step, index) => [tooLong(`Step ${index + 1}`, step.label), tooLong(`Step ${index + 1} description`, step.description)]))
}

export function first(problems: (string | undefined)[]) {
  return problems.find(problem => problem !== undefined)
}
