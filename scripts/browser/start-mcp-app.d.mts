export interface McpAppLaunch {
  /** The link to open in a browser. It carries the page key of this launch. */
  url: string
  stop(): Promise<void>
}

export function startMcpApp(options: {
  publishedHost: string | undefined
  title: string
  modules: string
  launchTool: string
  launchArguments?: Record<string, unknown>
  resourceUris?: string[]
  uiPath?: string
  Client: unknown
  StdioClientTransport: unknown
  rolldown: unknown
  bridgeEntry: string | URL
}): Promise<McpAppLaunch>
