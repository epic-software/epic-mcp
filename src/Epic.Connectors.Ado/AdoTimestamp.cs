namespace Epic.Connectors.Ado;

/// <summary>
/// Normalizes SDK timestamps before the connector exposes them to callers.
/// </summary>
internal static class AdoTimestamp
{
    /// <summary>
    /// Interprets an unspecified SDK time as UTC and normalizes times that already have a kind.
    /// </summary>
    internal static DateTimeOffset ToUtc(DateTime value) => value.Kind == DateTimeKind.Unspecified
        ? new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc))
        : new DateTimeOffset(value.ToUniversalTime());
}
