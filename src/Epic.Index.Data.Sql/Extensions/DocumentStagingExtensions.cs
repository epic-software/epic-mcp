using Epic.Index.Data.Sql.Stores;

namespace Epic.Index.Data.Sql.Extensions;

/// <summary>
/// Reads the outcome of a staged document for a caller that made the document ID itself.
/// </summary>
internal static class DocumentStagingExtensions
{
    /// <summary>
    /// Says why an upload was not staged.
    /// </summary>
    /// <param name="staging">What became of the document.</param>
    /// <returns>The rejection, or <see langword="null"/> when the document was staged.</returns>
    /// <remarks>
    /// The ID is new for every upload, so an index that holds it holds another document by chance, also when the bytes
    /// are the same. The caller then tries another ID.
    /// </remarks>
    internal static UploadRejection? ToUploadRejection(this DocumentStaging staging) => staging switch
    {
        DocumentStaging.Staged => null,
        DocumentStaging.AlreadyThere or DocumentStaging.Refused { Reason: DocumentRefusal.IdentityUsed } => new UploadRejection.IdentityCollision(),
        DocumentStaging.Refused { Reason: DocumentRefusal.IndexMissing } => new UploadRejection.DestinationMissing(IndexStore.Unavailable),
        DocumentStaging.Refused { Reason: DocumentRefusal.FolderMissing } => new UploadRejection.DestinationMissing("Choose a folder in this index."),
        DocumentStaging.Refused { Reason: DocumentRefusal.FileNameTaken } => new UploadRejection.Conflict(DocumentStore.FileNameTaken),
        DocumentStaging.Refused { Reason: var other } => throw new InvalidOperationException($"The refusal {other} has no answer for an upload.")
    };
}
