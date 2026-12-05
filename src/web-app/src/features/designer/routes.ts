import { route } from "@epic/web-ui/router"

export const designerHome = route("designer", "")
export const designerContext = route("designer", ":contextId")
export const designerScenario = route("designer", ":contextId/:scenarioId")
