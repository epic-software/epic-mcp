export interface McpAppLaunch {
  /** The link to open in a browser. It carries the page key of this launch. */
  url: string
  stop(): Promise<void>
}

export function startMcpApp(options: {
  publishedHost: string | undefined
  title: string
  modules: string
  launchers: ReadonlyArray<{ name: string; arguments?: Record<string, unknown> }>
  resourceUris?: string[]
  /** Absolute path to an HTML override checked at launch and read again on each view request. */
  uiPath?: string
  Client: unknown
  StdioClientTransport: unknown
  rolldown: unknown
  bridgeEntry: string | URL
}): Promise<McpAppLaunch>
