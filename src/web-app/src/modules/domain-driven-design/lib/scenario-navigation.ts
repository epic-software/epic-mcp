import type { ScenarioViewModel } from "../viewmodels/process-scenarios.ts"

export function filterScenarios(scenarios: ScenarioViewModel[], query: string): ScenarioViewModel[] {
  const search = query.trim().toLowerCase()
  return scenarios.filter((scenario) => [
    scenario.id, scenario.title, scenario.businessPurpose,
    ...scenario.startingFacts.preconditions, ...scenario.startingFacts.assumptions,
    scenario.interaction.participant, scenario.interaction.trigger,
    ...scenario.interaction.informationUsed, ...scenario.interaction.actions,
    ...scenario.successfulOutcome,
    ...scenario.alternativeOutcomes.flatMap((outcome) => [outcome.title, outcome.outcome, outcome.unresolved ?? ""]),
    ...scenario.openQuestions.flatMap((question) => [question.question, question.blocks]),
  ].some((value) => value.toLowerCase().includes(search)))
}

export function selectActiveScenario(
  positions: { id: string; top: number }[],
  activationTop: number,
  atBottom = false,
): string | undefined {
  if (atBottom) return positions.at(-1)?.id
  let activeId = positions[0]?.id
  for (const position of positions) {
    if (position.top <= activationTop) activeId = position.id
  }
  return activeId
}

export function calculateReadingProgress(
  positions: { top: number; bottom: number }[],
  readingLine: number,
  atBottom = false,
): number {
  if (!positions.length) return 0
  if (atBottom) return 100
  const start = positions[0].top
  const range = positions.at(-1)!.bottom - start
  if (range <= 0) return 0
  return Math.max(0, Math.min(100, Math.round((readingLine - start) / range * 100)))
}
