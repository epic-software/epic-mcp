# Epic Index reader and uploads

Open **INDEX** in the Epic SPA. A single index opens on its upload view. If several indexes are available, choose one in the file explorer. Drop a Markdown file on the upload view or click to browse, then confirm its destination folder. Select a file in the explorer to read it. The shell breadcrumb lets you return to uploads, choose an index within the current workspace, or browse all indexes.

| Requirement | Behavior |
| --- | --- |
| Composition | The optional Index module owns the HTML and operations. The SPA loads the resource on its Index route and forwards Index operations from the sandboxed frame. The published module requires Findings for the shared workspace registry. |
| Navigation | Opening an index shows uploads even when documents already exist. The index breadcrumb returns to uploads, the workspace breadcrumb opens its index picker, and the root breadcrumb returns to all indexes. [Navigation tests](../web-app/tests/index-navigation.test.ts) |
| Access | Index catalog and document reads require `index.read`. Creating an index or folder and uploading a file require `index.write`. |
| Reader | A document read requires the workspace, index key, and a document ID. The reader checks the stored byte count and digest, then renders sanitized Markdown. Payloads that no longer match their saved bytes are rejected. The reading view hides opaque citation tokens and highlights supported fenced code languages using Epic’s shared highlighter. Stored Markdown is preserved. Index displays links and source sections already in the Markdown. It does not import separate citation metadata. |
| Input | A file must have a safe Markdown filename, contain valid UTF-8, and fit the 10 MiB byte limit. The bridge sends one bounded base64 payload. Storage preserves the original bytes, including a BOM or original line endings. |
| Upload metadata | A Markdown front matter title or level-one heading is preserved as authored. Uploads and **Summarize** reserve a request for a ready document and use MCP Apps `ui/message` to start a conversation turn. The message contains the request ID. The agent calls index_document_summary_read to retrieve the bound Markdown, then calls `index_document_summary_save` with one to three sentences. The request ID binds the write to the original document and a newer request supersedes it. Replaying a completed save returns the persisted result. The agent can fill a missing title on upload or replace a filename fallback on demand. Descriptions are saved as metadata for the future document list and omitted from the reader. A failed handoff preserves the document and its current description. The Index page polls for completion while open. |
| Ownership | The workspace must already exist. A folder must belong to the selected index. |
| Storage | SQLite keeps metadata and exact uploaded bytes in separate tables. A single transaction commits both rows. |
| Conflicts | Duplicate folder names within an index and duplicate original filenames within a folder are case-insensitive conflicts. Generated document IDs are reserved within the index. A generated ID collision retries admission. |
| Recovery | A failed payload write rolls back its document metadata. SQLite backup and restore cover both. |

Publish with [Publish-Epic.ps1](../../scripts/Publish-Epic.ps1) and enable `findings,index,workspace` in `MCP_MODULES`. The Epic launcher selects Index automatically. `EPIC_DATABASE` selects the shared database.

- [Domain requirements](Domain/knowledge-index.md)
- [Published Index upload checks](../../tests/Epic.Architecture.Tests/IndexAppTests.cs)
