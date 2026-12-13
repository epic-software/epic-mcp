using System.ComponentModel;
using Epic.Index;
using Epic.Mcp;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Index;

/// <summary>
/// Lets a person attach an Index document or dossier as context, and lets a tool result link to one.
/// </summary>
/// <remarks>
/// <para>
/// Templates share the queries and read capability with the tools so resources carry the same third-party notice and text window.
/// A refusal or missing document becomes an <see cref="McpException"/> with the same message.
/// </para>
/// <para>
/// An address names a thing and no storage. A connected installation reads the copy on this PC when this PC holds
/// what the address names, and asks the host only otherwise (<see cref="IndexReads.ByAddressAsync"/>). So the
/// address that the receipt of a typed request gives for a document on this PC is read on this PC. The JSON names
/// the storage that answered, as the result of the read tool does.
/// </para>
/// </remarks>
/// <param name="reads">The Index queries shared with the tools.</param>
/// <param name="authorization">Caller permission and operation-budget policy.</param>
[McpServerResourceType]
internal sealed class IndexResources(IndexReads reads, ICapabilityAuthorization authorization)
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
    public ValueTask<string> ReadDocumentAsync(Guid workspaceId, string shortKey, string documentId, CancellationToken cancellationToken) =>
        ReadAsync(storage => reads.DocumentAsync(storage, workspaceId, shortKey, documentId, 0, TextWindow.DefaultLimit, cancellationToken));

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
    public ValueTask<string> ReadDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, CancellationToken cancellationToken) =>
        ReadAsync(storage => reads.DossierAsync(storage, workspaceId, shortKey, dossierId, null, 0, TextWindow.DefaultLimit, cancellationToken));

    // The JSON is the structured content of the read tool, so it names the storage that the address was read from.
    private ValueTask<string> ReadAsync<T>(Func<IndexStorage, Task<T>> query) where T : IThirdPartyTextResult =>
        IndexToolEnvelope.Instance.RunAsync(authorization, [IndexActions.Read],
            async () =>
            {
                (T value, IndexStorage storage) = await reads.ByAddressAsync(query);
                return StorageNamedResult.Json(value, storage).GetRawText();
            },
            (failure, _) => throw ResourceFailures.ToException(failure));
}
