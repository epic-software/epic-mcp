import { flag, nullable, oneOf, optional, shape, text } from "@epic/web-ui/payload"
import type { WorkspaceContext, WorkspaceContextSelection } from "../contracts/epic-module.ts"

const context = shape<WorkspaceContext>({
  authority: text, threadId: optional(nullable(text)), projectId: optional(nullable(text)),
})
export const workspaceContextSelection = shape<WorkspaceContextSelection>({
  workspaceId: nullable(text),
  source: nullable(oneOf("thread", "project")),
  context: nullable(context),
  requiresConfirmation: optional(flag),
  requestedWorkspaceId: optional(nullable(text)),
})
