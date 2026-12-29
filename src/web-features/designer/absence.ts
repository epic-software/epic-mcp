import { useHostCapabilities } from "../host.tsx"
import type { DesignerGateway } from "./gateway.ts"

/**
 * What a reader is told in place of a part that this shell cannot serve, or nothing for a part that it has. The part keeps its
 * place in the view, so nobody takes its silence for an answer. The words are those of the shell, which knows where the data is.
 */
export function useAbsence({ implementation, workItems }: DesignerGateway) {
  const stated = useHostCapabilities().unavailable?.designer
  return {
    implementation: stated?.implementation ?? (implementation ? undefined : "Implementation evidence is not available here."),
    workItems: stated?.workItems ?? (workItems ? undefined : "Work items are not available here."),
  }
}
