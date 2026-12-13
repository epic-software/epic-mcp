namespace Epic.Requests;

/// <summary>
/// States what a request settled about the write it asked for.
/// </summary>
public enum RequestOutcome
{
    /// <summary>
    /// Committed by this call.
    /// </summary>
    Applied,

    /// <summary>
    /// A repeat of a request that committed earlier. The receipt names the effects of the first call.
    /// </summary>
    AlreadyApplied,

    /// <summary>
    /// Stored and accepted, and not finished. The receipt names the operation that finishes it.
    /// </summary>
    Accepted,

    /// <summary>
    /// Refused before it could commit. It says nothing about an earlier send of the same request.
    /// </summary>
    Rejected,

    /// <summary>
    /// Did not commit, and no earlier send of it did.
    /// </summary>
    NotCommitted,

    /// <summary>
    /// May or may not have committed. The caller sends the request again with the same request ID, unless the receipt
    /// names another next step, as that of a request that writes in more than one commit does.
    /// </summary>
    Unknown,

    /// <summary>
    /// Some steps committed and the others did not, for a request that writes in more than one commit. The receipt
    /// names what committed and says what stopped the rest. Nothing is undone.
    /// </summary>
    PartlyApplied
}
