# Epic Index reader and uploads

Open **INDEX** in the Epic SPA. A single index opens on its upload view. If several indexes are available, choose one in the file explorer. Drop a Markdown file on the upload view or click to browse, then confirm its destination folder. Select a file in the explorer to read it. The shell breadcrumb lets you return to uploads, choose an index within the current workspace, or browse all indexes.

| Requirement | Behavior |
| --- | --- |
| Composition | The optional Index module owns the HTML and operations. The SPA loads the resource on its Index route and forwards Index operations from the sandboxed frame. The published module requires Findings for the shared workspace registry. |
| Navigation | Opening an index shows uploads even when documents already exist. The index breadcrumb returns to uploads, the workspace breadcrumb opens its index picker, and the root breadcrumb returns to all indexes. [Navigation tests](../web-app/tests/index-navigation.test.ts) |
| Access | Index catalog and document reads require `index.read`. Creating an index or folder, uploading a file and saving a dossier document require `index.write`. The catalog is visible to both the application and calling agent. |
| Reader | A document read requires the workspace, index key, and a document ID. The reader checks the stored byte count and digest, then renders sanitized Markdown. Payloads that no longer match their saved bytes are rejected. The reading view hides opaque citation tokens and highlights supported fenced code languages using Epic’s shared highlighter. Stored Markdown is preserved. Index displays links and source sections already in the Markdown. It does not import separate citation metadata. |
| Input | A file must have a safe Markdown filename, contain valid UTF-8, and fit the 10 MiB byte limit. The bridge sends one bounded base64 payload. Storage preserves the original bytes, including a BOM or original line endings. |
| Upload metadata | A Markdown front matter title or level-one heading is preserved as authored. Uploads and **Summarize** reserve a request for a ready document and use MCP Apps `ui/message` to start a conversation turn. The message contains the request ID. The agent calls index_document_summary_read to retrieve the bound Markdown, then calls `index_document_summary_save` with one to three sentences. The request ID binds the write to the original document and a newer request supersedes it. Replaying a completed save returns the persisted result. The agent can fill a missing title on upload or replace a filename fallback on demand. Descriptions are saved as metadata for the future document list and omitted from the reader. A failed handoff preserves the document and its current description. The Index page polls for completion while open. |
| Ownership | The workspace must already exist. A folder must belong to the selected index. |
| Storage | SQLite keeps metadata and exact uploaded bytes in separate tables. A single transaction commits both rows. |
| Conflicts | Duplicate folder names within an index and duplicate original filenames within a folder are case-insensitive conflicts. Generated document IDs are reserved within the index. A generated ID collision retries admission. |
| Recovery | A failed payload write rolls back its document metadata. SQLite backup and restore cover both. |

Publish with [Publish-Epic.ps1](../../scripts/Publish-Epic.ps1) and enable `findings,index,workspace` in `MCP_MODULES`. The Epic launcher selects Index automatically. `EPIC_DATABASE` selects the shared database.

## Work item dossier documents

- Select `workspace,index,findings` to expose the complete agent workflow. `open_work_item` retrieves work item evidence. The calling agent summarizes it using the returned `dossierTemplate`, looks up an existing workspace, index and folder through `index_catalog`, then calls `index_work_item_dossier_save`.
- [WorkItemDossierContract](../Epic.Mcp/WorkItemDossierContract.cs) owns the exact format: dossier title, executive summary, Facts, Requirements, People and Opinions. Facts and Requirements use Id, Claim, Value, Valid for, Page and Sourced? columns. Keep the level-one Requirements heading.
- Keep claims, requirements, attributed actions and opinions separate. The agent cites work item URLs in Sourced? and relevant People or Opinions cells. Unpaginated work items use N/A in Page. Unknown validity and roles use Not stated. Empty evidence tables remain empty. The server checks structure; factual accuracy remains the calling agent's responsibility.
- Validate headings, section order, table columns, separators, row widths and a nonempty executive summary before document admission. Derive the stored title from `# Dossier: <title>`. Reject an unchanged title placeholder. The Markdown dossier is document content; its optional description remains list metadata.
- Save UTF-8 Markdown with CRLF line endings through the existing upload transaction. Keep the workspace, index and folder ownership checks, 10 MiB limit, safe filename rules, generated document IDs, digest verification and conflict behavior. A canceled or failed save leaves no partial document.
- Source retrieval requires `workspace.read`, destination lookup requires `index.read` and dossier admission requires `index.write`. The two agent functions have no application-only visibility marker. Existing upload and metadata summary operations retain their contracts.
- No additional provider or model client runs inside Index. Workspace's provider adapter collects source evidence, the calling agent writes the dossier and Index admits the document. The shared MCP contract carries only the cross-module format and handoff instructions.

| Requirement | Verification |
| --- | --- |
| Complete Markdown, source locator and exact dossier template handed to the agent | `WorkItemToolTests.Read_ReturnsCompleteMarkdownProvenanceAndIndexHandoff` |
| Positive ID and read authorization checked before provider access | `WorkItemToolTests.Read_InvalidIdFailsBeforeProviderAccess`, `Read_DeniedPermissionDoesNotFetchSourceEvidence` |
| Provider failures return no partial source | `WorkItemToolTests.Read_ProviderFailureReturnsNoPartialMarkdown` |
| Cancellation before and during the source read | `WorkItemToolTests.Read_CancellationPropagatesWithoutReturningPartialSource` |
| Missing organization or token requires host configuration before network access | `WorkItemToolTests.Read_MissingOrganizationReportsSettingsBeforeCredentialOrNetworkAccess`, `Read_MissingCredentialsReportsHostConfigurationWithoutNetworkAccess` |
| Agent-visible functions, catalog destination lookup, exact template, durable summary body, title, CRLF and duplicate rejection over MCP | `WorkItemIndexTests.AgentWorkflow_AdvertisesFunctionsReadsEvidenceAndPersistsDossierAsDocumentBody` |
| Workspace read, Index read and Index write permissions checked separately | `WorkItemIndexTests.AgentWorkflow_EnforcesEachPermissionWithoutSavingADocument` |
| Required dossier structure, executive summary and concrete title | `WorkItemIndexTests.Save_RejectsMalformedDossierBeforeWritingMetadataOrPayload` |
| Destination ownership, filename safety, strict UTF-8 and size limit | `WorkItemIndexTests.Save_RejectsInvalidDestinationNamesEncodingAndOversizedBodies` |
| Cancellation and failed payload writes leave no partial document | `WorkItemIndexTests.Save_CancellationAndPayloadFailureLeaveNoPartialDocument` |
| Empty evidence tables and escaped pipe characters remain valid | `WorkItemIndexTests.Save_AcceptsEmptyEvidenceTablesAndEscapedPipes` |
| Published agent visibility and existing application behavior | `WorkspaceAppTests.PublishedModule_AdvertisesViewAndReturnsTextToClientsWithoutApps`, `IndexAppTests.PublishedIndex_UploadsExactBytesAndRollsBackFailedPayloadWrites` |

## Sources

- [Domain requirements](Domain/knowledge-index.md)
- [Shared dossier format and agent instructions](../Epic.Mcp/WorkItemDossierContract.cs)
- [Dossier structure admission](WorkItemDossierMarkdown.cs)
- [Agent work item function tests](../../tests/Epic.UnitTests/WorkItemToolTests.cs)
- [MCP dossier workflow tests](../../tests/Epic.ContractTests/WorkItemIndexTests.cs)
- [Published Index upload checks](../../tests/Epic.Architecture.Tests/IndexAppTests.cs)
- [Published Workspace function checks](../../tests/Epic.Architecture.Tests/WorkspaceAppTests.cs)
