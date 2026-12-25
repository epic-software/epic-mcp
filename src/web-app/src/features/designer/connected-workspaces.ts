/** A workspace as a picker shows it. */
export type WorkspaceChoice = { id: string; name: string }

/** The workspace a person picked for the models of the host, with the selection of this PC it was picked under. */
export type WorkspacePick = { id: string; preferred?: string }

/**
 * The workspaces whose models on the host a person can open. They are the ones the host lists. A host that does not
 * list them, or cannot be asked now, leaves the workspaces this PC knows: the host can have models for those, because a
 * workspace has one ID in both places. A workspace that the launch asked for by ID comes last under that ID, because
 * this PC has no name for it.
 */
export function connectedWorkspaces(listed: readonly WorkspaceChoice[] | undefined, onThisPc: readonly WorkspaceChoice[] | undefined,
  requestedId: string | undefined): readonly WorkspaceChoice[] {
  if (listed) return listed
  const known = onThisPc ?? []
  return requestedId && !known.some(workspace => workspace.id === requestedId) ? [...known, { id: requestedId, name: requestedId }] : known
}

/**
 * The workspace the pages show. A pick holds while the selection of this PC stays what it was when the person picked:
 * selecting another workspace on this PC is the later choice, and the pages follow it when the list has that workspace.
 * Without either, the first workspace of the list is shown.
 */
export function shownWorkspace(choices: readonly WorkspaceChoice[], pick: WorkspacePick | undefined, preferred: string | undefined) {
  const wanted = pick && pick.preferred === preferred ? pick.id : preferred
  return choices.find(workspace => workspace.id === wanted) ?? choices[0]
}
