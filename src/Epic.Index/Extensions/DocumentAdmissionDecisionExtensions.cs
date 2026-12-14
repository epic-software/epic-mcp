namespace Epic.Index;

/// <summary>
/// Extends <see cref="DocumentAdmissionDecision"/> with the answer of an upload.
/// </summary>
public static class DocumentAdmissionDecisionExtensions
{
    /// <summary>
    /// Gives the refusal of an upload whose document identity was made for it, before anything is staged.
    /// </summary>
    /// <param name="decision">What the rules of the index decide.</param>
    /// <returns>The refusal, or null for a document that may be stored.</returns>
    /// <remarks>An identity that is in use is a collision, also with the same bytes: the caller made the identity anew.</remarks>
    public static UploadRejection? ToUploadRejection(this DocumentAdmissionDecision decision) => decision switch
    {
        DocumentAdmissionDecision.Admit => null,
        DocumentAdmissionDecision.AlreadyThere => new UploadRejection.IdentityCollision(),
        DocumentAdmissionDecision.Refused refused => DocumentAdmission.ToUploadRejection(refused.Reason)
    };
}
