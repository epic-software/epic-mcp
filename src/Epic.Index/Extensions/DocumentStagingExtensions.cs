namespace Epic.Index;

/// <summary>
/// Extends <see cref="DocumentStaging"/> with the answer of an upload.
/// </summary>
public static class DocumentStagingExtensions
{
    /// <summary>
    /// Gives the refusal of an upload whose document identity was made for it.
    /// </summary>
    /// <param name="staging">What became of the document.</param>
    /// <returns>The refusal, or null for a document that is staged.</returns>
    /// <remarks>An identity that is in use is a collision, also with the same bytes: the caller made the identity anew.</remarks>
    public static UploadRejection? ToUploadRejection(this DocumentStaging staging) => staging switch
    {
        DocumentStaging.Staged => null,
        DocumentStaging.AlreadyThere => new UploadRejection.IdentityCollision(),
        DocumentStaging.Refused refused => DocumentAdmission.ToUploadRejection(refused.Reason)
    };
}
