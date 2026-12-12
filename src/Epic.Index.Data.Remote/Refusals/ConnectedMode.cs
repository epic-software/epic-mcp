using Epic.Index.Domain;

namespace Epic.Index.Data.Remote.Refusals;

/// <summary>
/// The answer to an Index operation that connected mode does not offer yet.
/// </summary>
internal static class ConnectedMode
{
    internal const string NotAvailable =
        "This Index operation is not available in connected mode yet. Summaries and dossiers work only when local Epic is not connected to a host.";

    internal static IndexRuleException Refusal() => new(NotAvailable);

    internal static Task<T> Refuse<T>() => Task.FromException<T>(Refusal());
}
