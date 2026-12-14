using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Epic.Index;
using Epic.Index.Lists;
using Epic.Mcp;
using Epic.Modules.Index.Paging;
using Epic.Modules.Index.Results;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Index;

internal sealed partial class IndexTools
{
    /// <summary>
    /// Names the dossier listing.
    /// </summary>
    internal const string DossierListName = "index_dossier_list";

    /// <summary>
    /// Names the dossier entry read.
    /// </summary>
    internal const string DossierReadName = "index_dossier_read";

    /// <summary>
    /// Names the dossier page read.
    /// </summary>
    internal const string DossierPageReadName = "index_dossier_page_read";

    /// <summary>
    /// Names the dossier source read.
    /// </summary>
    internal const string DossierSourceReadName = "index_dossier_source_read";

    /// <summary>
    /// Names the dossier source upload.
    /// </summary>
    internal const string DossierUploadName = "index_dossier_upload";

    /// <summary>
    /// Names the load of a dossier for editing.
    /// </summary>
    internal const string DossierDraftReadName = "index_dossier_draft_read";

    /// <summary>
    /// Names the dossier save.
    /// </summary>
    internal const string DossierSaveName = "index_dossier_save";

    /// <summary>
    /// Lets the caller choose a subject before reading any authored pages.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the index, from index_catalog.</param>
    /// <param name="shortKey">Key of the index within the workspace, from index_catalog.</param>
    /// <param name="progress">Receives one report per page read; bound by the SDK to the request's progress token.</param>
    /// <param name="storage">The storage that keeps the index, or null for the installation's own.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The saved dossiers of the index.</returns>
    [McpServerTool(Name = DossierListName, Title = "List dossiers", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DossierListResult))]
    [Description("Lists saved dossiers in the selected Epic index. Use the returned dossier ID with index_dossier_read to open its main page. " + ThirdPartyText.ToolDescription)]
    public partial ValueTask<CallToolResult> ListDossiers(Guid workspaceId, string shortKey, IProgress<ProgressNotificationValue> progress,
        [Description(IndexStorages.ArgumentDescription)] IndexStorage? storage = null, CancellationToken cancellationToken = default) =>
        ReadAsync(storage, async () =>
        {
            IIndexDossiers dossiers = storages.For(storage).Dossiers;
            // Only a storage that gives this list in pages has progress to report.
            return DossierListResult.From(await (dossiers is IIndexDossierListProgress inPages
                ? inPages.ListDossiersAsync(workspaceId, shortKey, new IndexListToolProgress(progress), cancellationToken)
                : dossiers.ListDossiersAsync(workspaceId, shortKey, cancellationToken)));
        });

    /// <summary>
    /// Gives readers a stable entry page and only the metadata needed to choose further reads.
    /// </summary>
    /// <remarks>Null revision selects the current composition. Use the returned revision ID for subsequent page and source reads.</remarks>
    /// <param name="workspaceId">ID of the workspace that owns the index, from index_catalog.</param>
    /// <param name="shortKey">Key of the index within the workspace, from index_catalog.</param>
    /// <param name="dossierId">Dossier ID, from index_dossier_list.</param>
    /// <param name="revisionId">ID of a saved revision to read. Omit or pass null for the current revision.</param>
    /// <param name="offset">Character position of the main page to start reading at.</param>
    /// <param name="limit">Most characters of the main page to return.</param>
    /// <param name="storage">The storage that keeps the index, or null for the installation's own.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The entry view of the revision.</returns>
    [McpServerTool(Name = DossierReadName, Title = "Read a dossier", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DossierReadResult))]
    [Description("Reads a dossier's executive summary, its main page with embedded statements, ordered subpage links with reading guidance, and source metadata. Keep the returned revision ID for page and source reads. When mainPage.window.nextOffset is not null, read the rest of the main page with index_dossier_page_read. " + ThirdPartyText.ToolDescription)]
    public partial ValueTask<CallToolResult> ReadDossier(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId = null,
        [Description(TextWindow.OffsetDescription)][Range(0, int.MaxValue)] int offset = 0,
        [Description(TextWindow.LimitDescription)][Range(1, TextWindow.MaxLimit)] int limit = Epic.Mcp.TextWindow.DefaultLimit,
        [Description(IndexStorages.ArgumentDescription)] IndexStorage? storage = null, CancellationToken cancellationToken = default) =>
        ReadAsync(storage, () => reads.DossierAsync(storage, workspaceId, shortKey, dossierId, revisionId, offset, limit, cancellationToken));

    /// <summary>
    /// Lets the reader inspect saved changes without fetching the authored page bodies.
    /// </summary>
    /// <remarks>Returns at most 25 revisions, newest first. The continuation sequence is exclusive; null starts with the latest revision.</remarks>
    /// <param name="workspaceId">ID of the workspace that owns the index.</param>
    /// <param name="shortKey">Key of the index within the workspace.</param>
    /// <param name="dossierId">Dossier ID, from index_dossier_list.</param>
    /// <param name="beforeSequence">The nextBeforeSequence of the previous result, to read older revisions. Omit or pass null to start at the newest revision.</param>
    /// <param name="storage">The storage that keeps the index, or null for the installation's own.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The revisions and the cursor for older ones.</returns>
    [McpServerTool(Name = "index_dossier_activity", Title = "List dossier revisions", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(DossierActivityResult))]
    [Description("Lists recent dossier revisions and the changes in each. Pass the returned nextBeforeSequence to read older revisions.")]
    public partial ValueTask<CallToolResult> ReadDossierActivity(Guid workspaceId, string shortKey, Guid dossierId,
        [Range(1, int.MaxValue)] int? beforeSequence = null,
        [Description(IndexStorages.ArgumentDescription)] IndexStorage? storage = null, CancellationToken cancellationToken = default) =>
        ReadAsync(storage, () => storages.For(storage).Dossiers.ReadDossierActivityAsync(workspaceId, shortKey, dossierId, beforeSequence, cancellationToken));

    /// <summary>
    /// Limits a page read to the exact dossier revision already selected by the caller.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the index, from index_catalog.</param>
    /// <param name="shortKey">Key of the index within the workspace, from index_catalog.</param>
    /// <param name="dossierId">Dossier ID, from index_dossier_list.</param>
    /// <param name="revisionId">Revision ID of the dossier, from dossier.revisionId of index_dossier_read.</param>
    /// <param name="pageId">Page ID: the main page ID or a subpage's pageId, from index_dossier_read.</param>
    /// <param name="offset">Character position to start reading at.</param>
    /// <param name="limit">Most characters to return.</param>
    /// <param name="storage">The storage that keeps the index, or null for the installation's own.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>One window of the page with its statements.</returns>
    [McpServerTool(Name = DossierPageReadName, Title = "Read a dossier page", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DossierPageResult))]
    [Description("Reads one page of a saved dossier revision, the main page or a subpage, with its embedded statements and their sources, one part at a time. When window.nextOffset is not null, call again with that offset. " + ThirdPartyText.ToolDescription)]
    public partial ValueTask<CallToolResult> ReadDossierPage(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, Guid pageId,
        [Description(TextWindow.OffsetDescription)][Range(0, int.MaxValue)] int offset = 0,
        [Description(TextWindow.LimitDescription)][Range(1, TextWindow.MaxLimit)] int limit = Epic.Mcp.TextWindow.DefaultLimit,
        [Description(IndexStorages.ArgumentDescription)] IndexStorage? storage = null, CancellationToken cancellationToken = default) =>
        ReadAsync(storage, async () => DossierPageResult.From(
            await storages.For(storage).Dossiers.ReadDossierPageAsync(workspaceId, shortKey, dossierId, revisionId, pageId, cancellationToken), offset, limit));

    /// <summary>
    /// Resolves raw evidence only if the selected revision attaches it.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the index, from index_catalog.</param>
    /// <param name="shortKey">Key of the index within the workspace, from index_catalog.</param>
    /// <param name="dossierId">Dossier ID, from index_dossier_list.</param>
    /// <param name="revisionId">Revision ID of the dossier, from dossier.revisionId of index_dossier_read.</param>
    /// <param name="documentId">Document ID of an attached source, from sources of index_dossier_read.</param>
    /// <param name="offset">Character position to start reading at.</param>
    /// <param name="limit">Most characters to return.</param>
    /// <param name="storage">The storage that keeps the index, or null for the installation's own.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>One window of the document, framed as third-party text.</returns>
    [McpServerTool(Name = DossierSourceReadName, Title = "Read a dossier source document", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(DossierSourceResult))]
    [Description("Reads one original Markdown document attached to a saved dossier revision, one part at a time. When window.nextOffset is not null, call again with that offset. " + ThirdPartyText.ToolDescription)]
    public partial ValueTask<CallToolResult> ReadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, string documentId,
        [Description(TextWindow.OffsetDescription)][Range(0, int.MaxValue)] int offset = 0,
        [Description(TextWindow.LimitDescription)][Range(1, TextWindow.MaxLimit)] int limit = Epic.Mcp.TextWindow.DefaultLimit,
        [Description(IndexStorages.ArgumentDescription)] IndexStorage? storage = null, CancellationToken cancellationToken = default) =>
        ReadAsync(storage, async () => DossierSourceResult.Read(
            await storages.For(storage).Dossiers.ReadDossierSourceAsync(workspaceId, shortKey, dossierId, revisionId, documentId, cancellationToken), offset, limit));

    /// <summary>
    /// Attaches original Markdown without exposing an upload before its dossier revision commits.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the index, from index_catalog.</param>
    /// <param name="shortKey">Key of the index within the workspace, from index_catalog.</param>
    /// <param name="dossierId">Dossier ID, from index_dossier_list.</param>
    /// <param name="uploadRevisionId">New GUID that names the dossier revision this upload creates. Reuse it only to retry the identical upload.</param>
    /// <param name="folderId">ID of the destination folder, from index_sources. Omit or pass null for the folder named Dossier sources, created when missing.</param>
    /// <param name="fileName">Filename ending in .md, at most 255 characters, unused in the folder without regard to case, with no characters a Windows filename forbids.</param>
    /// <param name="contentText">The Markdown content as text, at most 10 MiB as UTF-8. Give this or contentBase64, not both.</param>
    /// <param name="contentBase64">The file bytes, base64-encoded UTF-8 Markdown of at most 10 MiB. Give this or contentText, not both.</param>
    /// <param name="title">Document title, at most 200 characters. Omit or pass null to use the filename without .md.</param>
    /// <param name="executiveSummary">Executive summary for the dossier. Required when the dossier has none yet; otherwise omit it or pass the current summary unchanged.</param>
    /// <param name="storage">The storage that keeps the index. A connected installation refuses the call without it.</param>
    /// <param name="cancellationToken">Cancels the upload before it commits.</param>
    /// <returns>The dossier at its new revision, framed as text that other people wrote.</returns>
    [McpServerTool(Name = DossierUploadName, Title = "Upload a source to a dossier", ReadOnly = false, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(DossierWriteResult))]
    [Description("Uploads one Markdown file and attaches it to the current dossier as a new revision. Pass the Markdown as contentText; contentBase64 is for the original bytes of a file. Supply an executive summary when the dossier has none. Reuse the upload revision ID only for an identical retry. " + ThirdPartyText.ToolDescription)]
    public partial ValueTask<CallToolResult> UploadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId,
        string fileName, Guid? folderId = null, string? contentText = null, string? contentBase64 = null, string? title = null,
        string? executiveSummary = null, [Description(IndexStorages.WriteArgumentDescription)] IndexStorage? storage = null,
        CancellationToken cancellationToken = default) =>
        WriteDossierAsync(storage, IndexContractOperations.UploadDossierSource, async dossiers => DossierWriteResult.From(
            await dossiers.UploadDossierSourceAsync(workspaceId, shortKey, dossierId, uploadRevisionId, folderId, fileName, contentBase64, contentText,
                title, executiveSummary, cancellationToken)), cancellationToken);

    /// <summary>
    /// Returns authored Markdown and embed positions so editing preserves evidence links.
    /// </summary>
    /// <remarks>
    /// Other people may have written the pages and the passages that the statements quote, on a host and, after a fetch,
    /// on this PC. So the draft leads with the same notice as a read of the dossier, whichever storage answered.
    /// </remarks>
    /// <param name="workspaceId">ID of the workspace that owns the index, from index_catalog.</param>
    /// <param name="shortKey">Key of the index within the workspace, from index_catalog.</param>
    /// <param name="dossierId">Dossier ID, from index_dossier_list.</param>
    /// <param name="storage">The storage that keeps the index, or null for the installation's own.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The current composition as a draft, framed as text that quotes third parties.</returns>
    [McpServerTool(Name = DossierDraftReadName, Title = "Load a dossier for editing", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(DossierDraftResult))]
    [Description("Loads the current dossier composition as a complete draft: authored page Markdown without statement text, embed positions, statements, sources and the revision ID to save against. Change it and pass it to index_dossier_save with a new revisionId. " + ThirdPartyText.ToolDescription)]
    public partial ValueTask<CallToolResult> EditDossier(Guid workspaceId, string shortKey, Guid dossierId,
        [Description(IndexStorages.ArgumentDescription)] IndexStorage? storage = null, CancellationToken cancellationToken = default) =>
        ReadAsync(storage, async () => DossierDraftResult.From(
            await storages.For(storage).Dossiers.EditDossierAsync(workspaceId, shortKey, dossierId, cancellationToken)));

    /// <summary>
    /// Saves a complete composition and returns the same revision on an identical retry.
    /// </summary>
    /// <remarks>
    /// For a new dossier, omit the expected revision. For an edit, supply the revision loaded by
    /// <see cref="EditDossier"/>. Reuse the request revision ID only for identical content. After a stale
    /// edit, reload the composition and reconcile changes before saving with a fresh revision ID. A save replaces the
    /// whole composition, so a misspelt member is refused and not dropped. The two members that a loaded draft carries
    /// beside the draft itself are left out.
    /// </remarks>
    /// <param name="workspaceId">ID of the workspace that owns the index, from index_catalog.</param>
    /// <param name="shortKey">Key of the index within the workspace, from index_catalog.</param>
    /// <param name="draft">The complete dossier: every page, statement and source of the new revision. Anything left out is not in the new revision, and a member that a draft does not have is refused.</param>
    /// <param name="storage">The storage that keeps the index. A connected installation refuses the call without it.</param>
    /// <param name="cancellationToken">Cancels the save before it commits.</param>
    /// <returns>The saved revision.</returns>
    [McpServerTool(Name = DossierSaveName, Title = "Save a dossier", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DossierWriteResult))]
    [Description("Saves a dossier's required executive summary, main page, ordered subpages with guidance, statements and selected source IDs as a new revision; earlier revisions stay readable. For an edit, start from index_dossier_draft_read. Use a new revision ID for a changed draft and reuse the ID for an identical retry. " + ThirdPartyText.ToolDescription)]
    public partial ValueTask<CallToolResult> SaveDossier(Guid workspaceId, string shortKey,
        [KnownMembersOnly(DossierDraftResult.NoticeMember, StorageNamedResult.Member)] DossierDraft draft,
        [Description(IndexStorages.WriteArgumentDescription)] IndexStorage? storage = null, CancellationToken cancellationToken = default) =>
        WriteDossierAsync(storage, IndexContractOperations.SaveDossier, async dossiers => DossierWriteResult.From(
            await dossiers.SaveDossierAsync(workspaceId, shortKey, draft, cancellationToken)), cancellationToken);

    // A host may not offer dossiers. A write for one that does not is refused before it is let through, so it draws
    // nothing from the budget for writes to the host. The question what the host offers goes to the host itself, so a
    // caller who may not share there, or whose budget for such writes is spent, is refused without asking it.
    private ValueTask<CallToolResult> WriteDossierAsync<T>(IndexStorage? storage, string operation, Func<IIndexDossiers, Task<T>> write,
        CancellationToken cancellationToken) =>
        IndexToolEnvelope.WriteByStorage.RunAsync(authorization, [IndexActions.Write], writes: true, async () =>
        {
            IndexOperations operations = storages.For(storages.OfWrite(storage));
            if (operations.Offer is { } offer && authorization.Allows(IndexActions.Share))
            {
                authorization.RequireBudget(IndexActions.Share);
                await offer.RequireAsync(operation, cancellationToken);
            }

            IndexStorage written = Admit(storage);
            return StorageNamedResult.Ok(await write(operations.Dossiers), written);
        });
}
