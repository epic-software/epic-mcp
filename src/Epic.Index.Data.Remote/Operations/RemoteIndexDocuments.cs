using Epic.Index.Data.Remote.Api;
using Epic.Index.Data.Remote.Refusals;

namespace Epic.Index.Data.Remote.Operations;

/// <summary>
/// Uploads and reads documents on the host.
/// </summary>
/// <remarks>
/// <para>
/// An upload is sent with PUT under its upload ID, so sending it again cannot store it twice. Its receipt confirms it
/// only when it names the upload, the index, the folder and the filename that were sent and the size of the content,
/// which is what local storage holds a receipt to before it answers a repeat with it. A document that keeps its ID is
/// sent the same way under that ID, and its answer must name the ID and the size. It must name the filename when the
/// host says that it stored the document now: a document that was there keeps the name it has.
/// </para>
/// <para>
/// The text of a document comes from the host and is third-party text, as it is in standalone mode. The original
/// bytes of a document and a document under its ID are beyond the first slice, so they are asked of a host that
/// states them and of no other.
/// </para>
/// </remarks>
internal sealed class RemoteIndexDocuments(IndexApi api) : IIndexDocuments
{
    public Task<UploadResult> UploadAsync(UploadCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        long? size = SentContent.Bytes(command.ContentBase64, command.ContentText);
        return api.WriteAsync<UploadBody, UploadResult>(HttpMethod.Put,
            IndexApiPaths.Upload(command.Destination.WorkspaceId, command.Destination.ShortKey, command.UploadId),
            new(command.FolderId, command.FileName, command.ContentText, command.ContentBase64, command.Title, command.Description),
            IndexApiCall.Upload, DocumentAnswers.IsComplete,
            result => result.Receipt.UploadId == command.UploadId && result.Receipt.Destination == command.Destination
                && result.Receipt.FolderId == command.FolderId && result.Receipt.OriginalFileName == command.FileName
                && result.Receipt.Size == size, cancellationToken);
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
        long? size = SentContent.Bytes(command.ContentBase64, null);
        await api.RequireAsync(IndexContractOperations.AdmitDocument, cancellationToken).ConfigureAwait(false);
        return await api.PutAsync<AdmitDocumentBody, AdmitDocumentResult>(path,
            new(command.Folder, command.FileName, command.Title, command.Description, command.ContentBase64), IndexApiCall.Save,
            DocumentAnswers.IsComplete,
            result => result.Document.Id == command.DocumentId && result.Document.Size == size
                && (!result.Created || result.Document.OriginalFileName == command.FileName),
            DocumentRefusals.Admit, cancellationToken).ConfigureAwait(false);
    }
}
