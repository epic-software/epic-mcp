using System.Net;

namespace Epic.Providers.Http;

/// <summary>
/// Reports a transport or deadline failure without carrying provider-controlled exception text.
/// </summary>
/// <remarks>
/// The exception that stopped the request is not attached, because a log or an error report prints the cause
/// of an exception. <see cref="Cause"/> keeps what may be known about it.
/// </remarks>
/// <param name="requestDispatched">Whether the transport began sending the request.</param>
/// <param name="cause">What stopped the request, when the transport could tell.</param>
public sealed class ProviderUnreachableException(bool requestDispatched, ProviderFailureCause cause = ProviderFailureCause.Unknown)
    : Exception($"The provider request did not complete ({cause}).")
{
    /// <summary>
    /// Indicates whether the transport began sending the request.
    /// </summary>
    /// <value><see langword="true"/> when a write behind this request may have reached the provider.</value>
    public bool RequestDispatched { get; } = requestDispatched;

    /// <summary>
    /// Tells what stopped the request.
    /// </summary>
    /// <value>A fixed word of the transport. It never holds provider or network text.</value>
    public ProviderFailureCause Cause { get; } = cause;

    /// <summary>
    /// Describes a failed send and keeps only the kind of its failure.
    /// </summary>
    /// <param name="error">The exception the send ended with.</param>
    /// <param name="requestDispatched">Whether the transport began sending the request.</param>
    /// <param name="callerCancelled">
    /// Whether the caller cancelled. Pass <see langword="true"/> only where a cancelled call is still reported
    /// as a failure, because a sent write may have completed.
    /// </param>
    /// <returns>The failure to throw in place of <paramref name="error"/>.</returns>
    public static ProviderUnreachableException From(Exception error, bool requestDispatched, bool callerCancelled = false) =>
        new(requestDispatched, Classify(error, callerCancelled));

    private static ProviderFailureCause Classify(Exception error, bool callerCancelled) => error switch
    {
        ProviderUnreachableException unreachable => unreachable.Cause,
        OperationCanceledException when callerCancelled => ProviderFailureCause.CallerCancelled,

        // The primary handler reports its connect timeout as a cancellation that wraps a timeout.
        OperationCanceledException { InnerException: TimeoutException } => ProviderFailureCause.ConnectTimeout,
        OperationCanceledException => ProviderFailureCause.OperationDeadline,
        HttpRequestException { StatusCode: HttpStatusCode.ProxyAuthenticationRequired } => ProviderFailureCause.Proxy,
        HttpRequestException request => request.HttpRequestError switch
        {
            HttpRequestError.NameResolutionError => ProviderFailureCause.NameResolution,
            HttpRequestError.ConnectionError => ProviderFailureCause.Connection,
            HttpRequestError.SecureConnectionError => ProviderFailureCause.SecureConnection,
            HttpRequestError.ProxyTunnelError => ProviderFailureCause.Proxy,
            HttpRequestError.ResponseEnded => ProviderFailureCause.ResponseEnded,
            HttpRequestError.HttpProtocolError or HttpRequestError.VersionNegotiationError
                or HttpRequestError.ExtendedConnectNotSupported or HttpRequestError.InvalidResponse
                or HttpRequestError.ConfigurationLimitExceeded => ProviderFailureCause.Protocol,
            _ => ProviderFailureCause.Unknown
        },
        IOException => ProviderFailureCause.ResponseEnded,
        _ => ProviderFailureCause.Unknown
    };
}
