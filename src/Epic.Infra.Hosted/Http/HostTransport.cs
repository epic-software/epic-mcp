namespace Epic.Infra.Hosted.Http;

/// <summary>
/// Owns the one HTTP client that reaches the host.
/// </summary>
/// <remarks>
/// A test hands in a handler of its own. The handler for real use comes from <see cref="Create"/> and follows no
/// redirect, keeps no cookies and uses the proxy and certificate checks of the operating system.
/// </remarks>
public sealed class HostTransport : IDisposable
{
    /// <summary>
    /// The time one request gets, from sending it until its whole answer is read.
    /// </summary>
    public static readonly TimeSpan DefaultRequestBudget = TimeSpan.FromSeconds(100);

    private readonly HttpMessageInvoker _sender;

    /// <summary>
    /// Creates a transport over a handler.
    /// </summary>
    /// <param name="handler">The handler that sends requests. The transport disposes it.</param>
    /// <param name="requestBudget">The time one request gets.</param>
    public HostTransport(HttpMessageHandler handler, TimeSpan requestBudget)
    {
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(requestBudget, TimeSpan.Zero);
        _sender = new(handler, disposeHandler: true);
        RequestBudget = requestBudget;
    }

    /// <summary>
    /// Gets the time one request gets.
    /// </summary>
    public TimeSpan RequestBudget { get; }

    /// <summary>
    /// Creates the transport for real use.
    /// </summary>
    /// <returns>A transport that the caller disposes.</returns>
    public static HostTransport Create() => new(CreatePrimaryHandler(), DefaultRequestBudget);

    // A redirect would carry the request, and a client that follows it the token, to an address the person never
    // configured. Cookies have no use for a bearer token and would be state that outlives a sign-out.
    internal static SocketsHttpHandler CreatePrimaryHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    };

    internal Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        _sender.SendAsync(request, cancellationToken);

    /// <inheritdoc/>
    public void Dispose() => _sender.Dispose();
}
