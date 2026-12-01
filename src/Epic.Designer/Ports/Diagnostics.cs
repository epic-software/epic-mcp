namespace Epic.Designer;

/// <summary>
/// Receives what a Designer workflow leaves out of its answer, so an operator can find out why.
/// </summary>
/// <remarks>
/// A workflow that checks several providers answers its caller even when a provider is slow: the items
/// it could not check are reported as unavailable or hidden. The caller sees only that signal. This port
/// carries the reason to the host's log. An implementation must not throw and must be safe from any thread.
/// </remarks>
public interface IDesignerDiagnostics
{
    /// <summary>
    /// Reports that the shared time budget of a provider check expired before every item was checked.
    /// </summary>
    /// <param name="check">The kind of check, for example <c>source access</c>.</param>
    /// <param name="completed">The number of items that were checked in time.</param>
    /// <param name="requested">The number of items that had to be checked.</param>
    void ProviderBudgetExpired(string check, int completed, int requested);

    /// <summary>
    /// Reports a retained source whose provider supplied unusable metadata.
    /// </summary>
    /// <param name="sourceId">The retained Designer source ID.</param>
    /// <param name="provider">The registered provider kind.</param>
    /// <param name="reason">A validation reason that contains no provider response data.</param>
    void ProviderMetadataRejected(Guid sourceId, string provider, string reason);
}
