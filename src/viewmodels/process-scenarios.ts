export interface ScenarioViewModel {
  id: string
  title: string
  businessPurpose: string
  startingFacts: {
    preconditions: string[]
    assumptions: string[]
  }
  interaction: {
    participant: string
    trigger: string
    informationUsed: string[]
    actions: string[]
  }
  successfulOutcome: string[]
  alternativeOutcomes: {
    title: string
    outcome: string
    unresolved?: string
  }[]
  openQuestions: {
    question: string
    blocks: string
  }[]
  sourceSections: string
}

export interface ProcessScenariosViewModel {
  description: string
  contextId: string
  source: string
  sourceNote: string
  scenarios: ScenarioViewModel[]
}
