namespace Epic.Providers.Http;

/// <summary>
/// Reports an answer that is larger than its reader accepts. The answer arrived, so a write it answers was sent.
/// </summary>
/// <param name="limit">The largest accepted body, in bytes.</param>
public sealed class ProviderResponseTooLargeException(long limit)
    : Exception("The provider response exceeded the accepted size.")
{
    /// <summary>
    /// Gets the limit that the answer exceeded.
    /// </summary>
    /// <value>The largest accepted body, in bytes.</value>
    public long Limit { get; } = limit;
}
