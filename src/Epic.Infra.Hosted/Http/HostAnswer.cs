namespace Epic.Infra.Hosted.Http;

/// <summary>
/// One complete answer of the host, read within the size limit of its request.
/// </summary>
/// <remarks>
/// The answer is untrusted input. The status is never 401 and never a redirect: <see cref="HostConnection"/> settles
/// those itself. It is 304 only for a request that named the entity tag of what its sender holds.
/// </remarks>
/// <param name="Status">The HTTP status code.</param>
/// <param name="MediaType">The media type of the body without parameters, or <see langword="null"/> when none was stated.</param>
/// <param name="Body">The bytes of the body.</param>
public sealed record HostAnswer(int Status, string? MediaType, ReadOnlyMemory<byte> Body)
{
    /// <summary>
    /// Gets how long the host asked its caller to wait before the next request, or <see langword="null"/> when it
    /// named no time.
    /// </summary>
    /// <value>The value of <c>Retry-After</c> when the host gave it as a number of seconds.</value>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>
    /// Gets the strong entity tag that the host gave the body, in the quoted form of the <c>ETag</c> header, or
    /// <see langword="null"/> when it gave none or a weak one.
    /// </summary>
    /// <remarks>
    /// Only a strong tag says that two bodies are the same bytes, so only a strong tag lets a caller use what it
    /// holds in place of a body.
    /// </remarks>
    public string? EntityTag { get; init; }
}
