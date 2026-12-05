using System.ComponentModel;
using Epic.Index;
using Epic.Mcp;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Index;

internal sealed partial class IndexTools
{
    /// <summary>
    /// Lets the caller choose a subject before reading any authored pages.
    /// </summary>
    [McpServerTool(Name = "index_dossier_list", ReadOnly = true, Destructive = false)]
    [Description("Lists saved dossiers in the selected Epic index. Use the returned dossier ID to open its main page.")]
    public ValueTask<CallToolResult> ListDossiers(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        ReadAsync(async () => new { dossiers = await dossiers.ListDossiersAsync(workspaceId, shortKey, cancellationToken) });

    /// <summary>
    /// Gives readers a stable entry page and only the metadata needed to choose further reads.
    /// </summary>
    /// <remarks>Null revision selects the current composition. Use the returned revision ID for subsequent page and source reads.</remarks>
    [McpServerTool(Name = "index_dossier_read", ReadOnly = true, Destructive = false)]
    [Description("Reads a dossier's executive summary, main page, ordered subpage links with reading guidance, and source metadata. Keep the returned revision ID for further page and source reads.")]
    public ValueTask<CallToolResult> ReadDossier(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId = null,
        CancellationToken cancellationToken = default) =>
        ReadAsync(() => dossiers.ReadDossierAsync(workspaceId, shortKey, dossierId, revisionId, cancellationToken));

    /// <summary>
    /// Lets the reader inspect saved changes without fetching the authored page bodies.
    /// </summary>
    /// <remarks>Returns at most 25 revisions, newest first. The continuation sequence is exclusive; null starts with the latest revision.</remarks>
    [McpServerTool(Name = "index_dossier_activity", ReadOnly = true, Destructive = false)]
    [Description("Lists recent dossier revisions and the changes in each. Pass the returned nextBeforeSequence to read older revisions.")]
    public ValueTask<CallToolResult> ReadDossierActivity(Guid workspaceId, string shortKey, Guid dossierId, int? beforeSequence = null,
        CancellationToken cancellationToken = default) =>
        ReadAsync(() => dossiers.ReadDossierActivityAsync(workspaceId, shortKey, dossierId, beforeSequence, cancellationToken));

    /// <summary>
    /// Limits a page read to the exact dossier revision already selected by the caller.
    /// </summary>
    [McpServerTool(Name = "index_dossier_page_read", ReadOnly = true, Destructive = false)]
    [Description("Reads one authored page and its pinned claims from a saved dossier revision.")]
    public ValueTask<CallToolResult> ReadDossierPage(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, Guid pageId,
        CancellationToken cancellationToken) =>
        ReadAsync(() => dossiers.ReadDossierPageAsync(workspaceId, shortKey, dossierId, revisionId, pageId, cancellationToken));

    /// <summary>
    /// Resolves raw evidence only if the selected revision attaches it.
    /// </summary>
    [McpServerTool(Name = "index_dossier_source_read", ReadOnly = true, Destructive = false)]
    [Description("Reads one original Markdown document attached to a saved dossier revision. " + ThirdPartyText.ToolDescription)]
    public ValueTask<CallToolResult> ReadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, string documentId,
        CancellationToken cancellationToken) =>
        ReadAsync(async () => new DossierSourceResult(ThirdPartyText.Notice(DossierSourceResult.Source),
            await dossiers.ReadDossierSourceAsync(workspaceId, shortKey, dossierId, revisionId, documentId, cancellationToken)));

    /// <summary>
    /// Attaches original Markdown without exposing an upload before its dossier revision commits.
    /// </summary>
    [McpServerTool(Name = "index_dossier_upload", ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Uploads one Markdown file and attaches it to the current dossier. Supply an executive summary when the dossier has none. Reuse the upload revision ID for an identical retry.")]
    public CallToolResult UploadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId,
        Guid? folderId, string fileName, string contentBase64, string? title, string? executiveSummary = null,
        CancellationToken cancellationToken = default) =>
        RunUpload(() => dossiers.UploadDossierSource(workspaceId, shortKey, dossierId, uploadRevisionId,
            folderId, fileName, contentBase64, title, executiveSummary, cancellationToken));


    /// <summary>
    /// Returns authored Markdown and embed positions so editing preserves evidence links.
    /// </summary>
    [McpServerTool(Name = "index_dossier_edit", ReadOnly = true, Destructive = false)]
    [Description("Loads the current dossier composition into the Index editor.")]
    public ValueTask<CallToolResult> EditDossier(Guid workspaceId, string shortKey, Guid dossierId, CancellationToken cancellationToken) =>
        ReadAsync(() => dossiers.EditDossierAsync(workspaceId, shortKey, dossierId, cancellationToken));

    /// <summary>
    /// Saves a complete composition and returns the same revision on an identical retry.
    /// </summary>
    /// <remarks>
    /// For a new dossier, omit the expected revision. For an edit, supply the revision loaded by
    /// <see cref="EditDossier"/>. Reuse the request revision ID only for identical content. After a stale
    /// edit, reload the composition and reconcile changes before saving with a fresh revision ID.
    /// </remarks>
    [McpServerTool(Name = "index_dossier_save", ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Saves a dossier's required executive summary, main page, ordered subpages with guidance, and selected source IDs. Use a new revision ID for a changed draft and reuse the ID for an identical retry.")]
    public CallToolResult SaveDossier(Guid workspaceId, string shortKey, DossierDraft draft, CancellationToken cancellationToken) =>
        IndexToolEnvelope.Instance.Run(authorization, IndexActions.Write,
            () => ToolResults.Ok(dossiers.SaveDossier(workspaceId, shortKey, draft, cancellationToken)), WriteFailure);
}
