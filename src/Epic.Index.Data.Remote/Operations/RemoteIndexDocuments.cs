using Epic.Index.Data.Remote.Api;

namespace Epic.Index.Data.Remote.Operations;

/// <summary>
/// Uploads and reads documents on the host.
/// </summary>
/// <remarks>
/// An upload is sent with PUT under its upload ID, so sending it again cannot store it twice. Its receipt confirms it
/// only when it names the upload, the index, the folder and the filename that were sent, which is what local storage
/// holds a receipt to before it answers a repeat with it. The text of a document comes from the host and is
/// third-party text, as it is in standalone mode.
/// </remarks>
internal sealed class RemoteIndexDocuments(IndexApi api) : IIndexDocuments
{
    public Task<UploadResult> UploadAsync(UploadCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return api.WriteAsync<UploadBody, UploadResult>(HttpMethod.Put,
            IndexApiPaths.Upload(command.Destination.WorkspaceId, command.Destination.ShortKey, command.UploadId),
            new(command.FolderId, command.FileName, command.ContentText, command.ContentBase64, command.Title, command.Description),
            IndexApiCall.Upload, static result => result.Receipt.Destination is not null,
            result => result.Receipt.UploadId == command.UploadId && result.Receipt.Destination == command.Destination
                && result.Receipt.FolderId == command.FolderId && result.Receipt.OriginalFileName == command.FileName, cancellationToken);
    }

    public Task<string> ReadMarkdownAsync(Guid workspaceId, string shortKey, string documentId, CancellationToken cancellationToken) =>
        api.ReadTextAsync(IndexApiPaths.Document(workspaceId, shortKey, documentId), cancellationToken);
}
