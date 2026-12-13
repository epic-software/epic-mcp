using Epic.Index.Data.Remote.Api;

namespace Epic.Index.Data.Remote.Operations;

/// <summary>
/// Uploads and reads documents on the host.
/// </summary>
/// <remarks>
/// An upload is sent with PUT under its upload ID, so sending it again cannot store it twice. The text of a document
/// comes from the host and is third-party text, as it is in standalone mode.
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

    public Task<byte[]> ReadOriginalAsync(Guid workspaceId, string shortKey, string documentId, CancellationToken cancellationToken) =>
        Refusals.ConnectedMode.Refuse<byte[]>();

    public Task<AdmitDocumentResult> AdmitDocumentAsync(AdmitDocumentCommand command, CancellationToken cancellationToken) =>
        Refusals.ConnectedMode.Refuse<AdmitDocumentResult>();
}
