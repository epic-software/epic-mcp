export interface ContextWorkflowViewModel {
  contextId: string
  title: string
  note: string
  stages: {
    stage: string
    businessIntent: string
    information: string
    outcome: string
  }[]
}
