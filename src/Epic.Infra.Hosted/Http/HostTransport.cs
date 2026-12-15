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

    private const int NotModified = 304;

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

    /// <summary>
    /// Sends one request and reads its answer, within the time a request gets and the size the caller allows.
    /// </summary>
    /// <typeparam name="T">What the caller makes of the answer.</typeparam>
    /// <param name="request">The request, with an absolute address.</param>
    /// <param name="maximumAnswerBytes">The largest body that is read.</param>
    /// <param name="read">Makes the result from the answer and its body, while the answer is still open.</param>
    /// <param name="cancellationToken">Cancels the exchange.</param>
    /// <param name="omitBody">Identifies refusals that need only the response headers.</param>
    /// <param name="optionalBodyStatus">A status whose headers remain conclusive if its details cannot be read.</param>
    /// <returns>What <paramref name="read"/> made.</returns>
    /// <exception cref="HostUnavailableException">No usable answer arrived, or the answer is a redirect.</exception>
    internal async Task<T> ExchangeAsync<T>(HttpRequestMessage request, int maximumAnswerBytes, Func<HttpResponseMessage, byte[], T> read,
        CancellationToken cancellationToken, Func<int, bool>? omitBody = null, int? optionalBodyStatus = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumAnswerBytes);
        Uri target = request.RequestUri ?? throw new ArgumentException("A request needs an address.", nameof(request));
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(RequestBudget);
        try
        {
            using HttpResponseMessage response = await _sender.SendAsync(request, budget.Token).ConfigureAwait(false);
            int status = (int)response.StatusCode;
            // A 304 answers a request that named what its sender holds. It names no other address, so it is no
            // redirect. Without such a request it is an answer that nothing asked for, and it is refused like one.
            bool notModified = status == NotModified && request.Headers.IfNoneMatch.Count > 0;
            if ((status is >= 300 and < 400 && !notModified) || (response.RequestMessage?.RequestUri ?? target) != target)
            {
                throw new HostUnavailableException(HostUnavailableReason.Redirected);
            }

            byte[] body = [];
            if (omitBody?.Invoke(status) != true)
            {
                try
                {
                    body = await ReadBodyAsync(response.Content, maximumAnswerBytes, budget.Token).ConfigureAwait(false);
                }
                catch (Exception failure) when (status == optionalBodyStatus &&
                    failure is IOException or HttpRequestException or OperationCanceledException
                        or HostUnavailableException { Reason: HostUnavailableReason.AnswerTooLarge })
                {
                    // A missing detail cannot make the already received refusal uncertain.
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            return read(response, body);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (OperationCanceledException timeout)
        {
            // The handler reports its connect timeout as a cancellation that wraps a timeout. The request did not leave
            // then. Once the budget has ended as well, it is not known which of the two ended the request.
            throw new HostUnavailableException(timeout.InnerException is TimeoutException && !budget.IsCancellationRequested
                ? HostUnavailableReason.NoConnection
                : HostUnavailableReason.TimedOut, timeout);
        }
        catch (HttpRequestException failure)
        {
            throw new HostUnavailableException(NeverLeft(failure) ? HostUnavailableReason.NoConnection : HostUnavailableReason.NoAnswer,
                WithoutAnswer(failure));
        }
        catch (IOException failure)
        {
            throw new HostUnavailableException(HostUnavailableReason.NoAnswer, WithoutAnswer(failure));
        }
    }

    // For an answer that is no valid HTTP, .NET quotes the line that it cannot read: the status line, a header or the
    // length of a part. Such a line can repeat what the other side was sent, and a log writes a failure with everything
    // behind it. So the quote goes no further, and what stays is the kind of the failure.
    private static Exception WithoutAnswer(Exception failure)
    {
        for (Exception? cause = failure; cause is not null; cause = cause.InnerException)
        {
            if (cause is HttpRequestException { HttpRequestError: HttpRequestError.InvalidResponse }
                or HttpIOException { HttpRequestError: HttpRequestError.InvalidResponse })
            {
                return new HttpRequestException(HttpRequestError.InvalidResponse, "The answer is not valid HTTP.");
            }
        }

        return failure;
    }

    // Without a connection the request never left, so a write that fails this way stored nothing.
    private static bool NeverLeft(HttpRequestException failure) => failure.HttpRequestError is HttpRequestError.NameResolutionError
        or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError or HttpRequestError.ProxyTunnelError;

    private static async Task<byte[]> ReadBodyAsync(HttpContent content, int maximumBytes, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > maximumBytes)
        {
            throw new HostUnavailableException(HostUnavailableReason.AnswerTooLarge);
        }

        Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var body = new MemoryStream();
            byte[] buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) != 0)
            {
                if (body.Length + read > maximumBytes)
                {
                    throw new HostUnavailableException(HostUnavailableReason.AnswerTooLarge);
                }

                body.Write(buffer, 0, read);
            }

            return body.ToArray();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _sender.Dispose();
}
