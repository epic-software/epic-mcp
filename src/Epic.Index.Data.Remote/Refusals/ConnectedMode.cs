using Epic.Index.Domain;

namespace Epic.Index.Data.Remote.Refusals;

/// <summary>
/// The answer to an Index operation that the connected storage does not offer yet.
/// </summary>
internal static class ConnectedMode
{
    internal const string NotAvailable =
        "This Index operation is not available for connected indexes yet. Summaries and dossiers work for local indexes only.";

    internal static IndexRuleException Refusal() => new(NotAvailable);

    internal static Task<T> Refuse<T>() => Task.FromException<T>(Refusal());
}
