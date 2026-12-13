using Epic.Index.Data.Remote.Api;
using Epic.Index.Data.Remote.Refusals;

namespace Epic.Index.Data.Remote.Operations;

/// <summary>
/// Uploads and reads documents on the host.
/// </summary>
/// <remarks>
/// An upload is sent with PUT under its upload ID, and a document that keeps its ID under that ID, so sending either
/// again cannot store it twice. The text of a document comes from the host and is third-party text, as it is in
/// standalone mode. The original bytes of a document and a document under its ID are beyond the first slice, so they
/// are asked of a host that states them and of no other.
/// </remarks>
internal sealed class RemoteIndexDocuments(IndexApi api) : IIndexDocuments
{
    public Task<UploadResult> UploadAsync(UploadCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return api.WriteAsync<UploadBody, UploadResult>(HttpMethod.Put,
            IndexApiPaths.Upload(command.Destination.WorkspaceId, command.Destination.ShortKey, command.UploadId),
            new(command.FolderId, command.FileName, command.ContentText, command.ContentBase64, command.Title, command.Description),
            IndexApiCall.Upload, static result => result.Receipt.Destination is not null, cancellationToken);
    }

    public Task<string> ReadMarkdownAsync(Guid workspaceId, string shortKey, string documentId, CancellationToken cancellationToken) =>
        api.ReadTextAsync(IndexApiPaths.Document(workspaceId, shortKey, documentId), cancellationToken);

    public async Task<byte[]> ReadOriginalAsync(Guid workspaceId, string shortKey, string documentId, CancellationToken cancellationToken)
    {
        string path = IndexApiPaths.DocumentOriginal(workspaceId, shortKey, documentId);
        await api.RequireAsync(IndexContractOperations.ReadDocumentOriginal, cancellationToken).ConfigureAwait(false);
        return await api.ReadBytesAsync(path, DocumentRefusals.ReadOriginal, cancellationToken).ConfigureAwait(false);
    }

    public async Task<AdmitDocumentResult> AdmitDocumentAsync(AdmitDocumentCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        string path = IndexApiPaths.Document(command.Destination.WorkspaceId, command.Destination.ShortKey, command.DocumentId);
        await api.RequireAsync(IndexContractOperations.AdmitDocument, cancellationToken).ConfigureAwait(false);
        return await api.PutAsync<AdmitDocumentBody, AdmitDocumentResult>(path,
            new(command.Folder, command.FileName, command.Title, command.Description, command.ContentBase64), IndexApiCall.Save,
            result => result.Document.Id == command.DocumentId, DocumentRefusals.Admit, cancellationToken).ConfigureAwait(false);
    }
}
