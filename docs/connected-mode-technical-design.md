# Connected mode for Index: where the design is kept

This file held the technical design of connected mode until 2026-12-13. On that day it was split into four documents. They are kept in the platform repository, `epic-platform`, in its `docs` folder. This file holds no design text any more.

| Document in `epic-platform/docs` | What it holds |
| --- | --- |
| [`local-mcp-technical-design.md`](https://github.com/epic-software/epic-platform/blob/HEAD/docs/local-mcp-technical-design.md) | Connected mode as it is built: the processes, the Index API a host must offer (section 4.2), what sign-in requires from a host, the settings, and the decisions that are made. |
| [`local-mcp-requirement-acceptance-matrix.md`](https://github.com/epic-software/epic-platform/blob/HEAD/docs/local-mcp-requirement-acceptance-matrix.md) | The requirements (`REQ-C..`), the scenarios (`SC-C..`) and the checks (`CHK-C..`). The matrix alone says which IDs exist, so this file names no first or last one. |
| [`local-mcp-future-state-roadmap.md`](https://github.com/epic-software/epic-platform/blob/HEAD/docs/local-mcp-future-state-roadmap.md) | The phases CP1 to CP9 in order, and the proposals that are not agreed yet. |
| [`local-mcp-technical-debt-and-findings.md`](https://github.com/epic-software/epic-platform/blob/HEAD/docs/local-mcp-technical-debt-and-findings.md) | Concerns, limits, technical debt and findings, each with an ID that starts with `FND-C`. |

No ID changed in the split, and the chapters that stayed in the design kept their numbers. Chapters 2 and 7 of the design are now pointers to the matrix, the roadmap and the register.

The code and the tests of connected mode stay in this repository. So does the tested form of the Index API: the fixtures under [`tests/Contracts/index-api`](../tests/Contracts/index-api/README.md).

The text as it stood before the split is in the git history of this repository. The last commit with the full text is [`549bd74`](https://github.com/epic-software/epic-mcp/blob/549bd74a1d9fdab854bfc504edb44de7eb41ed3a/docs/connected-mode-technical-design.md), the parent of the commit that made this file a pointer. `git show 549bd74:docs/connected-mode-technical-design.md` prints it.
