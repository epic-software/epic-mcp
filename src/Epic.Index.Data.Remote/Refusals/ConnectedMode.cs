using Epic.Index.Domain;

namespace Epic.Index.Data.Remote.Refusals;

/// <summary>
/// The answer to an Index operation that the connected storage does not offer, or that its host does not.
/// </summary>
internal static class ConnectedMode
{
    /// <summary>
    /// What a caller is told about an operation that no host offers through local Epic yet: a summary.
    /// </summary>
    internal const string NotAvailable =
        "This Index operation is not available for connected indexes yet. Summaries work for local indexes only.";

    /// <summary>
    /// What a caller is told about an operation that the host of this installation does not state in its contract.
    /// </summary>
    internal const string NotOffered =
        "This Index operation is not available for connected indexes yet. The host that this installation is connected to does not offer it.";

    /// <summary>
    /// What a caller is told about an operation beyond the first slice when the host speaks a newer contract than this build reads.
    /// </summary>
    internal const string NewerContract =
        "This Index operation is not available for connected indexes yet. The host speaks a newer version of the Index API than this local Epic reads: update local Epic.";

    internal static IndexRuleException Refusal(string message = NotAvailable) => new(message, IIndexOffer.RefusedMember);

    internal static Task<T> Refuse<T>() => Task.FromException<T>(Refusal());
}
