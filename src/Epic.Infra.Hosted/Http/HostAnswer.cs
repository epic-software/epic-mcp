namespace Epic.Infra.Hosted.Http;

/// <summary>
/// One complete answer of the host, read within the size limit of its request.
/// </summary>
/// <remarks>
/// The answer is untrusted input. The status is never 401 and never a redirect: <see cref="HostConnection"/> settles
/// those itself.
/// </remarks>
/// <param name="Status">The HTTP status code.</param>
/// <param name="MediaType">The media type of the body without parameters, or <see langword="null"/> when none was stated.</param>
/// <param name="Body">The bytes of the body.</param>
public sealed record HostAnswer(int Status, string? MediaType, ReadOnlyMemory<byte> Body);
