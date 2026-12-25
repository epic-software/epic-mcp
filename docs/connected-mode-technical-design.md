# Connected mode for Index: where the design is kept

For implementation evidence and work item links that a PC records on a host, see [Designer evidence on a host](designer-evidence-on-a-host.md).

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

## Verify an Epic Identity account

With an Epic Identity host, run the following command using its exact issuer, including the final slash when present.

```shell
Epic.Mcp.Host check-identity --host https://localhost:7294 --client-id epic-mcp --issuer https://localhost:7243/
```

The command discovers the Platform resource, signs in with PKCE and an ephemeral loopback callback, and prints the account GUID returned by the protected `/api/v1/me` endpoint. It never saves this grant or reads a saved sign-in. Append `--no-browser` to open the printed address manually. The response carries an application `accountId`. Discovery and the authorization exchange establish the configured issuer. For saved Epic profiles, sign-out clears the PC first and requests refresh-token revocation at the same-origin endpoint advertised by that issuer. A warning indicates unconfirmed remote sign-out.

The optional `--issuer` argument on the regular `sign-in` command opts in to the same resource binding for a saved sign-in on supported systems. Without this option, existing providers keep their scope-based requests.
