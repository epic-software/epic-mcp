# Connected mode for Index: where the design is kept

For the owner-private review queue, verification and promotion, see [Live review](connected-live-review.md).

The platform repository, `epic-platform`, holds the design, acceptance matrix, and debt register in `docs`. The roadmap is in Epic Index under workspace Epic, index Technical designs, dossier Hosted MCP.

| Document in `epic-platform/docs` | What it holds |
| --- | --- |
| [`local-mcp-technical-design.md`](https://github.com/epic-software/epic-platform/blob/HEAD/docs/local-mcp-technical-design.md) | Connected mode as it is built: the processes, the Index API a host must offer (section 4.2), what sign-in requires from a host, the settings, and the decisions that are made. |
| [`local-mcp-requirement-acceptance-matrix.md`](https://github.com/epic-software/epic-platform/blob/HEAD/docs/local-mcp-requirement-acceptance-matrix.md) | The requirements (`REQ-C..`), the scenarios (`SC-C..`) and the checks (`CHK-C..`). The matrix alone says which IDs exist, so this file names no first or last one. |
| [`local-mcp-technical-debt-and-findings.md`](https://github.com/epic-software/epic-platform/blob/HEAD/docs/local-mcp-technical-debt-and-findings.md) | Concerns, limits, technical debt and findings, each with an ID that starts with `FND-C`. |

No ID changed in the split, and the chapters that stayed in the design kept their numbers. Chapters 2 and 7 of the design are now pointers to the matrix, the roadmap and the register.

The code and the tests of connected mode stay in this repository. So does the tested form of the Index API: the fixtures under [`tests/Contracts/index-api`](../tests/Contracts/index-api/README.md).

The Index API has an operation that touches no Index data: `issueViewTicket`, at `POST /api/index/view-tickets`. A host that states it in its answer at `GET /api/index/contract` issues a short-lived, read-only view ticket for the signed-in person, and local Epic hands it with the origin of the host to the Epic app in the `_meta` of the launch of the Index view, so the page can read from the view surface of the host where a client refuses the calls of the app. A host that does not state it is not asked, and the launch opens as before. The requirement matrix in the platform repository holds the requirements for it as `REQ-C29` and `REQ-C30`. The tests of the ticket, the launch and the resource in this repository carry `REQ-C29`. No test here carries `REQ-C30`: the reads of the page from the host are covered by the browser requirement `epic-shell-browser-host-reads` and by tests of the web app that carry no requirement ID. The rules that local Epic holds a ticket to are in the [fixture rules](../tests/Contracts/index-api/README.md), and what the launch carries is in the [contributor reference](contributor-reference.md) under "Host view".

The text as it stood before the split is in the git history of this repository. The last commit with the full text is [`549bd74`](https://github.com/epic-software/epic-mcp/blob/549bd74a1d9fdab854bfc504edb44de7eb41ed3a/docs/connected-mode-technical-design.md), the parent of the commit that made this file a pointer. `git show 549bd74:docs/connected-mode-technical-design.md` prints it.
