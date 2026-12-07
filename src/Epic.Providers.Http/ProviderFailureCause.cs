namespace Epic.Providers.Http;

/// <summary>
/// Names what stopped a provider request, in words of the transport and never of the provider.
/// </summary>
/// <remarks>
/// A failed request leaves the transport without its exception, because the text of that exception may come
/// from the provider or from the network. This value is what remains, so that an operator can still tell a
/// name that does not resolve from a refused proxy or a deadline.
/// </remarks>
public enum ProviderFailureCause
{
    /// <summary>
    /// The transport reported nothing more specific.
    /// </summary>
    Unknown,

    /// <summary>
    /// The host name did not resolve.
    /// </summary>
    NameResolution,

    /// <summary>
    /// No connection could be opened, or it was refused or reset.
    /// </summary>
    Connection,

    /// <summary>
    /// No connection was opened within the connect timeout of the primary handler.
    /// </summary>
    ConnectTimeout,

    /// <summary>
    /// The TLS handshake failed.
    /// </summary>
    SecureConnection,

    /// <summary>
    /// A proxy refused the request or its tunnel.
    /// </summary>
    Proxy,

    /// <summary>
    /// The answer broke the HTTP protocol or a limit of the transport.
    /// </summary>
    Protocol,

    /// <summary>
    /// The connection ended before the answer was complete.
    /// </summary>
    ResponseEnded,

    /// <summary>
    /// One attempt exceeded its time limit.
    /// </summary>
    AttemptTimeout,

    /// <summary>
    /// The operation exceeded its budget across all attempts and waits.
    /// </summary>
    OperationDeadline,

    /// <summary>
    /// The caller cancelled after a request was sent whose outcome still had to be reported.
    /// </summary>
    CallerCancelled
}
