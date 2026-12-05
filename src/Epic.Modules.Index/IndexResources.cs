using System.ComponentModel;
using Epic.Index;
using Epic.Mcp;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Index;

/// <summary>
/// Lets a person attach an Index document or dossier as context, and lets a tool result link to one.
/// </summary>
/// <remarks>
/// Each template reads through the matching read tool, so it returns the same JSON, with the third-party notice and
/// the first window of the text, and demands the same capability. A refusal or a missing document becomes an
/// <see cref="McpException"/> with the message the tool would return.
/// </remarks>
/// <param name="catalogs">Index catalog use cases.</param>
/// <param name="documents">Document use cases.</param>
/// <param name="summaries">Summary use cases.</param>
/// <param name="dossiers">Dossier use cases.</param>
/// <param name="authorization">Caller permission and operation-budget policy.</param>
[McpServerResourceType]
internal sealed class IndexResources(IndexCatalogs catalogs, IndexDocuments documents, IndexSummaries summaries, IndexDossiers dossiers,
    ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Names the document template.
    /// </summary>
    internal const string DocumentName = "index_document";

    /// <summary>
    /// Names the dossier template.
    /// </summary>
    internal const string DossierName = "index_dossier";

    /// <summary>
    /// Addresses one uploaded document of an index.
    /// </summary>
    internal const string DocumentUri = "epic://index/{workspaceId}/{shortKey}/documents/{documentId}";

    /// <summary>
    /// Addresses the current revision of one dossier of an index.
    /// </summary>
    internal const string DossierUri = "epic://index/{workspaceId}/{shortKey}/dossiers/{dossierId}";

    private IndexTools Tools => new(catalogs, documents, summaries, dossiers, authorization);

    /// <summary>
    /// Reads one uploaded document as <see cref="IndexTools.ReadName"/> does with its default window.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the index.</param>
    /// <param name="shortKey">Key of the index within the workspace.</param>
    /// <param name="documentId">Document ID within the index.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The JSON the read tool returns.</returns>
    /// <exception cref="McpException">The caller lacks Index read access or the document is unavailable.</exception>
    [McpServerResource(Name = DocumentName, Title = "Index document", UriTemplate = DocumentUri, MimeType = "application/json")]
    [Description("An uploaded Markdown document of an Epic knowledge index, as index_document_read returns it: the first part of the text with a notice that it is third-party data. Read further parts with index_document_read.")]
    public async ValueTask<string> ReadDocumentAsync(Guid workspaceId, string shortKey, string documentId, CancellationToken cancellationToken) =>
        Json(await Tools.Read(workspaceId, shortKey, documentId, cancellationToken: cancellationToken));

    /// <summary>
    /// Reads the current revision of one dossier as <see cref="IndexTools.DossierReadName"/> does.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the index.</param>
    /// <param name="shortKey">Key of the index within the workspace.</param>
    /// <param name="dossierId">Dossier ID within the index.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The JSON the read tool returns.</returns>
    /// <exception cref="McpException">The caller lacks Index read access or the dossier is unavailable.</exception>
    [McpServerResource(Name = DossierName, Title = "Index dossier", UriTemplate = DossierUri, MimeType = "application/json")]
    [Description("The current revision of an Epic Index dossier, as index_dossier_read returns it: the executive summary, the first part of the main page, the subpage links and the attached sources.")]
    public async ValueTask<string> ReadDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, CancellationToken cancellationToken) =>
        Json(await Tools.ReadDossier(workspaceId, shortKey, dossierId, cancellationToken: cancellationToken));

    // The JSON block is always the last block of a successful tool result.
    private static string Json(CallToolResult result) => result.IsError == true
        ? throw new McpException(string.Join(" ", result.Content.OfType<TextContentBlock>().Select(block => block.Text)))
        : result.Content.OfType<TextContentBlock>().Last().Text;
}
