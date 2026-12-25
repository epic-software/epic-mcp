/**
 * The storage a page names in its address. A page that names none shows the installation's own storage: the host of
 * a connected installation, the database on this PC otherwise.
 */
export type IndexStorage = "local"

/**
 * The storage a call names, as the Index tools take it in their storage argument. A page of a connected installation
 * names one in every call, because the server refuses a write there that names none.
 */
export type NamedStorage = "connected" | IndexStorage

/** The storage that the calls of a page name. A page of the installation's own storage names the host in a connected installation and none otherwise. */
export function namedStorage(storage: IndexStorage | undefined, connected: boolean): NamedStorage | undefined {
  return storage ?? (connected ? "connected" : undefined)
}
